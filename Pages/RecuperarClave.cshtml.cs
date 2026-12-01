using System;
using System.Threading.Tasks;
using AtilsonCargoSpa.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AtilsonCargoSpa.Pages
{
    [AllowAnonymous]
    public class RecuperarClaveModel : PageModel
    {
        private readonly RecuperacionClaveService _recuperacion;
        public RecuperarClaveModel(RecuperacionClaveService recuperacion) => _recuperacion = recuperacion;

        [BindProperty] public string? Correo { get; set; }
        [TempData] public string? Aviso { get; set; }
        public string? Error { get; set; }

        public void OnGet()
        {
            Response.Headers["Cache-Control"] = "no-store";
            Response.Headers["Referrer-Policy"] = "no-referrer";
        }

        public async Task<IActionResult> OnPostAsync()
        {
            Response.Headers["Cache-Control"] = "no-store";
            string correo = (Correo ?? "").Trim();
            if (correo.Length == 0 || correo.Length > 100 || !correo.Contains('@'))
            {
                Error = "Escribe una dirección de correo válida.";
                return Page();
            }

            await _recuperacion.SolicitarAsync(correo, HttpContext.Connection.RemoteIpAddress?.ToString());
            // Nunca confirmar si un correo está registrado o activo.
            Aviso = "Si existe una cuenta activa con ese correo y el servicio de envío está disponible, recibirás instrucciones para restablecer la contraseña. Revisa también spam.";
            return RedirectToPage();
        }
    }
}
