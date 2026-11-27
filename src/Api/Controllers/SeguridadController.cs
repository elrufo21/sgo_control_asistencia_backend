using Asistencia.Domain;
using Asistencia.Application.Contracts.Seguridad;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using static Asistencia.Application.Validacion;
using System.Security.Claims;
using Asistencia.Application;
using static Asistencia.Api.Security.ApiSupport;


namespace Asistencia.Api.Controllers;

[ApiController]
[Authorize]
[Route("api")]
public sealed class SeguridadController : ControllerBase
{
    private readonly ISeguridad repository;

    public SeguridadController(ISeguridad repository)
    {
        this.repository = repository;
    }

    [HttpGet("seguridad/areas/{areaId:int}/permisos")]
    public async Task<IResult> PermisosArea(int areaId)
    {
        var u = User;
        if (!Acceso(u, "seguridad")) return Results.Forbid();
        if (!await repository.BuscarArea(areaId)) return Results.NotFound();
        return Results.Ok(await repository.PermisosArea(areaId));
    }

    [HttpPut("seguridad/areas/{areaId:int}/permisos")]
    public async Task<IResult> GuardarPermisosArea(int areaId, MatrizArea matriz, CancellationToken cancelacion)
    {
        var u = User;
        if (!Acceso(u, "seguridad", "editar")) return Results.Forbid();
        if (matriz.Permisos is null || matriz.Permisos.Any(p => p is null || !Valid(p.Codigo, 30)) || matriz.Permisos.Select(p => p!.Codigo).Distinct(StringComparer.Ordinal).Count() != matriz.Permisos.Count) return Bad("Envíe todos los permisos sin duplicados.");
        return Resultado(await repository.GuardarArea(UsuarioSesion(u), areaId, matriz.Permisos, cancelacion));
    }

    [HttpGet("seguridad/usuarios")]
    public async Task<IResult> UsuariosActivos()
    {
        var u = User;
        if (!Acceso(u, "seguridad")) return Results.Forbid();
        return Results.Ok(await repository.UsuariosActivos());
    }

    [HttpGet("seguridad/usuarios/{id:int}/permisos")]
    public async Task<IResult> PermisosUsuario(int id)
    {
        var u = User;
        if (!Acceso(u, "seguridad")) return Results.Forbid();
        if (!await repository.BuscarUsuario(id)) return Results.NotFound();
        return Results.Ok(await repository.PermisosUsuario(id));
    }

    [HttpPut("seguridad/usuarios/{id:int}/permisos")]
    public async Task<IResult> GuardarPermisosUsuario(int id, MatrizUsuario matriz, CancellationToken cancelacion)
    {
        var u = User;
        if (!Acceso(u, "seguridad", "editar")) return Results.Forbid();
        if (matriz.Permisos is null || matriz.Permisos.Any(p => p is null || !Valid(p.Codigo, 30)) || matriz.Permisos.Select(p => p!.Codigo).Distinct(StringComparer.Ordinal).Count() != matriz.Permisos.Count) return Bad("Envíe todos los permisos sin duplicados.");
        return Resultado(await repository.GuardarUsuario(UsuarioSesion(u), id, matriz.Permisos, cancelacion));
    }

    private static IResult Resultado(int resultado) => resultado switch
    {
        -1 => Results.Forbid(),
        0 => Results.NotFound(),
        _ => Results.Ok()
    };
}
