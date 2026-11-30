using SimonFleet.Api.Data.Entities;
using SimonFleet.Core.Fuel;
using SimonFleet.Core.Privacy;

namespace SimonFleet.Api.Vehicles;

/// <summary>Una medición de un vehículo, tal como la ve el cliente.</summary>
/// <param name="RecordedAt">Momento de la medición en el dispositivo, en UTC.</param>
/// <param name="Latitude">Latitud en grados.</param>
/// <param name="Longitude">Longitud en grados.</param>
/// <param name="SpeedKmh">Velocidad en kilómetros por hora.</param>
/// <param name="FuelLiters">Combustible restante, en litros.</param>
/// <param name="TemperatureC">Temperatura del sensor, en grados Celsius.</param>
public sealed record ReadingDto(
    DateTimeOffset RecordedAt,
    double Latitude,
    double Longitude,
    double SpeedKmh,
    double FuelLiters,
    double TemperatureC);

/// <summary>Resultado del cálculo predictivo. Solo se entrega a administradores.</summary>
/// <param name="Status">Estado del combustible: datos insuficientes, detenido, normal, alerta o crítico.</param>
/// <param name="ConsumptionRateLph">Consumo estimado, en litros por hora. Nulo si no se puede calcular.</param>
/// <param name="AutonomyHours">Horas de marcha que quedan al ritmo actual. Nulo si el vehículo no consume.</param>
public sealed record PredictionDto(FuelStatus Status, double? ConsumptionRateLph, double? AutonomyHours);

/// <summary>Vehículo de la flota con su última lectura.</summary>
/// <param name="Id">Identificador del vehículo. Se usa para pedir el histórico.</param>
/// <param name="DeviceId">Identificador del dispositivo. Enmascarado si quien consulta no es administrador.</param>
/// <param name="Plate">Placa.</param>
/// <param name="Name">Nombre visible en el panel, por ejemplo «Camión 01».</param>
/// <param name="TankCapacityLiters">Capacidad del tanque, en litros.</param>
/// <param name="LastReading">Última medición recibida. Nula si el vehículo aún no ha reportado.</param>
/// <param name="Prediction">Predicción de combustible. Nula para quien no es administrador, o si no hay lectura.</param>
public sealed record VehicleDto(
    Guid Id,
    string DeviceId,
    string Plate,
    string Name,
    double TankCapacityLiters,
    ReadingDto? LastReading,
    PredictionDto? Prediction);

/// <summary>
/// Único punto donde un vehículo se convierte en lo que ve el cliente. La privacidad se aplica aquí,
/// en el servidor: un usuario no administrador nunca recibe el ID real del dispositivo ni la
/// información predictiva, ni por REST ni por WebSocket.
/// </summary>
public static class VehicleMapper
{
    public static VehicleDto ToDto(Vehicle vehicle, bool isAdmin)
    {
        var state = vehicle.State;

        return new VehicleDto(
            vehicle.Id,
            isAdmin ? vehicle.DeviceId : DeviceIdMasker.MaskId(vehicle.DeviceId),
            vehicle.Plate,
            vehicle.Name,
            vehicle.TankCapacityLiters,
            state is null
                ? null
                : new ReadingDto(
                    state.RecordedAt, state.Latitude, state.Longitude,
                    state.SpeedKmh, state.FuelLiters, state.TemperatureC),
            state is null || !isAdmin
                ? null
                : new PredictionDto(state.FuelStatus, state.ConsumptionRateLph, state.AutonomyHours));
    }
}
