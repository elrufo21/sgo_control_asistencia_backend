using Asistencia.Domain;
using Asistencia.Application.Contracts.Usuarios;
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
public sealed class UsuariosController : ControllerBase
{
    private readonly IUsuarios repository;

    public UsuariosController(IUsuarios repository)
    {
        this.repository = repository;
    }

    [HttpGet("usuarios")]
    public async Task<IResult> Listar()
    {
        var u = User;
        return Acceso(u, "usuarios", "ver") ? Results.Ok(await repository.Listar(Acceso(u, "seguridad", "editar"), AreaSesion(u))) : Results.Forbid();
    }

    [HttpPost("usuarios")]
    public async Task<IResult> Crear(Usuario input, CancellationToken cancelacion)
    {
        var usuario = User;
        if (!Acceso(usuario, "usuarios", "crear")) return Results.Forbid();
        if (!input.Valid(true)) return Bad("Revise el usuario, personal, rol, estado y contraseña de al menos 6 caracteres.");
        return Respuesta(await Guardar("CREAR", null, input, usuario, cancelacion));
    }

    [HttpPut("usuarios/{id:int}")]
    public async Task<IResult> Editar(int id, Usuario input, CancellationToken cancelacion)
    {
        var usuario = User;
        if (!Acceso(usuario, "usuarios", "editar")) return Results.Forbid();
        if (!input.Valid(false)) return Bad("Revise los datos del usuario.");
        if (UsuarioSesion(usuario) == id && (input.Rol != usuario.FindFirstValue(ClaimTypes.Role) ||
            input.Estado != "ACTIVO" || input.PersonalId?.ToString() != usuario.FindFirstValue("personalId")))
            return Bad("No puede desactivar su propia cuenta ni cambiar su rol o personal.");
        return Respuesta(await Guardar("ACTUALIZAR", id, input, usuario, cancelacion));
    }

    [HttpDelete("usuarios/{id:int}")]
    public async Task<IResult> Eliminar(int id, CancellationToken cancelacion)
    {
        var usuario = User;
        if (!Acceso(usuario, "usuarios", "eliminar")) return Results.Forbid();
        return Respuesta(await Guardar("ELIMINAR", id, null, usuario, cancelacion));
    }

    private Task<int> Guardar(string accion, int? id, Usuario? input, ClaimsPrincipal usuario, CancellationToken cancelacion)
    {
        var claveHash = string.IsNullOrEmpty(input?.Clave) ? null : Hash(input.Clave);
        return repository.Guardar(accion, id, input, UsuarioSesion(usuario), claveHash, cancelacion);
    }

    private static IResult Respuesta(int resultado) => resultado switch
    {
        -2 => Bad("El personal debe tener un área asignada."),
        -1 => Results.Forbid(),
        0 => Results.NotFound(),
        _ => Results.Ok()
    };
}
