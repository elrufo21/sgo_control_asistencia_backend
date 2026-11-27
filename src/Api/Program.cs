using Asistencia.Api.Filters;
using Asistencia.Api.Security;
using Asistencia.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
var proteccionDatos = builder.Services.AddDataProtection().SetApplicationName("ControlAsistencia");
var rutaClaves = builder.Configuration["DataProtection:KeysPath"];
if (!string.IsNullOrWhiteSpace(rutaClaves)) proteccionDatos.PersistKeysToFileSystem(new DirectoryInfo(rutaClaves));
var origenes = (builder.Configuration["FrontendOrigins"] ?? "*")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
var corsLibre = origenes.Contains("*");
builder.Services.AddCors(options => options.AddPolicy("Frontend", policy =>
{
    if (corsLibre) policy.SetIsOriginAllowed(_ => true);
    else policy.WithOrigins(origenes);
    policy.AllowAnyHeader().AllowAnyMethod().AllowCredentials();
}));
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
{
    o.Cookie.Name = "Asistencia.Session"; o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = builder.Environment.IsProduction() ? SameSiteMode.None : SameSiteMode.Strict;
    o.Cookie.SecurePolicy = builder.Environment.IsProduction() ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
    o.ExpireTimeSpan = TimeSpan.FromHours(8); o.SlidingExpiration = false;
    o.EventsType = typeof(SesionCookieEvents);
});
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(o =>
{
    o.AddFixedWindowLimiter("login", x => { x.PermitLimit = 5; x.Window = TimeSpan.FromMinutes(1); x.QueueLimit = 0; });
    o.AddFixedWindowLimiter("lector", x => { x.PermitLimit = 20; x.Window = TimeSpan.FromMinutes(1); x.QueueLimit = 0; });
    o.AddFixedWindowLimiter("listado-publico", x => { x.PermitLimit = 120; x.Window = TimeSpan.FromMinutes(1); x.QueueLimit = 0; });
});
builder.Services.AddControllers(options => options.Filters.Add<ResultadoHttpFilter>())
    .ConfigureApiBehaviorOptions(options =>
    {
        options.SuppressMapClientErrors = true;
        options.InvalidModelStateResponseFactory = _ => new Microsoft.AspNetCore.Mvc.BadRequestResult();
    });
builder.Services.AddInfrastructureServices();
builder.Services.AddScoped<SesionCookieEvents>();
builder.Services.AddSingleton<Asistencia.Application.AtencionesService>();

var app = builder.Build();
app.UseExceptionHandler(errors => errors.Run(async context =>
{
    var exception = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error as SqlException;
    var (status, message) = exception?.Number switch
    {
        2601 or 2627 => (409, "Ya existe un registro con ese dato único."),
        547 => (409, "El registro está relacionado con otros datos o contiene una referencia inválida."),
        50000 => (400, exception.Message),
        _ => (500, "Ocurrió un error al procesar la solicitud. Verifique la configuración de la base de datos.")
    };
    context.Response.StatusCode = status;
    await context.Response.WriteAsJsonAsync(new { mensaje = message });
}));
app.UseCors("Frontend");
app.Use(async (context, next) =>
{
    var origen = context.Request.Headers.Origin.ToString();
    if (!corsLibre && app.Environment.IsProduction() && !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method)
        && !HttpMethods.IsOptions(context.Request.Method) && origen.Length > 0 && !origenes.Contains(origen, StringComparer.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    await next();
});
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.Run();
