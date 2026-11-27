using Asistencia.Domain;

namespace Asistencia.Application.Contracts.Identity;

public interface ISesion
{
    Task<bool> PersonalDisponible(int id);
    Task<int> CrearAdministrador(string alias, string hash, int personalId);
    Task<IReadOnlyList<CredencialesUsuario>> BuscarCredenciales(string alias);
    Task<DatosSesion?> Leer(int usuario, CancellationToken cancelacion);
}
