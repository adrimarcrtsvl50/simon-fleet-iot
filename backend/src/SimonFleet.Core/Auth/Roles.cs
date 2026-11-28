namespace SimonFleet.Core.Auth;

/// <summary>Roles soportados por la plataforma.</summary>
public static class Roles
{
    /// <summary>Ve IDs de dispositivo completos y el sistema de alertas predictivas.</summary>
    public const string Admin = "admin";

    /// <summary>Operador: ve la flota con IDs enmascarados y sin alertas.</summary>
    public const string User = "user";

    public static bool IsValid(string? role) => role is Admin or User;
}
