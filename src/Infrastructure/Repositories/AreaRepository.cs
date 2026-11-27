using Asistencia.Infrastructure.Persistence;
using Asistencia.Application.Contracts.Areas;
using Asistencia.Domain;
using System.Data;
using Microsoft.Data.SqlClient;

namespace Asistencia.Infrastructure.Repositories;

internal sealed class AreaRepository : IArea
{
    private readonly CatalogoSql catalogo;
    private readonly SqlDatabase db;

    public AreaRepository(CatalogoSql catalogo, SqlDatabase db)
    {
        this.catalogo = catalogo;
        this.db = db;
    }

    public async Task<IReadOnlyList<Area>> ListarAreas(CancellationToken cancellationToken)
    {
        var rows = await catalogo.Ejecutar("dbo.CA_usp_Area", "LISTAR", cancellationToken);
        return rows.Select(ParsearArea).ToArray();
    }

    public async Task<bool> AreaTienePersonal(int id, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(db.Connection());
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand("SELECT TOP (1) 1 FROM dbo.CA_Personal WHERE AreaId=@id", connection);
        command.Parameters.Add("@id", SqlDbType.Int).Value = id;
        return await command.ExecuteScalarAsync(cancellationToken) is not null;
    }

    public Task<string?> CrearArea(string nombre, CancellationToken cancellationToken) =>
        catalogo.Guardar("dbo.CA_usp_Area", $"CREAR|{nombre}", cancellationToken);

    public Task<string?> EditarArea(int id, string nombre, CancellationToken cancellationToken) =>
        catalogo.Guardar("dbo.CA_usp_Area", $"ACTUALIZAR|{id}|{nombre}", cancellationToken);

    public Task<string?> EliminarArea(int id, CancellationToken cancellationToken) =>
        catalogo.Guardar("dbo.CA_usp_Area", $"ELIMINAR|{id}", cancellationToken);

    private static Area ParsearArea(string row)
    {
        var parts = row.Split('|', 2);
        if (parts.Length != 2 || !int.TryParse(parts[0], out var id))
            throw new InvalidDataException("Respuesta inválida del procedimiento de áreas.");
        return new Area(id, parts[1]);
    }
}
