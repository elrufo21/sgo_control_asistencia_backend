namespace Asistencia.Domain;

public sealed record ResultadoHuella(int Lecturas, byte[]? Plantilla, ImagenHuella Imagen);
public sealed record ImagenHuella(int Ancho, int Alto, string Pixeles);
public sealed record PlantillaPersonal(int PersonalId, byte[] Contenido);
public sealed class HuellaException : Exception
{
    public HuellaException(string mensaje) : base(mensaje) { }
}

public sealed record PlantillaProtegida(int PersonalId, byte[] Contenido);
public sealed record FotoPersonal(byte[] Contenido, string TipoContenido);
public sealed record EvaluacionMarcacion(string Tipo, bool Registrada, long JornadaId, int Numero, string? Aviso = null);
public sealed record IdentidadLector(string? Codigo, string Nombres, string? Area, string Dni, string Estado, byte[]? FotoBytes, string? FotoTipo);
