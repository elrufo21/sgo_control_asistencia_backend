# Prueba de permisos por área

La prueba modifica datos: debe ejecutarse únicamente con una base local nueva llamada `CA_Codex_Area_20261120`, nunca contra desarrollo compartido ni producción.

1. Cree esa base vacía en `(localdb)\MSSQLLocalDB`.
2. Desde la raíz, aplica `sql/instalar-base-vacia.sql` con `sqlcmd` o SSMS en modo SQLCMD.
3. Ejecute `sql/tests/fixture_permisos_area.sql`. El fixture comprueba el nombre de la base y requiere tablas vacías; sus cuentas y contraseña son exclusivamente de prueba.
4. Inicie la API local en `http://127.0.0.1:5191` con `ConnectionStrings__DefaultConnection` apuntando a esa base y ambiente `Development`. Desde la raíz ejecuta `dotnet run --project backend/src/Api/Asistencia.Api.csproj --no-launch-profile --urls http://127.0.0.1:5191`.
5. En otra consola PowerShell ejecute:

```powershell
$env:ASISTENCIA_TEST_PERMISOS = '1'
$env:ASISTENCIA_TEST_URL = 'http://127.0.0.1:5191/api/'
node backend/tests/permisos-area.integration.mjs
```

La prueba usa datos sintéticos. Para repetirla desde cero, reinstala la base de prueba. Verifica catálogos, ficha de personal, horario semanal, reporte, asignación de horas, aislamiento por área, revocación de permisos y protección del último gestor.

Para incluir inicio, cierre y corrección de atenciones, inicia la API de pruebas con `Atenciones__CodigoPruebaHabilitado=true` y ejecuta la prueba con `ASISTENCIA_TEST_ATENCIONES=1`.
