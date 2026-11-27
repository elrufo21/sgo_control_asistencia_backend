namespace Asistencia.Domain;

public sealed record PermisoSesion(string Codigo, bool Crear, bool Editar, bool Eliminar);
public sealed record DatosSesion(string Rol, int? PersonalId, int? AreaId, string? Nombres, string? Apellidos,
    IReadOnlyList<PermisoSesion> Permisos);
