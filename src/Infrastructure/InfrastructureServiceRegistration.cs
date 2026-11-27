using Asistencia.Application.Contracts.Areas;
using Asistencia.Application.Contracts.Atenciones;
using Asistencia.Application.Contracts.Feriados;
using Asistencia.Application.Contracts.Identity;
using Asistencia.Application.Contracts.Lector;
using Asistencia.Application.Contracts.Permisos;
using Asistencia.Application.Contracts.Personales;
using Asistencia.Application.Contracts.Reportes;
using Asistencia.Application.Contracts.Seguridad;
using Asistencia.Application.Contracts.Turnos;
using Asistencia.Application.Contracts.Usuarios;
using Asistencia.Infrastructure.Services.Biometria;
using Asistencia.Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection;

namespace Asistencia.Infrastructure.Persistence;

public static class InfrastructureServiceRegistration
{
    public static IServiceCollection AddInfrastructureServices(this IServiceCollection services)
    {
        services.AddSingleton<SqlDatabase>();
        services.AddSingleton<CatalogoSql>();
        services.AddSingleton<IArea, AreaRepository>();
        services.AddSingleton<IFeriado, FeriadoRepository>();
        services.AddSingleton<IPersonal, PersonalRepository>();
        services.AddSingleton<ITurnos, TurnosRepository>();
        services.AddSingleton<IUsuarios, UsuariosRepository>();
        services.AddSingleton<ISeguridad, SeguridadRepository>();
        services.AddSingleton<ISesion, SesionRepository>();
        services.AddSingleton<IAtenciones, AtencionesRepository>();
        services.AddSingleton<IPermisos, PermisosRepository>();
        services.AddSingleton<IReportes, ReportesRepository>();
        services.AddSingleton<ILector, LectorRepository>();
        services.AddSingleton<ILectorBiometrico, RegistroHuellaService>();
        return services;
    }
}
