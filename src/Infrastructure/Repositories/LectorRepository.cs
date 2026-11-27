using Asistencia.Infrastructure.Persistence;
using System.Data;
using Asistencia.Application.Contracts.Lector;
using Asistencia.Domain;
using Microsoft.Data.SqlClient;
using static Asistencia.Infrastructure.Persistence.SqlDatabase;

namespace Asistencia.Infrastructure.Repositories;

internal sealed class LectorRepository : ILector
{
    private readonly SqlDatabase db;

    public LectorRepository(SqlDatabase db) => this.db = db;

    public Task<IReadOnlyList<PlantillaProtegida>> Plantillas() =>
        db.Query(LeerPlantillaProtegida, "SELECT h.PersonalId id,h.PlantillaProtegida huella FROM dbo.CA_PersonalHuella h JOIN dbo.CA_Personal p ON p.PersonalId=h.PersonalId WHERE p.PersonalEstado='ACTIVO' AND h.Formato='ZKFinger10'");

    public Task<IReadOnlyList<IdentidadLector>> Identidad(int id) =>
        db.Query(LeerIdentidadLector, "SELECT p.PersonalCodigo codigo,CONCAT(p.PersonalNombres,' ',p.PersonalApellidos) nombres,a.AreaNombre area,CASE WHEN LEN(ISNULL(p.PersonalDNI,''))>4 THEN '****'+RIGHT(p.PersonalDNI,4) ELSE '****' END dni,p.PersonalEstado estado,f.Contenido fotoBytes,f.TipoContenido fotoTipo FROM dbo.CA_Personal p LEFT JOIN dbo.CA_Area a ON a.AreaId=p.AreaId LEFT JOIN dbo.CA_PersonalFoto f ON f.PersonalId=p.PersonalId WHERE p.PersonalId=@id", ("@id", id));

    public Task<IReadOnlyList<JornadaLector>> JornadasPersonal(int id, DateTime fecha, long? jornadaId) =>
        db.Query(LeerJornadaLector, ConsultaJornada + " WHERE a.PersonalId=@id AND ((@jornada IS NOT NULL AND a.Id=@jornada) OR (@jornada IS NULL AND (a.Fecha=@fecha OR (a.Fecha=DATEADD(day,-1,@fecha) AND a.SalidaProgramada<a.EntradaProgramada AND a.NroMarcacion<a.MarcacionesProgramadas)))) ORDER BY a.Fecha DESC", ("@id", id), ("@fecha", fecha), ("@jornada", jornadaId));

    public Task<IReadOnlyList<PermisoLector>> PermisosPersonal(int id, DateTime fecha) =>
        db.Query(LeerPermisoLector, ConsultaPermisosLector + " AND x.PersonalId=@id ORDER BY x.Salida DESC,x.Id DESC", ("@fecha", fecha), ("@id", id));

    public Task<IReadOnlyList<JornadaLector>> Jornada(long jornadaId, int personalId) =>
        db.Query(LeerJornadaLector, ConsultaJornada + " WHERE a.Id=@id AND a.PersonalId=@personal", ("@id", jornadaId), ("@personal", personalId));

    public Task<IReadOnlyList<PermisoLector>> PermisosHoy(DateTime fecha) =>
        db.Query(LeerPermisoLector, ConsultaPermisosLector + " ORDER BY x.Salida DESC,x.Id DESC", ("@fecha", fecha));

    public Task<IReadOnlyList<JornadaLector>> JornadasHoy(DateTime fecha) =>
        db.Query(LeerJornadaLector, ConsultaJornada + FiltroJornadasHoy, ("@fecha", fecha));

    public async Task<EvaluacionMarcacion?> Evaluar(int personalId, DateTime fechaHora, string modo, CancellationToken cancelacion)
    {
        await using var connection = new SqlConnection(db.Connection());
        await connection.OpenAsync(cancelacion);
        await using var command = new SqlCommand(modo == "" ? "dbo.CA_EvaluarMarcacion" : "dbo.CA_MarcarPermiso", connection)
        {
            CommandType = CommandType.StoredProcedure
        };
        command.Parameters.Add(Parameter("@PersonalId", SqlDbType.Int, personalId));
        command.Parameters.Add(Parameter("@FechaHora", SqlDbType.DateTime2, fechaHora));
        if (modo != "") command.Parameters.Add(Parameter("@Accion", SqlDbType.VarChar, modo, 10));
        try
        {
            if (modo != "")
                return new EvaluacionMarcacion(Convert.ToString(await command.ExecuteScalarAsync(cancelacion)) ?? "", true, 0, 0);

            await using var reader = await command.ExecuteReaderAsync(cancelacion);
            if (!await reader.ReadAsync(cancelacion)) return null;
            return new EvaluacionMarcacion(reader.GetString(0), reader.GetBoolean(1), reader.GetInt64(2), reader.GetInt32(3));
        }
        catch (SqlException ex) when (ex.Number == 50000)
        {
            return new EvaluacionMarcacion("", false, 0, 0, ex.Message);
        }
    }

    public async Task<string?> Confirmar(ConfirmacionMarca marca, CancellationToken cancelacion)
    {
        await using var connection = new SqlConnection(db.Connection());
        await connection.OpenAsync(cancelacion);
        await using var command = new SqlCommand("dbo.CA_EvaluarMarcacion", connection) { CommandType = CommandType.StoredProcedure };
        command.Parameters.Add(Parameter("@PersonalId", SqlDbType.Int, marca.PersonalId));
        command.Parameters.Add(Parameter("@FechaHora", SqlDbType.DateTime2, marca.FechaHora));
        command.Parameters.Add(Parameter("@Confirmar", SqlDbType.Bit, true));
        command.Parameters.Add(Parameter("@JornadaEsperada", SqlDbType.BigInt, marca.JornadaId));
        command.Parameters.Add(Parameter("@NumeroEsperado", SqlDbType.Int, marca.Numero));
        try
        {
            await using var reader = await command.ExecuteReaderAsync(cancelacion);
            return await reader.ReadAsync(cancelacion) ? reader.GetString(0) : null;
        }
        catch (SqlException ex) when (ex.Number == 50000)
        {
            throw new MarcacionException(ex.Message);
        }
    }
    const string ConsultaJornada = "SELECT a.Id id,CONVERT(varchar(10),a.Fecha,23) fecha,CONCAT(p.PersonalNombres,' ',p.PersonalApellidos) nombres,CONVERT(varchar(8),a.HoraIngreso,108) ingreso,CONVERT(varchar(8),a.SalidaRefrigerio,108) salidaRefrigerio,CONVERT(varchar(8),a.IngresoRefrigerio,108) retornoRefrigerio,CONVERT(varchar(8),a.HoraSalida,108) salida,a.NroMarcacion nroMarcacion,a.MarcacionesProgramadas marcacionesProgramadas,CASE WHEN a.Estado='T' THEN 'TARDE' ELSE 'A TIEMPO' END estado FROM dbo.CA_Asistencia a JOIN dbo.CA_Personal p ON p.PersonalId=a.PersonalId";
    const string FiltroJornadasHoy = " WHERE a.Fecha=@fecha OR (a.HoraIngreso>=@fecha AND a.HoraIngreso<DATEADD(day,1,@fecha)) OR (a.SalidaRefrigerio>=@fecha AND a.SalidaRefrigerio<DATEADD(day,1,@fecha)) OR (a.IngresoRefrigerio>=@fecha AND a.IngresoRefrigerio<DATEADD(day,1,@fecha)) OR (a.HoraSalida>=@fecha AND a.HoraSalida<DATEADD(day,1,@fecha)) ORDER BY a.HoraIngreso DESC,a.Id DESC";
    const string ConsultaPermisosLector = "SELECT x.Id id,CONVERT(varchar(10),x.Fecha,23) fecha,CONCAT(p.PersonalNombres,' ',p.PersonalApellidos) nombres,CONVERT(varchar(19),x.Salida,126) salida,CONVERT(varchar(19),x.Retorno,126) retorno,x.Estado estado FROM dbo.CA_Permiso x JOIN dbo.CA_Personal p ON p.PersonalId=x.PersonalId WHERE x.Estado IN ('EN_CURSO','FINALIZADO') AND ((x.Salida>=@fecha AND x.Salida<DATEADD(day,1,@fecha)) OR (x.Retorno>=@fecha AND x.Retorno<DATEADD(day,1,@fecha)) OR (x.Estado='EN_CURSO' AND x.Salida<@fecha))";

    private static PlantillaProtegida LeerPlantillaProtegida(SqlDataReader row) => new(
        row.GetInt32(0), row.GetFieldValue<byte[]>(1));
    private static IdentidadLector LeerIdentidadLector(SqlDataReader row) => new(
        row.IsDBNull(0) ? null : row.GetString(0), row.GetString(1), row.IsDBNull(2) ? null : row.GetString(2),
        row.GetString(3), row.GetString(4), row.IsDBNull(5) ? null : row.GetFieldValue<byte[]>(5),
        row.IsDBNull(6) ? null : row.GetString(6));
    private static JornadaLector LeerJornadaLector(SqlDataReader row) => new(
        row.GetInt64(0), row.GetString(1), row.GetString(2),
        row.IsDBNull(3) ? null : row.GetString(3), row.IsDBNull(4) ? null : row.GetString(4), row.IsDBNull(5) ? null : row.GetString(5),
        row.IsDBNull(6) ? null : row.GetString(6), row.GetInt32(7), Convert.ToInt32(row.GetValue(8)),
        row.GetString(9));
    private static PermisoLector LeerPermisoLector(SqlDataReader row) => new(
        row.GetInt32(0), row.GetString(1), row.GetString(2),
        row.GetString(3), row.IsDBNull(4) ? null : row.GetString(4), row.GetString(5));
}
