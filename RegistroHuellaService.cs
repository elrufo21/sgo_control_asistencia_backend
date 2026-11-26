using System.Reflection;
using System.Security.Cryptography;

public sealed class RegistroHuellaService : IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<byte[]> muestras = new();
    private readonly Timer limpieza;
    private string? usuario;
    private int personalId;
    private DateTime expira;
    private bool requiereRetiro = true;

    public RegistroHuellaService()
    {
        limpieza = new Timer(_ => {
            if (!gate.Wait(0)) return;
            try { if (usuario is not null && DateTime.UtcNow >= expira) Limpiar(); }
            finally { gate.Release(); }
        }, null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
    }

    public async Task<ResultadoHuella> CapturarAsync(string usuarioActual, int empleado, CancellationToken cancelacion)
    {
        if (!await gate.WaitAsync(0, cancelacion)) throw new HuellaException("El lector está ocupado. Inténtelo nuevamente.");
        try
        {
            if (DateTime.UtcNow >= expira || (usuario == usuarioActual && personalId != empleado)) Limpiar();
            if (usuario is not null && usuario != usuarioActual) throw new HuellaException("Otro administrador está registrando una huella. Inténtelo más tarde.");
            usuario = usuarioActual; personalId = empleado; expira = DateTime.UtcNow.AddMinutes(2);
            var captura = await CapturarLectorAsync(muestras.Count > 0, true, cancelacion);
            var muestra = captura.Muestra;
            requiereRetiro = true;
            try
            {
                if (muestras.Count > 0 && Comparar(muestras[0], muestra) <= 0)
                    throw new HuellaException("La lectura no coincide. Use el mismo dedo y vuelva a intentarlo.");
                muestras.Add(muestra); muestra = Array.Empty<byte>();
                var imagen = new ImagenHuella(captura.Ancho, captura.Alto, Convert.ToBase64String(captura.Imagen!));
                if (muestras.Count < 3) return new ResultadoHuella(muestras.Count, null, imagen);
                try { var plantilla = Combinar(muestras[0], muestras[1], muestras[2]); Limpiar(); return new ResultadoHuella(3, plantilla, imagen); }
                catch { Limpiar(); throw; }
            }
            finally { CryptographicOperations.ZeroMemory(muestra); if (captura.Imagen is not null) CryptographicOperations.ZeroMemory(captura.Imagen); }
        }
        catch (OperationCanceledException) { Limpiar(); throw; }
        catch (HuellaException) when (muestras.Count == 0) { Limpiar(); throw; }
        finally { gate.Release(); }
    }

    public async Task<int> IdentificarAsync(IReadOnlyList<PlantillaPersonal> plantillas, CancellationToken cancelacion)
    {
        if (!await gate.WaitAsync(0, cancelacion)) throw new HuellaException("El lector está ocupado. Inténtelo nuevamente.");
        try
        {
            if (usuario is not null && DateTime.UtcNow >= expira) Limpiar();
            if (usuario is not null) throw new HuellaException("Hay un registro de huella en curso. Inténtelo nuevamente en unos minutos.");
            if (plantillas.Count == 0) throw new HuellaException("No hay huellas de empleados activos registradas.");
            var captura=await CapturarLectorAsync(requiereRetiro,false,cancelacion);
            var muestra=captura.Muestra;
            requiereRetiro=true;
            try { return Identificar(muestra,plantillas); }
            finally { CryptographicOperations.ZeroMemory(muestra); }
        }
        finally { gate.Release(); }
    }

    private async Task<(byte[] Muestra, byte[]? Imagen, int Ancho, int Alto)> CapturarLectorAsync(bool esperarRetiro, bool incluirImagen, CancellationToken cancelacion)
    {
        if (!OperatingSystem.IsWindows()) throw new HuellaException("El lector requiere Windows y el SDK ZKFinger en el equipo del backend.");
        var sdk = CargarSdk(); var iniciado = false; var dispositivo = IntPtr.Zero;
        try
        {
            var codigo = (int)Invocar(sdk, "Init")!;
            if (codigo != 0) throw new HuellaException("No se pudo iniciar el SDK del lector. Cierre otras aplicaciones que lo estén usando.");
            iniciado = true;
            if ((int)Invocar(sdk, "GetDeviceCount")! < 1) throw new HuellaException("No se encontró el lector de huellas conectado al equipo del backend.");
            dispositivo = (IntPtr)Invocar(sdk, "OpenDevice", 0)!;
            if (dispositivo == IntPtr.Zero) throw new HuellaException("No se pudo abrir el lector. Verifique la conexión y cierre otras aplicaciones que lo usen.");
            var ancho = Parametro(sdk, dispositivo, 1); var alto = Parametro(sdk, dispositivo, 2);
            if (ancho <= 0 || alto <= 0 || (long)ancho * alto > 4_000_000) throw new HuellaException("El lector devolvió un tamaño de imagen no válido.");
            var imagen = new byte[ancho * alto]; var buffer = new byte[2048];
            try
            {
                var limite = DateTime.UtcNow.AddSeconds(25); var retirado = !esperarRetiro;
                while (DateTime.UtcNow < limite)
                {
                    cancelacion.ThrowIfCancellationRequested();
                    object?[] args = { dispositivo, imagen, buffer, buffer.Length };
                    var rc = (int)Invocar(sdk, "AcquireFingerprint", args)!;
                    if (!retirado) { if (rc is -8 or -9) retirado = true; }
                    else if (rc == 0)
                    {
                        var length = (int)args[3]!;
                        if (length <= 0 || length > buffer.Length) throw new HuellaException("El lector devolvió una plantilla inválida.");
                        return (buffer[..length], incluirImagen ? (byte[])imagen.Clone() : null, ancho, alto);
                    }
                    else if (rc is not (-8 or -9)) throw new HuellaException("El lector no pudo completar la lectura. Verifique la conexión.");
                    await Task.Delay(200, cancelacion);
                }
                throw new HuellaException(esperarRetiro && !retirado ? "Retire el dedo del lector y vuelva a intentar." : "No se detectó una huella. Inténtelo nuevamente.");
            }
            finally { CryptographicOperations.ZeroMemory(imagen); CryptographicOperations.ZeroMemory(buffer); }
        }
        finally
        {
            if (dispositivo != IntPtr.Zero) Invocar(sdk, "CloseDevice", dispositivo);
            if (iniciado) Invocar(sdk, "Terminate");
        }
    }

    private static Type CargarSdk()
    {
        try { return Assembly.LoadFrom(Path.Combine(Environment.SystemDirectory, "libzkfpcsharp.dll")).GetType("libzkfpcsharp.zkfp2", true)!; }
        catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException or TypeLoadException)
        { throw new HuellaException("No se encontró el SDK ZKFinger compatible en el equipo del backend."); }
    }
    private static object? Invocar(Type sdk, string nombre, params object?[] args)
    {
        try { return sdk.GetMethod(nombre)!.Invoke(null, args); }
        catch (TargetInvocationException) { throw new HuellaException("El SDK del lector produjo un error. Verifique el controlador y la conexión."); }
    }
    private static int Parametro(Type sdk, IntPtr dispositivo, int id)
    {
        var valor = new byte[4]; object?[] args = { dispositivo, id, valor, valor.Length };
        if ((int)Invocar(sdk, "GetParameters", args)! != 0 || (int)args[3]! != 4) return 0;
        return BitConverter.ToInt32(valor);
    }
    private static int Comparar(byte[] primera, byte[] siguiente)
    {
        var sdk = CargarSdk();
        if ((int)Invocar(sdk, "Init")! != 0) throw new HuellaException("No se pudo iniciar el SDK para verificar la lectura.");
        try {
            var db = (IntPtr)Invocar(sdk, "DBInit")!;
            if (db == IntPtr.Zero) throw new HuellaException("No se pudo verificar la lectura.");
            try { return (int)Invocar(sdk, "DBMatch", db, primera, siguiente)!; }
            finally { Invocar(sdk, "DBFree", db); }
        } finally { Invocar(sdk, "Terminate"); }
    }
    private static byte[] Combinar(byte[] a, byte[] b, byte[] c)
    {
        var sdk = CargarSdk();
        if ((int)Invocar(sdk, "Init")! != 0) throw new HuellaException("No se pudo iniciar el SDK para generar la plantilla.");
        var db = (IntPtr)Invocar(sdk, "DBInit")!;
        if (db == IntPtr.Zero) { Invocar(sdk, "Terminate"); throw new HuellaException("No se pudo generar la plantilla de huella."); }
        var output = new byte[2048];
        try
        {
            object?[] args = { db, a, b, c, output, output.Length };
            var rc=(int)Invocar(sdk, "DBMerge", args)!; var length=(int)args[5]!;
            if (rc != 0 || length <= 0 || length > output.Length) throw new HuellaException("No se pudo combinar las lecturas. Reinicie el registro.");
            return output[..length];
        }
        finally { CryptographicOperations.ZeroMemory(output); Invocar(sdk, "DBFree", db); Invocar(sdk, "Terminate"); }
    }
    private static int Identificar(byte[] muestra, IReadOnlyList<PlantillaPersonal> plantillas)
    {
        var sdk=CargarSdk();
        if ((int)Invocar(sdk,"Init")! != 0) throw new HuellaException("No se pudo iniciar el SDK para identificar la huella.");
        try
        {
            var db=(IntPtr)Invocar(sdk,"DBInit")!;
            if(db==IntPtr.Zero) throw new HuellaException("No se pudo iniciar el comparador de huellas.");
            try
            {
                var encontrada=0;
                foreach(var plantilla in plantillas)
                {
                    var score=(int)Invocar(sdk,"DBMatch",db,plantilla.Contenido,muestra)!;
                    if(score<=0) continue;
                    if(encontrada!=0) throw new HuellaException("La huella coincide con más de un registro. Contacte al administrador.");
                    encontrada=plantilla.PersonalId;
                }
                if(encontrada==0) throw new HuellaException("Huella no reconocida. Inténtelo nuevamente o contacte al administrador.");
                return encontrada;
            }
            finally { Invocar(sdk,"DBFree",db); }
        }
        finally { Invocar(sdk,"Terminate"); }
    }
    private void Limpiar()
    {
        foreach (var muestra in muestras) CryptographicOperations.ZeroMemory(muestra);
        muestras.Clear(); usuario = null; personalId = 0; expira = default;
    }
    public void Dispose() { limpieza.Dispose(); gate.Wait(); try { Limpiar(); } finally { gate.Release(); } }
}
public sealed record ResultadoHuella(int Lecturas, byte[]? Plantilla, ImagenHuella Imagen);
public sealed record ImagenHuella(int Ancho, int Alto, string Pixeles);
public sealed record PlantillaPersonal(int PersonalId, byte[] Contenido);
public sealed class HuellaException : Exception { public HuellaException(string mensaje) : base(mensaje) { } }
