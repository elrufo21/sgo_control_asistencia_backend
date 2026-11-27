using Asistencia.Infrastructure.Persistence;
using System.Data;
using Asistencia.Application.Contracts.Turnos;
using Asistencia.Domain;
using Microsoft.Data.SqlClient;
using static Asistencia.Infrastructure.Persistence.SqlDatabase;

namespace Asistencia.Infrastructure.Repositories;

internal sealed class TurnosRepository : ITurnos
{
    private readonly SqlDatabase db;

    public TurnosRepository(SqlDatabase db) => this.db = db;

    public Task<IReadOnlyList<TurnoListado>> Listar() =>
        db.Query(LeerTurnoListado, ConsultaTurnos);

    public Task<int> Crear(Turno turno) =>
        db.Execute("INSERT dbo.CA_Turno(Nombre,HoraEntrada,HoraSalida,Estado,Marcaciones,SalidaRefrigerio,RetornoRefrigerio,ToleranciaAntes,ToleranciaDespues,MinutosEntre) VALUES(@n,@e,@s,@estado,@marcaciones,@sr,@rr,@antes,@despues,@entre)", ParametrosTurno(turno));

    public Task<int> Editar(int id, Turno turno) =>
        db.Execute("UPDATE dbo.CA_Turno SET Nombre=@n,HoraEntrada=@e,HoraSalida=@s,Estado=@estado,Marcaciones=@marcaciones,SalidaRefrigerio=@sr,RetornoRefrigerio=@rr,ToleranciaAntes=@antes,ToleranciaDespues=@despues,MinutosEntre=@entre WHERE TurnoId=@id", ParametrosTurno(turno).Append(("@id", (object?)id)).ToArray());

    public Task<int> Eliminar(int id) =>
        db.Execute("DELETE dbo.CA_Turno WHERE TurnoId=@id", ("@id", id));
    const string ConsultaTurnos = "SELECT TurnoId id,Nombre nombre,CONVERT(varchar(5),HoraEntrada,108) entrada,CONVERT(varchar(5),HoraSalida,108) salida,CONVERT(varchar(5),SalidaRefrigerio,108) salidaRefrigerio,CONVERT(varchar(5),RetornoRefrigerio,108) retornoRefrigerio,ToleranciaAntes toleranciaAntes,ToleranciaDespues toleranciaDespues,MinutosEntre minutosEntre,Marcaciones marcaciones,Estado estado FROM dbo.CA_Turno ORDER BY Nombre";

    private static (string, object?)[] ParametrosTurno(Turno turno) =>
        new (string, object?)[] { ("@n", turno.Nombre!.Trim()), ("@e", turno.Entrada), ("@s", turno.Salida),
            ("@estado", turno.Estado), ("@marcaciones", turno.Marcaciones),
            ("@sr", turno.Marcaciones == 4 ? turno.SalidaRefrigerio : null),
            ("@rr", turno.Marcaciones == 4 ? turno.RetornoRefrigerio : null),
            ("@antes", turno.ToleranciaAntes), ("@despues", turno.ToleranciaDespues), ("@entre", turno.MinutosEntre) };

    private static TurnoListado LeerTurnoListado(SqlDataReader row) => new(
        row.GetInt32(0), row.GetString(1), row.GetString(2),
        row.GetString(3), row.IsDBNull(4) ? null : row.GetString(4), row.IsDBNull(5) ? null : row.GetString(5),
        row.GetInt32(6), row.GetInt32(7), row.GetInt32(8),
        Convert.ToInt32(row.GetValue(9)), row.GetString(10));
}
