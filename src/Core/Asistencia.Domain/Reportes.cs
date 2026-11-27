namespace Asistencia.Domain;

public sealed record FilaReporteAsistencia(long Id, int PersonalId, string Fecha, string Empleado,
    string? Turno, string? EntradaProgramada, string? SalidaProgramada, string? Entrada,
    string? SalidaRefrigerio, string? RetornoRefrigerio, string? Salida, int Tardanzas,
    string Estado, string EstadoMarcacion, int MarcacionesProgramadas);

public sealed record MarcaAsistencia(string Id, string FechaHora, string Tipo);
