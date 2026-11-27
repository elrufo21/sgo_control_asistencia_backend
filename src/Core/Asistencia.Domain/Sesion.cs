namespace Asistencia.Domain;

public record Login(string? Usuario, string? Clave);

public record Bootstrap(string? Key, string? Usuario, string? Clave, int? PersonalId);

public sealed record CredencialesUsuario(int Id, string Alias, string ClaveHash, string Rol,
    int? PersonalId);
