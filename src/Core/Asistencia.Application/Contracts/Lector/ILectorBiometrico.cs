using Asistencia.Domain;

namespace Asistencia.Application.Contracts.Lector;

public interface ILectorBiometrico
{
    Task<ResultadoHuella> CapturarAsync(string usuarioActual, int empleado, CancellationToken cancelacion);
    Task<int> IdentificarAsync(IReadOnlyList<PlantillaPersonal> plantillas, CancellationToken cancelacion);
}
