namespace Asistencia.Domain;

public record AccionAtencion(string? Accion, string? PacienteDocumento, string? PacienteNombre, string? Detalle, string? Codigo);

public record CorreccionAtencion(string? Inicio, string? Fin, string? Motivo);

public sealed record Atencion(long Id, int PersonalId, string Profesional, string PacienteDocumento,
    string PacienteNombre, string Inicio, string? Fin, long? DuracionSegundos,
    string? Detalle, string MetodoInicio, string? MetodoFin);

public sealed record AuditoriaAtencion(long Id, string Usuario, string FechaHora, string Motivo,
    string InicioAnterior, string FinAnterior, string InicioNuevo, string FinNuevo);
