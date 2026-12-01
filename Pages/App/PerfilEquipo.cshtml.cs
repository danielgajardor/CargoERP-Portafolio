using System;
using System.Linq;
using System.Threading.Tasks;
using AtilsonCargoSpa.Models;
using AtilsonCargoSpa.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtilsonCargoSpa.Pages.App
{
    public class PerfilEquipoModel : PageModel
    {
        private readonly AtilsonContext _db;
        private readonly PresenciaEquipoService _presencia;
        public PerfilEquipoModel(AtilsonContext db, PresenciaEquipoService presencia) { _db = db; _presencia = presencia; }

        public Usuario? Persona { get; private set; }
        public PerfilUsuario? Perfil { get; private set; }
        public bool EsYo { get; private set; }
        public PresenciaEquipoService.Estado? Estado { get; private set; }

        public async Task<IActionResult> OnGetAsync(int id)
        {
            Persona = await _db.Usuarios.AsNoTracking().FirstOrDefaultAsync(u =>
                u.Id == id && u.Activo == 1 && u.Rol != "Cliente");
            if (Persona == null) return NotFound();
            Perfil = await _db.PerfilesUsuario.AsNoTracking().FirstOrDefaultAsync(p => p.IdUsuario == id);
            var correo = PerfilUsuarioService.CorreoDe(User);
            EsYo = string.Equals(correo, Persona.Correo, StringComparison.OrdinalIgnoreCase);
            var estados = await _presencia.EstadosAsync(new[] { id });
            Estado = estados[id];
            return Page();
        }
    }
}
