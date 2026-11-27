using Asistencia.Domain;

using Asistencia.Application;
using System.Security.Claims;
using System.Security.Cryptography;

namespace Asistencia.Api.Security;

internal static class ApiSupport
{
    public static string Hash(string password) { var salt = RandomNumberGenerator.GetBytes(16); var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, 210000, HashAlgorithmName.SHA256, 32); return $"{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}"; }
    public static bool Verify(string password, string stored) { try { var p = stored.Split('.'); var expected = Convert.FromBase64String(p[1]); return CryptographicOperations.FixedTimeEquals(expected, Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(p[0]), 210000, HashAlgorithmName.SHA256, 32)); } catch { return false; } }
    public static bool Acceso(ClaimsPrincipal user, string modulo, string accion = "ver") => user.HasClaim("permisoArea", $"{modulo}:{accion}");
    public static int? AreaSesion(ClaimsPrincipal user) => int.TryParse(user.FindFirstValue("areaId"), out var id) ? id : null;

    public static IResult Bad(string message) => Results.BadRequest(new { mensaje = message });

    public static int UsuarioSesion(ClaimsPrincipal user) => int.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public static IResult RespuestaAtencion(AccionAtencion input, string? error) => error is null
        ? Results.Ok(new { mensaje = input.Accion == "INICIAR" ? "Atención iniciada." : "Atención finalizada." })
        : Bad(error);
}
