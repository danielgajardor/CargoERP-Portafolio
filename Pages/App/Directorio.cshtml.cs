using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AtilsonCargoSpa.Models;
using AtilsonCargoSpa.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtilsonCargoSpa.Pages.App
{
    // Directorio del equipo (oct-2026): quién es quién y cómo contactarlo.
    // Foto, cargo y teléfono los completa cada persona en Mi perfil.
    public class DirectorioModel : PageModel
    {
        private readonly AtilsonContext _context;
        private readonly PresenciaEquipoService _presencia;
        public DirectorioModel(AtilsonContext context, PresenciaEquipoService presencia) { _context = context; _presencia = presencia; }

        public record Persona(Usuario Usuario, PerfilUsuario? Perfil, PresenciaEquipoService.Estado Estado);
        public int TotalEnLinea { get; private set; }
        public int TotalDesconectados { get; private set; }
        public List<Persona> Personas { get; private set; } = new();
        public bool FaltaScript { get; private set; }
        /// <summary>Id de quien mira el directorio (para no ofrecerle escribirse a sí mismo).</summary>
        public int IdYo { get; private set; }

        public async Task OnGetAsync()
        {
            var usuarios = await _context.Usuarios.AsNoTracking()
                .Where(u => u.Rol != "Cliente" && u.Activo == 1)
                .OrderBy(u => u.NombreCompleto).ToListAsync();
            string? correo = PerfilUsuarioService.CorreoDe(User)?.ToLower();
            IdYo = usuarios.FirstOrDefault(u => u.Correo.ToLower() == correo)?.Id ?? 0;
            var perfiles = new Dictionary<int, PerfilUsuario>();
            try
            {
                var ids = usuarios.Select(u => u.Id).ToList();
                perfiles = (await _context.PerfilesUsuario.AsNoTracking().Where(p => ids.Contains(p.IdUsuario)).ToListAsync())
                    .GroupBy(p => p.IdUsuario).ToDictionary(g => g.Key, g => g.First());
            }
            catch
            {
                FaltaScript = true; // Sql/2026-10_perfiles_soporte.sql aún no se corre
            }
            var estados = await _presencia.EstadosAsync(usuarios.Select(u => u.Id));
            Personas = usuarios.Select(u =>
            {
                perfiles.TryGetValue(u.Id, out var p);
                return new Persona(u, p, estados[u.Id]);
            }).OrderByDescending(p => p.Estado.EnLinea).ThenBy(p => p.Usuario.NombreCompleto).ToList();
            TotalEnLinea = Personas.Count(p => p.Estado.EnLinea);
            TotalDesconectados = Personas.Count - TotalEnLinea;
        }
        public async Task<IActionResult> OnPostLatidoAsync()
        {
            await _presencia.LatidoAsync(User);
            return new JsonResult(new { ok = true });
        }

        public async Task<IActionResult> OnGetEstadosAsync()
        {
            var usuarios = await _context.Usuarios.AsNoTracking()
                .Where(u => u.Rol != "Cliente" && u.Activo == 1)
                .Select(u => u.Id).ToListAsync();
            var estados = await _presencia.EstadosAsync(usuarios);
            return new JsonResult(new
            {
                total = usuarios.Count,
                enLinea = estados.Values.Count(e => e.EnLinea),
                estados = estados.Values
            });
        }
    }
}
