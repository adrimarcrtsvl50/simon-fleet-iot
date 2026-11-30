using SimonFleet.Api.Data.Entities;
using SimonFleet.Core.Fuel;
using SimonFleet.Core.Privacy;

namespace SimonFleet.Api.Vehicles;

/// <summary>Medición tal como la ve el cliente. Los campos se describen en la documentación de la API.</summary>
public sealed record ReadingDto(
    DateTimeOffset RecordedAt, double Latitude, double Longitude,
    double SpeedKmh, double FuelLiters, double TemperatureC);

/// <summary>Cálculo de autonomía. Solo se entrega a un administrador.</summary>
public sealed record PredictionDto(FuelStatus Status, double? ConsumptionRateLph, double? AutonomyHours);

/// <summary>Vehículo con su última lectura. prediction es null si quien consulta no es administrador.</summary>
public sealed record VehicleDto(
    Guid Id, string DeviceId, string Plate, string Name, double TankCapacityLiters,
    ReadingDto? LastReading, PredictionDto? Prediction);

public static class VehicleMapper
{
    /// <summary>
    /// Único punto donde un vehículo se convierte en lo que ve el cliente.
    /// Quien no es administrador no recibe el ID real del dispositivo ni la predicción.
    /// </summary>
    public static VehicleDto ToDto(Vehicle vehicle, bool isAdmin)
    {
        var state = vehicle.State;
        return new VehicleDto(
            vehicle.Id,
            isAdmin ? vehicle.DeviceId : DeviceIdMasker.MaskId(vehicle.DeviceId),
            vehicle.Plate, vehicle.Name, vehicle.TankCapacityLiters,
            state is null ? null : new ReadingDto(
                state.RecordedAt, state.Latitude, state.Longitude,
                state.SpeedKmh, state.FuelLiters, state.TemperatureC),
            state is null || !isAdmin ? null : new PredictionDto(
                state.FuelStatus, state.ConsumptionRateLph, state.AutonomyHours));
    }
}
