using Asistencia.Domain;

namespace Asistencia.Application.Contracts.Reportes;

public interface IReportes
{
    Task<IReadOnlyList<FilaReporteAsistencia>> ReporteAsistencia(DateTime inicio, DateTime fin, DateTime ahora, CancellationToken cancelacion);
    Task<IReadOnlyList<MarcaAsistencia>> MiAsistencia(int id);
}
