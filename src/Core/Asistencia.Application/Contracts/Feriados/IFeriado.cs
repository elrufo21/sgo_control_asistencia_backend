using Asistencia.Domain;

namespace Asistencia.Application.Contracts.Feriados;

public interface IFeriado
{
    Task<IReadOnlyList<Feriado>> ListarFeriados(CancellationToken cancellationToken);
    Task<string?> CrearFeriado(string fecha, string nombre, CancellationToken cancellationToken);
    Task<string?> EditarFeriado(int id, string fecha, string nombre, CancellationToken cancellationToken);
    Task<string?> EliminarFeriado(int id, CancellationToken cancellationToken);
}
