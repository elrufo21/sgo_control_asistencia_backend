# Prueba de permisos por área

La prueba modifica datos: debe ejecutarse únicamente con una base local nueva llamada `CA_Codex_Area_20261120`, nunca contra desarrollo compartido ni producción.

1. Cree esa base vacía en `(localdb)\MSSQLLocalDB`.
2. Ejecute sobre ella, en orden, `sql/instalacion.sql`, `20261112_area_dnx.sql`, `20261112_personal_dnx.sql`, `20261112_usuarios_dnx.sql`, `20261112_foto_personal.sql`, `20261113_huella_personal.sql`, `20261112_asistencia_dnx.sql`, `20261112_horario_semanal.sql`, `20261113_turno_jornada.sql`, `20261113_marcaciones_por_turno.sql`, `20261116_marcaciones_confirmadas.sql`, `20261120_permisos_por_area.sql` y `20261120_permisos_por_usuario.sql`.
3. Ejecute `sql/tests/fixture_permisos_area.sql`. El fixture comprueba el nombre de la base y requiere tablas vacías; sus cuentas y contraseña son exclusivamente de prueba.
4. Inicie la API local en `http://127.0.0.1:5191` con `ConnectionStrings__DefaultConnection` apuntando a esa base y ambiente `Development`.
5. En otra consola PowerShell ejecute:

```powershell
$env:ASISTENCIA_TEST_PERMISOS = '1'
$env:ASISTENCIA_TEST_URL = 'http://127.0.0.1:5191/api/'
node backend/tests/permisos-area.integration.mjs
```

La prueba crea y modifica cuentas y permisos de ejemplo. Para repetirla desde cero, reinstale la base de prueba. Verifica aislamiento por área, igualdad entre roles, acciones CRUD, catálogos necesarios, revocación y protección del último gestor de permisos.
