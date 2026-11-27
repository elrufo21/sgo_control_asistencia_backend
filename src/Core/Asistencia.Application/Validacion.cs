namespace Asistencia.Application;

public static class Validacion
{
    public static DateTime AhoraLima()
    {
        var zona = TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "SA Pacific Standard Time" : "America/Lima");
        var hora = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zona);
        return hora.AddTicks(-(hora.Ticks % TimeSpan.TicksPerSecond));
    }

    public static bool Valid(string? s, int max) => !string.IsNullOrWhiteSpace(s) && s.Trim().Length <= max;
}
