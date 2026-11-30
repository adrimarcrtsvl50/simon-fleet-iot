using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using SimonFleet.Api.Auth;
using SimonFleet.Api.Configuration;
using SimonFleet.Core.Telemetry;

namespace SimonFleet.Api.Telemetry;

/// <summary>Lote de lecturas acumuladas sin conexión. El campo se describe en la documentación de la API.</summary>
public sealed record TelemetryBatchRequest(IReadOnlyList<TelemetryInput> Readings);

public static class TelemetryEndpoints
{
    public static IEndpointRouteBuilder MapTelemetryEndpoints(this IEndpointRouteBuilder app)
    {
        // Solo dispositivos: se autentican con X-Device-Key, no con el JWT de los usuarios.
        var group = app.MapGroup("/api/telemetry").WithTags("Telemetría").RequireAuthorization(Policies.Device);
        group.MapPost("/", IngestOneAsync).WithSummary("Ingesta de una lectura (GPS, combustible, temperatura).");
        group.MapPost("/batch", IngestBatchAsync).WithSummary("Ingesta de un lote, para dispositivos que acumularon lecturas sin conexión.");
        return app;
    }

    private static async Task<Results<Ok<IngestResult>, ProblemHttpResult>> IngestOneAsync(
        TelemetryInput reading, TelemetryIngestionService ingestion, CancellationToken cancellationToken)
    {
        var result = await ingestion.IngestAsync([reading], cancellationToken);
        return result.Rejected.Count == 0
            ? TypedResults.Ok(result)
            : TypedResults.Problem(title: "Lectura rechazada.", detail: result.Rejected[0].Reason, statusCode: StatusCodes.Status422UnprocessableEntity);
    }

    /// <summary>Guarda las lecturas válidas y devuelve las inválidas. Una corrupta no bloquea la cola del dispositivo.</summary>
    private static async Task<Results<Ok<IngestResult>, ProblemHttpResult>> IngestBatchAsync(
        TelemetryBatchRequest request, TelemetryIngestionService ingestion, IOptions<IngestSettings> settings, CancellationToken cancellationToken)
    {
        var maxBatchSize = settings.Value.MaxBatchSize;
        if (request.Readings.Count == 0 || request.Readings.Count > maxBatchSize)
        {
            return TypedResults.Problem(
                title: "Tamaño de lote inválido.",
                detail: $"El lote debe tener entre 1 y {maxBatchSize} lecturas.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        return TypedResults.Ok(await ingestion.IngestAsync(request.Readings, cancellationToken));
    }
}
