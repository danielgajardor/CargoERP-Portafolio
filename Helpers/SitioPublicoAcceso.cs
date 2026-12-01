using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AtilsonCargoSpa.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.DependencyInjection;

namespace AtilsonCargoSpa.Helpers
{
    // =====================================================================================
    // Sitio web público oculto (16-nov-2026).
    // Con appsettings › SitioWeb:Visible = false:
    //   - Inicio (/), servicios (/servicios/...), itinerarios públicos (/Itinerarios), nosotros y
    //     privacidad responden 404 a los visitantes: el sitio "no existe" (tampoco sus formularios
    //     de contacto, asistente ni noticias).
    //   - La dirección principal (/) lleva al ingreso del sistema (/Login), o al inicio de quien ya
    //     tiene sesión (ERP o portal). Con SitioWeb:InicioOculto = "NoEncontrado" también responde 404.
    //   - El equipo con sesión iniciada sigue viendo el sitio, con un aviso de vista previa
    //     (SitioWeb:VistaPreviaEquipo = false lo oculta también para el equipo).
    //   - Buscadores: robots.txt pide no indexar nada y todas las respuestas llevan X-Robots-Tag.
    // El ERP, el portal de clientes, el registro de clientes y los enlaces de los correos siguen
    // igual. No se borra ninguna página: al volver a SitioWeb:Visible = true todo queda como antes.
    // =====================================================================================
    public static class SitioPublicoAcceso
    {
        // Páginas del sitio público (Pages/*.cshtml con _LayoutPublico, y la de privacidad).
        public static readonly HashSet<string> PaginasPublicas = new(StringComparer.OrdinalIgnoreCase)
        {
            "/Index", "/Itinerarios", "/Nosotros", "/Servicios/Servicio", "/Privacy"
        };

        public const string ClaveVistaPrevia = "SitioVistaPrevia";

        /// <summary>Va después de UseRouting y UseAuthentication (necesita la página elegida y el usuario).</summary>
        public static IApplicationBuilder UseSitioPublicoOculto(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
        {
            var sitio = ctx.RequestServices.GetRequiredService<SitioWebInfo>();
            if (sitio.Visible)
            {
                await next();
                return;
            }

            // Que los buscadores no indexen nada mientras el sitio está oculto.
            ctx.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
            if (HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Path.Equals("/robots.txt", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Response.ContentType = "text/plain; charset=utf-8";
                await ctx.Response.WriteAsync("User-agent: *\nDisallow: /\n");
                return;
            }

            var pagina = ctx.GetEndpoint()?.Metadata.GetMetadata<PageActionDescriptor>();
            if (pagina == null || !PaginasPublicas.Contains(pagina.ViewEnginePath))
            {
                await next();
                return;
            }

            var u = ctx.User;
            bool conSesion = u.Identity?.IsAuthenticated == true;
            bool equipo = conSesion && PermisosEquipo.RolesInternos.Any(u.IsInRole);
            if (equipo && sitio.VistaPreviaEquipo)
            {
                ctx.Items[ClaveVistaPrevia] = true;
                await next();
                return;
            }

            // Solo la dirección principal exacta (/) lleva al ingreso; /Index y lo demás "no existen".
            bool inicio = string.Equals(pagina.ViewEnginePath, "/Index", StringComparison.OrdinalIgnoreCase)
                          && (!ctx.Request.Path.HasValue || ctx.Request.Path.Value == "/")
                          && HttpMethods.IsGet(ctx.Request.Method) && !ctx.Request.Query.ContainsKey("handler");
            if (inicio && sitio.InicioOcultoLlevaALogin)
            {
                string destino = !conSesion ? "/Login"
                    : u.IsInRole("Cliente") ? "/PortalCliente/Index"
                    : "/App/Dashboard";
                ctx.Response.Redirect(destino);
                return;
            }

            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
        });
    }
}
