namespace Asistencia.Domain;

public record Turno(string? Nombre, string? Entrada, string? Salida, string? Estado, int? Marcaciones, string? SalidaRefrigerio, string? RetornoRefrigerio, int? ToleranciaAntes, int? ToleranciaDespues, int? MinutosEntre)
{
    public bool Valid()
    {
        if ((Marcaciones != 2 && Marcaciones != 4) || string.IsNullOrWhiteSpace(Nombre) || Nombre.Length > 100 || (Estado != "ACTIVO" && Estado != "INACTIVO") || !TimeSpan.TryParseExact(Entrada, "hh\\:mm", null, out var entrada) || !TimeSpan.TryParseExact(Salida, "hh\\:mm", null, out var salida) || entrada == salida || ToleranciaAntes is null or < 0 or > 720 || ToleranciaDespues is null or < 0 or > 720 || MinutosEntre is null or < 1 or > 1440) return false;
        if (Marcaciones == 2) return true;
        if (!TimeSpan.TryParseExact(SalidaRefrigerio, "hh\\:mm", null, out var refSalida) || !TimeSpan.TryParseExact(RetornoRefrigerio, "hh\\:mm", null, out var refRetorno)) return false;
        var jornada = (salida - entrada).TotalMinutes; if (jornada <= 0) jornada += 1440;
        var inicio = (refSalida - entrada).TotalMinutes; if (inicio <= 0) inicio += 1440;
        var fin = (refRetorno - entrada).TotalMinutes; if (fin <= 0) fin += 1440;
        return inicio < fin && fin < jornada;
    }
}

public sealed record TurnoListado(int Id, string Nombre, string Entrada, string Salida,
    string? SalidaRefrigerio, string? RetornoRefrigerio, int ToleranciaAntes, int ToleranciaDespues,
    int MinutosEntre, int Marcaciones, string Estado);
