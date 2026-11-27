using Asistencia.Domain;
using Asistencia.Application.Contracts.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using static Asistencia.Application.Validacion;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using System.Security.Claims;
using System.Security.Cryptography;
using Asistencia.Application;
using static Asistencia.Api.Security.ApiSupport;

namespace Asistencia.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class SesionController : ControllerBase
{
    private readonly ISesion repository;
    private readonly IConfiguration configuration;

    public SesionController(ISesion repository, IConfiguration configuration)
    {
        this.repository = repository;
        this.configuration = configuration;
    }

    [HttpPost("bootstrap")]
    [EnableRateLimiting("login")]
    public async Task<IResult> CrearAdministrador(Bootstrap input)
    {
        var secret = configuration["BootstrapKey"];
        if (string.IsNullOrEmpty(secret) || !CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(secret), System.Text.Encoding.UTF8.GetBytes(input.Key ?? ""))) return Results.Unauthorized();
        if (!Valid(input.Usuario, 60) || input.Clave is null || input.Clave.Length < 6 || input.Clave.Length > 200 || input.PersonalId is null or <= 0) return Bad("Indique usuario, contraseña de 6 a 200 caracteres y personal con área asignada.");
        if (!await repository.PersonalDisponible(input.PersonalId.Value)) return Bad("El personal debe estar activo y tener un área asignada.");
        var count = await repository.CrearAdministrador(input.Usuario!.Trim(), Hash(input.Clave), input.PersonalId.Value);
        return count == 1 ? Results.Ok(new { mensaje = "Administrador creado. Retire BootstrapKey de la configuración." }) : Results.Conflict(new { mensaje = "Ya existen usuarios." });
    }

    [HttpPost("login")]
    [EnableRateLimiting("login")]
    public async Task<IResult> Iniciar(Login input)
    {
        var context = HttpContext;
        if (!Valid(input.Usuario, 60) || input.Clave is null || input.Clave.Length > 200) return Results.Unauthorized();
        var credenciales = (await repository.BuscarCredenciales(input.Usuario!.Trim())).SingleOrDefault();
        if (credenciales is null || !Verify(input.Clave, credenciales.ClaveHash)) return Results.Unauthorized();

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, credenciales.Id.ToString()),
            new(ClaimTypes.Name, credenciales.Alias),
            new(ClaimTypes.Role, credenciales.Rol)
        };
        if (credenciales.PersonalId.HasValue)
            claims.Add(new Claim("personalId", credenciales.PersonalId.Value.ToString()));

        await context.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
        return Results.Ok(new { usuario = credenciales.Alias, rol = credenciales.Rol, personalId = credenciales.PersonalId });
    }

    [HttpPost("logout")]
    [Authorize]
    public async Task<IResult> Cerrar()
    {
        var c = HttpContext;
        await c.SignOutAsync(); return Results.Ok();
    }

    [HttpGet("session")]
    [Authorize]
    public IResult Consultar()
    {
        var u = User;
        return Results.Ok(new { usuario = u.Identity!.Name, rol = u.FindFirstValue(ClaimTypes.Role), personalId = u.FindFirstValue("personalId"), areaId = u.FindFirstValue("areaId"), nombres = u.FindFirstValue("nombres"), apellidos = u.FindFirstValue("apellidos"), permisos = u.FindAll("permisoArea").Select(c => c.Value).ToArray() });
    }
}
