using Asistencia.Domain;

namespace Asistencia.Application.Contracts.Atenciones;

public interface IAtenciones
{
    Task<IReadOnlyList<Atencion>> Listar(int? personal);
    Task<IReadOnlyList<AuditoriaAtencion>> Historial(long id);
    Task<int> Corregir(long id, int usuario, DateTime ahora, string motivo, DateTime inicio, DateTime fin, CancellationToken cancelacion);
    Task<int> Registrar(int personalId, string accion, DateTime ahora, string metodo, string? documento, string? paciente, string? detalle, CancellationToken cancelacion);
}
