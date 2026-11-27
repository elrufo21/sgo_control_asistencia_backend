using Asistencia.Domain;

namespace Asistencia.Application.Contracts.Areas;

public interface IArea
{
    Task<IReadOnlyList<Area>> ListarAreas(CancellationToken cancellationToken);
    Task<bool> AreaTienePersonal(int id, CancellationToken cancellationToken);
    Task<string?> CrearArea(string nombre, CancellationToken cancellationToken);
    Task<string?> EditarArea(int id, string nombre, CancellationToken cancellationToken);
    Task<string?> EliminarArea(int id, CancellationToken cancellationToken);
}
