using Asistencia.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Asistencia.Application.Contracts.Personales;
using Asistencia.Domain;
using System.Data;
using System.Globalization;

using static Asistencia.Infrastructure.Persistence.SqlDatabase;

namespace Asistencia.Infrastructure.Repositories;

internal sealed class PersonalRepository : IPersonal
{
    private readonly SqlDatabase db;

    public PersonalRepository(SqlDatabase db) => this.db = db;

    public Task<int> Guardar(int actor, int? id, Empleado input, DateTime ahora, byte[]? foto, string? tipoFoto,
        CancellationToken cancelacion)
    {
        var nacimiento = string.IsNullOrEmpty(input.Nacimiento)
            ? (DateTime?)null
            : DateTime.ParseExact(input.Nacimiento, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        return db.Procedure("dbo.CA_GuardarPersonal", cancelacion,
            Parameter("@Actor", SqlDbType.Int, actor),
            Parameter("@Id", SqlDbType.Int, id),
            Parameter("@Nombres", SqlDbType.VarChar, input.Nombres!.Trim(), 140),
            Parameter("@Apellidos", SqlDbType.VarChar, input.Apellidos!.Trim(), 140),
            Parameter("@Dni", SqlDbType.VarChar, input.Dni!.Trim(), 20),
            Parameter("@AreaId", SqlDbType.Int, input.AreaId),
            Parameter("@Telefono", SqlDbType.VarChar, Opcional(input.Telefono), 40),
            Parameter("@Email", SqlDbType.VarChar, Opcional(input.Email), 100),
            Parameter("@Estado", SqlDbType.VarChar, input.Estado, 10),
            Parameter("@TurnoId", SqlDbType.Int, input.TurnoId),
            Parameter("@Ahora", SqlDbType.DateTime2, ahora),
            Parameter("@ActualizarNacimiento", SqlDbType.Bit, input.Nacimiento is not null),
            Parameter("@Nacimiento", SqlDbType.Date, nacimiento),
            Parameter("@Direccion", SqlDbType.VarChar, input.Direccion?.Trim(), 140),
            Parameter("@EliminarFoto", SqlDbType.Bit, input.EliminarFoto),
            Parameter("@Foto", SqlDbType.VarBinary, foto, -1),
            Parameter("@TipoFoto", SqlDbType.VarChar, tipoFoto, 30));
    }

    private static string? Opcional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();


    public Task<IReadOnlyList<PersonaCatalogo>> Catalogo(bool limitar, int? area) =>
        db.Query(LeerPersonaCatalogo, "SELECT PersonalId id,PersonalNombres nombres,PersonalApellidos apellidos FROM dbo.CA_Personal WHERE @limitar=0 OR AreaId=@area ORDER BY PersonalApellidos,PersonalNombres", ("@limitar", limitar ? 1 : 0), ("@area", area));

    public Task<IReadOnlyList<EmpleadoListado>> Listar() =>
        db.Query(LeerEmpleadoListado, "SELECT p.PersonalId id,p.PersonalNombres nombres,p.PersonalApellidos apellidos,p.PersonalDNI dni,p.AreaId areaId,a.AreaNombre area,p.PersonalTelefono telefono,p.PersonalEmail email,CONVERT(varchar(10),p.PersonalNacimiento,23) nacimiento,p.PersonalDireccion direccion,p.PersonalIngreso ingreso,CONVERT(varchar(19),p.PersonalActualizacion,126) actualizacion,p.PersonalEstado estado,p.TurnoId turnoId,CAST(CASE WHEN f.PersonalId IS NULL THEN 0 ELSE 1 END AS bit) tieneFoto,CAST(CASE WHEN h.PersonalId IS NULL AND p.Huella IS NULL THEN 0 ELSE 1 END AS bit) tieneHuella FROM dbo.CA_Personal p LEFT JOIN dbo.CA_Area a ON a.AreaId=p.AreaId LEFT JOIN dbo.CA_PersonalFoto f ON f.PersonalId=p.PersonalId LEFT JOIN dbo.CA_PersonalHuella h ON h.PersonalId=p.PersonalId ORDER BY p.PersonalApellidos,p.PersonalNombres");

    public Task<bool> BuscarDni(string dni, int? personalId) =>
        db.Exists("SELECT TOP 1 1 FROM dbo.CA_Personal WHERE PersonalDNI=@dni AND (@id IS NULL OR PersonalId<>@id)", ("@dni", dni), ("@id", personalId));

    public Task<bool> BuscarPersonalActivo(int id) =>
        db.Exists("SELECT PersonalId FROM dbo.CA_Personal WHERE PersonalId=@id AND PersonalEstado='ACTIVO'", ("@id", id));

    public Task<IReadOnlyList<TurnoPersonal>> TurnoPersonal(int id) =>
        db.Query(LeerTurnoPersonal, "SELECT PersonalId id,TurnoId turnoId FROM dbo.CA_Personal WHERE PersonalId=@id", ("@id", id));

    public Task<IReadOnlyList<HorarioDia>> DiasHorario(int id) =>
        db.Query(LeerHorarioDia, "SELECT DiaSemana diaSemana,TurnoId turnoId FROM dbo.CA_HorarioSemanal WHERE PersonalId=@id ORDER BY DiaSemana", ("@id", id));

    public Task<IReadOnlyList<ProteccionPersonal>> ProteccionPersonal(int personalId) =>
        db.Query(LeerProteccionPersonal, "SELECT p.AreaId,CASE WHEN EXISTS(SELECT 1 FROM dbo.CA_Usuario u JOIN dbo.CA_PermisoEfectivo i ON i.UsuarioId=u.UsuarioId WHERE u.PersonalId=p.PersonalId AND i.Codigo='seguridad' AND i.Permitido=1 AND i.Editar=1) OR EXISTS(SELECT 1 FROM dbo.CA_AreaIndicador i WHERE i.AreaId=p.AreaId AND i.IndicadorCodigo='seguridad' AND i.Permitido=1 AND i.Editar=1) THEN 1 ELSE 0 END esSeguridad,CASE WHEN EXISTS(SELECT 1 FROM dbo.CA_Usuario u WHERE u.PersonalId=p.PersonalId) THEN 1 ELSE 0 END tieneCuenta FROM dbo.CA_Personal p WHERE p.PersonalId=@id", ("@id", personalId));

    public async Task<FotoPersonal?> Foto(int id)
    {
        await using var cn = new SqlConnection(db.Connection()); await cn.OpenAsync();
        await using var cmd = new SqlCommand("SELECT Contenido,TipoContenido FROM dbo.CA_PersonalFoto WHERE PersonalId=@id", cn); cmd.Parameters.AddWithValue("@id", id);
        await using var rd = await cmd.ExecuteReaderAsync(); if (!await rd.ReadAsync()) return null;
        return new FotoPersonal((byte[])rd.GetValue(0), rd.GetString(1));
    }

    public async Task<int> Eliminar(int id)
    {
        await using var cn = new SqlConnection(db.Connection()); await cn.OpenAsync();
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync();
        await using var cmd = new SqlCommand("DELETE dbo.CA_PersonalFoto WHERE PersonalId=@id; DELETE dbo.CA_PersonalHuella WHERE PersonalId=@id; DELETE dbo.CA_Personal WHERE PersonalId=@id; SELECT @@ROWCOUNT;", cn, tx);
        cmd.Parameters.AddWithValue("@id", id);
        var eliminados = Convert.ToInt32(await cmd.ExecuteScalarAsync());
        await tx.CommitAsync();
        return eliminados;
    }

    public async Task<bool> GuardarHuella(int id, int usuario, string? personalActor, byte[] cifrada, CancellationToken cancelacion)
    {
        await using var cn = new SqlConnection(db.Connection()); await cn.OpenAsync(cancelacion);
        await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.Serializable, cancelacion);
        await using (var autorizacion = new SqlCommand(@"SELECT TOP 1 1 FROM dbo.CA_Personal destino WITH (UPDLOCK,HOLDLOCK)
            JOIN dbo.CA_Usuario actor WITH (HOLDLOCK) ON actor.UsuarioId=@usuario AND actor.Estado='ACTIVO' AND actor.PersonalId=@personalActor
            JOIN dbo.CA_Personal pa WITH (HOLDLOCK) ON pa.PersonalId=actor.PersonalId
            JOIN dbo.CA_PermisoEfectivo permiso ON permiso.UsuarioId=actor.UsuarioId AND permiso.Codigo='empleados' AND permiso.Permitido=1 AND permiso.Editar=1
            WHERE destino.PersonalId=@id AND destino.PersonalEstado='ACTIVO' AND (
              (NOT EXISTS(SELECT 1 FROM dbo.CA_AreaIndicador s WHERE s.AreaId=destino.AreaId AND s.IndicadorCodigo='seguridad' AND s.Permitido=1 AND s.Editar=1) AND NOT EXISTS(SELECT 1 FROM dbo.CA_Usuario du JOIN dbo.CA_PermisoEfectivo s ON s.UsuarioId=du.UsuarioId WHERE du.PersonalId=destino.PersonalId AND s.Codigo='seguridad' AND s.Permitido=1 AND s.Editar=1))
              OR EXISTS(SELECT 1 FROM dbo.CA_PermisoEfectivo s WHERE s.UsuarioId=actor.UsuarioId AND s.Codigo='seguridad' AND s.Permitido=1 AND s.Editar=1))", cn, tx))
        {
            autorizacion.Parameters.AddWithValue("@id", id); autorizacion.Parameters.AddWithValue("@usuario", usuario); autorizacion.Parameters.AddWithValue("@personalActor", (object?)personalActor ?? DBNull.Value);
            if (await autorizacion.ExecuteScalarAsync(cancelacion) is null) return false;
        }
        await using var cmd = new SqlCommand("UPDATE dbo.CA_PersonalHuella WITH (UPDLOCK,SERIALIZABLE) SET PlantillaProtegida=@huella,Formato='ZKFinger10',FechaRegistro=SYSUTCDATETIME() WHERE PersonalId=@id; IF @@ROWCOUNT=0 INSERT dbo.CA_PersonalHuella(PersonalId,PlantillaProtegida,Formato,FechaRegistro) VALUES(@id,@huella,'ZKFinger10',SYSUTCDATETIME());", cn, tx);
        cmd.Parameters.AddWithValue("@id", id); cmd.Parameters.Add("@huella", SqlDbType.VarBinary, -1).Value = cifrada;
        await cmd.ExecuteNonQueryAsync(cancelacion); await tx.CommitAsync(cancelacion); return true;
    }

    public async Task<int> GuardarHorario(int id, IReadOnlyList<HorarioDia> horario, CancellationToken cancelacion)
    {
        using var dias = new DataTable();
        dias.Columns.Add("DiaSemana", typeof(byte));
        dias.Columns.Add("TurnoId", typeof(int));
        foreach (var dia in horario)
            dias.Rows.Add((byte)dia.DiaSemana, (object?)dia.TurnoId ?? DBNull.Value);

        return await db.Procedure("dbo.CA_GuardarHorarioSemanal", cancelacion,
            Parameter("@PersonalId", SqlDbType.Int, id),
            Table("@Dias", "dbo.CA_DiasHorario", dias));
    }

    private static PersonaCatalogo LeerPersonaCatalogo(SqlDataReader row) => new(
        row.GetInt32(0), row.GetString(1), row.GetString(2));
    private static EmpleadoListado LeerEmpleadoListado(SqlDataReader row) => new(
        row.GetInt32(0), row.GetString(1), row.GetString(2),
        row.GetString(3), row.IsDBNull(4) ? null : row.GetInt32(4), row.IsDBNull(5) ? null : row.GetString(5),
        row.IsDBNull(6) ? null : row.GetString(6), row.IsDBNull(7) ? null : row.GetString(7), row.IsDBNull(8) ? null : row.GetString(8),
        row.IsDBNull(9) ? null : row.GetString(9), row.IsDBNull(10) ? null : row.GetString(10), row.IsDBNull(11) ? null : row.GetString(11),
        row.GetString(12), row.IsDBNull(13) ? null : row.GetInt32(13), row.GetBoolean(14),
        row.GetBoolean(15));
    private static TurnoPersonal LeerTurnoPersonal(SqlDataReader row) => new(
        row.GetInt32(0), row.IsDBNull(1) ? null : row.GetInt32(1));
    private static HorarioDia LeerHorarioDia(SqlDataReader row) => new(
        Convert.ToInt32(row.GetValue(0)), row.IsDBNull(1) ? null : row.GetInt32(1));
    private static ProteccionPersonal LeerProteccionPersonal(SqlDataReader row) => new(
        row.IsDBNull(0) ? null : row.GetInt32(0), row.GetInt32(1), row.GetInt32(2));
}
