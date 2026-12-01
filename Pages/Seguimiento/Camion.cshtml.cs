using System;
using System.Globalization;
using AtilsonCargoSpa.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AtilsonCargoSpa.Pages.Seguimiento
{
    // Acceso público ÚNICAMENTE por token aleatorio temporal entregado al conductor.
    // No hay listado de sesiones ni posibilidad de buscar otros bookings por ID.
    public class CamionModel : PageModel
    {
        private readonly SeguimientoCamionService _gps;

        public CamionModel(SeguimientoCamionService gps) => _gps = gps;

        public bool EnlaceValido { get; private set; }
        public string Token { get; private set; } = "";
        public string Booking { get; private set; } = "";
        public DateTimeOffset Expira { get; private set; }

        public IActionResult OnGet(string? token)
        {
            Response.Headers["Cache-Control"] = "no-store, private";
            Response.Headers["Referrer-Policy"] = "no-referrer";
            Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
            var sesion = _gps.ObtenerEnlace(token);
            if (sesion == null) return Page();
            Token = sesion.Token;
            Booking = sesion.Booking;
            Expira = sesion.Expira;
            EnlaceValido = true;
            return Page();
        }

        // Solo acepta ubicación con permiso voluntario; ASP.NET valida el token
        // anti-CSRF del formulario y el token secreto de la sesión GPS.
        // El navegador envía coordenadas con punto decimal (formato JavaScript).
        // En servidores con cultura es-CL el binder de double puede interpretar
        // "-33.0458" como un número incorrecto. Leer cadenas y convertir SIEMPRE
        // con InvariantCulture evita rechazar posiciones GPS válidas.
        public IActionResult OnPostActualizar(
            string? token, string? lat, string? lon,
            string? precisionMetros, string? velocidadMetrosPorSegundo)
        {
            Response.Headers["Cache-Control"] = "no-store";

            bool Coordenada(string? valor, out double numero) =>
                double.TryParse(valor, NumberStyles.Float, CultureInfo.InvariantCulture, out numero);

            double? Opcional(string? valor) =>
                string.IsNullOrWhiteSpace(valor) ? null :
                Coordenada(valor, out var numero) ? numero : double.NaN;

            if (!Coordenada(lat, out double latitud) || !Coordenada(lon, out double longitud))
                return new JsonResult(new { ok = false, mensaje = "No se recibieron coordenadas GPS válidas." })
                { StatusCode = 400 };

            bool ok = _gps.Actualizar(token, latitud, longitud,
                Opcional(precisionMetros), Opcional(velocidadMetrosPorSegundo));
            return new JsonResult(new
            {
                ok,
                mensaje = ok ? "Ubicación recibida." :
                    "No se pudo registrar la posición. El enlace puede haber vencido o las coordenadas no son válidas."
            })
            { StatusCode = ok ? 200 : 400 };
        }

        public IActionResult OnPostDetener(string? token)
        {
            Response.Headers["Cache-Control"] = "no-store";
            bool ok = _gps.Detener(token);
            return new JsonResult(new { ok, mensaje = ok ? "Seguimiento detenido." : "Enlace vencido." })
            { StatusCode = ok ? 200 : 400 };
        }
    }
}
