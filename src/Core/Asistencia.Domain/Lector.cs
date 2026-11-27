namespace Asistencia.Domain;

public record ConfirmacionMarca(int PersonalId, long JornadaId, int Numero, DateTime FechaHora, string Tipo);

public record SolicitudConfirmacion(string? Token);

public sealed class MarcacionException : Exception
{
    public MarcacionException(string mensaje) : base(mensaje) { }
}

public sealed record JornadaLector(long Id, string Fecha, string Nombres, string? Ingreso,
    string? SalidaRefrigerio, string? RetornoRefrigerio, string? Salida, int NroMarcacion,
    int MarcacionesProgramadas, string Estado);

public sealed record PermisoLector(int Id, string Fecha, string Nombres, string Salida,
    string? Retorno, string Estado);
