using Asistencia.Infrastructure.Persistence;
using System.Data;
using Asistencia.Application.Contracts.Atenciones;
using Asistencia.Domain;
using Microsoft.Data.SqlClient;
using static Asistencia.Infrastructure.Persistence.SqlDatabase;

namespace Asistencia.Infrastructure.Repositories;

internal sealed class AtencionesRepository : IAtenciones
{
    private readonly SqlDatabase db;

    public AtencionesRepository(SqlDatabase db) => this.db = db;

    public Task<IReadOnlyList<Atencion>> Listar(int? personal) =>
        db.Query(LeerAtencion, @"SELECT a.Id id,a.PersonalId personalId,CONCAT(p.PersonalNombres,' ',p.PersonalApellidos) profesional,a.PacienteDocumento pacienteDocumento,a.PacienteNombre pacienteNombre,CONVERT(varchar(19),a.Inicio,126) inicio,CONVERT(varchar(19),a.Fin,126) fin,CASE WHEN a.Fin IS NULL THEN NULL ELSE DATEDIFF_BIG(second,a.Inicio,a.Fin) END duracionSegundos,a.Detalle detalle,a.MetodoInicio metodoInicio,a.MetodoFin metodoFin FROM dbo.CA_Atencion a JOIN dbo.CA_Personal p ON p.PersonalId=a.PersonalId WHERE (@personal IS NULL OR a.PersonalId=@personal) ORDER BY a.Id DESC", ("@personal", personal));

    public Task<IReadOnlyList<AuditoriaAtencion>> Historial(long id) =>
        db.Query(LeerAuditoriaAtencion, @"SELECT h.Id id,u.UsuarioAlias usuario,CONVERT(varchar(19),h.FechaHora,126) fechaHora,h.Motivo motivo,CONVERT(varchar(19),h.InicioAnterior,126) inicioAnterior,CONVERT(varchar(19),h.FinAnterior,126) finAnterior,CONVERT(varchar(19),h.InicioNuevo,126) inicioNuevo,CONVERT(varchar(19),h.FinNuevo,126) finNuevo FROM dbo.CA_AtencionAuditoria h JOIN dbo.CA_Usuario u ON u.UsuarioId=h.UsuarioId WHERE h.AtencionId=@id ORDER BY h.Id DESC", ("@id", id));

    public Task<int> Corregir(long id, int usuario, DateTime ahora, string motivo, DateTime inicio, DateTime fin, CancellationToken cancelacion) =>
        db.Procedure("dbo.CA_CorregirAtencion", cancelacion,
            Parameter("@Id", SqlDbType.BigInt, id),
            Parameter("@Usuario", SqlDbType.Int, usuario),
            Parameter("@Ahora", SqlDbType.DateTime2, ahora),
            Parameter("@Motivo", SqlDbType.NVarChar, motivo, 500),
            Parameter("@Inicio", SqlDbType.DateTime2, inicio),
            Parameter("@Fin", SqlDbType.DateTime2, fin));

    public async Task<int> Registrar(int personalId, string accion, DateTime ahora, string metodo, string? documento, string? paciente, string? detalle, CancellationToken cancelacion)
    {
        try
        {
            return await db.Procedure("dbo.CA_RegistrarAtencion", cancelacion,
            Parameter("@PersonalId", SqlDbType.Int, personalId),
            Parameter("@Accion", SqlDbType.VarChar, accion, 10),
            Parameter("@FechaHora", SqlDbType.DateTime2, ahora),
            Parameter("@Metodo", SqlDbType.VarChar, metodo, 10),
            Parameter("@Documento", SqlDbType.NVarChar, documento, 30),
            Parameter("@Paciente", SqlDbType.NVarChar, paciente, 180),
            Parameter("@Detalle", SqlDbType.NVarChar, detalle, 2000));

        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
            return -1;
        }
    }
    private static Atencion LeerAtencion(SqlDataReader row) => new(
        row.GetInt64(0), row.GetInt32(1), row.GetString(2),
        row.GetString(3), row.GetString(4), row.GetString(5),
        row.IsDBNull(6) ? null : row.GetString(6), row.IsDBNull(7) ? null : row.GetInt64(7), row.IsDBNull(8) ? null : row.GetString(8),
        row.GetString(9), row.IsDBNull(10) ? null : row.GetString(10));
    private static AuditoriaAtencion LeerAuditoriaAtencion(SqlDataReader row) => new(
        row.GetInt64(0), row.GetString(1), row.GetString(2),
        row.GetString(3), row.GetString(4), row.GetString(5),
        row.GetString(6), row.GetString(7));
}
