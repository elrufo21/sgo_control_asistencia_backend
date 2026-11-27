namespace Asistencia.Domain;

public record Empleado(string? Nombres, string? Apellidos, string? Dni, int? AreaId, string? Telefono, string? Email, string? Estado, int? TurnoId, string? FotoBase64 = null, bool EliminarFoto = false, string? Nacimiento = null, string? Direccion = null)
{
    public bool Valid() => AreaId is > 0 && !string.IsNullOrWhiteSpace(Nombres) && Nombres.Trim().Length <= 140 && !string.IsNullOrWhiteSpace(Apellidos) && Apellidos.Trim().Length <= 140 && !string.IsNullOrWhiteSpace(Dni) && Dni.Trim().Length <= 20 && (Telefono?.Length ?? 0) <= 40 && (Email?.Length ?? 0) <= 100 && (Direccion?.Length ?? 0) <= 140 && (string.IsNullOrEmpty(Nacimiento) || DateTime.TryParseExact(Nacimiento, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _)) && (Estado == "ACTIVO" || Estado == "INACTIVO");
}

public record HorarioDia(int DiaSemana, int? TurnoId);

public record HorarioSemanal(List<HorarioDia>? Dias);

public sealed record PersonaCatalogo(int Id, string Nombres, string Apellidos);

public sealed record EmpleadoListado(int Id, string Nombres, string Apellidos, string Dni,
    int? AreaId, string? Area, string? Telefono, string? Email,
    string? Nacimiento, string? Direccion, string? Ingreso, string? Actualizacion,
    string Estado, int? TurnoId, bool TieneFoto, bool TieneHuella);

public sealed record TurnoPersonal(int Id, int? TurnoId);

public sealed record ProteccionPersonal(int? AreaId, int EsSeguridad, int TieneCuenta);
