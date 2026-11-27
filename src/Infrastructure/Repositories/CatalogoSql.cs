using Asistencia.Infrastructure.Persistence;
using System.Data;
using Microsoft.Data.SqlClient;

namespace Asistencia.Infrastructure.Repositories;

internal sealed class CatalogoSql
{
    private readonly SqlDatabase db;

    public CatalogoSql(SqlDatabase db) => this.db = db;

    public async Task<string?> Guardar(string procedure, string data, CancellationToken cancellationToken)
    {
        var rows = await Ejecutar(procedure, data, cancellationToken);
        var response = rows.FirstOrDefault();
        if (response?.StartsWith("OK|", StringComparison.Ordinal) == true)
            return null;
        return response?.Replace("ERROR|", "") ?? "El procedimiento no devolvió respuesta.";
    }

    public async Task<List<string>> Ejecutar(string procedure, string data, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(db.Connection());
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(procedure, connection) { CommandType = CommandType.StoredProcedure };
        command.Parameters.Add("@Data", SqlDbType.VarChar, -1).Value = data;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
            rows.Add(reader.GetString(0));
        return rows;
    }

}
