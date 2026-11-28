namespace SimonFleet.Core.Privacy;

/// <summary>
/// Enmascara identificadores de dispositivo para usuarios no administradores,
/// p. ej. <c>DEV-8F3A-XC54</c> → <c>DEV-****-XC54</c>.
/// </summary>
public static class DeviceIdMasker
{
    private const string Mask = "****";
    private const int VisibleTailLength = 4;

    public static string MaskId(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return Mask;
        }

        var segments = deviceId.Trim().Split('-', StringSplitOptions.RemoveEmptyEntries);

        // Formato segmentado: se conservan prefijo y sufijo, y todo lo intermedio se colapsa
        // en una máscara de longitud fija para no revelar ni el contenido ni su tamaño.
        if (segments.Length >= 3)
        {
            return $"{segments[0]}-{Mask}-{segments[^1]}";
        }

        // Formato sin estructura: solo queda visible la cola, si el ID es lo bastante largo.
        var compact = string.Concat(segments);
        return compact.Length > VisibleTailLength * 2
            ? $"{Mask}{compact[^VisibleTailLength..]}"
            : Mask;
    }
}
