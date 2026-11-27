using Microsoft.Extensions.Configuration;
using System.Data;
using Microsoft.Data.SqlClient;

namespace Asistencia.Infrastructure.Persistence;

internal sealed class SqlDatabase
{
    private readonly IConfiguration configuration;

    public SqlDatabase(IConfiguration configuration)
    {
        this.configuration = configuration;
    }

    public string Connection() => configuration.GetConnectionString("DefaultConnection") is { Length: > 0 } s ? s : throw new InvalidOperationException("Configure ConnectionStrings:DefaultConnection");
    public async Task<IReadOnlyList<T>> Query<T>(Func<SqlDataReader, T> map, string sql, params (string, object?)[] args)
    {
        await using var connection = new SqlConnection(Connection());
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        foreach (var (name, value) in args)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return await ReadRows(command, map, CancellationToken.None);
    }

    public async Task<bool> Exists(string sql, params (string, object?)[] args)
    {
        await using var connection = new SqlConnection(Connection());
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        foreach (var (name, value) in args)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return await command.ExecuteScalarAsync() is not null;
    }

    public async Task<int> Execute(string sql, params (string, object?)[] args)
    {
        await using var connection = new SqlConnection(Connection());
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        foreach (var (name, value) in args)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return await command.ExecuteNonQueryAsync();
    }

    public async Task<int> Procedure(string name, CancellationToken cancellationToken, params SqlParameter[] parameters)
    {
        await using var connection = new SqlConnection(Connection());
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(name, connection) { CommandType = CommandType.StoredProcedure };
        command.Parameters.AddRange(parameters);
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
    }

    public static SqlParameter Parameter(string name, SqlDbType type, object? value, int size = 0) =>
        new(name, type, size) { Value = value ?? DBNull.Value };

    public static SqlParameter Table(string name, string type, DataTable values) =>
        new(name, SqlDbType.Structured) { TypeName = type, Value = values };

    public async Task<IReadOnlyList<T>> QueryProcedure<T>(Func<SqlDataReader, T> map, string name,
        CancellationToken cancellationToken, params SqlParameter[] parameters)
    {
        await using var connection = new SqlConnection(Connection());
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(name, connection) { CommandType = CommandType.StoredProcedure };
        command.Parameters.AddRange(parameters);
        return await ReadRows(command, map, cancellationToken);
    }

    private static async Task<IReadOnlyList<T>> ReadRows<T>(SqlCommand command, Func<SqlDataReader, T> map,
        CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<T>();
        while (await reader.ReadAsync(cancellationToken))
            rows.Add(map(reader));
        return rows;
    }
}
