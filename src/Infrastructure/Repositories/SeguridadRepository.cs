using Asistencia.Infrastructure.Persistence;
using System.Data;
using Asistencia.Application.Contracts.Seguridad;
using Asistencia.Domain;
using Microsoft.Data.SqlClient;
using static Asistencia.Infrastructure.Persistence.SqlDatabase;

namespace Asistencia.Infrastructure.Repositories;

internal sealed class SeguridadRepository : ISeguridad
{
    private readonly SqlDatabase db;

    public SeguridadRepository(SqlDatabase db) => this.db = db;

    public Task<bool> BuscarArea(int areaId) =>
        db.Exists("SELECT AreaId FROM dbo.CA_Area WHERE AreaId=@area", ("@area", areaId));

    public Task<IReadOnlyList<PermisoArea>> PermisosArea(int areaId) =>
        db.Query(LeerPermisoArea, @"SELECT i.Codigo codigo,i.Nombre nombre,i.PermiteCrear permiteCrear,i.PermiteEditar permiteEditar,i.PermiteEliminar permiteEliminar,
            ISNULL(a.Permitido,CONVERT(bit,0)) permitido,ISNULL(a.Crear,CONVERT(bit,0)) crear,ISNULL(a.Editar,CONVERT(bit,0)) editar,ISNULL(a.Eliminar,CONVERT(bit,0)) eliminar
            FROM dbo.CA_Indicador i LEFT JOIN dbo.CA_AreaIndicador a ON a.IndicadorCodigo=i.Codigo AND a.AreaId=@area ORDER BY i.Orden,i.Codigo", ("@area", areaId));

    public Task<IReadOnlyList<UsuarioSeguridad>> UsuariosActivos() =>
        db.Query(LeerUsuarioSeguridad, "SELECT u.UsuarioId id,u.UsuarioAlias usuario,CONCAT(p.PersonalNombres,' ',p.PersonalApellidos) personal,a.AreaNombre area FROM dbo.CA_Usuario u JOIN dbo.CA_Personal p ON p.PersonalId=u.PersonalId LEFT JOIN dbo.CA_Area a ON a.AreaId=p.AreaId WHERE u.Estado='ACTIVO' ORDER BY u.UsuarioAlias");

    public Task<bool> BuscarUsuario(int id) =>
        db.Exists("SELECT UsuarioId FROM dbo.CA_Usuario WHERE UsuarioId=@id", ("@id", id));

    public Task<IReadOnlyList<PermisoUsuario>> PermisosUsuario(int id) =>
        db.Query(LeerPermisoUsuario, @"SELECT i.Codigo codigo,i.Nombre nombre,i.PermiteCrear permiteCrear,i.PermiteEditar permiteEditar,i.PermiteEliminar permiteEliminar,
            x.Permitido permitido,x.Crear crear,x.Editar editar,x.Eliminar eliminar,
            e.Permitido efectivoPermitido,e.Crear efectivoCrear,e.Editar efectivoEditar,e.Eliminar efectivoEliminar
            FROM dbo.CA_Indicador i LEFT JOIN dbo.CA_UsuarioIndicador x ON x.IndicadorCodigo=i.Codigo AND x.UsuarioId=@id
            LEFT JOIN dbo.CA_PermisoEfectivo e ON e.Codigo=i.Codigo AND e.UsuarioId=@id ORDER BY i.Orden,i.Codigo", ("@id", id));

    public async Task<int> GuardarArea(int actor, int areaId, IReadOnlyList<PermisoAreaEntrada?> permisos, CancellationToken cancelacion)
    {
        using var tabla = TablaPermisos();
        foreach (var p in permisos)
            tabla.Rows.Add(p!.Codigo!, p.Permitido, p.Crear, p.Editar, p.Eliminar);
        return await db.Procedure("dbo.CA_GuardarMatrizPermisos", cancelacion,
            Parameter("@Actor", SqlDbType.Int, actor),
            Parameter("@AreaId", SqlDbType.Int, areaId), Table("@Permisos", "dbo.CA_MatrizPermisos", tabla));
    }

    public async Task<int> GuardarUsuario(int actor, int id, IReadOnlyList<PermisoUsuarioEntrada?> permisos, CancellationToken cancelacion)
    {
        using var tabla = TablaPermisos();
        foreach (var p in permisos)
            tabla.Rows.Add(p!.Codigo!, (object?)p.Permitido ?? DBNull.Value,
                (object?)p.Crear ?? DBNull.Value, (object?)p.Editar ?? DBNull.Value, (object?)p.Eliminar ?? DBNull.Value);
        return await db.Procedure("dbo.CA_GuardarMatrizPermisos", cancelacion,
            Parameter("@Actor", SqlDbType.Int, actor),
            Parameter("@UsuarioId", SqlDbType.Int, id), Table("@Permisos", "dbo.CA_MatrizPermisos", tabla));
    }
    private static DataTable TablaPermisos()
    {
        var table = new DataTable();
        table.Columns.Add("Codigo", typeof(string));
        table.Columns.Add("Permitido", typeof(bool));
        table.Columns.Add("Crear", typeof(bool));
        table.Columns.Add("Editar", typeof(bool));
        table.Columns.Add("Eliminar", typeof(bool));
        return table;
    }
    private static PermisoArea LeerPermisoArea(SqlDataReader row) => new(
        row.GetString(0), row.GetString(1), row.GetBoolean(2),
        row.GetBoolean(3), row.GetBoolean(4), row.GetBoolean(5),
        row.GetBoolean(6), row.GetBoolean(7), row.GetBoolean(8));
    private static UsuarioSeguridad LeerUsuarioSeguridad(SqlDataReader row) => new(
        row.GetInt32(0), row.GetString(1), row.GetString(2),
        row.IsDBNull(3) ? null : row.GetString(3));
    private static PermisoUsuario LeerPermisoUsuario(SqlDataReader row) => new(
        row.GetString(0), row.GetString(1), row.GetBoolean(2),
        row.GetBoolean(3), row.GetBoolean(4), row.IsDBNull(5) ? null : row.GetBoolean(5),
        row.IsDBNull(6) ? null : row.GetBoolean(6), row.IsDBNull(7) ? null : row.GetBoolean(7), row.IsDBNull(8) ? null : row.GetBoolean(8),
        row.IsDBNull(9) ? null : row.GetBoolean(9), row.IsDBNull(10) ? null : row.GetBoolean(10), row.IsDBNull(11) ? null : row.GetBoolean(11),
        row.IsDBNull(12) ? null : row.GetBoolean(12));
}
