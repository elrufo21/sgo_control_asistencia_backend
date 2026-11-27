namespace Asistencia.Domain;

public record AsignacionPermiso(string? Mes, int? Minutos);

public record CorreccionPermiso(string? Salida, string? Retorno, string? Motivo);

public sealed record ResumenPermisosHoras(int Id, string Empleado, string Estado, int? Limite,
    int Usado);

public sealed record PermisoHoras(int Id, int PersonalId, string Empleado, string Fecha,
    string Estado, string Salida, string? Retorno);

public sealed record AuditoriaPermiso(long Id, string Usuario, string FechaHora, string Motivo,
    string? SalidaAnterior, string? RetornoAnterior, string? SalidaNueva, string? RetornoNuevo);
