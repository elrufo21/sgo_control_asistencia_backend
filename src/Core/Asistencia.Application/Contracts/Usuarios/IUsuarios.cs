using Asistencia.Domain;

namespace Asistencia.Application.Contracts.Usuarios;

public interface IUsuarios
{
    Task<IReadOnlyList<UsuarioListado>> Listar(bool esGestor, int? area);
    Task<int> Guardar(string accion, int? id, Usuario? input, int actor, string? claveHash, CancellationToken cancelacion);
}
