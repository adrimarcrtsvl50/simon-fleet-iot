using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SimonFleet.Api.Configuration;
using SimonFleet.Api.Data;
using SimonFleet.Api.Data.Entities;
using SimonFleet.Core.Auth;
using SimonFleet.Core.Fuel;

namespace SimonFleet.Api.Push;

/// <summary>Envía notificaciones push a los administradores cuando aparece un riesgo nuevo.</summary>
public interface IPushNotifier
{
    void NotifyAlert(Alert alert, Vehicle vehicle);
}

/// <summary>
/// Envía las notificaciones a través del servicio Expo Push. Trabaja en segundo plano con una cola:
/// la ingesta solo encola y nunca espera ni falla por culpa de un servicio externo.
/// </summary>
public sealed class ExpoPushDispatcher(
    IServiceScopeFactory scopeFactory,
    IHttpClientFactory httpClientFactory,
    IOptions<PushSettings> settings,
    ILogger<ExpoPushDispatcher> logger)
    : BackgroundService, IPushNotifier
{
    public const string HttpClientName = "expo-push";
    private const int ExpoBatchLimit = 100;

    private readonly Channel<PushJob> _queue = Channel.CreateBounded<PushJob>(
        new BoundedChannelOptions(200) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    public void NotifyAlert(Alert alert, Vehicle vehicle)
    {
        if (!settings.Value.Enabled)
        {
            return;
        }

        var title = alert.Severity == AlertSeverity.Critical
            ? $"Combustible crítico: {vehicle.Name}"
            : $"Combustible bajo: {vehicle.Name}";

        _queue.Writer.TryWrite(new PushJob(title, $"{vehicle.Plate} · {alert.Message}", alert.Id, vehicle.Id));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var job in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await SendAsync(job, stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Una notificación perdida no debe tumbar el servicio: la alerta sigue visible en el panel.
                logger.LogWarning(exception, "No se pudo enviar la notificación push de la alerta {AlertId}.", job.AlertId);
            }
        }
    }

    private async Task SendAsync(PushJob job, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FleetDbContext>();

        var tokens = await (
            from token in db.PushTokens
            join user in db.Users on token.UserId equals user.Id
            where user.Role == Roles.Admin
            select token.Token).ToListAsync(cancellationToken);

        if (tokens.Count == 0)
        {
            return;
        }

        var http = httpClientFactory.CreateClient(HttpClientName);
        foreach (var chunk in tokens.Chunk(ExpoBatchLimit))
        {
            var messages = chunk.Select(token => new ExpoMessage(
                token, job.Title, job.Body, new ExpoData(job.AlertId, job.VehicleId)));

            using var response = await http.PostAsJsonAsync(settings.Value.ExpoEndpoint, messages, cancellationToken);
            response.EnsureSuccessStatusCode();

            var result = await response.Content.ReadFromJsonAsync<ExpoResponse>(cancellationToken);
            await RemoveUnregisteredTokensAsync(db, chunk, result, cancellationToken);
        }

        logger.LogInformation("Notificación push enviada a {Count} dispositivo(s).", tokens.Count);
    }

    /// <summary>Expo responde un ticket por mensaje, en el mismo orden. Los tokens dados de baja se eliminan.</summary>
    private static async Task RemoveUnregisteredTokensAsync(
        FleetDbContext db, string[] sent, ExpoResponse? response, CancellationToken cancellationToken)
    {
        var tickets = response?.Data ?? [];
        var unregistered = sent
            .Where((_, index) => index < tickets.Count && tickets[index].Details?.Error == "DeviceNotRegistered")
            .ToList();

        if (unregistered.Count > 0)
        {
            await db.PushTokens.Where(token => unregistered.Contains(token.Token)).ExecuteDeleteAsync(cancellationToken);
        }
    }

    private sealed record PushJob(string Title, string Body, Guid AlertId, Guid VehicleId);

    private sealed record ExpoData(Guid AlertId, Guid VehicleId);

    private sealed record ExpoMessage(string To, string Title, string Body, ExpoData Data)
    {
        public string Sound => "default";

        public string Priority => "high";

        public string ChannelId => "alerts";
    }

    private sealed record ExpoResponse(List<ExpoTicket>? Data);

    private sealed record ExpoTicket(string? Status, string? Message, ExpoTicketDetails? Details);

    private sealed record ExpoTicketDetails(string? Error);
}
