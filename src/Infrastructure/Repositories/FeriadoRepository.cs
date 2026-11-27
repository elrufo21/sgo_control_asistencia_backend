using Asistencia.Application.Contracts.Feriados;
using Asistencia.Domain;
using System.Data;
using Microsoft.Data.SqlClient;

namespace Asistencia.Infrastructure.Repositories;

internal sealed class FeriadoRepository : IFeriado
{
    private readonly CatalogoSql catalogo;

    public FeriadoRepository(CatalogoSql catalogo)
    {
        this.catalogo = catalogo;
    }

    public async Task<IReadOnlyList<Feriado>> ListarFeriados(CancellationToken cancellationToken)
    {
        var rows = await catalogo.Ejecutar("dbo.CA_usp_FeriadoWEB", "LISTAR", cancellationToken);
        return rows.Select(ParsearFeriado).ToArray();
    }

    public Task<string?> CrearFeriado(string fecha, string nombre, CancellationToken cancellationToken) =>
        catalogo.Guardar("dbo.CA_usp_FeriadoWEB", $"CREAR|{fecha}|{nombre}", cancellationToken);

    public Task<string?> EditarFeriado(int id, string fecha, string nombre, CancellationToken cancellationToken) =>
        catalogo.Guardar("dbo.CA_usp_FeriadoWEB", $"ACTUALIZAR|{id}|{fecha}|{nombre}", cancellationToken);

    public Task<string?> EliminarFeriado(int id, CancellationToken cancellationToken) =>
        catalogo.Guardar("dbo.CA_usp_FeriadoWEB", $"ELIMINAR|{id}", cancellationToken);

    private static Feriado ParsearFeriado(string row)
    {
        var parts = row.Split('|', 3);
        if (parts.Length != 3 || !int.TryParse(parts[0], out var id))
            throw new InvalidDataException("Respuesta inválida del procedimiento de feriados.");
        return new Feriado(id, parts[1], parts[2]);
    }
}
