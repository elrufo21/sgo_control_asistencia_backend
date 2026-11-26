using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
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
builder.Services.AddCors(options => options.AddPolicy("Frontend", policy => {
    if (corsLibre) policy.SetIsOriginAllowed(_ => true);
    else policy.WithOrigins(origenes);
    policy.AllowAnyHeader().AllowAnyMethod().AllowCredentials();
}));
builder.Services.AddSingleton<RegistroHuellaService>();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o => {
    o.Cookie.Name = "Asistencia.Session"; o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = builder.Environment.IsProduction() ? SameSiteMode.None : SameSiteMode.Strict;
    o.Cookie.SecurePolicy = builder.Environment.IsProduction() ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
    o.ExpireTimeSpan = TimeSpan.FromHours(8); o.SlidingExpiration = false;
    o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
    o.Events.OnValidatePrincipal = async c => {
        var id=c.Principal?.FindFirstValue(ClaimTypes.NameIdentifier); var role=c.Principal?.FindFirstValue(ClaimTypes.Role); var personal=c.Principal?.FindFirstValue("personalId");
        await using var cn=new SqlConnection(builder.Configuration.GetConnectionString("DefaultConnection")); await cn.OpenAsync();
        await using var cmd=new SqlCommand("SELECT u.Rol,u.PersonalId,p.AreaId,p.PersonalNombres,p.PersonalApellidos FROM dbo.CA_Usuario u LEFT JOIN dbo.CA_Personal p ON p.PersonalId=u.PersonalId WHERE u.UsuarioId=@id AND u.Estado='ACTIVO'",cn); cmd.Parameters.AddWithValue("@id",id ?? "");
        int? areaId=null;
        await using(var rd=await cmd.ExecuteReaderAsync()) {
            if(!await rd.ReadAsync() || rd.GetString(0)!=role || (rd.IsDBNull(1)?null:rd.GetInt32(1).ToString())!=personal) { c.RejectPrincipal(); await c.HttpContext.SignOutAsync(); return; }
            if(!rd.IsDBNull(2)) areaId=rd.GetInt32(2);
            if(c.Principal?.Identity is ClaimsIdentity identidadNombre) {
                if(!rd.IsDBNull(3)) identidadNombre.AddClaim(new Claim("nombres",rd.GetString(3)));
                if(!rd.IsDBNull(4)) identidadNombre.AddClaim(new Claim("apellidos",rd.GetString(4)));
            }
        }
        if(areaId.HasValue && c.Principal?.Identity is ClaimsIdentity identidad) {
            identidad.AddClaim(new Claim("areaId",areaId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            await using var permisos=new SqlCommand("SELECT Codigo,Crear,Editar,Eliminar FROM dbo.CA_PermisoEfectivo WHERE UsuarioId=@usuario AND Permitido=1",cn);
            permisos.Parameters.AddWithValue("@usuario",id!);
            await using var lista=await permisos.ExecuteReaderAsync();
            while(await lista.ReadAsync()) {
                var codigo=lista.GetString(0); identidad.AddClaim(new Claim("permisoArea",$"{codigo}:ver"));
                if(lista.GetBoolean(1)) identidad.AddClaim(new Claim("permisoArea",$"{codigo}:crear"));
                if(lista.GetBoolean(2)) identidad.AddClaim(new Claim("permisoArea",$"{codigo}:editar"));
                if(lista.GetBoolean(3)) identidad.AddClaim(new Claim("permisoArea",$"{codigo}:eliminar"));
            }
        }
    };
});
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(o => {
    o.AddFixedWindowLimiter("login", x => { x.PermitLimit = 5; x.Window = TimeSpan.FromMinutes(1); x.QueueLimit = 0; });
    o.AddFixedWindowLimiter("lector", x => { x.PermitLimit = 20; x.Window = TimeSpan.FromMinutes(1); x.QueueLimit = 0; });
    o.AddFixedWindowLimiter("listado-publico", x => { x.PermitLimit = 120; x.Window = TimeSpan.FromMinutes(1); x.QueueLimit = 0; });
});
var app = builder.Build();
app.UseExceptionHandler(a => a.Run(async c => { var ex=c.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error as SqlException; c.Response.StatusCode = ex?.Number is 2601 or 2627 or 547 ? 409 : ex?.Number==50000 ? 400 : 500; var message=ex?.Number is 2601 or 2627 ? "Ya existe un registro con ese dato único." : ex?.Number==547 ? "El registro está relacionado con otros datos o contiene una referencia inválida." : ex?.Number==50000 ? ex.Message : "Ocurrió un error al procesar la solicitud. Verifique la configuración de la base de datos."; await c.Response.WriteAsJsonAsync(new { mensaje=message }); }));
app.UseCors("Frontend");
app.Use(async (context, next) => {
    var origen = context.Request.Headers.Origin.ToString();
    if (!corsLibre && app.Environment.IsProduction() && !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method)
        && !HttpMethods.IsOptions(context.Request.Method) && origen.Length > 0 && !origenes.Contains(origen, StringComparer.OrdinalIgnoreCase)) {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    await next();
});
app.UseRateLimiter(); app.UseAuthentication(); app.UseAuthorization();
string Connection() => builder.Configuration.GetConnectionString("DefaultConnection") is { Length: > 0 } s ? s : throw new InvalidOperationException("Configure ConnectionStrings:DefaultConnection");
async Task<List<Dictionary<string, object?>>> Query(string sql, params (string, object?)[] args) {
    await using var cn = new SqlConnection(Connection()); await cn.OpenAsync(); await using var cmd = new SqlCommand(sql, cn);
    foreach (var (key,value) in args) cmd.Parameters.AddWithValue(key, value ?? DBNull.Value);
    await using var rd = await cmd.ExecuteReaderAsync(); var rows = new List<Dictionary<string,object?>>();
    while (await rd.ReadAsync()) { var row = new Dictionary<string,object?>(); for (var i=0;i<rd.FieldCount;i++) row[rd.GetName(i)] = rd.IsDBNull(i) ? null : rd.GetValue(i); rows.Add(row); } return rows;
}
async Task<int> Execute(string sql, params (string, object?)[] args) {
    await using var cn = new SqlConnection(Connection()); await cn.OpenAsync(); await using var cmd = new SqlCommand(sql, cn);
    foreach (var (key,value) in args) cmd.Parameters.AddWithValue(key, value ?? DBNull.Value); return await cmd.ExecuteNonQueryAsync();
}
string Hash(string password) { var salt=RandomNumberGenerator.GetBytes(16); var hash=Rfc2898DeriveBytes.Pbkdf2(password,salt,210000,HashAlgorithmName.SHA256,32); return $"{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}"; }
bool Verify(string password,string stored) { try { var p=stored.Split('.'); var expected=Convert.FromBase64String(p[1]); return CryptographicOperations.FixedTimeEquals(expected,Rfc2898DeriveBytes.Pbkdf2(password,Convert.FromBase64String(p[0]),210000,HashAlgorithmName.SHA256,32)); } catch { return false; } }
bool Acceso(ClaimsPrincipal user,string modulo,string accion="ver") => user.HasClaim("permisoArea",$"{modulo}:{accion}");
int? AreaSesion(ClaimsPrincipal user) => int.TryParse(user.FindFirstValue("areaId"),out var id) ? id : null;
async Task<bool> PuedeModificarPersonal(ClaimsPrincipal user,int personalId,int? nuevaArea=null,bool comprobarArea=false) {
    if(Acceso(user,"seguridad","editar")) return true;
    var filas=await Query("SELECT p.AreaId,CASE WHEN EXISTS(SELECT 1 FROM dbo.CA_Usuario u JOIN dbo.CA_PermisoEfectivo i ON i.UsuarioId=u.UsuarioId WHERE u.PersonalId=p.PersonalId AND i.Codigo='seguridad' AND i.Permitido=1 AND i.Editar=1) OR EXISTS(SELECT 1 FROM dbo.CA_AreaIndicador i WHERE i.AreaId=p.AreaId AND i.IndicadorCodigo='seguridad' AND i.Permitido=1 AND i.Editar=1) THEN 1 ELSE 0 END esSeguridad,CASE WHEN EXISTS(SELECT 1 FROM dbo.CA_Usuario u WHERE u.PersonalId=p.PersonalId) THEN 1 ELSE 0 END tieneCuenta FROM dbo.CA_Personal p WHERE p.PersonalId=@id",("@id",personalId));
    if(filas.Count==0) return true;
    var fila=filas[0];
    if(Convert.ToInt32(fila["esSeguridad"])==1) return false;
    var areaActual=fila["AreaId"] is int valor ? valor : (int?)null;
    return !comprobarArea || Convert.ToInt32(fila["tieneCuenta"])==0 || areaActual==nuevaArea;
}
bool LectorLocal(HttpContext context) {
    var ip=context.Connection.RemoteIpAddress;
    if(ip is null || !System.Net.IPAddress.IsLoopback(ip.IsIPv4MappedToIPv6?ip.MapToIPv4():ip)) return false;
    var origen=context.Request.Headers.Origin.ToString();
    return new[]{"http://127.0.0.1:5173","http://localhost:5173","http://127.0.0.1:5100","http://localhost:5100"}.Contains(origen,StringComparer.OrdinalIgnoreCase);
}
DateTime AhoraLima() {
    var tz=TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows()?"SA Pacific Standard Time":"America/Lima");
    return TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,tz);
}
const string ConsultaJornada="SELECT a.Id id,CONVERT(varchar(10),a.Fecha,23) fecha,CONCAT(p.PersonalNombres,' ',p.PersonalApellidos) nombres,CONVERT(varchar(8),a.HoraIngreso,108) ingreso,CONVERT(varchar(8),a.SalidaRefrigerio,108) salidaRefrigerio,CONVERT(varchar(8),a.IngresoRefrigerio,108) retornoRefrigerio,CONVERT(varchar(8),a.HoraSalida,108) salida,a.NroMarcacion nroMarcacion,a.MarcacionesProgramadas marcacionesProgramadas,CASE WHEN a.Estado='T' THEN 'TARDE' ELSE 'A TIEMPO' END estado FROM dbo.CA_Asistencia a JOIN dbo.CA_Personal p ON p.PersonalId=a.PersonalId";
const string FiltroJornadasHoy=" WHERE a.Fecha=@fecha OR (a.HoraIngreso>=@fecha AND a.HoraIngreso<DATEADD(day,1,@fecha)) OR (a.SalidaRefrigerio>=@fecha AND a.SalidaRefrigerio<DATEADD(day,1,@fecha)) OR (a.IngresoRefrigerio>=@fecha AND a.IngresoRefrigerio<DATEADD(day,1,@fecha)) OR (a.HoraSalida>=@fecha AND a.HoraSalida<DATEADD(day,1,@fecha)) ORDER BY a.HoraIngreso DESC,a.Id DESC";
const string ConsultaPermisosLector="SELECT x.Id id,CONVERT(varchar(10),x.Fecha,23) fecha,CONCAT(p.PersonalNombres,' ',p.PersonalApellidos) nombres,CONVERT(varchar(19),x.Salida,126) salida,CONVERT(varchar(19),x.Retorno,126) retorno,x.Estado estado FROM dbo.CA_Permiso x JOIN dbo.CA_Personal p ON p.PersonalId=x.PersonalId WHERE x.Estado IN ('EN_CURSO','FINALIZADO') AND ((x.Salida>=@fecha AND x.Salida<DATEADD(day,1,@fecha)) OR (x.Retorno>=@fecha AND x.Retorno<DATEADD(day,1,@fecha)) OR (x.Estado='EN_CURSO' AND x.Salida<@fecha))";
IResult Bad(string message) => Results.BadRequest(new { mensaje=message });
bool Valid(string? s, int max) => !string.IsNullOrWhiteSpace(s) && s.Trim().Length <= max;
bool TryFoto(string input, out byte[] bytes, out string mime) {
    bytes=Array.Empty<byte>(); mime="";
    if(input.Length>4_194_400) return false;
    var comma=input.IndexOf(','); if(comma<0) return false;
    var header=input[..comma];
    mime=header switch {"data:image/jpeg;base64"=>"image/jpeg","data:image/png;base64"=>"image/png","data:image/webp;base64"=>"image/webp",_=>""};
    if(mime=="") return false;
    try { bytes=Convert.FromBase64String(input[(comma+1)..]); } catch(FormatException) { return false; }
    if(bytes.Length==0 || bytes.Length>3*1024*1024) return false;
    return mime switch {
        "image/jpeg"=>bytes.Length>=3 && bytes[0]==0xff && bytes[1]==0xd8 && bytes[2]==0xff,
        "image/png"=>bytes.Length>=8 && bytes.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}),
        "image/webp"=>bytes.Length>=12 && bytes.AsSpan(0,4).SequenceEqual("RIFF"u8) && bytes.AsSpan(8,4).SequenceEqual("WEBP"u8),
        _=>false
    };
}
async Task<List<string>> DnxProc(string procedure, string data) {
    await using var cn = new SqlConnection(Connection()); await cn.OpenAsync();
    await using var cmd = new SqlCommand(procedure, cn) { CommandType = CommandType.StoredProcedure };
    cmd.Parameters.Add("@Data", SqlDbType.VarChar, -1).Value = data;
    await using var reader = await cmd.ExecuteReaderAsync(); var rows = new List<string>();
    while (await reader.ReadAsync()) rows.Add(reader.GetString(0)); return rows;
}
Task<List<string>> AreaDnx(string data) => DnxProc("dbo.CA_usp_Area",data);
Task<List<string>> FeriadoDnx(string data) => DnxProc("dbo.CA_usp_FeriadoWEB",data);
IResult AreaResult(List<string> rows) => rows.Count > 0 && rows[0].StartsWith("OK|") ? Results.Ok() : Bad(rows.Count > 0 ? rows[0].Replace("ERROR|", "") : "El procedimiento no devolvió respuesta.");
async Task<IResult> RegistrarAtencion(int personalId, AccionAtencion x, string metodo) {
    if (x.Accion != "INICIAR" && x.Accion != "FINALIZAR") return Bad("Seleccione una acción válida.");
    if (x.Accion == "INICIAR" && (!Valid(x.PacienteDocumento,30) || !Valid(x.PacienteNombre,180))) return Bad("Indique el documento y nombre del paciente.");
    if (x.Accion == "FINALIZAR" && !Valid(x.Detalle,2000)) return Bad("Describa la atención realizada.");
    await using var cn = new SqlConnection(Connection()); await cn.OpenAsync();
    await using var cmd = new SqlCommand(x.Accion == "INICIAR" ? @"INSERT dbo.CA_Atencion(PersonalId,PacienteDocumento,PacienteNombre,Inicio,MetodoInicio) SELECT PersonalId,@documento,@nombre,@ahora,@metodo FROM dbo.CA_Personal WHERE PersonalId=@personal AND PersonalEstado='ACTIVO'; SELECT @@ROWCOUNT;" : @"UPDATE a SET Fin=@ahora,Detalle=@detalle,MetodoFin=@metodo FROM dbo.CA_Atencion a JOIN dbo.CA_Personal p ON p.PersonalId=a.PersonalId WHERE a.PersonalId=@personal AND a.Fin IS NULL AND a.Inicio<=@ahora AND p.PersonalEstado='ACTIVO'; SELECT @@ROWCOUNT;", cn);
    cmd.Parameters.AddWithValue("@personal",personalId); cmd.Parameters.AddWithValue("@ahora",AhoraLima()); cmd.Parameters.AddWithValue("@metodo",metodo);
    cmd.Parameters.AddWithValue("@documento",(object?)x.PacienteDocumento?.Trim() ?? DBNull.Value); cmd.Parameters.AddWithValue("@nombre",(object?)x.PacienteNombre?.Trim() ?? DBNull.Value); cmd.Parameters.AddWithValue("@detalle",(object?)x.Detalle?.Trim() ?? DBNull.Value);
    try { var count=Convert.ToInt32(await cmd.ExecuteScalarAsync()); return count==1 ? Results.Ok(new { mensaje=x.Accion=="INICIAR" ? "Atención iniciada." : "Atención finalizada." }) : Bad(x.Accion=="INICIAR" ? "El empleado no está activo." : "No hay una atención en curso para este empleado."); }
    catch(SqlException ex) when(ex.Number is 2601 or 2627) { return Bad("Ya tienes una atención en curso. Finalízala antes de iniciar otra."); }
}
async Task<IResult> GuardarPersonalDnx(Empleado x, int? id, ClaimsPrincipal usuario) {
    var entrada = new[] { x.Nombres, x.Apellidos, x.Dni, x.Telefono, x.Email, x.Nacimiento, x.Direccion };
    if (entrada.Any(v => v?.Contains('|') == true)) return Bad("Los datos del empleado no pueden contener el carácter |.");
    byte[]? foto=null; var tipoFoto="";
    if(x.FotoBase64 is not null) { if(x.EliminarFoto || !TryFoto(x.FotoBase64,out var decoded,out tipoFoto)) return Bad("La foto debe ser JPG, PNG o WEBP válido y pesar hasta 3 MB."); foto=decoded; }
    await using var cn = new SqlConnection(Connection()); await cn.OpenAsync();
    await using var tx = (SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.Serializable);
    if (!id.HasValue && x.TurnoId.HasValue) {
        await using var checkTurno = new SqlCommand("SELECT TurnoId FROM dbo.CA_Turno WITH (UPDLOCK,HOLDLOCK) WHERE TurnoId=@id AND Estado='ACTIVO'",cn,tx);
        checkTurno.Parameters.AddWithValue("@id",x.TurnoId.Value);
        if(await checkTurno.ExecuteScalarAsync() is null) return Bad("Seleccione un turno activo existente.");
    }
    var extras = new string[11]; Array.Fill(extras, "");
    int? areaAnterior=null;
    if (!id.HasValue) extras[2]=AhoraLima().ToString("yyyy-MM-ddTHH:mm:ss",System.Globalization.CultureInfo.InvariantCulture);
    if (id.HasValue) {
        await using var old = new SqlCommand("SELECT PersonalCodigo,CONVERT(varchar(10),PersonalNacimiento,23),PersonalIngreso,PersonalDireccion,PersonalTelefonoAsi,PersonalSueldo,PersonalBajaFecha,PersonalRuc,PersonalImagen,CompaniaId,AreaId FROM dbo.CA_Personal WITH (UPDLOCK,HOLDLOCK) WHERE PersonalId=@id",cn,tx);
        old.Parameters.AddWithValue("@id",id.Value); await using var rd=await old.ExecuteReaderAsync();
        if (!await rd.ReadAsync()) return Results.NotFound();
        for(var i=0;i<extras.Length;i++) extras[i]=rd.IsDBNull(i)?"":Convert.ToString(rd.GetValue(i),System.Globalization.CultureInfo.InvariantCulture) ?? "";
        var indiceArea=rd.GetOrdinal("AreaId");
        areaAnterior=rd.IsDBNull(indiceArea)?null:rd.GetInt32(indiceArea);
        if(extras.Any(v=>v.Contains('|'))) return Bad("Los datos existentes contienen el carácter | y no pueden editarse con el procedimiento DNX.");
    }
    if(id.HasValue && id.Value.ToString()==usuario.FindFirstValue("personalId") && (areaAnterior!=x.AreaId || x.Estado!="ACTIVO")) return Bad("No puede cambiar su propia área ni desactivar su personal.");
    if(id.HasValue && !Acceso(usuario,"seguridad","editar")) {
        await using(var seguridad=new SqlCommand("SELECT TOP 1 1 FROM dbo.CA_Usuario u JOIN dbo.CA_PermisoEfectivo e ON e.UsuarioId=u.UsuarioId WHERE u.PersonalId=@id AND e.Codigo='seguridad' AND e.Permitido=1 AND e.Editar=1 UNION ALL SELECT 1 FROM dbo.CA_AreaIndicador WHERE AreaId=@area AND IndicadorCodigo='seguridad' AND Permitido=1 AND Editar=1",cn,tx)) { seguridad.Parameters.AddWithValue("@area",(object?)areaAnterior ?? DBNull.Value); seguridad.Parameters.AddWithValue("@id",id.Value); if(await seguridad.ExecuteScalarAsync() is not null) return Results.Forbid(); }
        await using var cuentas=new SqlCommand("SELECT Rol FROM dbo.CA_Usuario WITH (UPDLOCK,HOLDLOCK) WHERE PersonalId=@id",cn,tx); cuentas.Parameters.AddWithValue("@id",id.Value);
        await using var rd=await cuentas.ExecuteReaderAsync();
        while(await rd.ReadAsync()) if(areaAnterior!=x.AreaId) return Results.Forbid();
    }
    var fields = new List<string> {id.HasValue ? "ACTUALIZAR" : "CREAR"};
    if(id.HasValue) fields.Add(id.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    fields.AddRange(new[] {x.Nombres!.Trim(),x.Apellidos!.Trim(),x.AreaId?.ToString() ?? "",extras[0],x.Nacimiento ?? extras[1],extras[2],x.Dni!.Trim(),x.Direccion ?? extras[3],x.Telefono ?? "",extras[4],x.Email ?? "",extras[5],x.Estado!,extras[6],extras[7],extras[8],extras[9],extras[10]});
    await using var cmd = new SqlCommand("dbo.CA_usp_Personal",cn,tx){CommandType=CommandType.StoredProcedure};
    cmd.Parameters.Add("@Data",SqlDbType.VarChar,-1).Value=string.Join('|',fields);
    var result=Convert.ToString(await cmd.ExecuteScalarAsync()) ?? "";
    var parts=result.Split('|',3);
    if(parts.Length<2 || parts[0]!="OK") return Bad(result.StartsWith("ERROR|")?result[6..]:"El procedimiento de personal no devolvió una respuesta válida.");
    if(!id.HasValue && !int.TryParse(parts[1],out _)) return Bad("El procedimiento no devolvió el identificador del empleado.");
    var personalId=id ?? int.Parse(parts[1],System.Globalization.CultureInfo.InvariantCulture);
    await using var turno = new SqlCommand("UPDATE dbo.CA_Personal SET TurnoId=@turno, PersonalActualizacion=CASE WHEN @actualizar=1 THEN @fecha ELSE PersonalActualizacion END WHERE PersonalId=@id",cn,tx);
    turno.Parameters.AddWithValue("@turno",(object?)x.TurnoId ?? DBNull.Value); turno.Parameters.AddWithValue("@id",personalId);
    turno.Parameters.AddWithValue("@actualizar",id.HasValue); turno.Parameters.Add("@fecha",SqlDbType.DateTime2).Value=AhoraLima();
    await turno.ExecuteNonQueryAsync();
    if (!id.HasValue && x.TurnoId.HasValue) {
        await using var horario = new SqlCommand("INSERT dbo.CA_HorarioSemanal(PersonalId,DiaSemana,TurnoId) SELECT @id,dia,@turno FROM (VALUES (1),(2),(3),(4),(5),(6),(7)) AS dias(dia)",cn,tx);
        horario.Parameters.AddWithValue("@id",personalId); horario.Parameters.AddWithValue("@turno",x.TurnoId.Value);
        await horario.ExecuteNonQueryAsync();
    }
    if (foto is not null || x.EliminarFoto) {
        await using var delete=new SqlCommand("DELETE dbo.CA_PersonalFoto WHERE PersonalId=@id",cn,tx);
        delete.Parameters.AddWithValue("@id",personalId); await delete.ExecuteNonQueryAsync();
        if(foto is not null) {
            await using var insert=new SqlCommand("INSERT dbo.CA_PersonalFoto(PersonalId,Contenido,TipoContenido) VALUES(@id,@foto,@tipo)",cn,tx);
            insert.Parameters.AddWithValue("@id",personalId); insert.Parameters.Add("@foto",SqlDbType.VarBinary,-1).Value=foto; insert.Parameters.AddWithValue("@tipo",tipoFoto);
            await insert.ExecuteNonQueryAsync();
        }
    }
    await tx.CommitAsync(); return Results.Ok();
}
async Task<int> GuardarUsuarioDnx(Usuario x,int? id,ClaimsPrincipal usuario) {
    await using var cn=new SqlConnection(Connection()); await cn.OpenAsync();
    await using var tx=(SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.Serializable);
    if(x.PersonalId is null) return -2;
    await using(var vinculo=new SqlCommand("SELECT PersonalId FROM dbo.CA_Personal WITH (UPDLOCK,HOLDLOCK) WHERE PersonalId=@personal AND AreaId IS NOT NULL",cn,tx)) { vinculo.Parameters.AddWithValue("@personal",x.PersonalId.Value); if(await vinculo.ExecuteScalarAsync() is null) return -2; }
    if(!Acceso(usuario,"seguridad","editar")) {
        var area=AreaSesion(usuario);
        if(area is null || (!id.HasValue && x.Rol!="EMPLEADO") || x.PersonalId is null || id?.ToString()==usuario.FindFirstValue(ClaimTypes.NameIdentifier)) return -1;
        await using(var superior=new SqlCommand(@"SELECT TOP 1 1 FROM dbo.CA_AreaIndicador a
            LEFT JOIN dbo.CA_PermisoEfectivo e ON e.UsuarioId=@actor AND e.Codigo=a.IndicadorCodigo
            WHERE a.AreaId=@area AND ((a.Permitido=1 AND ISNULL(e.Permitido,0)=0) OR (a.Crear=1 AND ISNULL(e.Crear,0)=0) OR (a.Editar=1 AND ISNULL(e.Editar,0)=0) OR (a.Eliminar=1 AND ISNULL(e.Eliminar,0)=0))",cn,tx)) { superior.Parameters.AddWithValue("@actor",usuario.FindFirstValue(ClaimTypes.NameIdentifier)!); superior.Parameters.AddWithValue("@area",area); if(await superior.ExecuteScalarAsync() is not null) return -1; }
        await using(var personal=new SqlCommand("SELECT PersonalId FROM dbo.CA_Personal WITH (UPDLOCK,HOLDLOCK) WHERE PersonalId=@personal AND AreaId=@area",cn,tx)) { personal.Parameters.AddWithValue("@personal",x.PersonalId); personal.Parameters.AddWithValue("@area",area); if(await personal.ExecuteScalarAsync() is null) return -1; }
        if(id.HasValue) { await using var actual=new SqlCommand("SELECT UsuarioId FROM dbo.CA_Usuario WITH (UPDLOCK,HOLDLOCK) WHERE UsuarioId=@id AND PersonalId=@personal AND Rol=@rol AND NOT EXISTS(SELECT 1 FROM dbo.CA_UsuarioIndicador e WHERE e.UsuarioId=@id) AND NOT EXISTS(SELECT 1 FROM dbo.CA_PermisoEfectivo e WHERE e.UsuarioId=@id AND e.Codigo='seguridad' AND e.Permitido=1 AND e.Editar=1)",cn,tx); actual.Parameters.AddWithValue("@id",id.Value); actual.Parameters.AddWithValue("@personal",x.PersonalId); actual.Parameters.AddWithValue("@rol",x.Rol!); if(await actual.ExecuteScalarAsync() is null) return -1; }
    }
    await using var cmd=new SqlCommand("dbo.CA_usp_Usuario",cn,tx){CommandType=CommandType.StoredProcedure};
    cmd.Parameters.AddWithValue("@Accion",id.HasValue?"ACTUALIZAR":"CREAR");
    cmd.Parameters.AddWithValue("@UsuarioId",(object?)id ?? DBNull.Value);
    cmd.Parameters.AddWithValue("@UsuarioAlias",x.UsuarioAlias!.Trim());
    cmd.Parameters.AddWithValue("@ClaveHash",string.IsNullOrEmpty(x.Clave)?DBNull.Value:Hash(x.Clave));
    cmd.Parameters.AddWithValue("@Rol",x.Rol!); cmd.Parameters.AddWithValue("@Estado",x.Estado!);
    cmd.Parameters.AddWithValue("@PersonalId",(object?)x.PersonalId ?? DBNull.Value);
    var resultado=Convert.ToInt32(await cmd.ExecuteScalarAsync(),System.Globalization.CultureInfo.InvariantCulture);
    await tx.CommitAsync(); return resultado;
}

app.MapPost("/api/bootstrap", async (Bootstrap input) => {
    var secret=builder.Configuration["BootstrapKey"];
    if (string.IsNullOrEmpty(secret) || !CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(secret),System.Text.Encoding.UTF8.GetBytes(input.Key ?? ""))) return Results.Unauthorized();
    if (!Valid(input.Usuario,60) || input.Clave is null || input.Clave.Length < 6 || input.Clave.Length > 200 || input.PersonalId is null or <=0) return Bad("Indique usuario, contraseña de 6 a 200 caracteres y personal con área asignada.");
    if((await Query("SELECT PersonalId FROM dbo.CA_Personal WHERE PersonalId=@id AND AreaId IS NOT NULL AND PersonalEstado='ACTIVO'",("@id",input.PersonalId))).Count==0) return Bad("El personal debe estar activo y tener un área asignada.");
    var count=await Execute("INSERT INTO dbo.CA_Usuario (UsuarioAlias,ClaveHash,Rol,Estado,PersonalId) SELECT @u,@h,'ADMIN','ACTIVO',p.PersonalId FROM dbo.CA_Personal p WITH (UPDLOCK,HOLDLOCK) WHERE p.PersonalId=@personal AND p.AreaId IS NOT NULL AND p.PersonalEstado='ACTIVO' AND NOT EXISTS (SELECT 1 FROM dbo.CA_Usuario WITH (UPDLOCK,HOLDLOCK))",("@u",input.Usuario!.Trim()),("@h",Hash(input.Clave)),("@personal",input.PersonalId));
    return count==1 ? Results.Ok(new { mensaje="Administrador creado. Retire BootstrapKey de la configuración." }) : Results.Conflict(new { mensaje="Ya existen usuarios." });
}).RequireRateLimiting("login");
app.MapPost("/api/login", async (Login input, HttpContext context) => {
    if (!Valid(input.Usuario,60) || input.Clave is null || input.Clave.Length>200) return Results.Unauthorized();
    var rows=await Query("SELECT UsuarioId,UsuarioAlias,ClaveHash,Rol,PersonalId FROM dbo.CA_Usuario WHERE UsuarioAlias=@u AND Estado='ACTIVO'",("@u",input.Usuario!.Trim()));
    if (rows.Count!=1 || !Verify(input.Clave,Convert.ToString(rows[0]["ClaveHash"])!)) return Results.Unauthorized();
    var row=rows[0]; var claims=new List<Claim>{new(ClaimTypes.NameIdentifier, row["UsuarioId"]!.ToString()!),new(ClaimTypes.Name,row["UsuarioAlias"]!.ToString()!),new(ClaimTypes.Role,row["Rol"]!.ToString()!)};
    if(row["PersonalId"]!=null) claims.Add(new Claim("personalId",row["PersonalId"]!.ToString()!));
    await context.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity(claims,CookieAuthenticationDefaults.AuthenticationScheme))); return Results.Ok(new { usuario=row["UsuarioAlias"],rol=row["Rol"],personalId=row["PersonalId"] });
}).RequireRateLimiting("login");
app.MapPost("/api/logout", async (HttpContext c) => { await c.SignOutAsync(); return Results.Ok(); }).RequireAuthorization();
app.MapGet("/api/session", (ClaimsPrincipal u) => Results.Ok(new { usuario=u.Identity!.Name, rol=u.FindFirstValue(ClaimTypes.Role), personalId=u.FindFirstValue("personalId"), areaId=u.FindFirstValue("areaId"), nombres=u.FindFirstValue("nombres"), apellidos=u.FindFirstValue("apellidos"), permisos=u.FindAll("permisoArea").Select(c=>c.Value).ToArray() })).RequireAuthorization();
app.MapPost("/api/lector/atencion", async (AccionAtencion x,HttpContext context,RegistroHuellaService lector,IDataProtectionProvider proteccion,CancellationToken cancelacion) => {
    if(!LectorLocal(context)) return Results.Forbid();
    context.Response.Headers.CacheControl="private, no-store";
    var plantillas=new List<PlantillaPersonal>();
    try {
        var cifradas=await Query("SELECT h.PersonalId id,h.PlantillaProtegida huella FROM dbo.CA_PersonalHuella h JOIN dbo.CA_Personal p ON p.PersonalId=h.PersonalId WHERE p.PersonalEstado='ACTIVO' AND h.Formato='ZKFinger10'");
        var protector=proteccion.CreateProtector("ControlAsistencia.Huella.ZKFinger.v1");
        foreach(var row in cifradas) plantillas.Add(new PlantillaPersonal(Convert.ToInt32(row["id"]),protector.Unprotect((byte[])row["huella"]!)));
        var id=await lector.IdentificarAsync(plantillas,cancelacion);
        return await RegistrarAtencion(id,x,"HUELLA");
    } catch(HuellaException ex) { return Bad(ex.Message); }
      catch(CryptographicException) { return Results.Problem("No se pudieron abrir las huellas protegidas."); }
      catch(OperationCanceledException) when(cancelacion.IsCancellationRequested) { return Results.StatusCode(499); }
    finally { foreach(var plantilla in plantillas) CryptographicOperations.ZeroMemory(plantilla.Contenido); }
}).RequireRateLimiting("lector");
app.MapPost("/api/lector/marcar", async (HttpContext context, RegistroHuellaService lector, IDataProtectionProvider proteccion, CancellationToken cancelacion) => {
    if(!LectorLocal(context)) return Results.Forbid();
    var modo=context.Request.Query["modo"].ToString();
    if(modo!="" && modo!="SALIDA" && modo!="RETORNO") return Bad("Acción de lector inválida.");
    context.Response.Headers.CacheControl="private, no-store";
    var plantillas=new List<PlantillaPersonal>();
    try {
        var cifradas=await Query("SELECT h.PersonalId id,h.PlantillaProtegida huella FROM dbo.CA_PersonalHuella h JOIN dbo.CA_Personal p ON p.PersonalId=h.PersonalId WHERE p.PersonalEstado='ACTIVO' AND h.Formato='ZKFinger10'");
        var protector=proteccion.CreateProtector("ControlAsistencia.Huella.ZKFinger.v1");
        foreach(var row in cifradas) plantillas.Add(new PlantillaPersonal(Convert.ToInt32(row["id"]),protector.Unprotect((byte[])row["huella"]!)));
        var id=await lector.IdentificarAsync(plantillas,cancelacion);
        var personal=await Query("SELECT p.PersonalCodigo codigo,CONCAT(p.PersonalNombres,' ',p.PersonalApellidos) nombres,a.AreaNombre area,CASE WHEN LEN(ISNULL(p.PersonalDNI,''))>4 THEN '****'+RIGHT(p.PersonalDNI,4) ELSE '****' END dni,p.PersonalEstado estado,f.Contenido fotoBytes,f.TipoContenido fotoTipo FROM dbo.CA_Personal p LEFT JOIN dbo.CA_Area a ON a.AreaId=p.AreaId LEFT JOIN dbo.CA_PersonalFoto f ON f.PersonalId=p.PersonalId WHERE p.PersonalId=@id",("@id",id));
        if(personal.Count==0) return Bad("El empleado identificado ya no está disponible.");
        var datos=personal[0];
        var foto=datos["fotoBytes"] as byte[];
        var tipoFoto=datos["fotoTipo"] as string;
        datos.Remove("fotoBytes"); datos.Remove("fotoTipo");
        datos["foto"]=foto is not null && tipoFoto is "image/jpeg" or "image/png" or "image/webp" ? $"data:{tipoFoto};base64,{Convert.ToBase64String(foto)}" : null;
        var now=AhoraLima();
        await using var cn=new SqlConnection(Connection()); await cn.OpenAsync(cancelacion);
        await using var cmd=new SqlCommand(modo=="" ? "dbo.CA_EvaluarMarcacion" : "dbo.CA_MarcarPermiso",cn){CommandType=CommandType.StoredProcedure};
        if(modo!="") cmd.Parameters.AddWithValue("@Accion",modo);
        cmd.Parameters.AddWithValue("@PersonalId",id); cmd.Parameters.Add("@FechaHora",SqlDbType.DateTime2).Value=now;
        string? tipo=null, aviso=null, tokenConfirmacion=null; long? jornadaId=null; var registrada=true;
        try {
            if(modo!="") tipo=Convert.ToString(await cmd.ExecuteScalarAsync(cancelacion)) ?? "";
            else {
                await using var rd=await cmd.ExecuteReaderAsync(cancelacion);
                if(!await rd.ReadAsync(cancelacion)) return Results.Problem("No se pudo evaluar la marcación.");
                tipo=rd.GetString(0); registrada=rd.GetBoolean(1); jornadaId=rd.GetInt64(2);
                if(!registrada) {
                    var solicitud=new ConfirmacionMarca(id,rd.GetInt64(2),rd.GetInt32(3),now,tipo);
                    tokenConfirmacion=proteccion.CreateProtector("ControlAsistencia.ConfirmacionMarca.v1").ToTimeLimitedDataProtector().Protect(System.Text.Json.JsonSerializer.Serialize(solicitud),TimeSpan.FromSeconds(30));
                    aviso=$"¿Confirmas {tipo.ToLowerInvariant()}?";
                }
            }
        } catch(SqlException ex) when(ex.Number==50000) { registrada=false; aviso=ex.Message; }
        var jornadas=await Query(ConsultaJornada+" WHERE a.PersonalId=@id AND ((@jornada IS NOT NULL AND a.Id=@jornada) OR (@jornada IS NULL AND (a.Fecha=@fecha OR (a.Fecha=DATEADD(day,-1,@fecha) AND a.SalidaProgramada<a.EntradaProgramada AND a.NroMarcacion<a.MarcacionesProgramadas)))) ORDER BY a.Fecha DESC",("@id",id),("@fecha",now.Date),("@jornada",jornadaId));
        if(jornadas.Count==0 && registrada && modo=="") return Results.Problem("No se pudo consultar la jornada del empleado.");
        var permisos=await Query(ConsultaPermisosLector+" AND x.PersonalId=@id ORDER BY x.Salida DESC,x.Id DESC",("@fecha",now.Date),("@id",id));
        return Results.Ok(new { registrada,tipo,mensaje=aviso,tokenConfirmacion,fechaHora=now.ToString("yyyy-MM-ddTHH:mm:ss"),personal=datos,jornada=jornadas.FirstOrDefault(),permisos });
    } catch(HuellaException ex) { return Bad(ex.Message); }
      catch(CryptographicException) { return Results.Problem("No se pudieron abrir las huellas protegidas. Revise las claves del sistema."); }
      catch(OperationCanceledException) when(cancelacion.IsCancellationRequested) { return Results.StatusCode(499); }
    finally { foreach(var plantilla in plantillas) CryptographicOperations.ZeroMemory(plantilla.Contenido); }
}).RequireRateLimiting("lector");
app.MapPost("/api/lector/confirmar", async (SolicitudConfirmacion solicitud,HttpContext context,IDataProtectionProvider proteccion,CancellationToken cancelacion) => {
    if(!LectorLocal(context)) return Results.Forbid();
    context.Response.Headers.CacheControl="private, no-store";
    if(string.IsNullOrWhiteSpace(solicitud.Token) || solicitud.Token.Length>4096) return Bad("La confirmación no es válida.");
    ConfirmacionMarca? marca;
    try { marca=System.Text.Json.JsonSerializer.Deserialize<ConfirmacionMarca>(proteccion.CreateProtector("ControlAsistencia.ConfirmacionMarca.v1").ToTimeLimitedDataProtector().Unprotect(solicitud.Token)); }
    catch(CryptographicException) { return Bad("La confirmación venció. Vuelva a marcar su huella."); }
    catch(System.Text.Json.JsonException) { return Bad("La confirmación no es válida."); }
    if(marca is null) return Bad("La confirmación no es válida.");
    await using var cn=new SqlConnection(Connection()); await cn.OpenAsync(cancelacion);
    await using var cmd=new SqlCommand("dbo.CA_EvaluarMarcacion",cn){CommandType=CommandType.StoredProcedure};
    cmd.Parameters.AddWithValue("@PersonalId",marca.PersonalId); cmd.Parameters.Add("@FechaHora",SqlDbType.DateTime2).Value=marca.FechaHora;
    cmd.Parameters.AddWithValue("@Confirmar",true); cmd.Parameters.AddWithValue("@JornadaEsperada",marca.JornadaId); cmd.Parameters.AddWithValue("@NumeroEsperado",marca.Numero);
    try {
        await using var rd=await cmd.ExecuteReaderAsync(cancelacion);
        if(!await rd.ReadAsync(cancelacion)) return Results.Problem("No se pudo confirmar la marcación.");
        var tipo=rd.GetString(0);
        await rd.DisposeAsync();
        var jornadas=await Query(ConsultaJornada+" WHERE a.Id=@id AND a.PersonalId=@personal",("@id",marca.JornadaId),("@personal",marca.PersonalId));
        return Results.Ok(new { registrada=true,tipo,fechaHora=marca.FechaHora.ToString("yyyy-MM-ddTHH:mm:ss"),jornada=jornadas.FirstOrDefault() });
    } catch(SqlException ex) when(ex.Number==50000) { return Bad(ex.Message); }
}).RequireRateLimiting("lector");
var api=app.MapGroup("/api").RequireAuthorization();
api.MapGet("/seguridad/areas/{areaId:int}/permisos", async (int areaId, ClaimsPrincipal u) => {
    if(!Acceso(u,"seguridad")) return Results.Forbid();
    if((await Query("SELECT AreaId FROM dbo.CA_Area WHERE AreaId=@area",("@area",areaId))).Count==0) return Results.NotFound();
    return Results.Ok(await Query(@"SELECT i.Codigo codigo,i.Nombre nombre,i.PermiteCrear permiteCrear,i.PermiteEditar permiteEditar,i.PermiteEliminar permiteEliminar,
        ISNULL(a.Permitido,CONVERT(bit,0)) permitido,ISNULL(a.Crear,CONVERT(bit,0)) crear,ISNULL(a.Editar,CONVERT(bit,0)) editar,ISNULL(a.Eliminar,CONVERT(bit,0)) eliminar
        FROM dbo.CA_Indicador i LEFT JOIN dbo.CA_AreaIndicador a ON a.IndicadorCodigo=i.Codigo AND a.AreaId=@area ORDER BY i.Orden,i.Codigo",("@area",areaId)));
});
api.MapPut("/seguridad/areas/{areaId:int}/permisos", async (int areaId,MatrizArea matriz,ClaimsPrincipal u) => {
    if(!Acceso(u,"seguridad","editar")) return Results.Forbid();
    if(matriz.Permisos is null || matriz.Permisos.Any(p=>p is null || string.IsNullOrWhiteSpace(p.Codigo)) || matriz.Permisos.Select(p=>p!.Codigo).Distinct(StringComparer.Ordinal).Count()!=matriz.Permisos.Count) return Bad("Envíe todos los permisos sin duplicados.");
    await using var cn=new SqlConnection(Connection()); await cn.OpenAsync();
    await using var tx=(SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.Serializable);
    await using(var existe=new SqlCommand("SELECT AreaId FROM dbo.CA_Area WITH (UPDLOCK,HOLDLOCK) WHERE AreaId=@area",cn,tx)) { existe.Parameters.AddWithValue("@area",areaId); if(await existe.ExecuteScalarAsync() is null) return Results.NotFound(); }
    var indicadores=new Dictionary<string,(bool crear,bool editar,bool eliminar)>(StringComparer.Ordinal);
    await using(var cmd=new SqlCommand("SELECT Codigo,PermiteCrear,PermiteEditar,PermiteEliminar FROM dbo.CA_Indicador WITH (HOLDLOCK)",cn,tx))
    await using(var rd=await cmd.ExecuteReaderAsync()) while(await rd.ReadAsync()) indicadores.Add(rd.GetString(0),(rd.GetBoolean(1),rd.GetBoolean(2),rd.GetBoolean(3)));
    if(matriz.Permisos.Count!=indicadores.Count) return Bad("La matriz está desactualizada. Vuelva a cargarla.");
    foreach(var permiso in matriz.Permisos) {
        if(!indicadores.TryGetValue(permiso!.Codigo!,out var reglas) || (!permiso.Permitido && (permiso.Crear || permiso.Editar || permiso.Eliminar)) || (permiso.Crear&&!reglas.crear) || (permiso.Editar&&!reglas.editar) || (permiso.Eliminar&&!reglas.eliminar)) return Bad("La matriz contiene permisos inválidos.");
    }
    await using(var borrar=new SqlCommand("DELETE dbo.CA_AreaIndicador WHERE AreaId=@area",cn,tx)) { borrar.Parameters.AddWithValue("@area",areaId); await borrar.ExecuteNonQueryAsync(); }
    foreach(var permiso in matriz.Permisos.Where(p=>p!.Permitido)) {
        await using var insertar=new SqlCommand("INSERT dbo.CA_AreaIndicador(AreaId,IndicadorCodigo,Permitido,Crear,Editar,Eliminar) VALUES(@area,@codigo,1,@crear,@editar,@eliminar)",cn,tx);
        insertar.Parameters.AddWithValue("@area",areaId); insertar.Parameters.AddWithValue("@codigo",permiso!.Codigo!); insertar.Parameters.AddWithValue("@crear",permiso.Crear); insertar.Parameters.AddWithValue("@editar",permiso.Editar); insertar.Parameters.AddWithValue("@eliminar",permiso.Eliminar); await insertar.ExecuteNonQueryAsync();
    }
    await using(var control=new SqlCommand(@"SELECT TOP 1 1 FROM dbo.CA_PermisoEfectivo a
        JOIN dbo.CA_Usuario u ON u.UsuarioId=a.UsuarioId AND u.Estado='ACTIVO'
        WHERE a.Codigo='seguridad' AND a.Permitido=1 AND a.Editar=1",cn,tx))
        if(await control.ExecuteScalarAsync() is null) return Bad("Debe quedar al menos un usuario activo con permiso para administrar la matriz.");
    await tx.CommitAsync(); return Results.Ok();
});
api.MapGet("/seguridad/usuarios", async (ClaimsPrincipal u) => {
    if(!Acceso(u,"seguridad")) return Results.Forbid();
    return Results.Ok(await Query("SELECT u.UsuarioId id,u.UsuarioAlias usuario,CONCAT(p.PersonalNombres,' ',p.PersonalApellidos) personal,a.AreaNombre area FROM dbo.CA_Usuario u JOIN dbo.CA_Personal p ON p.PersonalId=u.PersonalId LEFT JOIN dbo.CA_Area a ON a.AreaId=p.AreaId WHERE u.Estado='ACTIVO' ORDER BY u.UsuarioAlias"));
});
api.MapGet("/seguridad/usuarios/{id:int}/permisos", async (int id,ClaimsPrincipal u) => {
    if(!Acceso(u,"seguridad")) return Results.Forbid();
    if((await Query("SELECT UsuarioId FROM dbo.CA_Usuario WHERE UsuarioId=@id",("@id",id))).Count==0) return Results.NotFound();
    return Results.Ok(await Query(@"SELECT i.Codigo codigo,i.Nombre nombre,i.PermiteCrear permiteCrear,i.PermiteEditar permiteEditar,i.PermiteEliminar permiteEliminar,
        x.Permitido permitido,x.Crear crear,x.Editar editar,x.Eliminar eliminar,
        e.Permitido efectivoPermitido,e.Crear efectivoCrear,e.Editar efectivoEditar,e.Eliminar efectivoEliminar
        FROM dbo.CA_Indicador i LEFT JOIN dbo.CA_UsuarioIndicador x ON x.IndicadorCodigo=i.Codigo AND x.UsuarioId=@id
        LEFT JOIN dbo.CA_PermisoEfectivo e ON e.Codigo=i.Codigo AND e.UsuarioId=@id ORDER BY i.Orden,i.Codigo",("@id",id)));
});
api.MapPut("/seguridad/usuarios/{id:int}/permisos", async (int id,MatrizUsuario matriz,ClaimsPrincipal u) => {
    if(!Acceso(u,"seguridad","editar")) return Results.Forbid();
    if(matriz.Permisos is null || matriz.Permisos.Any(p=>p is null || string.IsNullOrWhiteSpace(p.Codigo)) || matriz.Permisos.Select(p=>p!.Codigo).Distinct(StringComparer.Ordinal).Count()!=matriz.Permisos.Count) return Bad("Envíe todos los permisos sin duplicados.");
    await using var cn=new SqlConnection(Connection()); await cn.OpenAsync();
    await using var tx=(SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.Serializable);
    await using(var existe=new SqlCommand("SELECT UsuarioId FROM dbo.CA_Usuario WITH (UPDLOCK,HOLDLOCK) WHERE UsuarioId=@id",cn,tx)) { existe.Parameters.AddWithValue("@id",id); if(await existe.ExecuteScalarAsync() is null) return Results.NotFound(); }
    var indicadores=new Dictionary<string,(bool crear,bool editar,bool eliminar)>(StringComparer.Ordinal);
    await using(var cmd=new SqlCommand("SELECT Codigo,PermiteCrear,PermiteEditar,PermiteEliminar FROM dbo.CA_Indicador WITH (HOLDLOCK)",cn,tx))
    await using(var rd=await cmd.ExecuteReaderAsync()) while(await rd.ReadAsync()) indicadores.Add(rd.GetString(0),(rd.GetBoolean(1),rd.GetBoolean(2),rd.GetBoolean(3)));
    if(matriz.Permisos.Count!=indicadores.Count) return Bad("La matriz está desactualizada. Vuelva a cargarla.");
    foreach(var p in matriz.Permisos) if(!indicadores.TryGetValue(p!.Codigo!,out var regla) || (p.Crear==true&&!regla.crear) || (p.Editar==true&&!regla.editar) || (p.Eliminar==true&&!regla.eliminar)) return Bad("La matriz contiene permisos inválidos.");
    await using(var borrar=new SqlCommand("DELETE dbo.CA_UsuarioIndicador WHERE UsuarioId=@id",cn,tx)) { borrar.Parameters.AddWithValue("@id",id); await borrar.ExecuteNonQueryAsync(); }
    foreach(var p in matriz.Permisos.Where(p=>p!.Permitido.HasValue || p.Crear.HasValue || p.Editar.HasValue || p.Eliminar.HasValue)) {
        await using var cmd=new SqlCommand("INSERT dbo.CA_UsuarioIndicador(UsuarioId,IndicadorCodigo,Permitido,Crear,Editar,Eliminar) VALUES(@id,@codigo,@permitido,@crear,@editar,@eliminar)",cn,tx);
        cmd.Parameters.AddWithValue("@id",id); cmd.Parameters.AddWithValue("@codigo",p!.Codigo!); cmd.Parameters.AddWithValue("@permitido",(object?)p.Permitido ?? DBNull.Value); cmd.Parameters.AddWithValue("@crear",(object?)p.Crear ?? DBNull.Value); cmd.Parameters.AddWithValue("@editar",(object?)p.Editar ?? DBNull.Value); cmd.Parameters.AddWithValue("@eliminar",(object?)p.Eliminar ?? DBNull.Value); await cmd.ExecuteNonQueryAsync();
    }
    await using(var control=new SqlCommand("SELECT TOP 1 1 FROM dbo.CA_PermisoEfectivo e JOIN dbo.CA_Usuario u ON u.UsuarioId=e.UsuarioId AND u.Estado='ACTIVO' WHERE e.Codigo='seguridad' AND e.Permitido=1 AND e.Editar=1",cn,tx))
        if(await control.ExecuteScalarAsync() is null) return Bad("Debe quedar al menos un usuario activo con permiso para administrar la matriz.");
    await tx.CommitAsync(); return Results.Ok();
});
api.MapGet("/atenciones", async (ClaimsPrincipal u) => {
    if(!Acceso(u,"atenciones") || (!Acceso(u,"atenciones","editar") && !int.TryParse(u.FindFirstValue("personalId"),out _))) return Results.Forbid();
    var personal=Acceso(u,"atenciones","editar") ? (int?)null : int.Parse(u.FindFirstValue("personalId")!);
    return Results.Ok(await Query(@"SELECT a.Id id,a.PersonalId personalId,CONCAT(p.PersonalNombres,' ',p.PersonalApellidos) profesional,a.PacienteDocumento pacienteDocumento,a.PacienteNombre pacienteNombre,CONVERT(varchar(19),a.Inicio,126) inicio,CONVERT(varchar(19),a.Fin,126) fin,CASE WHEN a.Fin IS NULL THEN NULL ELSE DATEDIFF_BIG(second,a.Inicio,a.Fin) END duracionSegundos,a.Detalle detalle,a.MetodoInicio metodoInicio,a.MetodoFin metodoFin FROM dbo.CA_Atencion a JOIN dbo.CA_Personal p ON p.PersonalId=a.PersonalId WHERE (@personal IS NULL OR a.PersonalId=@personal) ORDER BY a.Id DESC",("@personal",personal)));
});
api.MapPost("/atenciones/prueba", async (AccionAtencion x,ClaimsPrincipal u) => {
    if(!Acceso(u,"atenciones","editar") || !Acceso(u,"seguridad","editar") || !Acceso(u,"empleados") || !builder.Configuration.GetValue<bool>("Atenciones:CodigoPruebaHabilitado")) return Results.Forbid();
    if(!int.TryParse(x.Codigo,out var personalId) || personalId<=0) return Bad("Indique el código del empleado.");
    return await RegistrarAtencion(personalId,x,"PRUEBA");
}).RequireRateLimiting("lector");
api.MapGet("/atenciones/{id:long}/historial", async (long id,ClaimsPrincipal u) => {
    if(!Acceso(u,"atenciones","editar")) return Results.Forbid();
    return Results.Ok(await Query(@"SELECT h.Id id,u.UsuarioAlias usuario,CONVERT(varchar(19),h.FechaHora,126) fechaHora,h.Motivo motivo,CONVERT(varchar(19),h.InicioAnterior,126) inicioAnterior,CONVERT(varchar(19),h.FinAnterior,126) finAnterior,CONVERT(varchar(19),h.InicioNuevo,126) inicioNuevo,CONVERT(varchar(19),h.FinNuevo,126) finNuevo FROM dbo.CA_AtencionAuditoria h JOIN dbo.CA_Usuario u ON u.UsuarioId=h.UsuarioId WHERE h.AtencionId=@id ORDER BY h.Id DESC",("@id",id)));
});
api.MapPut("/atenciones/{id:long}/corregir", async (long id,CorreccionAtencion x,ClaimsPrincipal u) => {
    if(!Acceso(u,"atenciones","editar")) return Results.Forbid();
    var cultura=System.Globalization.CultureInfo.InvariantCulture;
    var formatos=new[]{"yyyy-MM-ddTHH:mm","yyyy-MM-ddTHH:mm:ss"};
    if(!Valid(x.Motivo,500) || !DateTime.TryParseExact(x.Inicio,formatos,cultura,System.Globalization.DateTimeStyles.None,out var inicio) || !DateTime.TryParseExact(x.Fin,formatos,cultura,System.Globalization.DateTimeStyles.None,out var fin) || fin<inicio || fin>AhoraLima()) return Bad("Indique fechas válidas y un motivo para la corrección.");
    var usuario=int.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);
    var sql=@"SET XACT_ABORT ON; BEGIN TRANSACTION; DECLARE @anteriorInicio datetime2(0),@anteriorFin datetime2(0); SELECT @anteriorInicio=Inicio,@anteriorFin=Fin FROM dbo.CA_Atencion WITH (UPDLOCK,HOLDLOCK) WHERE Id=@id; IF @anteriorFin IS NULL BEGIN ROLLBACK; THROW 50000,'Solo se pueden corregir atenciones finalizadas.',1; END; INSERT dbo.CA_AtencionAuditoria(AtencionId,UsuarioId,FechaHora,Motivo,InicioAnterior,FinAnterior,InicioNuevo,FinNuevo) VALUES(@id,@usuario,@ahora,@motivo,@anteriorInicio,@anteriorFin,@inicio,@fin); UPDATE dbo.CA_Atencion SET Inicio=@inicio,Fin=@fin WHERE Id=@id; COMMIT;";
    await Execute(sql,("@id",id),("@usuario",usuario),("@ahora",AhoraLima()),("@motivo",x.Motivo!.Trim()),("@inicio",inicio),("@fin",fin)); return Results.Ok();
});
api.MapGet("/permisos", async (string? mes, ClaimsPrincipal u) => {
    if(!Acceso(u,"permisos","ver")) return Results.Forbid();
    if(!DateTime.TryParseExact(mes,"yyyy-MM",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var inicio)) return Bad("Seleccione un mes válido.");
    var fin=inicio.AddMonths(1);
    var resumen=await Query(@"SELECT p.PersonalId id,CONCAT(p.PersonalNombres,' ',p.PersonalApellidos) empleado,p.PersonalEstado estado,lim.LimiteMinutos limite,ISNULL(m.usado,0) usado FROM dbo.CA_Personal p OUTER APPLY (SELECT TOP 1 LimiteMinutos FROM dbo.CA_PermisoAsignacion WHERE PersonalId=p.PersonalId AND VigenteDesde<=@inicio ORDER BY VigenteDesde DESC) lim OUTER APPLY (SELECT SUM(DATEDIFF(second,CASE WHEN z.Salida<@inicio THEN @inicio ELSE z.Salida END,CASE WHEN z.Retorno>@fin THEN @fin ELSE z.Retorno END))/60 usado FROM dbo.CA_Permiso z WHERE z.PersonalId=p.PersonalId AND z.Estado='FINALIZADO' AND z.Salida<@fin AND z.Retorno>@inicio) m ORDER BY p.PersonalApellidos,p.PersonalNombres",("@inicio",inicio),("@fin",fin));
    var filas=await Query(@"SELECT x.Id id,x.PersonalId personalId,CONCAT(p.PersonalNombres,' ',p.PersonalApellidos) empleado,CONVERT(varchar(10),x.Fecha,23) fecha,x.Estado estado,CONVERT(varchar(19),x.Salida,126) salida,CONVERT(varchar(19),x.Retorno,126) retorno FROM dbo.CA_Permiso x JOIN dbo.CA_Personal p ON p.PersonalId=x.PersonalId WHERE x.Estado IN ('EN_CURSO','FINALIZADO') AND ((x.Fecha>=@inicio AND x.Fecha<@fin) OR (x.Salida<@fin AND x.Retorno>@inicio)) ORDER BY x.Fecha DESC,x.Id DESC",("@inicio",inicio),("@fin",fin));
    return Results.Ok(new { resumen, permisos=filas });
});
api.MapPut("/permisos/asignaciones/{id:int}", async (int id,AsignacionPermiso x,ClaimsPrincipal u) => {
    if(!Acceso(u,"permisos","editar"))return Results.Forbid();
    if(x.Minutos is null || x.Minutos<0 || x.Minutos>44640 || !DateTime.TryParseExact(x.Mes,"yyyy-MM",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var mes)) return Bad("Indique un mes y una cantidad válida de minutos.");
    var usuario=int.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);
    var sql=@"SET XACT_ABORT ON; SET TRANSACTION ISOLATION LEVEL SERIALIZABLE; BEGIN TRANSACTION; IF NOT EXISTS(SELECT 1 FROM dbo.CA_Personal WHERE PersonalId=@id) BEGIN ROLLBACK; THROW 50000,'El empleado no existe.',1; END; UPDATE dbo.CA_PermisoAsignacion WITH (UPDLOCK,HOLDLOCK) SET LimiteMinutos=@minutos,ActualizadoPor=@usuario,ActualizadoEn=@ahora WHERE PersonalId=@id AND VigenteDesde=@mes; IF @@ROWCOUNT=0 INSERT dbo.CA_PermisoAsignacion(PersonalId,VigenteDesde,LimiteMinutos,ActualizadoPor,ActualizadoEn) VALUES(@id,@mes,@minutos,@usuario,@ahora); COMMIT;";
    await Execute(sql,("@id",id),("@mes",mes),("@minutos",x.Minutos),("@usuario",usuario),("@ahora",AhoraLima())); return Results.Ok();
});
api.MapGet("/permisos/{id:int}/historial", async (int id,ClaimsPrincipal u) => { if(!Acceso(u,"permisos","ver"))return Results.Forbid(); return Results.Ok(await Query("SELECT a.Id id,u.UsuarioAlias usuario,CONVERT(varchar(19),a.FechaHora,126) fechaHora,a.Motivo motivo,CONVERT(varchar(19),a.SalidaAnterior,126) salidaAnterior,CONVERT(varchar(19),a.RetornoAnterior,126) retornoAnterior,CONVERT(varchar(19),a.SalidaNueva,126) salidaNueva,CONVERT(varchar(19),a.RetornoNuevo,126) retornoNuevo FROM dbo.CA_PermisoAuditoria a JOIN dbo.CA_Usuario u ON u.UsuarioId=a.UsuarioId WHERE a.PermisoId=@id ORDER BY a.Id DESC",("@id",id))); });
api.MapPut("/permisos/{id:int}/corregir", async (int id,CorreccionPermiso x,ClaimsPrincipal u) => {
    if(!Acceso(u,"permisos","editar"))return Results.Forbid();
    if(!Valid(x.Motivo,500) || !DateTime.TryParseExact(x.Salida,"yyyy-MM-ddTHH:mm",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var salida) || !DateTime.TryParseExact(x.Retorno,"yyyy-MM-ddTHH:mm",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var retorno) || retorno<salida || retorno>AhoraLima()) return Bad("Indique fechas válidas y el motivo de la corrección.");
    var usuario=int.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);
    var sql=@"SET XACT_ABORT ON; BEGIN TRANSACTION; DECLARE @salidaAnterior datetime2(0),@retornoAnterior datetime2(0),@estado varchar(15),@personal int,@lock int,@recurso nvarchar(255); SELECT @personal=PersonalId FROM dbo.CA_Permiso WHERE Id=@id; IF @personal IS NULL BEGIN ROLLBACK; THROW 50000,'Permiso no encontrado.',1; END; SET @recurso=N'CA_Asistencia_'+CONVERT(nvarchar(20),@personal); EXEC @lock=sp_getapplock @Resource=@recurso,@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=5000; IF @lock<0 BEGIN ROLLBACK; THROW 50000,'No se pudo bloquear la corrección.',1; END; SELECT @salidaAnterior=Salida,@retornoAnterior=Retorno,@estado=Estado FROM dbo.CA_Permiso WITH (UPDLOCK,HOLDLOCK) WHERE Id=@id; IF @estado IS NULL OR @estado NOT IN ('EN_CURSO','FINALIZADO') BEGIN ROLLBACK; THROW 50000,'Solo se puede corregir un permiso iniciado.',1; END; IF EXISTS(SELECT 1 FROM dbo.CA_Permiso WHERE PersonalId=@personal AND Id<>@id AND Salida<@retorno AND ISNULL(Retorno,CONVERT(datetime2(0),'9999-12-31'))>@salida) BEGIN ROLLBACK; THROW 50000,'La corrección se superpone con otro permiso.',1; END; IF EXISTS(SELECT 1 FROM dbo.CA_Permiso WHERE Id=@id AND Fecha<>CONVERT(date,@salida)) BEGIN ROLLBACK; THROW 50000,'La salida debe corresponder a la fecha de la marcación.',1; END; INSERT dbo.CA_PermisoAuditoria(PermisoId,UsuarioId,FechaHora,Accion,Motivo,SalidaAnterior,RetornoAnterior,SalidaNueva,RetornoNuevo) VALUES(@id,@usuario,@ahora,'CORRECCION',@motivo,@salidaAnterior,@retornoAnterior,@salida,@retorno); UPDATE dbo.CA_Permiso SET Salida=@salida,Retorno=@retorno,Estado='FINALIZADO' WHERE Id=@id; COMMIT;";
    await Execute(sql,("@id",id),("@usuario",usuario),("@ahora",AhoraLima()),("@motivo",x.Motivo!.Trim()),("@salida",salida),("@retorno",retorno)); return Results.Ok();
});
app.MapGet("/api/lector/publico/permisos-hoy", async (HttpContext contexto) => {
    contexto.Response.Headers.CacheControl="private, no-store";
    return Results.Ok(await Query(ConsultaPermisosLector+" ORDER BY x.Salida DESC,x.Id DESC",("@fecha",AhoraLima().Date)));
}).RequireRateLimiting("listado-publico");
app.MapGet("/api/lector/publico/jornadas-hoy", async (HttpContext contexto) => {
    contexto.Response.Headers.CacheControl="private, no-store";
    return Results.Ok(await Query(ConsultaJornada+FiltroJornadasHoy,("@fecha",AhoraLima().Date)));
}).RequireRateLimiting("listado-publico");
api.MapGet("/lector/permisos-hoy", async (ClaimsPrincipal u,HttpContext contexto) => {
    if(!Acceso(u,"lector")) return Results.Forbid();
    contexto.Response.Headers.CacheControl="private, no-store";
    return Results.Ok(await Query(ConsultaPermisosLector+" ORDER BY x.Salida DESC,x.Id DESC",("@fecha",AhoraLima().Date)));
});
api.MapGet("/lector/jornadas-hoy", async (ClaimsPrincipal u,HttpContext contexto) => {
    if(!Acceso(u,"lector")) return Results.Forbid();
    contexto.Response.Headers.CacheControl="private, no-store";
    var fecha=AhoraLima().Date;
    return Results.Ok(await Query(ConsultaJornada+FiltroJornadasHoy,("@fecha",fecha)));
});
async Task<IResult> CatalogoAreas() {
    var rows=await AreaDnx("LISTAR"); var areas=new List<object>();
    foreach(var row in rows) { var parts=row.Split('|',2); if(parts.Length!=2 || !int.TryParse(parts[0],out var id)) return Results.Problem("Respuesta inválida del procedimiento de áreas."); areas.Add(new {id,nombre=parts[1]}); }
    return Results.Ok(areas);
}
api.MapGet("/areas", async (ClaimsPrincipal u) => Acceso(u,"areas") ? await CatalogoAreas() : Results.Forbid());
api.MapGet("/catalogos/areas", async (string? uso,ClaimsPrincipal u) => {
    if(uso is not ("empleados" or "seguridad")) return Bad("Indique el uso del catálogo.");
    return Acceso(u,uso) ? await CatalogoAreas() : Results.Forbid();
});
api.MapGet("/catalogos/personal", async (string? uso,ClaimsPrincipal u) => {
    if(uso is not ("usuarios" or "reporte")) return Bad("Indique el uso del catálogo.");
    if(!Acceso(u,uso)) return Results.Forbid();
    var limitar=uso=="usuarios" && !Acceso(u,"seguridad","editar");
    var area=AreaSesion(u);
    return Results.Ok(await Query("SELECT PersonalId id,PersonalNombres nombres,PersonalApellidos apellidos FROM dbo.CA_Personal WHERE @limitar=0 OR AreaId=@area ORDER BY PersonalApellidos,PersonalNombres",("@limitar",limitar?1:0),("@area",area)));
});
api.MapPost("/areas", async (Area x, ClaimsPrincipal u) => { if(!Acceso(u,"areas","crear"))return Results.Forbid(); if(!Valid(x.Nombre,80)||x.Nombre!.Contains('|'))return Bad("Ingrese un nombre de área válido sin el carácter |."); return AreaResult(await AreaDnx($"CREAR|{x.Nombre.Trim()}")); });
api.MapPut("/areas/{id:int}", async (int id, Area x, ClaimsPrincipal u) => { if(!Acceso(u,"areas","editar"))return Results.Forbid(); if(!Valid(x.Nombre,80)||x.Nombre!.Contains('|'))return Bad("Ingrese un nombre de área válido sin el carácter |."); return AreaResult(await AreaDnx($"ACTUALIZAR|{id}|{x.Nombre.Trim()}")); });
api.MapDelete("/areas/{id:int}", async (int id, ClaimsPrincipal u) => { if(!Acceso(u,"areas","eliminar"))return Results.Forbid(); if((await Query("SELECT PersonalId FROM dbo.CA_Personal WHERE AreaId=@id",("@id",id))).Count>0)return Results.Conflict(new {mensaje="El área tiene empleados asignados."}); return AreaResult(await AreaDnx($"ELIMINAR|{id}")); });
api.MapGet("/empleados", async (ClaimsPrincipal u) => Acceso(u,"empleados","ver")?Results.Ok(await Query("SELECT p.PersonalId id,p.PersonalNombres nombres,p.PersonalApellidos apellidos,p.PersonalDNI dni,p.AreaId areaId,a.AreaNombre area,p.PersonalTelefono telefono,p.PersonalEmail email,CONVERT(varchar(10),p.PersonalNacimiento,23) nacimiento,p.PersonalDireccion direccion,p.PersonalIngreso ingreso,CONVERT(varchar(19),p.PersonalActualizacion,126) actualizacion,p.PersonalEstado estado,p.TurnoId turnoId,CAST(CASE WHEN f.PersonalId IS NULL THEN 0 ELSE 1 END AS bit) tieneFoto,CAST(CASE WHEN h.PersonalId IS NULL AND p.Huella IS NULL THEN 0 ELSE 1 END AS bit) tieneHuella FROM dbo.CA_Personal p LEFT JOIN dbo.CA_Area a ON a.AreaId=p.AreaId LEFT JOIN dbo.CA_PersonalFoto f ON f.PersonalId=p.PersonalId LEFT JOIN dbo.CA_PersonalHuella h ON h.PersonalId=p.PersonalId ORDER BY p.PersonalApellidos,p.PersonalNombres")):Results.Forbid());
api.MapGet("/empleados/consulta-dni/{dni}", async (string dni,bool? validarDuplicado,int? personalId,ClaimsPrincipal u,CancellationToken cancelacion) => {
    if(!Acceso(u,"empleados","ver")) return Results.Forbid();
    if(dni.Length!=8 || dni.Any(c=>c<'0'||c>'9')) return Bad("Ingrese un DNI de 8 dígitos.");
    if(validarDuplicado == true && (await Query("SELECT TOP 1 1 FROM dbo.CA_Personal WHERE PersonalDNI=@dni AND (@id IS NULL OR PersonalId<>@id)",("@dni",dni),("@id",personalId))).Count>0) return Results.Conflict(new { mensaje="El DNI ingresado ya existe. Por favor, verifica." });
    var token=builder.Configuration["ApisPeru:Token"];
    if(string.IsNullOrWhiteSpace(token)) return Bad("La consulta de DNI no está configurada. Contacte al administrador.");
    try {
        using var cliente=new HttpClient { Timeout=TimeSpan.FromSeconds(10) };
        using var respuesta=await cliente.GetAsync($"https://dniruc.apisperu.com/api/v1/dni/{dni}?token={Uri.EscapeDataString(token)}",cancelacion);
        if(!respuesta.IsSuccessStatusCode) return Bad("No se pudo consultar el DNI. Inténtelo nuevamente.");
        using var json=await System.Text.Json.JsonDocument.ParseAsync(await respuesta.Content.ReadAsStreamAsync(cancelacion), cancellationToken:cancelacion);
        var raiz=json.RootElement;
        if(raiz.ValueKind!=System.Text.Json.JsonValueKind.Object) return Bad("No se encontraron datos para ese DNI.");
        string Campo(string nombre) => raiz.TryGetProperty(nombre,out var valor) && valor.ValueKind==System.Text.Json.JsonValueKind.String ? valor.GetString()?.Trim() ?? "" : "";
        if(Campo("dni").Length>0 && Campo("dni")!=dni) return Bad("La consulta devolvió un DNI diferente.");
        var nombres=Campo("nombres"); var apellidos=string.Join(" ",new[]{Campo("apellidoPaterno"),Campo("apellidoMaterno")}.Where(v=>v.Length>0));
        if(nombres.Length==0 && apellidos.Length==0) return Bad("No se encontraron datos para ese DNI.");
        return Results.Ok(new { dni,nombres,apellidos });
    } catch(System.Text.Json.JsonException) { return Bad("El servicio de DNI devolvió una respuesta inválida."); }
      catch(HttpRequestException) { return Bad("No se pudo consultar el DNI. Inténtelo nuevamente."); }
      catch(TaskCanceledException) when(!cancelacion.IsCancellationRequested) { return Bad("La consulta de DNI tardó demasiado. Inténtelo nuevamente."); }
});
api.MapGet("/empleados/{id:int}/foto", async (int id, ClaimsPrincipal u, HttpContext context) => {
    if(!Acceso(u,"empleados","ver")) return Results.Forbid();
    await using var cn=new SqlConnection(Connection()); await cn.OpenAsync();
    await using var cmd=new SqlCommand("SELECT Contenido,TipoContenido FROM dbo.CA_PersonalFoto WHERE PersonalId=@id",cn); cmd.Parameters.AddWithValue("@id",id);
    await using var rd=await cmd.ExecuteReaderAsync(); if(!await rd.ReadAsync()) return Results.NotFound();
    context.Response.Headers.CacheControl="private, no-store"; context.Response.Headers.XContentTypeOptions="nosniff";
    return Results.File((byte[])rd.GetValue(0),rd.GetString(1));
});
api.MapPost("/empleados", async (Empleado x, ClaimsPrincipal u) => { if(!Acceso(u,"empleados","crear"))return Results.Forbid(); if(!x.Valid())return Bad("Revise los datos del empleado."); return await GuardarPersonalDnx(x,null,u); });
api.MapPut("/empleados/{id:int}", async (int id, Empleado x, ClaimsPrincipal u) => { if(!Acceso(u,"empleados","editar"))return Results.Forbid(); if(!x.Valid())return Bad("Revise los datos del empleado."); return await GuardarPersonalDnx(x,id,u); });
api.MapDelete("/empleados/{id:int}", async (int id, ClaimsPrincipal u) => {
    if(!Acceso(u,"empleados","eliminar") || !await PuedeModificarPersonal(u,id)) return Results.Forbid();
    await using var cn=new SqlConnection(Connection()); await cn.OpenAsync();
    await using var tx=(SqlTransaction)await cn.BeginTransactionAsync();
    await using var cmd=new SqlCommand("DELETE dbo.CA_PersonalFoto WHERE PersonalId=@id; DELETE dbo.CA_PersonalHuella WHERE PersonalId=@id; DELETE dbo.CA_Personal WHERE PersonalId=@id; SELECT @@ROWCOUNT;",cn,tx);
    cmd.Parameters.AddWithValue("@id",id);
    var eliminados=Convert.ToInt32(await cmd.ExecuteScalarAsync());
    await tx.CommitAsync();
    return eliminados>0?Results.Ok():Results.NotFound();
});
api.MapPost("/empleados/{id:int}/huella/capturar", async (int id, ClaimsPrincipal u, HttpContext context, RegistroHuellaService lector, IDataProtectionProvider proteccion, CancellationToken cancelacion) => {
    if(!Acceso(u,"empleados","editar") || !await PuedeModificarPersonal(u,id)) return Results.Forbid();
    context.Response.Headers.CacheControl="private, no-store";
    if((await Query("SELECT PersonalId FROM dbo.CA_Personal WHERE PersonalId=@id AND PersonalEstado='ACTIVO'",("@id",id))).Count==0) return Bad("El empleado no existe o está inactivo.");
    try {
        var captura=await lector.CapturarAsync(u.FindFirstValue(ClaimTypes.NameIdentifier)!,id,cancelacion);
        if(captura.Plantilla is null) return Results.Ok(new { lecturas=captura.Lecturas,registrada=false, imagen=captura.Imagen });
        try {
            var cifrada=proteccion.CreateProtector("ControlAsistencia.Huella.ZKFinger.v1").Protect(captura.Plantilla);
            await using var cn=new SqlConnection(Connection()); await cn.OpenAsync(cancelacion);
            await using var tx=(SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.Serializable,cancelacion);
            await using(var autorizacion=new SqlCommand(@"SELECT TOP 1 1 FROM dbo.CA_Personal destino WITH (UPDLOCK,HOLDLOCK)
                JOIN dbo.CA_Usuario actor WITH (HOLDLOCK) ON actor.UsuarioId=@usuario AND actor.Estado='ACTIVO' AND actor.PersonalId=@personalActor
                JOIN dbo.CA_Personal pa WITH (HOLDLOCK) ON pa.PersonalId=actor.PersonalId
                JOIN dbo.CA_PermisoEfectivo permiso ON permiso.UsuarioId=actor.UsuarioId AND permiso.Codigo='empleados' AND permiso.Permitido=1 AND permiso.Editar=1
                WHERE destino.PersonalId=@id AND destino.PersonalEstado='ACTIVO' AND (
                  (NOT EXISTS(SELECT 1 FROM dbo.CA_AreaIndicador s WHERE s.AreaId=destino.AreaId AND s.IndicadorCodigo='seguridad' AND s.Permitido=1 AND s.Editar=1) AND NOT EXISTS(SELECT 1 FROM dbo.CA_Usuario du JOIN dbo.CA_PermisoEfectivo s ON s.UsuarioId=du.UsuarioId WHERE du.PersonalId=destino.PersonalId AND s.Codigo='seguridad' AND s.Permitido=1 AND s.Editar=1))
                  OR EXISTS(SELECT 1 FROM dbo.CA_PermisoEfectivo s WHERE s.UsuarioId=actor.UsuarioId AND s.Codigo='seguridad' AND s.Permitido=1 AND s.Editar=1))",cn,tx)) {
                autorizacion.Parameters.AddWithValue("@id",id); autorizacion.Parameters.AddWithValue("@usuario",u.FindFirstValue(ClaimTypes.NameIdentifier)!); autorizacion.Parameters.AddWithValue("@personalActor",(object?)u.FindFirstValue("personalId") ?? DBNull.Value);
                if(await autorizacion.ExecuteScalarAsync(cancelacion) is null) return Results.Forbid();
            }
            await using var cmd=new SqlCommand("UPDATE dbo.CA_PersonalHuella WITH (UPDLOCK,SERIALIZABLE) SET PlantillaProtegida=@huella,Formato='ZKFinger10',FechaRegistro=SYSUTCDATETIME() WHERE PersonalId=@id; IF @@ROWCOUNT=0 INSERT dbo.CA_PersonalHuella(PersonalId,PlantillaProtegida,Formato,FechaRegistro) VALUES(@id,@huella,'ZKFinger10',SYSUTCDATETIME());",cn,tx);
            cmd.Parameters.AddWithValue("@id",id); cmd.Parameters.Add("@huella",SqlDbType.VarBinary,-1).Value=cifrada;
            await cmd.ExecuteNonQueryAsync(cancelacion); await tx.CommitAsync(cancelacion); return Results.Ok(new {lecturas=3,registrada=true,imagen=captura.Imagen});
        } finally { CryptographicOperations.ZeroMemory(captura.Plantilla); }
    } catch(HuellaException ex) { return Bad(ex.Message); }
      catch(OperationCanceledException) when(cancelacion.IsCancellationRequested) { return Results.StatusCode(499); }
});
api.MapGet("/empleados/{id:int}/horario", async (int id, ClaimsPrincipal u) => {
    if(!Acceso(u,"empleados","ver")) return Results.Forbid();
    var personal=await Query("SELECT PersonalId id,TurnoId turnoId FROM dbo.CA_Personal WHERE PersonalId=@id",("@id",id));
    if(personal.Count==0) return Results.NotFound();
    var dias=await Query("SELECT DiaSemana diaSemana,TurnoId turnoId FROM dbo.CA_HorarioSemanal WHERE PersonalId=@id ORDER BY DiaSemana",("@id",id));
    return Results.Ok(new { configurado=dias.Count>0, turnoAnterior=personal[0]["turnoId"], dias });
});
api.MapPut("/empleados/{id:int}/horario", async (int id, HorarioSemanal x, ClaimsPrincipal u) => {
    if(!Acceso(u,"empleados","editar")) return Results.Forbid();
    if(x.Dias is null || x.Dias.Count!=7 || x.Dias.Any(d=>d is null || d.DiaSemana<1 || d.DiaSemana>7 || d.TurnoId is <=0) || x.Dias.Select(d=>d.DiaSemana).Distinct().Count()!=7)
        return Bad("Envíe los siete días de la semana, sin duplicados.");
    await using var cn=new SqlConnection(Connection()); await cn.OpenAsync();
    await using var tx=(SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.Serializable);
    await using(var check=new SqlCommand("SELECT PersonalId FROM dbo.CA_Personal WITH (UPDLOCK,HOLDLOCK) WHERE PersonalId=@id",cn,tx)) {
        check.Parameters.AddWithValue("@id",id); if(await check.ExecuteScalarAsync() is null) return Results.NotFound();
    }
    foreach(var turnoId in x.Dias.Where(d=>d.TurnoId.HasValue).Select(d=>d.TurnoId!.Value).Distinct()) {
        await using var check=new SqlCommand("SELECT TurnoId FROM dbo.CA_Turno WITH (UPDLOCK,HOLDLOCK) WHERE TurnoId=@id AND Estado='ACTIVO'",cn,tx);
        check.Parameters.AddWithValue("@id",turnoId); if(await check.ExecuteScalarAsync() is null) return Bad("Seleccione únicamente turnos activos existentes.");
    }
    await using(var delete=new SqlCommand("DELETE dbo.CA_HorarioSemanal WHERE PersonalId=@id",cn,tx)) { delete.Parameters.AddWithValue("@id",id); await delete.ExecuteNonQueryAsync(); }
    foreach(var dia in x.Dias) {
        await using var insert=new SqlCommand("INSERT dbo.CA_HorarioSemanal(PersonalId,DiaSemana,TurnoId) VALUES(@id,@dia,@turno)",cn,tx);
        insert.Parameters.AddWithValue("@id",id); insert.Parameters.AddWithValue("@dia",dia.DiaSemana); insert.Parameters.AddWithValue("@turno",(object?)dia.TurnoId ?? DBNull.Value);
        await insert.ExecuteNonQueryAsync();
    }
    await tx.CommitAsync(); return Results.Ok();
});
const string ConsultaTurnos="SELECT TurnoId id,Nombre nombre,CONVERT(varchar(5),HoraEntrada,108) entrada,CONVERT(varchar(5),HoraSalida,108) salida,CONVERT(varchar(5),SalidaRefrigerio,108) salidaRefrigerio,CONVERT(varchar(5),RetornoRefrigerio,108) retornoRefrigerio,ToleranciaAntes toleranciaAntes,ToleranciaDespues toleranciaDespues,MinutosEntre minutosEntre,Marcaciones marcaciones,Estado estado FROM dbo.CA_Turno ORDER BY Nombre";
api.MapGet("/turnos", async (ClaimsPrincipal u) => Acceso(u,"turnos")?Results.Ok(await Query(ConsultaTurnos)):Results.Forbid());
api.MapGet("/catalogos/turnos", async (ClaimsPrincipal u) => Acceso(u,"empleados")?Results.Ok(await Query(ConsultaTurnos)):Results.Forbid());
api.MapPost("/turnos", async (Turno x, ClaimsPrincipal u) => { if(!Acceso(u,"turnos","crear"))return Results.Forbid(); if(!x.Valid())return Bad("Revise los datos del turno."); await Execute("INSERT dbo.CA_Turno(Nombre,HoraEntrada,HoraSalida,Estado,Marcaciones,SalidaRefrigerio,RetornoRefrigerio,ToleranciaAntes,ToleranciaDespues,MinutosEntre) VALUES(@n,@e,@s,@estado,@marcaciones,@sr,@rr,@antes,@despues,@entre)",x.Args()); return Results.Ok(); });
api.MapPut("/turnos/{id:int}", async (int id, Turno x, ClaimsPrincipal u) => { if(!Acceso(u,"turnos","editar"))return Results.Forbid(); if(!x.Valid())return Bad("Revise los datos del turno."); return await Execute("UPDATE dbo.CA_Turno SET Nombre=@n,HoraEntrada=@e,HoraSalida=@s,Estado=@estado,Marcaciones=@marcaciones,SalidaRefrigerio=@sr,RetornoRefrigerio=@rr,ToleranciaAntes=@antes,ToleranciaDespues=@despues,MinutosEntre=@entre WHERE TurnoId=@id",x.Args().Append(("@id",(object?)id)).ToArray())>0?Results.Ok():Results.NotFound(); });
api.MapDelete("/turnos/{id:int}", async (int id, ClaimsPrincipal u) => { if(!Acceso(u,"turnos","eliminar"))return Results.Forbid(); return await Execute("DELETE dbo.CA_Turno WHERE TurnoId=@id",("@id",id))>0?Results.Ok():Results.NotFound(); });
api.MapGet("/feriados", async (ClaimsPrincipal u) => { if(!Acceso(u,"feriados","ver"))return Results.Forbid(); var rows=await FeriadoDnx("LISTAR"); var result=new List<object>(); foreach(var row in rows){var parts=row.Split('|',3); if(parts.Length!=3||!int.TryParse(parts[0],out var id))return Results.Problem("Respuesta inválida del procedimiento de feriados."); result.Add(new{id,fecha=parts[1],nombre=parts[2]});} return Results.Ok(result); });
api.MapPost("/feriados", async (Feriado x, ClaimsPrincipal u) => { if(!Acceso(u,"feriados","crear"))return Results.Forbid(); if(!x.Valid())return Bad("Revise el nombre y fecha del feriado."); return AreaResult(await FeriadoDnx($"CREAR|{x.Fecha}|{x.Nombre!.Trim()}")); });
api.MapPut("/feriados/{id:int}", async (int id, Feriado x, ClaimsPrincipal u) => { if(!Acceso(u,"feriados","editar"))return Results.Forbid(); if(!x.Valid())return Bad("Revise el nombre y fecha del feriado."); return AreaResult(await FeriadoDnx($"ACTUALIZAR|{id}|{x.Fecha}|{x.Nombre!.Trim()}")); });
api.MapDelete("/feriados/{id:int}", async (int id, ClaimsPrincipal u) => { if(!Acceso(u,"feriados","eliminar"))return Results.Forbid(); return AreaResult(await FeriadoDnx($"ELIMINAR|{id}")); });
api.MapGet("/usuarios", async (ClaimsPrincipal u) => Acceso(u,"usuarios","ver")?Results.Ok(await Query("SELECT u.UsuarioId id,u.UsuarioAlias usuario,u.Rol rol,u.Estado estado,u.PersonalId personalId,CONCAT(p.PersonalNombres,' ',p.PersonalApellidos) nombre,a.AreaNombre area FROM dbo.CA_Usuario u LEFT JOIN dbo.CA_Personal p ON p.PersonalId=u.PersonalId LEFT JOIN dbo.CA_Area a ON a.AreaId=p.AreaId WHERE @admin=1 OR p.AreaId=@area ORDER BY u.UsuarioAlias",("@admin",Acceso(u,"seguridad","editar")?1:0),("@area",AreaSesion(u)))):Results.Forbid());
api.MapPost("/usuarios", async (Usuario x, ClaimsPrincipal u) => { if(!Acceso(u,"usuarios","crear"))return Results.Forbid(); if(!x.Valid(true))return Bad("Revise el usuario, personal, rol, estado y contraseña de al menos 6 caracteres."); var guardado=await GuardarUsuarioDnx(x,null,u); return guardado==-2?Bad("El personal debe tener un área asignada."):guardado<0?Results.Forbid():Results.Ok(); });
api.MapPut("/usuarios/{id:int}", async (int id, Usuario x, ClaimsPrincipal u) => { if(!Acceso(u,"usuarios","editar"))return Results.Forbid(); if(!x.Valid(false))return Bad("Revise los datos del usuario."); if(u.FindFirstValue(ClaimTypes.NameIdentifier)==id.ToString() && (x.Rol!=u.FindFirstValue(ClaimTypes.Role)||x.Estado!="ACTIVO"||x.PersonalId?.ToString()!=u.FindFirstValue("personalId")))return Bad("No puede desactivar su propia cuenta ni cambiar su rol o personal."); var guardado=await GuardarUsuarioDnx(x,id,u); return guardado==-2?Bad("El personal debe tener un área asignada."):guardado<0?Results.Forbid():guardado>0?Results.Ok():Results.NotFound(); });
api.MapDelete("/usuarios/{id:int}", async (int id, ClaimsPrincipal u) => { if(!Acceso(u,"usuarios","eliminar"))return Results.Forbid(); var eliminados=await Execute("DELETE dbo.CA_Usuario WHERE UsuarioId=@id",("@id",id)); return eliminados>0?Results.Ok():Results.NotFound(); });
api.MapGet("/reporte", async (string? desde,string? hasta,ClaimsPrincipal u) => { if(!Acceso(u,"reporte","ver"))return Results.Forbid(); if(!DateTime.TryParseExact(desde,"yyyy-MM-dd",null,System.Globalization.DateTimeStyles.None,out var start)||!DateTime.TryParseExact(hasta,"yyyy-MM-dd",null,System.Globalization.DateTimeStyles.None,out var end)||start>end||end.Subtract(start).TotalDays>366)return Bad("Seleccione un rango válido de hasta 367 días."); return Results.Ok(await Query("SELECT a.Id id,a.PersonalId personalId,CONVERT(varchar(10),a.Fecha,23) fecha,CONCAT(p.PersonalNombres,' ',p.PersonalApellidos) empleado,a.TurnoNombreProgramado turno,CONVERT(varchar(5),a.EntradaProgramada,108) entradaProgramada,CONVERT(varchar(5),a.SalidaProgramada,108) salidaProgramada,CONVERT(varchar(8),a.HoraIngreso,108) entrada,CONVERT(varchar(8),a.SalidaRefrigerio,108) salidaRefrigerio,CONVERT(varchar(8),a.IngresoRefrigerio,108) retornoRefrigerio,CONVERT(varchar(8),a.HoraSalida,108) salida,a.NroTardanza tardanzas,CASE WHEN a.Estado='T' THEN 'TARDANZA' ELSE 'ASISTIÓ' END estado,CASE WHEN a.HoraIngreso IS NOT NULL AND a.HoraSalida IS NOT NULL AND (a.MarcacionesProgramadas=2 OR (a.SalidaRefrigerio IS NOT NULL AND a.IngresoRefrigerio IS NOT NULL)) THEN 'COMPLETA' WHEN a.EntradaProgramada IS NULL OR a.SalidaProgramada IS NULL THEN 'SIN HORARIO' WHEN @ahora<=DATEADD(second,DATEDIFF(second,CONVERT(time,'00:00'),a.SalidaProgramada),DATEADD(day,CASE WHEN a.SalidaProgramada<a.EntradaProgramada THEN 1 ELSE 0 END,CONVERT(datetime2(0),a.Fecha))) THEN 'EN CURSO' ELSE 'INCOMPLETA' END estadoMarcacion,a.MarcacionesProgramadas marcacionesProgramadas FROM dbo.CA_Asistencia a JOIN dbo.CA_Personal p ON p.PersonalId=a.PersonalId WHERE a.Fecha>=@desde AND a.Fecha<=@hasta ORDER BY a.Fecha DESC,a.Id DESC",("@desde",start),("@hasta",end),("@ahora",AhoraLima()))); });
api.MapGet("/mi-asistencia", async (ClaimsPrincipal u) => { if(!Acceso(u,"lector"))return Results.Forbid(); if(!int.TryParse(u.FindFirstValue("personalId"),out var id))return Bad("Su usuario no tiene un empleado asignado."); return Results.Ok(await Query("SELECT TOP 20 CONCAT(a.Id,'-',v.orden) id,CONVERT(varchar(19),v.fechaHora,120) fechaHora,v.tipo FROM dbo.CA_Asistencia a CROSS APPLY (VALUES (1,a.HoraIngreso,'ENTRADA'),(2,a.SalidaRefrigerio,'SALIDA REFRIGERIO'),(3,a.IngresoRefrigerio,'RETORNO REFRIGERIO'),(4,a.HoraSalida,'SALIDA')) v(orden,fechaHora,tipo) WHERE a.PersonalId=@id AND v.fechaHora IS NOT NULL ORDER BY v.fechaHora DESC,a.Id DESC,v.orden DESC",("@id",id))); });
api.MapPost("/mi-asistencia", (ClaimsPrincipal u) => Acceso(u,"lector")?Bad("Use el lector biométrico para registrar y confirmar su marcación."):Results.Forbid());
app.Run();
record Login(string? Usuario,string? Clave); record Bootstrap(string? Key,string? Usuario,string? Clave,int? PersonalId); record Area(string? Nombre);
record Empleado(string? Nombres,string? Apellidos,string? Dni,int? AreaId,string? Telefono,string? Email,string? Estado,int? TurnoId,string? FotoBase64=null,bool EliminarFoto=false,string? Nacimiento=null,string? Direccion=null) {
 public bool Valid()=>AreaId is > 0&&!string.IsNullOrWhiteSpace(Nombres)&&Nombres.Trim().Length<=140&&!string.IsNullOrWhiteSpace(Apellidos)&&Apellidos.Trim().Length<=140&&!string.IsNullOrWhiteSpace(Dni)&&Dni.Trim().Length<=20&&(Telefono?.Length??0)<=40&&(Email?.Length??0)<=100&&(Direccion?.Length??0)<=140&&(string.IsNullOrEmpty(Nacimiento)||DateTime.TryParseExact(Nacimiento,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out _))&&(Estado=="ACTIVO"||Estado=="INACTIVO");
}
record Turno(string? Nombre,string? Entrada,string? Salida,string? Estado,int? Marcaciones,string? SalidaRefrigerio,string? RetornoRefrigerio,int? ToleranciaAntes,int? ToleranciaDespues,int? MinutosEntre) {
 public bool Valid() {
  if((Marcaciones!=2 && Marcaciones!=4) || string.IsNullOrWhiteSpace(Nombre) || Nombre.Length>100 || (Estado!="ACTIVO" && Estado!="INACTIVO") || !TimeSpan.TryParseExact(Entrada,"hh\\:mm",null,out var entrada) || !TimeSpan.TryParseExact(Salida,"hh\\:mm",null,out var salida) || entrada==salida || ToleranciaAntes is null or <0 or >720 || ToleranciaDespues is null or <0 or >720 || MinutosEntre is null or <1 or >1440) return false;
  if(Marcaciones==2) return true;
  if(!TimeSpan.TryParseExact(SalidaRefrigerio,"hh\\:mm",null,out var refSalida) || !TimeSpan.TryParseExact(RetornoRefrigerio,"hh\\:mm",null,out var refRetorno)) return false;
  var jornada=(salida-entrada).TotalMinutes; if(jornada<=0) jornada+=1440;
  var inicio=(refSalida-entrada).TotalMinutes; if(inicio<=0) inicio+=1440;
  var fin=(refRetorno-entrada).TotalMinutes; if(fin<=0) fin+=1440;
  return inicio<fin && fin<jornada;
 }
 public (string,object?)[] Args()=>new[]{("@n",(object?)Nombre!.Trim()),("@e",Entrada),("@s",Salida),("@estado",Estado),("@marcaciones",Marcaciones),("@sr",Marcaciones==4?SalidaRefrigerio:null),("@rr",Marcaciones==4?RetornoRefrigerio:null),("@antes",ToleranciaAntes),("@despues",ToleranciaDespues),("@entre",MinutosEntre)};
}

record Feriado(string? Nombre,string? Fecha) { public bool Valid()=>!string.IsNullOrWhiteSpace(Nombre)&&Nombre.Length<=250&&!Nombre.Contains('|')&&DateTime.TryParseExact(Fecha,"yyyy-MM-dd",null,System.Globalization.DateTimeStyles.None,out _); }
record HorarioDia(int DiaSemana,int? TurnoId);
record HorarioSemanal(List<HorarioDia>? Dias);
record PermisoAreaEntrada(string? Codigo,bool Permitido,bool Crear,bool Editar,bool Eliminar);
record MatrizArea(List<PermisoAreaEntrada?>? Permisos);
record PermisoUsuarioEntrada(string? Codigo,bool? Permitido,bool? Crear,bool? Editar,bool? Eliminar);
record MatrizUsuario(List<PermisoUsuarioEntrada?>? Permisos);
record Usuario(string? UsuarioAlias,string? Clave,string? Rol,string? Estado,int? PersonalId) { public bool Valid(bool create)=>!string.IsNullOrWhiteSpace(UsuarioAlias)&&UsuarioAlias.Length<=60&&(Rol=="ADMIN"||Rol=="EMPLEADO")&&(Estado=="ACTIVO"||Estado=="INACTIVO")&&(!create&&string.IsNullOrEmpty(Clave)||Clave is {Length:>=6 and <=200})&&PersonalId>0; }

record AsignacionPermiso(string? Mes,int? Minutos);
record CorreccionPermiso(string? Salida,string? Retorno,string? Motivo);
record AccionAtencion(string? Accion,string? PacienteDocumento,string? PacienteNombre,string? Detalle,string? Codigo);
record CorreccionAtencion(string? Inicio,string? Fin,string? Motivo);

record ConfirmacionMarca(int PersonalId,long JornadaId,int Numero,DateTime FechaHora,string Tipo);
record SolicitudConfirmacion(string? Token);
