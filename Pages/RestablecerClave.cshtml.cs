using System;
using System.Threading.Tasks;
using AtilsonCargoSpa.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace AtilsonCargoSpa.Pages
{
    [AllowAnonymous]
    public class RestablecerClaveModel : PageModel
    {
        private readonly RecuperacionClaveService _recuperacion;
        public RestablecerClaveModel(RecuperacionClaveService recuperacion) => _recuperacion = recuperacion;

        [BindProperty] public string? Token { get; set; }
        [BindProperty] public string? Nueva { get; set; }
        [BindProperty] public string? Confirmar { get; set; }
        public bool Exito { get; private set; }
        public bool TokenEnUrl { get; private set; }
        public string? Error { get; private set; }

        public async Task OnGetAsync(string? token)
        {
            Response.Headers["Cache-Control"] = "no-store";
            Response.Headers["Referrer-Policy"] = "no-referrer";
            Token = token;
            TokenEnUrl = !string.IsNullOrWhiteSpace(token);
            if (TokenEnUrl && !await _recuperacion.TokenValidoAsync(token))
                Error = "El enlace venció, ya fue utilizado o no es válido. Solicita uno nuevo.";
        }

        public async Task<IActionResult> OnPostAsync()
        {
            Response.Headers["Cache-Control"] = "no-store";
            Response.Headers["Referrer-Policy"] = "no-referrer";
            TokenEnUrl = false;
            var resultado = await _recuperacion.RestablecerAsync(Token, Nueva, Confirmar);
            if (resultado.Ok)
            {
                Exito = true;
                // No conservar claves ni token en propiedades enviadas a la vista.
                Token = null; Nueva = null; Confirmar = null;
            }
            else Error = resultado.Mensaje;
            return Page();
        }
    }
}
