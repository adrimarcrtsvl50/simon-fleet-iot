namespace SimonFleet.Core.Privacy;

/// <summary>Enmascara el ID para quien no es administrador: DEV-8F3A-XC54 queda DEV-****-XC54.</summary>
public static class DeviceIdMasker
{
    private const string Mask = "****";
    private const int VisibleTailLength = 4;

    public static string MaskId(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
            return Mask;

        var segments = deviceId.Trim().Split('-', StringSplitOptions.RemoveEmptyEntries);

        // Con tres segmentos se conservan prefijo y sufijo. La máscara tiene longitud fija.
        if (segments.Length >= 3)
            return $"{segments[0]}-{Mask}-{segments[^1]}";

        // Sin esa estructura solo queda visible la cola, si el ID es lo bastante largo.
        var compact = string.Concat(segments);
        return compact.Length > VisibleTailLength * 2 ? $"{Mask}{compact[^VisibleTailLength..]}" : Mask;
    }
}
