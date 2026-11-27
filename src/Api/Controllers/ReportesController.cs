using Asistencia.Domain;
using Asistencia.Application.Contracts.Reportes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using static Asistencia.Application.Validacion;
using System.Globalization;
using System.Security.Claims;
using static Asistencia.Api.Security.ApiSupport;


namespace Asistencia.Api.Controllers;

[ApiController]
[Authorize]
[Route("api")]
public sealed class ReportesController : ControllerBase
{
    private readonly IReportes repository;

    public ReportesController(IReportes repository)
    {
        this.repository = repository;
    }

    [HttpGet("reporte")]
    public async Task<IResult> ReporteAsistencia(string? desde, string? hasta, CancellationToken cancelacion)
    {
        var usuario = User;
        if (!Acceso(usuario, "reporte")) return Results.Forbid();
        if (!DateTime.TryParseExact(desde, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var inicio) ||
            !DateTime.TryParseExact(hasta, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fin) ||
            inicio > fin || (fin - inicio).TotalDays > 366)
            return Bad("Seleccione un rango válido de hasta 367 días.");

        return Results.Ok(await repository.ReporteAsistencia(inicio, fin, AhoraLima(), cancelacion));
    }

    [HttpGet("mi-asistencia")]
    public async Task<IResult> MiAsistencia()
    {
        var u = User;
        if (!Acceso(u, "lector")) return Results.Forbid(); if (!int.TryParse(u.FindFirstValue("personalId"), out var id)) return Bad("Su usuario no tiene un empleado asignado."); return Results.Ok(await repository.MiAsistencia(id));
    }

    [HttpPost("mi-asistencia")]
    public IResult RegistrarMiAsistencia()
    {
        var u = User;
        return Acceso(u, "lector") ? Bad("Use el lector biométrico para registrar y confirmar su marcación.") : Results.Forbid();
    }
}
