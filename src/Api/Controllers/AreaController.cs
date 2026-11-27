using Asistencia.Domain;
using Asistencia.Application.Contracts.Areas;
using static Asistencia.Application.Validacion;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using static Asistencia.Api.Security.ApiSupport;

namespace Asistencia.Api.Controllers;

[ApiController]
[Authorize]
[Route("api")]
public sealed class AreaController : ControllerBase
{
    private readonly IArea repository;

    public AreaController(IArea repository) => this.repository = repository;

    [HttpGet("areas")]
    public Task<IActionResult> ListarAreas(CancellationToken cancellationToken) => ObtenerAreas("areas", cancellationToken);

    [HttpGet("catalogos/areas")]
    public async Task<IActionResult> CatalogoAreas(string? uso, CancellationToken cancellationToken)
    {
        if (uso is not ("empleados" or "seguridad"))
            return BadRequest(new { mensaje = "Indique el uso del catálogo." });
        return await ObtenerAreas(uso, cancellationToken);
    }

    [HttpPost("areas")]
    public async Task<IActionResult> CrearArea(NombreArea input, CancellationToken cancellationToken)
    {
        if (!Acceso(User, "areas", "crear")) return Forbid();
        if (!NombreValido(input)) return ErrorNombreArea();
        return Guardado(await repository.CrearArea(input.Nombre!.Trim(), cancellationToken));
    }

    [HttpPut("areas/{id:int}")]
    public async Task<IActionResult> EditarArea(int id, NombreArea input, CancellationToken cancellationToken)
    {
        if (!Acceso(User, "areas", "editar")) return Forbid();
        if (!NombreValido(input)) return ErrorNombreArea();
        return Guardado(await repository.EditarArea(id, input.Nombre!.Trim(), cancellationToken));
    }

    [HttpDelete("areas/{id:int}")]
    public async Task<IActionResult> EliminarArea(int id, CancellationToken cancellationToken)
    {
        if (!Acceso(User, "areas", "eliminar")) return Forbid();
        if (await repository.AreaTienePersonal(id, cancellationToken))
            return Conflict(new { mensaje = "El área tiene empleados asignados." });
        return Guardado(await repository.EliminarArea(id, cancellationToken));
    }

    private async Task<IActionResult> ObtenerAreas(string permiso, CancellationToken cancellationToken)
    {
        if (!Acceso(User, permiso)) return Forbid();
        try { return Ok(await repository.ListarAreas(cancellationToken)); }
        catch (InvalidDataException ex) { return Problem(ex.Message); }
    }

    private IActionResult Guardado(string? error) => error is null ? Ok() : BadRequest(new { mensaje = error });
    private IActionResult ErrorNombreArea() => BadRequest(new { mensaje = "Ingrese un nombre de área válido sin el carácter |." });
    private static bool NombreValido(NombreArea input) => Valid(input.Nombre, 80) && !input.Nombre!.Contains('|');

    public sealed record NombreArea(string? Nombre);
}
