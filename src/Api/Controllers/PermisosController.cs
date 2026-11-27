using Asistencia.Domain;
using Asistencia.Application.Contracts.Permisos;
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
public sealed class PermisosController : ControllerBase
{
    private readonly IPermisos repository;

    public PermisosController(IPermisos repository)
    {
        this.repository = repository;
    }

    [HttpGet("permisos")]
    public async Task<IResult> Listar(string? mes)
    {
        var u = User;
        if (!Acceso(u, "permisos", "ver")) return Results.Forbid();
        if (!DateTime.TryParseExact(mes, "yyyy-MM", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var inicio)) return Bad("Seleccione un mes válido.");
        if (inicio.Year == 9999 && inicio.Month == 12) return Bad("Seleccione un mes válido.");
        var fin = inicio.AddMonths(1);
        var resumen = await repository.Resumen(inicio, fin);
        var filas = await repository.Listar(inicio, fin);
        return Results.Ok(new { resumen, permisos = filas });
    }

    [HttpPut("permisos/asignaciones/{id:int}")]
    public async Task<IResult> AsignarHoras(int id, AsignacionPermiso x, CancellationToken cancelacion)
    {
        var u = User;
        if (!Acceso(u, "permisos", "editar")) return Results.Forbid();
        if (x.Minutos is null || x.Minutos < 0 || x.Minutos > 44640 || !DateTime.TryParseExact(x.Mes, "yyyy-MM", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var mes)) return Bad("Indique un mes y una cantidad válida de minutos.");
        var usuario = int.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);
        await repository.Asignar(id, mes, x.Minutos.Value, usuario, AhoraLima(), cancelacion);
        return Results.Ok();
    }

    [HttpGet("permisos/{id:int}/historial")]
    public async Task<IResult> Historial(int id)
    {
        var u = User;
        if (!Acceso(u, "permisos", "ver")) return Results.Forbid(); return Results.Ok(await repository.Historial(id));
    }

    [HttpPut("permisos/{id:int}/corregir")]
    public async Task<IResult> Corregir(int id, CorreccionPermiso x, CancellationToken cancelacion)
    {
        var u = User;
        if (!Acceso(u, "permisos", "editar")) return Results.Forbid();
        if (!Valid(x.Motivo, 500) || !DateTime.TryParseExact(x.Salida, "yyyy-MM-ddTHH:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var salida) || !DateTime.TryParseExact(x.Retorno, "yyyy-MM-ddTHH:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var retorno) || retorno < salida || retorno > AhoraLima()) return Bad("Indique fechas válidas y el motivo de la corrección.");
        var usuario = int.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);
        await repository.Corregir(id, usuario, AhoraLima(), x.Motivo!.Trim(), salida, retorno, cancelacion);
        return Results.Ok();
    }
}
