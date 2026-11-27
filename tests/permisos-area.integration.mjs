const base=process.env.ASISTENCIA_TEST_URL;
if(process.env.ASISTENCIA_TEST_PERMISOS!=='1' || base!=='http://127.0.0.1:5191/api/') throw Error('Prueba destructiva: configure ASISTENCIA_TEST_PERMISOS=1 y ASISTENCIA_TEST_URL con el servidor local de prueba documentado.');
async function login(usuario){const r=await fetch(base+'login',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({usuario,clave:'Prueba123'})});if(!r.ok)throw Error(`Login ${usuario}: ${r.status}`);return r.headers.getSetCookie().find(x=>x.startsWith('Asistencia.Session=')).split(';')[0];}
async function call(cookie,path,method='GET',body){const r=await fetch(base+path,{method,headers:{Cookie:cookie,...(body?{'Content-Type':'application/json'}:{})},...(body?{body:JSON.stringify(body)}:{})});let data=await r.json().catch(()=>null);return {status:r.status,data};}
function expect(value,condition,message){if(!condition)throw Error(`${message}: ${JSON.stringify(value)}`);}
const manager=await login('TEST_MANAGER'),admin=await login('TEST_ADMIN'),empleado=await login('TEST_EMP'),managerEmpleado=await login('TEST_MANAGER_EMP');
let sm=await call(manager,'session'),sa=await call(admin,'session'),se=await call(empleado,'session'),sme=await call(managerEmpleado,'session');
expect(sm,sm.data?.nombres==='SEGURIDAD'&&sm.data?.apellidos==='PRUEBA','La sesión no devolvió el nombre del personal');
expect(sm,sm.data?.permisos?.includes('seguridad:editar'),'Gerencia sin permiso');expect(sme,sme.data?.permisos?.includes('seguridad:editar'),'El rol EMPLEADO no hereda el área');expect(sa,sa.data?.permisos?.includes('empleados:ver')&&!sa.data.permisos.includes('seguridad:ver'),'El rol ADMIN no respeta el área');expect(se,JSON.stringify(sa.data?.permisos)===JSON.stringify(se.data?.permisos),'Usuarios de la misma área tienen permisos distintos');
let denied=await call(admin,'seguridad/areas/2/permisos');expect(denied,denied.status===403,'ADMIN sin seguridad accedió a la matriz');let view=await call(admin,'empleados');expect(view,view.status===200,'Permiso para ver empleados no funciona');let create=await call(admin,'areas','POST',{nombre:'NO DEBE CREARSE'});expect(create,create.status===403,'Creación sin permiso');
const dniExistente=await call(admin,'empleados/consulta-dni/10000002?validarDuplicado=true');expect(dniExistente,dniExistente.status===409&&dniExistente.data?.mensaje?.includes('ya existe'),'No avisó del DNI existente');
const dniEditable=await call(admin,'empleados/consulta-dni/10000002?validarDuplicado=true&personalId=2');expect(dniEditable,dniEditable.status!==409,'La consulta en edición bloqueó el DNI propio');
const dniDeOtro=await call(admin,'empleados/consulta-dni/10000003?validarDuplicado=true&personalId=2');expect(dniDeOtro,dniDeOtro.status===409&&dniDeOtro.data?.mensaje?.includes('ya existe'),'No avisó del DNI de otro empleado en edición');
for(const ruta of ['turnos','feriados','usuarios','permisos?mes=2026-11','reporte?desde=2026-11-01&hasta=2026-11-02','lector/jornadas-hoy']) { const r=await call(admin,ruta); expect(r,r.status===403,`Acceso sin permiso: ${ruta}`); }
for(const ruta of ['catalogos/areas?uso=empleados','catalogos/turnos']) { const r=await call(admin,ruta); expect(r,r.status===200,`Catálogo necesario para empleados: ${ruta}`); }
for(const ruta of ['catalogos/areas?uso=seguridad','catalogos/personal?uso=usuarios','catalogos/personal?uso=reporte']) { const r=await call(admin,ruta); expect(r,r.status===403,`Catálogo sin permiso: ${ruta}`); }
let matriz=await call(manager,'seguridad/areas/2/permisos');expect(matriz,matriz.status===200&&matriz.data.length===10,'Consulta de matriz');let incompleta=await call(manager,'seguridad/areas/2/permisos','PUT',{permisos:matriz.data.slice(1)});expect(incompleta,incompleta.status===400,'Matriz incompleta aceptada');
const next=matriz.data.map(p=>p.codigo==='usuarios'?{...p,permitido:true,crear:true,editar:true,eliminar:true}:p.codigo==='empleados'?{...p,editar:true}:p.codigo==='areas'?{...p,permitido:true}:p);let saved=await call(manager,'seguridad/areas/2/permisos','PUT',{permisos:next});expect(saved,saved.status===200,'Guardar matriz');
let now=await call(admin,'session');expect(now,now.data?.permisos?.includes('usuarios:crear')&&now.data?.permisos?.includes('areas:ver'),'Cambios no se aplican a la sesión existente');
let catalogo=await call(admin,'catalogos/personal?uso=usuarios');expect(catalogo,catalogo.status===200&&catalogo.data.every(p=>[2,3].includes(p.id)),'Catálogo de usuarios expone otra área');
let createEmployee=await call(admin,'empleados','POST',{nombres:'NO',apellidos:'CREAR',dni:'12345678',areaId:2,estado:'ACTIVO'});expect(createEmployee,createEmployee.status===403,'Permitió crear empleados sin permiso');
let escalation=await call(admin,'usuarios','POST',{usuarioAlias:'TEST_ESCALA',clave:'Prueba123',rol:'ADMIN',estado:'ACTIVO',personalId:3});expect(escalation,escalation.status===403,'Permitió crear rol ADMIN');let cross=await call(admin,'usuarios','POST',{usuarioAlias:'TEST_OTRA_AREA',clave:'Prueba123',rol:'EMPLEADO',estado:'ACTIVO',personalId:1});expect(cross,cross.status===403,'Permitió crear cuenta de otra área');let valid=await call(admin,'usuarios','POST',{usuarioAlias:'TEST_NUEVO',clave:'Prueba123',rol:'EMPLEADO',estado:'ACTIVO',personalId:3});expect(valid,valid.status===200,'No permitió crear cuenta del área');
const personal={nombres:'ADMIN',apellidos:'LIMITADO',dni:'10000002',areaId:2,telefono:'900000002',email:null,estado:'ACTIVO',turnoId:null};
expect(view,view.data.find(p=>p.id===2)?.actualizacion===null,'La fecha anterior a la primera edición debe estar vacía');
const editSelf=await call(admin,'empleados/2','PUT',personal);expect(editSelf,editSelf.status===200,'Bloqueó editar la ficha propia conservando el área');
const listaEditada=await call(admin,'empleados');expect(listaEditada,listaEditada.status===200&&listaEditada.data.some(p=>p.id===2&&p.areaId===2&&p.telefono===personal.telefono),'No guardó el teléfono de la ficha propia');
const actualizacion=listaEditada.data.find(p=>p.id===2)?.actualizacion;expect(actualizacion,/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}$/.test(actualizacion),'No guardó la fecha y hora de actualización');
await new Promise(resolve=>setTimeout(resolve,1100));
const segundaEdicion=await call(admin,'empleados/2','PUT',personal);expect(segundaEdicion,segundaEdicion.status===200,'Falló la segunda edición');
const segundaLista=await call(admin,'empleados');expect(segundaLista,segundaLista.data.find(p=>p.id===2)?.actualizacion>actualizacion,'La fecha no avanzó al volver a guardar');
const moveSelf=await call(admin,'empleados/2','PUT',{...personal,areaId:1});expect(moveSelf,moveSelf.status===400,'Permitió cambiar área propia');
const deactivateSelf=await call(admin,'empleados/2','PUT',{...personal,estado:'INACTIVO'});expect(deactivateSelf,deactivateSelf.status===400,'Permitió desactivar personal propio');
const trasRechazo=await call(admin,'empleados');expect(trasRechazo,trasRechazo.data.find(p=>p.id===2)?.actualizacion===segundaLista.data.find(p=>p.id===2)?.actualizacion,'Una edición rechazada alteró la fecha');
const moveAccount=await call(admin,'empleados/3','PUT',{...personal,areaId:1,nombres:'EMPLEADO',apellidos:'LIMITADO',dni:'10000003'});expect(moveAccount,moveAccount.status===403,'Permitió mover personal con cuenta');

let feriado=await call(manager,'feriados','POST',{fecha:'2026-11-27',nombre:'FERIADO PRUEBA'});
expect(feriado,feriado.status===200,'Falló el controlador de feriados');
feriado=await call(manager,'feriados');
expect(feriado,feriado.status===200&&feriado.data.some(f=>f.fecha==='2026-11-27'&&f.nombre==='FERIADO PRUEBA'),'Cambió el contrato de feriados');
const turno=await call(manager,'turnos','POST',{nombre:'Turno prueba',entrada:'08:00',salida:'16:00',estado:'ACTIVO',marcaciones:2,toleranciaAntes:15,toleranciaDespues:15,minutosEntre:5});
expect(turno,turno.status===200,'No creó el turno de prueba');
const turnos=await call(manager,'turnos');
const turnoId=turnos.data.find(t=>t.nombre==='Turno prueba').id;
const dias=Array.from({length:7},(_,i)=>({diaSemana:i+1,turnoId:i<5?turnoId:null}));
let horario=await call(manager,'empleados/2/horario','PUT',{dias});
expect(horario,horario.status===200,'No guardó los siete días del horario');
horario=await call(manager,'empleados/2/horario','PUT',{dias:dias.map(d=>d.diaSemana===7?{...d,turnoId:999999}:d)});
expect(horario,horario.status===400,'Aceptó un turno inexistente');
horario=await call(manager,'empleados/2/horario');
expect(horario,horario.status===200&&JSON.stringify(horario.data.dias)===JSON.stringify(dias),'Cambió el horario tras rechazar un turno');
const fichaTipada=await call(admin,'empleados/2','PUT',{...personal,direccion:'Sala A | Puerta 2'});
expect(fichaTipada,fichaTipada.status===200,'El campo de texto sigue limitado por el formato delimitado');
const resultadoFicha=await call(manager,'empleados');
expect(resultadoFicha,resultadoFicha.data.find(p=>p.id===2)?.direccion==='Sala A | Puerta 2','No conservó la dirección al guardar');
const reporte=await call(manager,'reporte?desde=2026-11-01&hasta=2026-11-30');
expect(reporte,reporte.status===200&&Array.isArray(reporte.data),'Cambió el contrato del reporte');
const asignacion=await call(manager,'permisos/asignaciones/2','PUT',{mes:'2026-11',minutos:90});
expect(asignacion,asignacion.status===200,'No guardó la asignación de horas');
const resumen=await call(manager,'permisos?mes=2026-11');
expect(resumen,resumen.status===200&&resumen.data.resumen.some(p=>p.id===2&&p.limite===90),'No se reflejó la asignación');
if(process.env.ASISTENCIA_TEST_ATENCIONES==='1'){
  let atencion=await call(manager,'atenciones/prueba','POST',{accion:'INICIAR',codigo:'1',pacienteDocumento:'PRUEBA',pacienteNombre:'Paciente sintético'});
  expect(atencion,atencion.status===200,'No inició la atención de prueba');
  atencion=await call(manager,'atenciones/prueba','POST',{accion:'FINALIZAR',codigo:'1',detalle:'Detalle de prueba'});
  expect(atencion,atencion.status===200,'No finalizó la atención de prueba');
  const lista=await call(manager,'atenciones');
  const registro=lista.data.find(a=>a.pacienteDocumento==='PRUEBA');
  expect(lista,lista.status===200&&registro?.fin,'No devolvió la atención finalizada');
  const corregida=await call(manager,`atenciones/${registro.id}/corregir`,'PUT',{inicio:registro.inicio,fin:registro.inicio,motivo:'Prueba de auditoría'});
  expect(corregida,corregida.status===200,'No corrigió la atención');
  const historial=await call(manager,`atenciones/${registro.id}/historial`);
  expect(historial,historial.status===200&&historial.data[0]?.motivo==='Prueba de auditoría','No guardó la auditoría de la atención');
}

let matrizManager=await call(manager,'seguridad/areas/1/permisos');const lockout=matrizManager.data.map(p=>p.codigo==='seguridad'?{...p,permitido:false,editar:false}:p);let lock=await call(manager,'seguridad/areas/1/permisos','PUT',{permisos:lockout});expect(lock,lock.status===400,'Permitió eliminar último administrador de permisos');
const revoked=next.map(p=>p.codigo==='empleados'?{...p,permitido:false,crear:false,editar:false,eliminar:false}:p);saved=await call(manager,'seguridad/areas/2/permisos','PUT',{permisos:revoked});expect(saved,saved.status===200,'Revocación falló');denied=await call(admin,'empleados');expect(denied,denied.status===403,'Revocación no aplicada a sesión existente');
const userList=await call(manager,'seguridad/usuarios');expect(userList,userList.status===200,'Listado de permisos por usuario');
const userId=(alias)=>userList.data.find(u=>u.usuario===alias)?.id;
const individual=await call(manager,`seguridad/usuarios/${userId('TEST_ADMIN')}/permisos`);expect(individual,individual.status===200&&individual.data.length===10,'Matriz individual');
const override=individual.data.map(p=>p.codigo==='empleados'?{...p,permitido:true,editar:true}:p);
let result=await call(manager,`seguridad/usuarios/${userId('TEST_ADMIN')}/permisos`,'PUT',{permisos:override});expect(result,result.status===200,'Permiso individual no guardado');
let sesion=await call(admin,'session');expect(sesion,sesion.data.permisos.includes('empleados:editar'),'Permiso individual no aplica');
sesion=await call(empleado,'session');expect(sesion,!sesion.data.permisos.includes('empleados:ver'),'Permiso individual afectó a otro usuario');
result=await call(admin,'empleados');expect(result,result.status===200,'Permiso individual no aplicado al backend');
result=await call(manager,`seguridad/usuarios/${userId('TEST_ADMIN')}/permisos`,'PUT',{permisos:individual.data});expect(result,result.status===200,'No restauró herencia');
result=await call(admin,'empleados');expect(result,result.status===403,'Herencia no restaurada');
const denySecurity=async(alias)=>{const id=userId(alias);const m=await call(manager,`seguridad/usuarios/${id}/permisos`);return call(manager,`seguridad/usuarios/${id}/permisos`,'PUT',{permisos:m.data.map(p=>p.codigo==='seguridad'?{...p,permitido:false}:p)});};
result=await denySecurity('TEST_MANAGER_EMP');expect(result,result.status===200,'No permitió denegar permiso individual');
result=await denySecurity('TEST_MANAGER');expect(result,result.status===400,'Permitió quitar el último administrador');
const sinEliminar=await call(manager,`seguridad/usuarios/${userId('TEST_EMP')}/permisos`);
result=await call(manager,`seguridad/usuarios/${userId('TEST_EMP')}/permisos`,'PUT',{permisos:sinEliminar.data.map(p=>p.codigo==='usuarios'?{...p,eliminar:false}:p)});expect(result,result.status===200,'No revocó el permiso de eliminación');
result=await call(empleado,`usuarios/${userId('TEST_MANAGER')}`,'DELETE');expect(result,result.status===403,'Permitió eliminar sin permiso');
const gestor=await call(manager,`seguridad/usuarios/${userId('TEST_MANAGER_EMP')}/permisos`);
result=await call(manager,`seguridad/usuarios/${userId('TEST_MANAGER_EMP')}/permisos`,'PUT',{permisos:gestor.data.map(p=>p.codigo==='seguridad'?{...p,permitido:true,editar:true}:p)});expect(result,result.status===200,'No restauró el gestor de prueba');
result=await call(manager,`usuarios/${userId('TEST_MANAGER_EMP')}`,'DELETE');expect(result,result.status===200,'No permitió eliminar otro gestor');
result=await call(manager,`usuarios/${userId('TEST_MANAGER')}`,'DELETE');expect(result,result.status===400,'Permitió eliminar al último gestor');
result=await call(manager,'session');expect(result,result.status===200&&result.data?.permisos?.includes('seguridad:editar'),'La baja rechazada alteró la cuenta');
console.log('Permisos por área y usuario: herencia, excepciones, aislamiento y protección del último gestor verificados.');
