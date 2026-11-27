using Asistencia.Domain;
using Asistencia.Application.Contracts.Lector;
using Asistencia.Application.Contracts.Personales;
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
[Authorize]
[Route("api")]
public sealed class PersonalController : ControllerBase
{
    private readonly IPersonal repository;
    private readonly IConfiguration configuration;

    public PersonalController(IPersonal repository, IConfiguration configuration)
    {
        this.repository = repository;
        this.configuration = configuration;
    }

    [HttpGet("catalogos/personal")]
    public async Task<IResult> Catalogo(string? uso)
    {
        var u = User;
        if (uso is not ("usuarios" or "reporte")) return Bad("Indique el uso del catálogo.");
        if (!Acceso(u, uso)) return Results.Forbid();
        var limitar = uso == "usuarios" && !Acceso(u, "seguridad", "editar");
        var area = AreaSesion(u);
        return Results.Ok(await repository.Catalogo(limitar, area));
    }

    [HttpGet("empleados")]
    public async Task<IResult> Listar()
    {
        var u = User;
        return Acceso(u, "empleados", "ver") ? Results.Ok(await repository.Listar()) : Results.Forbid();
    }

    [HttpGet("empleados/consulta-dni/{dni}")]
    public async Task<IResult> ConsultarDni(string dni, bool? validarDuplicado, int? personalId, CancellationToken cancelacion)
    {
        var u = User;
        if (!Acceso(u, "empleados", "ver")) return Results.Forbid();
        if (dni.Length != 8 || dni.Any(c => c < '0' || c > '9')) return Bad("Ingrese un DNI de 8 dígitos.");
        if (validarDuplicado == true && await repository.BuscarDni(dni, personalId)) return Results.Conflict(new { mensaje = "El DNI ingresado ya existe. Por favor, verifica." });
        var token = configuration["ApisPeru:Token"];
        if (string.IsNullOrWhiteSpace(token)) return Bad("La consulta de DNI no está configurada. Contacte al administrador.");
        try
        {
            using var cliente = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            using var respuesta = await cliente.GetAsync($"https://dniruc.apisperu.com/api/v1/dni/{dni}?token={Uri.EscapeDataString(token)}", cancelacion);
            if (!respuesta.IsSuccessStatusCode) return Bad("No se pudo consultar el DNI. Inténtelo nuevamente.");
            using var json = await System.Text.Json.JsonDocument.ParseAsync(await respuesta.Content.ReadAsStreamAsync(cancelacion), cancellationToken: cancelacion);
            var raiz = json.RootElement;
            if (raiz.ValueKind != System.Text.Json.JsonValueKind.Object) return Bad("No se encontraron datos para ese DNI.");
            string Campo(string nombre) => raiz.TryGetProperty(nombre, out var valor) && valor.ValueKind == System.Text.Json.JsonValueKind.String ? valor.GetString()?.Trim() ?? "" : "";
            if (Campo("dni").Length > 0 && Campo("dni") != dni) return Bad("La consulta devolvió un DNI diferente.");
            var nombres = Campo("nombres"); var apellidos = string.Join(" ", new[] { Campo("apellidoPaterno"), Campo("apellidoMaterno") }.Where(v => v.Length > 0));
            if (nombres.Length == 0 && apellidos.Length == 0) return Bad("No se encontraron datos para ese DNI.");
            return Results.Ok(new { dni, nombres, apellidos });
        }
        catch (System.Text.Json.JsonException) { return Bad("El servicio de DNI devolvió una respuesta inválida."); }
        catch (HttpRequestException) { return Bad("No se pudo consultar el DNI. Inténtelo nuevamente."); }
        catch (TaskCanceledException) when (!cancelacion.IsCancellationRequested) { return Bad("La consulta de DNI tardó demasiado. Inténtelo nuevamente."); }
    }

    [HttpGet("empleados/{id:int}/foto")]
    public async Task<IResult> Foto(int id)
    {
        var u = User;
        var context = HttpContext;
        if (!Acceso(u, "empleados", "ver")) return Results.Forbid();
        var foto = await repository.Foto(id);
        if (foto is null) return Results.NotFound();
        context.Response.Headers.CacheControl = "private, no-store";
        context.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(foto.Contenido, foto.TipoContenido);
    }

    [HttpPost("empleados")]
    public async Task<IResult> Crear(Empleado x, CancellationToken cancelacion)
    {
        var u = User;
        if (!Acceso(u, "empleados", "crear")) return Results.Forbid(); if (!x.Valid()) return Bad("Revise los datos del empleado."); return await GuardarPersonal(x, null, u, repository, cancelacion);
    }

    [HttpPut("empleados/{id:int}")]
    public async Task<IResult> Editar(int id, Empleado x, CancellationToken cancelacion)
    {
        var u = User;
        if (!Acceso(u, "empleados", "editar")) return Results.Forbid(); if (!x.Valid()) return Bad("Revise los datos del empleado."); return await GuardarPersonal(x, id, u, repository, cancelacion);
    }

    [HttpDelete("empleados/{id:int}")]
    public async Task<IResult> Eliminar(int id)
    {
        var u = User;
        if (!Acceso(u, "empleados", "eliminar") || !await PuedeModificarPersonal(u, id)) return Results.Forbid();
        return await repository.Eliminar(id) > 0 ? Results.Ok() : Results.NotFound();
    }

    [HttpPost("empleados/{id:int}/huella/capturar")]
    public async Task<IResult> CapturarHuella(int id, [FromServices] ILectorBiometrico lector, [FromServices] IDataProtectionProvider proteccion, CancellationToken cancelacion)
    {
        var u = User;
        var context = HttpContext;
        if (!Acceso(u, "empleados", "editar") || !await PuedeModificarPersonal(u, id)) return Results.Forbid();
        context.Response.Headers.CacheControl = "private, no-store";
        if (!await repository.BuscarPersonalActivo(id)) return Bad("El empleado no existe o está inactivo.");
        try
        {
            var captura = await lector.CapturarAsync(u.FindFirstValue(ClaimTypes.NameIdentifier)!, id, cancelacion);
            if (captura.Plantilla is null) return Results.Ok(new { lecturas = captura.Lecturas, registrada = false, imagen = captura.Imagen });
            try
            {
                var cifrada = proteccion.CreateProtector("ControlAsistencia.Huella.ZKFinger.v1").Protect(captura.Plantilla);
                if (!await repository.GuardarHuella(id, UsuarioSesion(u), u.FindFirstValue("personalId"), cifrada, cancelacion))
                    return Results.Forbid();
                return Results.Ok(new { lecturas = 3, registrada = true, imagen = captura.Imagen });
            }
            finally { CryptographicOperations.ZeroMemory(captura.Plantilla); }
        }
        catch (HuellaException ex) { return Bad(ex.Message); }
        catch (OperationCanceledException) when (cancelacion.IsCancellationRequested) { return Results.StatusCode(499); }
    }

    [HttpGet("empleados/{id:int}/horario")]
    public async Task<IResult> Horario(int id)
    {
        var u = User;
        if (!Acceso(u, "empleados", "ver")) return Results.Forbid();
        var personal = await repository.TurnoPersonal(id);
        if (personal.Count == 0) return Results.NotFound();
        var dias = await repository.DiasHorario(id);
        return Results.Ok(new { configurado = dias.Count > 0, turnoAnterior = personal[0].TurnoId, dias });
    }

    [HttpPut("empleados/{id:int}/horario")]
    public async Task<IResult> GuardarHorario(int id, HorarioSemanal x, CancellationToken cancelacion)
    {
        var u = User;
        if (!Acceso(u, "empleados", "editar")) return Results.Forbid();
        if (x.Dias is null || x.Dias.Count != 7 || x.Dias.Any(d => d is null || d.DiaSemana < 1 || d.DiaSemana > 7 || d.TurnoId is <= 0) || x.Dias.Select(d => d.DiaSemana).Distinct().Count() != 7)
            return Bad("Envíe los siete días de la semana, sin duplicados.");
        return await repository.GuardarHorario(id, x.Dias, cancelacion) > 0 ? Results.Ok() : Results.NotFound();
    }

    async Task<bool> PuedeModificarPersonal(ClaimsPrincipal user, int personalId)
    {
        if (Acceso(user, "seguridad", "editar")) return true;
        var filas = await repository.ProteccionPersonal(personalId);
        if (filas.Count == 0) return true;
        var fila = filas[0];
        return fila.EsSeguridad != 1;
    }

    private static bool TryFoto(string input, out byte[] bytes, out string mime)
    {
        bytes = Array.Empty<byte>(); mime = "";
        if (input.Length > 4_194_400) return false;
        var comma = input.IndexOf(','); if (comma < 0) return false;
        var header = input[..comma];
        mime = header switch { "data:image/jpeg;base64" => "image/jpeg", "data:image/png;base64" => "image/png", "data:image/webp;base64" => "image/webp", _ => "" };
        if (mime == "") return false;
        try { bytes = Convert.FromBase64String(input[(comma + 1)..]); } catch (FormatException) { return false; }
        if (bytes.Length == 0 || bytes.Length > 3 * 1024 * 1024) return false;
        return mime switch
        {
            "image/jpeg" => bytes.Length >= 3 && bytes[0] == 0xff && bytes[1] == 0xd8 && bytes[2] == 0xff,
            "image/png" => bytes.Length >= 8 && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
            "image/webp" => bytes.Length >= 12 && bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) && bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8),
            _ => false
        };
    }

    private static async Task<IResult> GuardarPersonal(Empleado input, int? id, ClaimsPrincipal usuario,
        IPersonal repository, CancellationToken cancelacion)
    {
        byte[]? foto = null;
        string? tipoFoto = null;
        if (input.FotoBase64 is not null)
        {
            if (input.EliminarFoto || !TryFoto(input.FotoBase64, out foto, out tipoFoto))
                return Bad("La foto debe ser JPG, PNG o WEBP válido y pesar hasta 3 MB.");
        }

        var resultado = await repository.Guardar(UsuarioSesion(usuario), id, input, AhoraLima(), foto, tipoFoto, cancelacion);
        return resultado switch
        {
            -1 => Results.Forbid(),
            0 => Results.NotFound(),
            _ => Results.Ok()
        };
    }
}
