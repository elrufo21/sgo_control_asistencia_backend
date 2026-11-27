using Asistencia.Application.Contracts.Atenciones;
using Asistencia.Domain;
using static Asistencia.Application.Validacion;

namespace Asistencia.Application;

public sealed class AtencionesService
{
    private readonly IAtenciones repository;

    public AtencionesService(IAtenciones repository) => this.repository = repository;

    public async Task<string?> Registrar(int personalId, AccionAtencion input, string metodo, CancellationToken cancellationToken)
    {
        if (input.Accion is not ("INICIAR" or "FINALIZAR"))
            return "Seleccione una acción válida.";
        if (input.Accion == "INICIAR" && (!Valid(input.PacienteDocumento, 30) || !Valid(input.PacienteNombre, 180)))
            return "Indique el documento y nombre del paciente.";
        if (input.Accion == "FINALIZAR" && !Valid(input.Detalle, 2000))
            return "Describa la atención realizada.";

        var filas = await repository.Registrar(personalId, input.Accion, AhoraLima(), metodo,
            input.PacienteDocumento?.Trim(), input.PacienteNombre?.Trim(), input.Detalle?.Trim(), cancellationToken);
        if (filas == 1) return null;
        if (filas == -1) return "Ya tienes una atención en curso. Finalízala antes de iniciar otra.";
        return input.Accion == "INICIAR" ? "El empleado no está activo." : "No hay una atención en curso para este empleado.";
    }
}
