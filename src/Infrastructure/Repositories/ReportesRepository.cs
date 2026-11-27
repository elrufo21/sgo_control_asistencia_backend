using Asistencia.Infrastructure.Persistence;
using System.Data;
using Asistencia.Application.Contracts.Reportes;
using Asistencia.Domain;
using Microsoft.Data.SqlClient;
using static Asistencia.Infrastructure.Persistence.SqlDatabase;

namespace Asistencia.Infrastructure.Repositories;

internal sealed class ReportesRepository : IReportes
{
    private readonly SqlDatabase db;

    public ReportesRepository(SqlDatabase db) => this.db = db;

    public Task<IReadOnlyList<FilaReporteAsistencia>> ReporteAsistencia(DateTime inicio, DateTime fin, DateTime ahora, CancellationToken cancelacion) =>
        db.QueryProcedure(LeerFilaReporteAsistencia, "dbo.CA_ReporteAsistencia", cancelacion,
            Parameter("@Desde", SqlDbType.Date, inicio),
            Parameter("@Hasta", SqlDbType.Date, fin),
            Parameter("@Ahora", SqlDbType.DateTime2, ahora));

    public Task<IReadOnlyList<MarcaAsistencia>> MiAsistencia(int id) =>
        db.Query(LeerMarcaAsistencia, "SELECT TOP 20 CONCAT(a.Id,'-',v.orden) id,CONVERT(varchar(19),v.fechaHora,120) fechaHora,v.tipo FROM dbo.CA_Asistencia a CROSS APPLY (VALUES (1,a.HoraIngreso,'ENTRADA'),(2,a.SalidaRefrigerio,'SALIDA REFRIGERIO'),(3,a.IngresoRefrigerio,'RETORNO REFRIGERIO'),(4,a.HoraSalida,'SALIDA')) v(orden,fechaHora,tipo) WHERE a.PersonalId=@id AND v.fechaHora IS NOT NULL ORDER BY v.fechaHora DESC,a.Id DESC,v.orden DESC", ("@id", id));

    private static FilaReporteAsistencia LeerFilaReporteAsistencia(SqlDataReader row) => new(
        row.GetInt64(0), row.GetInt32(1), row.GetString(2),
        row.GetString(3), row.IsDBNull(4) ? null : row.GetString(4), row.IsDBNull(5) ? null : row.GetString(5),
        row.IsDBNull(6) ? null : row.GetString(6), row.IsDBNull(7) ? null : row.GetString(7), row.IsDBNull(8) ? null : row.GetString(8),
        row.IsDBNull(9) ? null : row.GetString(9), row.IsDBNull(10) ? null : row.GetString(10), row.GetInt32(11),
        row.GetString(12), row.GetString(13), Convert.ToInt32(row.GetValue(14)));
    private static MarcaAsistencia LeerMarcaAsistencia(SqlDataReader row) => new(
        row.GetString(0), row.GetString(1), row.GetString(2));
}
