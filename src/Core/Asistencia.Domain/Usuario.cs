namespace Asistencia.Domain;

public record Usuario(string? UsuarioAlias, string? Clave, string? Rol, string? Estado, int? PersonalId) { public bool Valid(bool create) => !string.IsNullOrWhiteSpace(UsuarioAlias) && UsuarioAlias.Length <= 60 && (Rol == "ADMIN" || Rol == "EMPLEADO") && (Estado == "ACTIVO" || Estado == "INACTIVO") && (!create && string.IsNullOrEmpty(Clave) || Clave is { Length: >= 6 and <= 200 }) && PersonalId > 0; }

public sealed record UsuarioListado(int Id, string Usuario, string Rol, string Estado,
    int? PersonalId, string Nombre, string? Area);
