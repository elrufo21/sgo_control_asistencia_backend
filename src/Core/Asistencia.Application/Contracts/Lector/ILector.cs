using Asistencia.Domain;

namespace Asistencia.Application.Contracts.Lector;

public interface ILector
{
    Task<IReadOnlyList<PlantillaProtegida>> Plantillas();
    Task<IReadOnlyList<IdentidadLector>> Identidad(int id);
    Task<IReadOnlyList<JornadaLector>> JornadasPersonal(int id, DateTime fecha, long? jornadaId);
    Task<IReadOnlyList<PermisoLector>> PermisosPersonal(int id, DateTime fecha);
    Task<IReadOnlyList<JornadaLector>> Jornada(long jornadaId, int personalId);
    Task<IReadOnlyList<PermisoLector>> PermisosHoy(DateTime fecha);
    Task<IReadOnlyList<JornadaLector>> JornadasHoy(DateTime fecha);
    Task<EvaluacionMarcacion?> Evaluar(int personalId, DateTime fechaHora, string modo, CancellationToken cancelacion);
    Task<string?> Confirmar(ConfirmacionMarca marca, CancellationToken cancelacion);
}
