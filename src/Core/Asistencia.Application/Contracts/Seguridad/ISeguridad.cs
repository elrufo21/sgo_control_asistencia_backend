using Asistencia.Domain;

namespace Asistencia.Application.Contracts.Seguridad;

public interface ISeguridad
{
    Task<bool> BuscarArea(int areaId);
    Task<IReadOnlyList<PermisoArea>> PermisosArea(int areaId);
    Task<IReadOnlyList<UsuarioSeguridad>> UsuariosActivos();
    Task<bool> BuscarUsuario(int id);
    Task<IReadOnlyList<PermisoUsuario>> PermisosUsuario(int id);
    Task<int> GuardarArea(int actor, int areaId, IReadOnlyList<PermisoAreaEntrada?> permisos, CancellationToken cancelacion);
    Task<int> GuardarUsuario(int actor, int id, IReadOnlyList<PermisoUsuarioEntrada?> permisos, CancellationToken cancelacion);
}
