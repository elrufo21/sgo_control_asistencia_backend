using Asistencia.Infrastructure.Persistence;
using Asistencia.Application.Contracts.Identity;
using Asistencia.Domain;
using System.Data;
using Microsoft.Data.SqlClient;

namespace Asistencia.Infrastructure.Repositories;

internal sealed class SesionRepository : ISesion
{
    private readonly SqlDatabase db;

    public SesionRepository(SqlDatabase db) => this.db = db;

    public async Task<DatosSesion?> Leer(int usuario, CancellationToken cancelacion)
    {
        const string sql = """
            SELECT u.Rol, u.PersonalId, p.AreaId, p.PersonalNombres, p.PersonalApellidos
            FROM dbo.CA_Usuario u LEFT JOIN dbo.CA_Personal p ON p.PersonalId=u.PersonalId
            WHERE u.UsuarioId=@usuario AND u.Estado='ACTIVO';

            SELECT Codigo, Crear, Editar, Eliminar FROM dbo.CA_PermisoEfectivo
            WHERE UsuarioId=@usuario AND Permitido=1;
            """;
        await using var connection = new SqlConnection(db.Connection());
        await connection.OpenAsync(cancelacion);
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@usuario", SqlDbType.Int).Value = usuario;

        await using var reader = await command.ExecuteReaderAsync(cancelacion);
        if (!await reader.ReadAsync(cancelacion)) return null;

        var permisos = new List<PermisoSesion>();
        var datos = new DatosSesion(reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetInt32(1),
            reader.IsDBNull(2) ? null : reader.GetInt32(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            permisos);

        if (datos.AreaId.HasValue && await reader.NextResultAsync(cancelacion))
        {
            while (await reader.ReadAsync(cancelacion))
                permisos.Add(new PermisoSesion(reader.GetString(0), reader.GetBoolean(1), reader.GetBoolean(2), reader.GetBoolean(3)));
        }
        return datos;
    }
    public Task<bool> PersonalDisponible(int id) =>
        db.Exists("SELECT PersonalId FROM dbo.CA_Personal WHERE PersonalId=@id AND AreaId IS NOT NULL AND PersonalEstado='ACTIVO'", ("@id", id));

    public Task<int> CrearAdministrador(string alias, string hash, int personalId) =>
        db.Execute("INSERT INTO dbo.CA_Usuario (UsuarioAlias,ClaveHash,Rol,Estado,PersonalId) SELECT @u,@h,'ADMIN','ACTIVO',p.PersonalId FROM dbo.CA_Personal p WITH (UPDLOCK,HOLDLOCK) WHERE p.PersonalId=@personal AND p.AreaId IS NOT NULL AND p.PersonalEstado='ACTIVO' AND NOT EXISTS (SELECT 1 FROM dbo.CA_Usuario WITH (UPDLOCK,HOLDLOCK))", ("@u", alias), ("@h", hash), ("@personal", personalId));

    public Task<IReadOnlyList<CredencialesUsuario>> BuscarCredenciales(string alias) =>
        db.Query(LeerCredencialesUsuario, "SELECT UsuarioId,UsuarioAlias,ClaveHash,Rol,PersonalId FROM dbo.CA_Usuario WHERE UsuarioAlias=@u AND Estado='ACTIVO'", ("@u", alias));



    private static CredencialesUsuario LeerCredencialesUsuario(SqlDataReader row) => new(
        row.GetInt32(0), row.GetString(1), row.GetString(2),
        row.GetString(3), row.IsDBNull(4) ? null : row.GetInt32(4));
}
