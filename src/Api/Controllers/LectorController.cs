using Asistencia.Domain;
using Asistencia.Application.Contracts.Lector;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using static Asistencia.Application.Validacion;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Asistencia.Application;
using static Asistencia.Api.Security.ApiSupport;

namespace Asistencia.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class LectorController : ControllerBase
{
    private readonly ILector repository;

    public LectorController(ILector repository)
    {
        this.repository = repository;
    }

    [HttpPost("lector/atencion")]
    [EnableRateLimiting("lector")]
    public async Task<IResult> Atencion(AccionAtencion x, [FromServices] ILectorBiometrico lector, [FromServices] IDataProtectionProvider proteccion, [FromServices] AtencionesService atenciones, CancellationToken cancelacion)
    {
        var context = HttpContext;
        if (!LectorLocal(context)) return Results.Forbid();
        context.Response.Headers.CacheControl = "private, no-store";
        var plantillas = new List<PlantillaPersonal>();
        try
        {
            var cifradas = await repository.Plantillas();
            var protector = proteccion.CreateProtector("ControlAsistencia.Huella.ZKFinger.v1");
            foreach (var row in cifradas) plantillas.Add(new PlantillaPersonal(row.PersonalId, protector.Unprotect(row.Contenido)));
            var id = await lector.IdentificarAsync(plantillas, cancelacion);
            return RespuestaAtencion(x, await atenciones.Registrar(id, x, "HUELLA", cancelacion));
        }
        catch (HuellaException ex) { return Bad(ex.Message); }
        catch (CryptographicException) { return Results.Problem("No se pudieron abrir las huellas protegidas."); }
        catch (OperationCanceledException) when (cancelacion.IsCancellationRequested) { return Results.StatusCode(499); }
        finally { foreach (var plantilla in plantillas) CryptographicOperations.ZeroMemory(plantilla.Contenido); }
    }

    [HttpPost("lector/marcar")]
    [EnableRateLimiting("lector")]
    public async Task<IResult> Marcar([FromServices] ILectorBiometrico lector, [FromServices] IDataProtectionProvider proteccion, CancellationToken cancelacion)
    {
        var context = HttpContext;
        if (!LectorLocal(context)) return Results.Forbid();
        var modo = context.Request.Query["modo"].ToString();
        if (modo != "" && modo != "SALIDA" && modo != "RETORNO") return Bad("Acción de lector inválida.");
        context.Response.Headers.CacheControl = "private, no-store";
        var plantillas = new List<PlantillaPersonal>();
        try
        {
            var cifradas = await repository.Plantillas();
            var protector = proteccion.CreateProtector("ControlAsistencia.Huella.ZKFinger.v1");
            foreach (var row in cifradas) plantillas.Add(new PlantillaPersonal(row.PersonalId, protector.Unprotect(row.Contenido)));
            var id = await lector.IdentificarAsync(plantillas, cancelacion);
            var personal = await repository.Identidad(id);
            if (personal.Count == 0) return Bad("El empleado identificado ya no está disponible.");
            var identidad = personal[0];
            var foto = identidad.FotoBytes;
            var tipoFoto = identidad.FotoTipo;
            var datos = new
            {
                identidad.Codigo,
                identidad.Nombres,
                identidad.Area,
                identidad.Dni,
                identidad.Estado,
                Foto = foto is not null && tipoFoto is "image/jpeg" or "image/png" or "image/webp"
                    ? $"data:{tipoFoto};base64,{Convert.ToBase64String(foto)}"
                    : null
            };
            var now = AhoraLima();
            var evaluacion = await repository.Evaluar(id, now, modo, cancelacion);
            if (evaluacion is null) return Results.Problem("No se pudo evaluar la marcación.");
            string? tipo = evaluacion.Aviso is null ? evaluacion.Tipo : null;
            var registrada = evaluacion.Registrada;
            long? jornadaId = evaluacion.JornadaId == 0 ? null : evaluacion.JornadaId;
            var aviso = evaluacion.Aviso;
            string? tokenConfirmacion = null;
            if (!registrada && aviso is null)
            {
                var solicitud = new ConfirmacionMarca(id, evaluacion.JornadaId, evaluacion.Numero, now, evaluacion.Tipo);
                tokenConfirmacion = proteccion.CreateProtector("ControlAsistencia.ConfirmacionMarca.v1")
                    .ToTimeLimitedDataProtector().Protect(System.Text.Json.JsonSerializer.Serialize(solicitud), TimeSpan.FromSeconds(30));
                aviso = $"¿Confirmas {evaluacion.Tipo.ToLowerInvariant()}?";
            }
            var jornadas = await repository.JornadasPersonal(id, now.Date, jornadaId);
            if (jornadas.Count == 0 && registrada && modo == "") return Results.Problem("No se pudo consultar la jornada del empleado.");
            var permisos = await repository.PermisosPersonal(id, now.Date);
            return Results.Ok(new { registrada, tipo, mensaje = aviso, tokenConfirmacion, fechaHora = now.ToString("yyyy-MM-ddTHH:mm:ss"), personal = datos, jornada = jornadas.FirstOrDefault(), permisos });
        }
        catch (HuellaException ex) { return Bad(ex.Message); }
        catch (CryptographicException) { return Results.Problem("No se pudieron abrir las huellas protegidas. Revise las claves del sistema."); }
        catch (OperationCanceledException) when (cancelacion.IsCancellationRequested) { return Results.StatusCode(499); }
        finally { foreach (var plantilla in plantillas) CryptographicOperations.ZeroMemory(plantilla.Contenido); }
    }

    [HttpPost("lector/confirmar")]
    [EnableRateLimiting("lector")]
    public async Task<IResult> Confirmar(SolicitudConfirmacion solicitud, [FromServices] IDataProtectionProvider proteccion, CancellationToken cancelacion)
    {
        var context = HttpContext;
        if (!LectorLocal(context)) return Results.Forbid();
        context.Response.Headers.CacheControl = "private, no-store";
        if (string.IsNullOrWhiteSpace(solicitud.Token) || solicitud.Token.Length > 4096) return Bad("La confirmación no es válida.");
        ConfirmacionMarca? marca;
        try { marca = System.Text.Json.JsonSerializer.Deserialize<ConfirmacionMarca>(proteccion.CreateProtector("ControlAsistencia.ConfirmacionMarca.v1").ToTimeLimitedDataProtector().Unprotect(solicitud.Token)); }
        catch (CryptographicException) { return Bad("La confirmación venció. Vuelva a marcar su huella."); }
        catch (System.Text.Json.JsonException) { return Bad("La confirmación no es válida."); }
        if (marca is null) return Bad("La confirmación no es válida.");
        try
        {
            var tipo = await repository.Confirmar(marca, cancelacion);
            if (tipo is null) return Results.Problem("No se pudo confirmar la marcación.");
            var jornadas = await repository.Jornada(marca.JornadaId, marca.PersonalId);
            return Results.Ok(new { registrada = true, tipo, fechaHora = marca.FechaHora.ToString("yyyy-MM-ddTHH:mm:ss"), jornada = jornadas.FirstOrDefault() });
        }
        catch (MarcacionException ex) { return Bad(ex.Message); }
    }

    [HttpGet("lector/publico/permisos-hoy")]
    [EnableRateLimiting("listado-publico")]
    public async Task<IResult> PermisosPublicos()
    {
        var contexto = HttpContext;
        contexto.Response.Headers.CacheControl = "private, no-store";
        return Results.Ok(await repository.PermisosHoy(AhoraLima().Date));
    }

    [HttpGet("lector/publico/jornadas-hoy")]
    [EnableRateLimiting("listado-publico")]
    public async Task<IResult> JornadasPublicas()
    {
        var contexto = HttpContext;
        contexto.Response.Headers.CacheControl = "private, no-store";
        return Results.Ok(await repository.JornadasHoy(AhoraLima().Date));
    }

    [HttpGet("lector/permisos-hoy")]
    [Authorize]
    public async Task<IResult> Permisos()
    {
        var u = User;
        var contexto = HttpContext;
        if (!Acceso(u, "lector")) return Results.Forbid();
        contexto.Response.Headers.CacheControl = "private, no-store";
        return Results.Ok(await repository.PermisosHoy(AhoraLima().Date));
    }

    [HttpGet("lector/jornadas-hoy")]
    [Authorize]
    public async Task<IResult> Jornadas()
    {
        var u = User;
        var contexto = HttpContext;
        if (!Acceso(u, "lector")) return Results.Forbid();
        contexto.Response.Headers.CacheControl = "private, no-store";
        var fecha = AhoraLima().Date;
        return Results.Ok(await repository.JornadasHoy(fecha));
    }

    bool LectorLocal(HttpContext context)
    {
        var ip = context.Connection.RemoteIpAddress;
        if (ip is null || !System.Net.IPAddress.IsLoopback(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip)) return false;
        var origen = context.Request.Headers.Origin.ToString();
        return new[] { "http://127.0.0.1:5173", "http://localhost:5173", "http://127.0.0.1:5100", "http://localhost:5100" }.Contains(origen, StringComparer.OrdinalIgnoreCase);
    }

}
