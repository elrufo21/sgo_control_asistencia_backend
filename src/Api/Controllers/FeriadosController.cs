using Asistencia.Domain;
using Asistencia.Application.Contracts.Feriados;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using static Asistencia.Api.Security.ApiSupport;

namespace Asistencia.Api.Controllers;

[ApiController]
[Authorize]
[Route("api")]
public sealed class FeriadosController : ControllerBase
{
    private readonly IFeriado repository;

    public FeriadosController(IFeriado repository) => this.repository = repository;

    [HttpGet("feriados")]
    public async Task<IActionResult> ListarFeriados(CancellationToken cancellationToken)
    {
        if (!Acceso(User, "feriados")) return Forbid();
        try { return Ok(await repository.ListarFeriados(cancellationToken)); }
        catch (InvalidDataException ex) { return Problem(ex.Message); }
    }

    [HttpPost("feriados")]
    public async Task<IActionResult> CrearFeriado(FeriadoEntrada input, CancellationToken cancellationToken)
    {
        if (!Acceso(User, "feriados", "crear")) return Forbid();
        if (!FechaValida(input)) return ErrorFeriado();
        return Guardado(await repository.CrearFeriado(input.Fecha!, input.Nombre!.Trim(), cancellationToken));
    }

    [HttpPut("feriados/{id:int}")]
    public async Task<IActionResult> EditarFeriado(int id, FeriadoEntrada input, CancellationToken cancellationToken)
    {
        if (!Acceso(User, "feriados", "editar")) return Forbid();
        if (!FechaValida(input)) return ErrorFeriado();
        return Guardado(await repository.EditarFeriado(id, input.Fecha!, input.Nombre!.Trim(), cancellationToken));
    }

    [HttpDelete("feriados/{id:int}")]
    public async Task<IActionResult> EliminarFeriado(int id, CancellationToken cancellationToken)
    {
        if (!Acceso(User, "feriados", "eliminar")) return Forbid();
        return Guardado(await repository.EliminarFeriado(id, cancellationToken));
    }

    private IActionResult Guardado(string? error) => error is null ? Ok() : BadRequest(new { mensaje = error });
    private IActionResult ErrorFeriado() => BadRequest(new { mensaje = "Revise el nombre y fecha del feriado." });
    private static bool FechaValida(FeriadoEntrada input) =>
        !string.IsNullOrWhiteSpace(input.Nombre) && input.Nombre.Length <= 250 && !input.Nombre.Contains('|') &&
        DateTime.TryParseExact(input.Fecha, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out _);

    public sealed record FeriadoEntrada(string? Nombre, string? Fecha);
}
