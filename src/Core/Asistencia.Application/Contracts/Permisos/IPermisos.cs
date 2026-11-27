using Asistencia.Domain;

namespace Asistencia.Application.Contracts.Permisos;

public interface IPermisos
{
    Task<IReadOnlyList<ResumenPermisosHoras>> Resumen(DateTime inicio, DateTime fin);
    Task<IReadOnlyList<PermisoHoras>> Listar(DateTime inicio, DateTime fin);
    Task<IReadOnlyList<AuditoriaPermiso>> Historial(int id);
    Task<int> Asignar(int id, DateTime mes, int minutos, int usuario, DateTime ahora, CancellationToken cancelacion);
    Task<int> Corregir(int id, int usuario, DateTime ahora, string motivo, DateTime salida, DateTime retorno, CancellationToken cancelacion);
}
