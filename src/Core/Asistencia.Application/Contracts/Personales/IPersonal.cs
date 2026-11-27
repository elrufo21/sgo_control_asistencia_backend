using Asistencia.Domain;

namespace Asistencia.Application.Contracts.Personales;

public interface IPersonal
{
    Task<int> Guardar(int actor, int? id, Empleado input, DateTime ahora, byte[]? foto, string? tipoFoto, CancellationToken cancelacion);
    Task<IReadOnlyList<PersonaCatalogo>> Catalogo(bool limitar, int? area);
    Task<IReadOnlyList<EmpleadoListado>> Listar();
    Task<bool> BuscarDni(string dni, int? personalId);
    Task<bool> BuscarPersonalActivo(int id);
    Task<IReadOnlyList<TurnoPersonal>> TurnoPersonal(int id);
    Task<IReadOnlyList<HorarioDia>> DiasHorario(int id);
    Task<IReadOnlyList<ProteccionPersonal>> ProteccionPersonal(int personalId);
    Task<FotoPersonal?> Foto(int id);
    Task<int> Eliminar(int id);
    Task<bool> GuardarHuella(int id, int usuario, string? personalActor, byte[] cifrada, CancellationToken cancelacion);
    Task<int> GuardarHorario(int id, IReadOnlyList<HorarioDia> horario, CancellationToken cancelacion);
}
