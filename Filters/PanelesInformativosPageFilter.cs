using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace AtilsonCargoSpa.Filters
{
    /// <summary>Paneles heredados: consultas GET únicamente. La edición real se realiza desde el Main Board y Detalle.</summary>
    public sealed class PanelesInformativosPageFilter : IAsyncPageFilter
    {
        public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context) => Task.CompletedTask;

        public async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
        {
            var ruta = context.ActionDescriptor.ViewEnginePath ?? string.Empty;
            bool panelAntiguo = ruta.Equals("/Operaciones/Maritimo", StringComparison.OrdinalIgnoreCase)
                || ruta.Equals("/Operaciones/Transporte", StringComparison.OrdinalIgnoreCase)
                || ruta.Equals("/Operaciones/Documental", StringComparison.OrdinalIgnoreCase);
            if (panelAntiguo && !Microsoft.AspNetCore.Http.HttpMethods.IsGet(context.HttpContext.Request.Method))
            {
                context.Result = new StatusCodeResult(405);
                return;
            }
            await next();
        }
    }
}
