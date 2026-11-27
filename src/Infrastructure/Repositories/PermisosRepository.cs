using Asistencia.Infrastructure.Persistence;
using System.Data;
using Asistencia.Application.Contracts.Permisos;
using Asistencia.Domain;
using Microsoft.Data.SqlClient;
using static Asistencia.Infrastructure.Persistence.SqlDatabase;

namespace Asistencia.Infrastructure.Repositories;

internal sealed class PermisosRepository : IPermisos
{
    private readonly SqlDatabase db;

    public PermisosRepository(SqlDatabase db) => this.db = db;

    public Task<IReadOnlyList<ResumenPermisosHoras>> Resumen(DateTime inicio, DateTime fin) =>
        db.Query(LeerResumenPermisosHoras, @"SELECT p.PersonalId id,CONCAT(p.PersonalNombres,' ',p.PersonalApellidos) empleado,p.PersonalEstado estado,lim.LimiteMinutos limite,ISNULL(m.usado,0) usado FROM dbo.CA_Personal p OUTER APPLY (SELECT TOP 1 LimiteMinutos FROM dbo.CA_PermisoAsignacion WHERE PersonalId=p.PersonalId AND VigenteDesde<=@inicio ORDER BY VigenteDesde DESC) lim OUTER APPLY (SELECT SUM(DATEDIFF(second,CASE WHEN z.Salida<@inicio THEN @inicio ELSE z.Salida END,CASE WHEN z.Retorno>@fin THEN @fin ELSE z.Retorno END))/60 usado FROM dbo.CA_Permiso z WHERE z.PersonalId=p.PersonalId AND z.Estado='FINALIZADO' AND z.Salida<@fin AND z.Retorno>@inicio) m ORDER BY p.PersonalApellidos,p.PersonalNombres", ("@inicio", inicio), ("@fin", fin));

    public Task<IReadOnlyList<PermisoHoras>> Listar(DateTime inicio, DateTime fin) =>
        db.Query(LeerPermisoHoras, @"SELECT x.Id id,x.PersonalId personalId,CONCAT(p.PersonalNombres,' ',p.PersonalApellidos) empleado,CONVERT(varchar(10),x.Fecha,23) fecha,x.Estado estado,CONVERT(varchar(19),x.Salida,126) salida,CONVERT(varchar(19),x.Retorno,126) retorno FROM dbo.CA_Permiso x JOIN dbo.CA_Personal p ON p.PersonalId=x.PersonalId WHERE x.Estado IN ('EN_CURSO','FINALIZADO') AND ((x.Fecha>=@inicio AND x.Fecha<@fin) OR (x.Salida<@fin AND x.Retorno>@inicio)) ORDER BY x.Fecha DESC,x.Id DESC", ("@inicio", inicio), ("@fin", fin));

    public Task<IReadOnlyList<AuditoriaPermiso>> Historial(int id) =>
        db.Query(LeerAuditoriaPermiso, "SELECT a.Id id,u.UsuarioAlias usuario,CONVERT(varchar(19),a.FechaHora,126) fechaHora,a.Motivo motivo,CONVERT(varchar(19),a.SalidaAnterior,126) salidaAnterior,CONVERT(varchar(19),a.RetornoAnterior,126) retornoAnterior,CONVERT(varchar(19),a.SalidaNueva,126) salidaNueva,CONVERT(varchar(19),a.RetornoNuevo,126) retornoNuevo FROM dbo.CA_PermisoAuditoria a JOIN dbo.CA_Usuario u ON u.UsuarioId=a.UsuarioId WHERE a.PermisoId=@id ORDER BY a.Id DESC", ("@id", id));

    public Task<int> Asignar(int id, DateTime mes, int minutos, int usuario, DateTime ahora, CancellationToken cancelacion) =>
        db.Procedure("dbo.CA_AsignarPermisoHoras", cancelacion,
            Parameter("@Id", SqlDbType.Int, id),
            Parameter("@Mes", SqlDbType.Date, mes),
            Parameter("@Minutos", SqlDbType.Int, minutos),
            Parameter("@Usuario", SqlDbType.Int, usuario),
            Parameter("@Ahora", SqlDbType.DateTime2, ahora));

    public Task<int> Corregir(int id, int usuario, DateTime ahora, string motivo, DateTime salida, DateTime retorno, CancellationToken cancelacion) =>
        db.Procedure("dbo.CA_CorregirPermisoHoras", cancelacion,
            Parameter("@Id", SqlDbType.Int, id),
            Parameter("@Usuario", SqlDbType.Int, usuario),
            Parameter("@Ahora", SqlDbType.DateTime2, ahora),
            Parameter("@Motivo", SqlDbType.NVarChar, motivo, 500),
            Parameter("@Salida", SqlDbType.DateTime2, salida),
            Parameter("@Retorno", SqlDbType.DateTime2, retorno));

    private static ResumenPermisosHoras LeerResumenPermisosHoras(SqlDataReader row) => new(
        row.GetInt32(0), row.GetString(1), row.GetString(2),
        row.IsDBNull(3) ? null : row.GetInt32(3), row.GetInt32(4));
    private static PermisoHoras LeerPermisoHoras(SqlDataReader row) => new(
        row.GetInt32(0), row.GetInt32(1), row.GetString(2),
        row.GetString(3), row.GetString(4), row.GetString(5),
        row.IsDBNull(6) ? null : row.GetString(6));
    private static AuditoriaPermiso LeerAuditoriaPermiso(SqlDataReader row) => new(
        row.GetInt64(0), row.GetString(1), row.GetString(2),
        row.GetString(3), row.IsDBNull(4) ? null : row.GetString(4), row.IsDBNull(5) ? null : row.GetString(5),
        row.IsDBNull(6) ? null : row.GetString(6), row.IsDBNull(7) ? null : row.GetString(7));
}
