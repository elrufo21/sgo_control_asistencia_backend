using Asistencia.Domain;
using Asistencia.Application.Contracts.Identity;
using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Asistencia.Api.Security;

internal sealed class SesionCookieEvents : CookieAuthenticationEvents
{
    private readonly ISesion repository;

    public SesionCookieEvents(ISesion repository) => this.repository = repository;

    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }

    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        var datos = int.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? await repository.Leer(id, context.HttpContext.RequestAborted)
            : null;

        if (datos is null || principal?.Identity is not ClaimsIdentity identidad ||
            datos.Rol != principal.FindFirstValue(ClaimTypes.Role) ||
            datos.PersonalId?.ToString(CultureInfo.InvariantCulture) != principal.FindFirstValue("personalId"))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync();
            return;
        }

        if (datos.Nombres is not null) identidad.AddClaim(new Claim("nombres", datos.Nombres));
        if (datos.Apellidos is not null) identidad.AddClaim(new Claim("apellidos", datos.Apellidos));
        if (datos.AreaId.HasValue) identidad.AddClaim(new Claim("areaId", datos.AreaId.Value.ToString(CultureInfo.InvariantCulture)));

        foreach (var permiso in datos.Permisos)
        {
            identidad.AddClaim(new Claim("permisoArea", $"{permiso.Codigo}:ver"));
            if (permiso.Crear) identidad.AddClaim(new Claim("permisoArea", $"{permiso.Codigo}:crear"));
            if (permiso.Editar) identidad.AddClaim(new Claim("permisoArea", $"{permiso.Codigo}:editar"));
            if (permiso.Eliminar) identidad.AddClaim(new Claim("permisoArea", $"{permiso.Codigo}:eliminar"));
        }
    }
}
