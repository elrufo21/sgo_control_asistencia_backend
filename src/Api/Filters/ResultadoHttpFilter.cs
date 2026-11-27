using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Asistencia.Api.Filters;

internal sealed class ResultadoHttpFilter : IResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        // Ejecuta los resultados existentes con su mismo formato, código de estado y encabezados.
        if (context.Result is ObjectResult { Value: IResult result })
            context.Result = new ResultadoHttp(result);
    }

    public void OnResultExecuted(ResultExecutedContext context) { }

    private sealed record ResultadoHttp(IResult Result) : IActionResult
    {
        public Task ExecuteResultAsync(ActionContext context) => Result.ExecuteAsync(context.HttpContext);
    }
}
