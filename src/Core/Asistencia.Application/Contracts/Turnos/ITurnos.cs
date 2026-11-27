using Asistencia.Domain;

namespace Asistencia.Application.Contracts.Turnos;

public interface ITurnos
{
    Task<IReadOnlyList<TurnoListado>> Listar();
    Task<int> Crear(Turno turno);
    Task<int> Editar(int id, Turno turno);
    Task<int> Eliminar(int id);
}
