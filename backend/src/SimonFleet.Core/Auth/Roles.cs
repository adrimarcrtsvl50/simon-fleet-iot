namespace SimonFleet.Core.Auth;

/// <summary>Roles: admin ve el ID del dispositivo y las alertas; user ve la flota con el ID enmascarado.</summary>
public static class Roles
{
    public const string Admin = "admin";
    public const string User = "user";
    public static bool IsValid(string? role) => role is Admin or User;
}
