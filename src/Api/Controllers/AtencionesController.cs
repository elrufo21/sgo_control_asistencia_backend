using Asistencia.Domain;
using Asistencia.Application.Contracts.Atenciones;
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
public sealed class AtencionesController : ControllerBase
{
    private readonly IAtenciones repository;
    private readonly IConfiguration configuration;

    public AtencionesController(IAtenciones repository, IConfiguration configuration)
    {
        this.repository = repository;
        this.configuration = configuration;
    }

    [HttpGet("atenciones")]
    public async Task<IResult> Listar()
    {
        var u = User;
        if (!Acceso(u, "atenciones") || (!Acceso(u, "atenciones", "editar") && !int.TryParse(u.FindFirstValue("personalId"), out _))) return Results.Forbid();
        var personal = Acceso(u, "atenciones", "editar") ? (int?)null : int.Parse(u.FindFirstValue("personalId")!);
        return Results.Ok(await repository.Listar(personal));
    }

    [HttpPost("atenciones/prueba")]
    [EnableRateLimiting("lector")]
    public async Task<IResult> RegistrarPrueba(AccionAtencion x, [FromServices] AtencionesService atenciones, CancellationToken cancelacion)
    {
        var u = User;
        if (!Acceso(u, "atenciones", "editar") || !Acceso(u, "seguridad", "editar") || !Acceso(u, "empleados") || !configuration.GetValue<bool>("Atenciones:CodigoPruebaHabilitado")) return Results.Forbid();
        if (!int.TryParse(x.Codigo, out var personalId) || personalId <= 0) return Bad("Indique el código del empleado.");
        return RespuestaAtencion(x, await atenciones.Registrar(personalId, x, "PRUEBA", cancelacion));
    }

    [HttpGet("atenciones/{id:long}/historial")]
    public async Task<IResult> Historial(long id)
    {
        var u = User;
        if (!Acceso(u, "atenciones", "editar")) return Results.Forbid();
        return Results.Ok(await repository.Historial(id));
    }

    [HttpPut("atenciones/{id:long}/corregir")]
    public async Task<IResult> Corregir(long id, CorreccionAtencion x, CancellationToken cancelacion)
    {
        var u = User;
        if (!Acceso(u, "atenciones", "editar")) return Results.Forbid();
        var cultura = System.Globalization.CultureInfo.InvariantCulture;
        var formatos = new[] { "yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss" };
        if (!Valid(x.Motivo, 500) || !DateTime.TryParseExact(x.Inicio, formatos, cultura, System.Globalization.DateTimeStyles.None, out var inicio) || !DateTime.TryParseExact(x.Fin, formatos, cultura, System.Globalization.DateTimeStyles.None, out var fin) || fin < inicio || fin > AhoraLima()) return Bad("Indique fechas válidas y un motivo para la corrección.");
        var usuario = int.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);
        await repository.Corregir(id, usuario, AhoraLima(), x.Motivo!.Trim(), inicio, fin, cancelacion);
        return Results.Ok();
    }
}
