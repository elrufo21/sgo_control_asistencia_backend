using Asistencia.Infrastructure.Persistence;
using System.Data;
using Asistencia.Application.Contracts.Usuarios;
using Asistencia.Domain;
using Microsoft.Data.SqlClient;
using static Asistencia.Infrastructure.Persistence.SqlDatabase;

namespace Asistencia.Infrastructure.Repositories;

internal sealed class UsuariosRepository : IUsuarios
{
    private readonly SqlDatabase db;

    public UsuariosRepository(SqlDatabase db) => this.db = db;

    public Task<IReadOnlyList<UsuarioListado>> Listar(bool esGestor, int? area) =>
        db.Query(LeerUsuarioListado, "SELECT u.UsuarioId id,u.UsuarioAlias usuario,u.Rol rol,u.Estado estado,u.PersonalId personalId,CONCAT(p.PersonalNombres,' ',p.PersonalApellidos) nombre,a.AreaNombre area FROM dbo.CA_Usuario u LEFT JOIN dbo.CA_Personal p ON p.PersonalId=u.PersonalId LEFT JOIN dbo.CA_Area a ON a.AreaId=p.AreaId WHERE @admin=1 OR p.AreaId=@area ORDER BY u.UsuarioAlias", ("@admin", esGestor ? 1 : 0), ("@area", area));

    public Task<int> Guardar(string accion, int? id, Usuario? input, int actor, string? claveHash, CancellationToken cancelacion) =>
        db.Procedure("dbo.CA_GuardarUsuario", cancelacion,
            Parameter("@Actor", SqlDbType.Int, actor),
            Parameter("@Accion", SqlDbType.VarChar, accion, 10),
            Parameter("@UsuarioId", SqlDbType.Int, id),
            Parameter("@UsuarioAlias", SqlDbType.VarChar, input?.UsuarioAlias?.Trim(), 60),
            Parameter("@ClaveHash", SqlDbType.VarChar, claveHash, 150),
            Parameter("@Rol", SqlDbType.VarChar, input?.Rol, 10),
            Parameter("@Estado", SqlDbType.VarChar, input?.Estado, 10),
            Parameter("@PersonalId", SqlDbType.Int, input?.PersonalId));

    private static UsuarioListado LeerUsuarioListado(SqlDataReader row) => new(
        row.GetInt32(0), row.GetString(1), row.GetString(2),
        row.GetString(3), row.IsDBNull(4) ? null : row.GetInt32(4), row.GetString(5),
        row.IsDBNull(6) ? null : row.GetString(6));
}
