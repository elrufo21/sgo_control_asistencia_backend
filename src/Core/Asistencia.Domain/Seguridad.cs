namespace Asistencia.Domain;

public record PermisoAreaEntrada(string? Codigo, bool Permitido, bool Crear, bool Editar, bool Eliminar);

public record MatrizArea(List<PermisoAreaEntrada?>? Permisos);

public record PermisoUsuarioEntrada(string? Codigo, bool? Permitido, bool? Crear, bool? Editar, bool? Eliminar);

public record MatrizUsuario(List<PermisoUsuarioEntrada?>? Permisos);

public sealed record PermisoArea(string Codigo, string Nombre, bool PermiteCrear, bool PermiteEditar,
    bool PermiteEliminar, bool Permitido, bool Crear, bool Editar,
    bool Eliminar);

public sealed record UsuarioSeguridad(int Id, string Usuario, string Personal, string? Area);

public sealed record PermisoUsuario(string Codigo, string Nombre, bool PermiteCrear, bool PermiteEditar,
    bool PermiteEliminar, bool? Permitido, bool? Crear, bool? Editar,
    bool? Eliminar, bool? EfectivoPermitido, bool? EfectivoCrear, bool? EfectivoEditar,
    bool? EfectivoEliminar);
