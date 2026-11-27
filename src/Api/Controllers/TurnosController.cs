using Asistencia.Domain;
using Asistencia.Application.Contracts.Turnos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Claims;
using Asistencia.Application;
using static Asistencia.Api.Security.ApiSupport;

namespace Asistencia.Api.Controllers;

[ApiController]
[Authorize]
[Route("api")]
public sealed class TurnosController : ControllerBase
{
    private readonly ITurnos repository;

    public TurnosController(ITurnos repository)
    {
        this.repository = repository;
    }

    [HttpGet("turnos")]
    public async Task<IResult> Listar()
    {
        var u = User;
        return Acceso(u, "turnos") ? Results.Ok(await repository.Listar()) : Results.Forbid();
    }

    [HttpGet("catalogos/turnos")]
    public async Task<IResult> Catalogo()
    {
        var u = User;
        return Acceso(u, "empleados") ? Results.Ok(await repository.Listar()) : Results.Forbid();
    }

    [HttpPost("turnos")]
    public async Task<IResult> Crear(Turno x)
    {
        var u = User;
        if (!Acceso(u, "turnos", "crear")) return Results.Forbid(); if (!x.Valid()) return Bad("Revise los datos del turno."); await repository.Crear(x); return Results.Ok();
    }

    [HttpPut("turnos/{id:int}")]
    public async Task<IResult> Editar(int id, Turno x)
    {
        var u = User;
        if (!Acceso(u, "turnos", "editar")) return Results.Forbid(); if (!x.Valid()) return Bad("Revise los datos del turno."); return await repository.Editar(id, x) > 0 ? Results.Ok() : Results.NotFound();
    }

    [HttpDelete("turnos/{id:int}")]
    public async Task<IResult> Eliminar(int id)
    {
        var u = User;
        if (!Acceso(u, "turnos", "eliminar")) return Results.Forbid(); return await repository.Eliminar(id) > 0 ? Results.Ok() : Results.NotFound();
    }

}
