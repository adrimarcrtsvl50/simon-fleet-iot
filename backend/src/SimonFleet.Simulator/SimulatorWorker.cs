using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Options;

namespace SimonFleet.Simulator;

/// <summary>
/// Simula una flota de dispositivos IoT que reportan a la API por HTTP.
/// </summary>
/// <remarks>
/// Se comporta como un dispositivo real frente a la falta de conexión: cada lectura entra en un búfer
/// en memoria y solo sale de él cuando la API confirma haberla recibido. Si la API no responde, las
/// lecturas se acumulan y se reenvían en lotes al volver. Como las marcas de tiempo caen siempre en
/// una rejilla fija, un reenvío repetido choca con el índice único del servidor y no duplica datos.
/// </remarks>
public sealed class SimulatorWorker(
    IHttpClientFactory httpClientFactory,
    IOptions<SimulatorOptions> options,
    TimeProvider time,
    ILogger<SimulatorWorker> logger)
    : BackgroundService
{
    public const string HttpClientName = "fleet-api";

    private readonly SimulatorOptions _options = options.Value;
    private readonly Queue<Reading> _buffer = new();
    private bool _apiWasDown;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(_options.IntervalSeconds);
        var backfill = TimeSpan.FromMinutes(_options.BackfillMinutes);
        var fleet = _options.Vehicles
            .Select(vehicle => new VehicleSimulation(vehicle, RouteCatalog.Get(vehicle.Route), backfill))
            .ToList();

        var liveStart = AlignToGrid(time.GetUtcNow(), interval);
        var next = liveStart - backfill + interval;

        logger.LogInformation(
            "Simulando {Count} vehículos cada {Interval} s contra {Api} ({Backfill} min de historia inicial).",
            fleet.Count, _options.IntervalSeconds, _options.ApiBaseUrl, _options.BackfillMinutes);

        using var timer = new PeriodicTimer(interval, time);
        do
        {
            // Genera todas las lecturas pendientes hasta «ahora»: la historia inicial en la primera
            // vuelta y, después, una por intervalo (o varias si el proceso se quedó atrás).
            var now = time.GetUtcNow();
            for (; next <= now; next += interval)
            {
                foreach (var vehicle in fleet)
                {
                    Enqueue(vehicle.Advance(interval, next));
                }
            }

            await FlushAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private void Enqueue(Reading reading)
    {
        _buffer.Enqueue(reading);

        // Búfer acotado: si la desconexión dura demasiado se sacrifican las lecturas más antiguas.
        while (_buffer.Count > _options.MaxBufferedReadings)
        {
            _buffer.Dequeue();
        }
    }

    private async Task FlushAsync(CancellationToken cancellationToken)
    {
        var client = httpClientFactory.CreateClient(HttpClientName);

        while (_buffer.Count > 0)
        {
            var batch = _buffer.Take(_options.MaxBatchSize).ToList();
            try
            {
                using var response = await client.PostAsJsonAsync(
                    "/api/telemetry/batch", new { readings = batch }, cancellationToken);

                if (IsTransient(response.StatusCode))
                {
                    ReportApiDown($"respuesta {(int)response.StatusCode}");
                    return;
                }

                if (!response.IsSuccessStatusCode)
                {
                    // Error permanente (clave incorrecta, lote inválido): reintentar no lo arregla.
                    logger.LogError(
                        "La API rechazó el lote con {Status}; se descartan {Count} lecturas. Revise Simulator:DeviceKey.",
                        (int)response.StatusCode, batch.Count);
                }
                else if (_apiWasDown)
                {
                    logger.LogInformation("API disponible de nuevo. Reenviando lecturas acumuladas.");
                    _apiWasDown = false;
                }
            }
            catch (Exception exception) when (
                exception is HttpRequestException or TaskCanceledException
                && !cancellationToken.IsCancellationRequested)
            {
                ReportApiDown(exception.Message);
                return;
            }

            // Solo ahora, con la entrega confirmada, las lecturas salen del búfer.
            for (var i = 0; i < batch.Count; i++)
            {
                _buffer.Dequeue();
            }
        }
    }

    private void ReportApiDown(string reason)
    {
        _apiWasDown = true;
        logger.LogWarning(
            "API no disponible ({Reason}). {Count} lecturas en búfer; se reintentará.", reason, _buffer.Count);
    }

    private static bool IsTransient(HttpStatusCode status) =>
        (int)status >= 500 || status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests;

    private static DateTimeOffset AlignToGrid(DateTimeOffset instant, TimeSpan interval) =>
        new(instant.Ticks - instant.Ticks % interval.Ticks, TimeSpan.Zero);
}
