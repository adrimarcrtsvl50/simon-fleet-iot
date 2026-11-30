using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using SimonFleet.Api.Auth;

namespace SimonFleet.Api.Configuration;

/// <summary>Texto de Scalar: descripción general, el candado de autenticación y un ejemplo en cada modelo.</summary>
internal static class OpenApiDocumentation
{
    private const string BearerScheme = "Bearer";
    private const string DeviceScheme = "DeviceKey";
    private const string BearerHelp =
        "Cabecera Authorization: Bearer {accessToken}. En el candado Bearer pega solo el accessToken de POST /api/auth/login (empieza por eyJ), sin la palabra Bearer.";

    public static void Configure(OpenApiOptions options)
    {
        options.AddDocumentTransformer((document, _, _) =>
        {
            DescribeDocument(document);
            return Task.CompletedTask;
        });
        options.AddOperationTransformer((operation, context, _) =>
        {
            DescribeOperation(operation, context);
            return Task.CompletedTask;
        });
        options.AddSchemaTransformer((schema, context, _) =>
        {
            DescribeSchema(schema, context);
            return Task.CompletedTask;
        });
    }

    private static void DescribeDocument(OpenApiDocument document)
    {
        document.Info.Title = "Simon Fleet";
        document.Info.Description =
            """
            Monitoreo de una flota. Los dispositivos envían posición, combustible y temperatura. La API guarda el histórico, estima la autonomía y avisa cuando el combustible no alcanza.

            En Scalar, el candado Auth:
            - Bearer: el accessToken de POST /api/auth/login (empieza por eyJ). No escribas la palabra Bearer. Sirve para vehículos, alertas y notificaciones.
            - DeviceKey: cabecera X-Device-Key. En la demo: dev-only-device-key-0123456789. Solo POST /api/telemetry y /batch. Un JWT aquí responde 401.
            - Demo: admin@simonfleet.test / Admin#2026 y operador@simonfleet.test / Operador#2026. El operador no ve predicción ni alertas, y el identificador del dispositivo va enmascarado.

            El WebSocket /ws no está en este documento: el token va en el primer mensaje.
            """;

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[BearerScheme] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "Pega solo el accessToken de POST /api/auth/login, sin la palabra Bearer.",
        };
        document.Components.SecuritySchemes[DeviceScheme] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Header,
            Name = DeviceKeyAuthenticationHandler.HeaderName,
            Description = "Clave del dispositivo, no el JWT. En la demo: dev-only-device-key-0123456789.",
        };
    }

    private static void DescribeOperation(OpenApiOperation operation, OpenApiOperationTransformerContext context)
    {
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        var path = context.Description.RelativePath ?? string.Empty;
        if (metadata.OfType<IAllowAnonymous>().Any())
        {
            if (path.Contains("api/auth/login", StringComparison.Ordinal))
                Append(operation, "Esta ruta no lleva Authorization. La respuesta incluye accessToken: ese valor se pega en el candado Bearer.");
            return;
        }

        var policies = metadata.OfType<IAuthorizeData>().Select(data => data.Policy).ToList();
        if (policies.Count == 0)
            return;

        var device = policies.Contains(Policies.Device);
        var scheme = device ? DeviceScheme : BearerScheme;
        operation.Security ??= [];
        operation.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(scheme, context.Document)] = [] });
        Append(operation, AuthNote(policies, device));
    }

    private static string AuthNote(List<string?> policies, bool device)
    {
        if (device)
            return "No acepta Authorization: Bearer. Un token de persona aquí responde 401. En el candado, esquema DeviceKey. En la demo la clave es dev-only-device-key-0123456789.";

        if (policies.Contains(Policies.AdminOnly))
            return BearerHelp + " El usuario tiene que ser administrador; un operador recibe 403.";

        return BearerHelp;
    }

    private static void DescribeSchema(OpenApiSchema schema, OpenApiSchemaTransformerContext context)
    {
        var typeName = context.JsonTypeInfo.Type.Name;
        if (context.JsonPropertyInfo is { } property)
        {
            ApplyPropertyDescription(schema, context, typeName, property);
            return;
        }

        if (Models.TryGetValue(typeName, out var modelText))
            schema.Description = modelText;

        if (schema.Examples is { Count: > 0 } || !Examples.TryGetValue(typeName, out var sample))
            return;

        schema.Examples ??= [];
        schema.Examples.Add(JsonNode.Parse(sample)!);
    }

    private static void ApplyPropertyDescription(
        OpenApiSchema schema, OpenApiSchemaTransformerContext context, string typeName, JsonPropertyInfo property)
    {
        var owner = (property.AttributeProvider as PropertyInfo)?.DeclaringType?.Name;
        if (owner is not null && Properties.TryGetValue($"{owner}.{property.Name}", out var propertyText))
        {
            schema.Metadata ??= new Dictionary<string, object>();
            schema.Metadata["x-ref-description"] = propertyText;
            if (!Models.ContainsKey(typeName))
                schema.Description = propertyText;
        }

        if (Models.TryGetValue(typeName, out var namedModel))
            schema.Description = namedModel;

        DescribeComponent(context, typeName);
    }

    private static void Append(OpenApiOperation operation, string text) =>
        operation.Description = string.IsNullOrWhiteSpace(operation.Description)
            ? text
            : operation.Description.TrimEnd() + "\n\n" + text;

    /// <summary>Copia la descripción al esquema de Models cuando el tipo solo aparece como campo de otro.</summary>
    private static void DescribeComponent(OpenApiSchemaTransformerContext context, string typeName)
    {
        if (!Models.TryGetValue(typeName, out var text)
            || context.Document?.Components?.Schemas is not { } schemas
            || !schemas.TryGetValue(typeName, out var component)
            || component is not OpenApiSchema concrete)
        {
            return;
        }

        concrete.Description = text;
    }

    private static readonly Dictionary<string, string> Models = new()
    {
        ["LoginRequest"] = "Correo y contraseña para obtener un token. No lleva Authorization.",
        ["LoginResponse"] = "Token emitido. accessToken es lo que se pega después en Authorization: Bearer.",
        ["UserDto"] = "Usuario autenticado. El rol admin ve predicción y alertas; user es el operador y no las recibe.",
        ["VehicleDto"] = "Vehículo de la flota con su última lectura. prediction llega null si quien consulta no es administrador.",
        ["ReadingDto"] = "Una medición de posición, velocidad, combustible y temperatura.",
        ["PredictionDto"] = "Cálculo de autonomía. Solo se entrega a un administrador.",
        ["TelemetryInput"] = "Lectura que envía un dispositivo. Va en POST /api/telemetry, con X-Device-Key, no con el JWT.",
        ["TelemetryBatchRequest"] = "Varias lecturas guardadas por el dispositivo mientras no tenía conexión.",
        ["IngestResult"] = "Qué pasó con el lote: cuántas se guardaron, cuántas ya existían y cuáles se rechazaron.",
        ["RejectedReading"] = "Una lectura del lote que no se guardó, con el motivo.",
        ["AlertDto"] = "Alerta de combustible bajo. Solo la recibe un administrador.",
        ["PushTokenRequest"] = "Token de Expo del teléfono, para avisarle al administrador cuando nace una alerta.",
        ["FuelStatus"] = "Estado del combustible. insufficientData: faltan lecturas. idle: no está consumiendo. normal: autonomía por encima de una hora. warning: por debajo de una hora. critical: por debajo de 30 minutos.",
        ["AlertSeverity"] = "Gravedad de la alerta. warning: autonomía por debajo de una hora. critical: por debajo de 30 minutos.",
        ["AlertType"] = "Motivo de la alerta. lowFuelPredicted: la autonomía prevista bajó del umbral.",
        ["HttpValidationProblemDetails"] = "Error de validación. errors indica qué campo falló y por qué.",
    };

    private static readonly Dictionary<string, string> Properties = new()
    {
        ["LoginRequest.email"] = "Correo del usuario. No distingue mayúsculas.",
        ["LoginRequest.password"] = "Contraseña en texto. Se compara con el hash PBKDF2 y no se guarda.",
        ["LoginResponse.accessToken"] = "JWT que empieza por eyJ. Se envía como Authorization: Bearer {accessToken}.",
        ["LoginResponse.expiresAt"] = "Momento UTC en el que el token deja de ser válido.",
        ["LoginResponse.user"] = "Usuario al que pertenece el token.",
        ["UserDto.id"] = "Identificador estable del usuario.",
        ["UserDto.email"] = "Correo con el que inició sesión.",
        ["UserDto.role"] = "admin o user. user es el operador.",
        ["VehicleDto.id"] = "Identificador del vehículo. Se usa para pedir el histórico.",
        ["VehicleDto.deviceId"] = "Identificador del dispositivo. Enmascarado si quien consulta no es administrador.",
        ["VehicleDto.plate"] = "Placa.",
        ["VehicleDto.name"] = "Nombre visible, por ejemplo Camión 01.",
        ["VehicleDto.tankCapacityLiters"] = "Capacidad del tanque, en litros.",
        ["VehicleDto.lastReading"] = "Última medición. Null si el vehículo aún no ha reportado.",
        ["VehicleDto.prediction"] = "Predicción de combustible. Null para quien no es administrador.",
        ["ReadingDto.recordedAt"] = "Momento de la medición en el dispositivo, en UTC.",
        ["ReadingDto.latitude"] = "Latitud en grados.",
        ["ReadingDto.longitude"] = "Longitud en grados.",
        ["ReadingDto.speedKmh"] = "Velocidad en kilómetros por hora.",
        ["ReadingDto.fuelLiters"] = "Combustible restante, en litros.",
        ["ReadingDto.temperatureC"] = "Temperatura del sensor, en grados Celsius.",
        ["PredictionDto.status"] = "insufficientData, idle, normal, warning o critical.",
        ["PredictionDto.consumptionRateLph"] = "Consumo estimado, en litros por hora. Null si no se puede calcular.",
        ["PredictionDto.autonomyHours"] = "Horas de marcha que quedan. Null si el vehículo no consume.",
        ["TelemetryInput.deviceId"] = "Identificador del dispositivo, como lo envía el equipo. Máximo 64 caracteres.",
        ["TelemetryInput.recordedAt"] = "Momento de la medición, en UTC. No más de 5 minutos al futuro ni más de 30 días de antigüedad.",
        ["TelemetryInput.latitude"] = "Latitud en grados, entre -90 y 90.",
        ["TelemetryInput.longitude"] = "Longitud en grados, entre -180 y 180.",
        ["TelemetryInput.speedKmh"] = "Velocidad en kilómetros por hora, entre 0 y 300.",
        ["TelemetryInput.fuelLiters"] = "Combustible restante, en litros, entre 0 y 2000.",
        ["TelemetryInput.temperatureC"] = "Temperatura en grados Celsius, entre -60 y 200.",
        ["TelemetryBatchRequest.readings"] = "Lecturas del lote. Entre 1 y 500.",
        ["IngestResult.accepted"] = "Lecturas nuevas que se guardaron.",
        ["IngestResult.duplicates"] = "Lecturas que ya existían y no se volvieron a insertar.",
        ["IngestResult.rejected"] = "Lecturas inválidas o de un dispositivo desconocido.",
        ["RejectedReading.index"] = "Posición de la lectura dentro del lote, empezando en 0.",
        ["RejectedReading.deviceId"] = "Identificador de dispositivo que traía la lectura.",
        ["RejectedReading.reason"] = "Por qué se rechazó.",
        ["AlertDto.id"] = "Identificador de la alerta. Se usa para reconocerla.",
        ["AlertDto.vehicleId"] = "Vehículo al que pertenece.",
        ["AlertDto.vehicleName"] = "Nombre del vehículo.",
        ["AlertDto.plate"] = "Placa del vehículo.",
        ["AlertDto.deviceId"] = "Identificador del dispositivo, sin enmascarar.",
        ["AlertDto.type"] = "Hoy solo lowFuelPredicted.",
        ["AlertDto.severity"] = "warning por debajo de una hora, o critical por debajo de 30 minutos.",
        ["AlertDto.message"] = "Texto listo para mostrar.",
        ["AlertDto.autonomyHours"] = "Horas de autonomía estimadas en el último cambio.",
        ["AlertDto.fuelLiters"] = "Litros restantes en ese momento.",
        ["AlertDto.createdAt"] = "Momento en que se abrió la alerta.",
        ["AlertDto.updatedAt"] = "Último cambio: apertura, escalada, reconocimiento o cierre.",
        ["AlertDto.acknowledgedAt"] = "Momento en que un administrador la marcó como vista. Null si nadie la ha reconocido.",
        ["AlertDto.resolvedAt"] = "Momento en que se cerró, al recargar o al superar 1,2 horas de autonomía. Null mientras sigue activa.",
        ["PushTokenRequest.token"] = "Token de Expo, con la forma ExponentPushToken[...].",
    };

    private static readonly Dictionary<string, string> Examples = new()
    {
        ["LoginRequest"] = """{"email":"admin@simonfleet.test","password":"Admin#2026"}""",
        ["LoginResponse"] = """{"accessToken":"eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.ejemplo.firma","expiresAt":"2026-11-28T23:00:00Z","user":{"id":"8d6f1c2a-4b33-4e11-9a70-1c2d3e4f5a6b","email":"admin@simonfleet.test","role":"admin"}}""",
        ["UserDto"] = """{"id":"8d6f1c2a-4b33-4e11-9a70-1c2d3e4f5a6b","email":"admin@simonfleet.test","role":"admin"}""",
        ["VehicleDto"] = """{"id":"3f1c2a44-7b0e-4d2a-9c11-6a0e5b7d1f20","deviceId":"DEV-9K2M-TR07","plate":"WTR-407","name":"Camión 01","tankCapacityLiters":200,"lastReading":{"recordedAt":"2026-11-28T21:03:02Z","latitude":4.711,"longitude":-74.0721,"speedKmh":42,"fuelLiters":36,"temperatureC":31.5},"prediction":{"status":"warning","consumptionRateLph":36,"autonomyHours":1}}""",
        ["ReadingDto"] = """{"recordedAt":"2026-11-28T21:03:02Z","latitude":4.711,"longitude":-74.0721,"speedKmh":42,"fuelLiters":36,"temperatureC":31.5}""",
        ["PredictionDto"] = """{"status":"warning","consumptionRateLph":36,"autonomyHours":1}""",
        ["TelemetryInput"] = """{"deviceId":"DEV-9K2M-TR07","recordedAt":"2026-11-28T21:03:02Z","latitude":4.711,"longitude":-74.0721,"speedKmh":42,"fuelLiters":36,"temperatureC":31.5}""",
        ["TelemetryBatchRequest"] = """{"readings":[{"deviceId":"DEV-9K2M-TR07","recordedAt":"2026-11-28T21:03:02Z","latitude":4.711,"longitude":-74.0721,"speedKmh":42,"fuelLiters":36,"temperatureC":31.5}]}""",
        ["IngestResult"] = """{"accepted":1,"duplicates":0,"rejected":[]}""",
        ["RejectedReading"] = """{"index":0,"deviceId":"DEV-DESCONOCIDO","reason":"Dispositivo desconocido."}""",
        ["AlertDto"] = """{"id":"a1b2c3d4-e5f6-4789-8abc-def012345678","vehicleId":"3f1c2a44-7b0e-4d2a-9c11-6a0e5b7d1f20","vehicleName":"Camión 01","plate":"WTR-407","deviceId":"DEV-9K2M-TR07","type":"lowFuelPredicted","severity":"warning","message":"Autonomía inferior a 1 hora.","autonomyHours":0.8,"fuelLiters":28,"createdAt":"2026-11-28T21:05:00Z","updatedAt":"2026-11-28T21:05:00Z","acknowledgedAt":null,"resolvedAt":null}""",
        ["PushTokenRequest"] = """{"token":"ExponentPushToken[ejemploDeToken]"}""",
    };
}
