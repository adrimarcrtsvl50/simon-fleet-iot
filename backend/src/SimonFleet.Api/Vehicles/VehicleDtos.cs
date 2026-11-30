using SimonFleet.Api.Data.Entities;
using SimonFleet.Core.Fuel;
using SimonFleet.Core.Privacy;

namespace SimonFleet.Api.Vehicles;

public sealed record ReadingDto(
    DateTimeOffset RecordedAt,
    double Latitude,
    double Longitude,
    double SpeedKmh,
    double FuelLiters,
    double TemperatureC);

/// <summary>Resultado del cálculo predictivo. Solo se entrega a administradores.</summary>
public sealed record PredictionDto(FuelStatus Status, double? ConsumptionRateLph, double? AutonomyHours);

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
