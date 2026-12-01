using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using AtilsonCargoSpa.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AtilsonCargoSpa.Services
{
    /// <summary>
    /// Presencia estimada por actividad en pestañas visibles; no implica conexión WebSocket permanente.
    /// Ventana: 5 minutos. El cliente hace latidos cada 60 segundos solo cuando está visible.
    /// </summary>
    public class PresenciaEquipoService
    {
        public static readonly TimeSpan Ventana = TimeSpan.FromMinutes(5);
        private readonly AtilsonContext _db;
        private readonly ILogger<PresenciaEquipoService> _logger;

        public PresenciaEquipoService(AtilsonContext db, ILogger<PresenciaEquipoService> logger)
        {
            _db = db;
            _logger = logger;
        }

        public record Estado(int IdUsuario, bool EnLinea, DateTime? UltimaActividad);

        public async Task LatidoAsync(ClaimsPrincipal principal)
        {
            if (principal.Identity?.IsAuthenticated != true || principal.IsInRole("Cliente")) return;
            string? correo = PerfilUsuarioService.CorreoDe(principal)?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(correo)) return;
            int? id = await _db.Usuarios.AsNoTracking()
                .Where(u => u.Correo.ToLower() == correo && u.Rol != "Cliente" && u.Activo == 1)
                .Select(u => (int?)u.Id).FirstOrDefaultAsync();
            if (id == null) return;
            DateTime ahora = DateTime.Now;

            // Un único UPDATE sin SELECT, y el primer acceso inserta solo si no existe.
            int n = await _db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE dbo.PresenciaUsuarios SET UltimaActividad = {ahora} WHERE IdUsuario = {id.Value}");
            if (n > 0) return;
            try
            {
                await _db.Database.ExecuteSqlInterpolatedAsync(
                    $"INSERT INTO dbo.PresenciaUsuarios (IdUsuario, UltimaActividad) SELECT {id.Value}, {ahora} WHERE NOT EXISTS (SELECT 1 FROM dbo.PresenciaUsuarios WHERE IdUsuario = {id.Value})");
            }
            catch (Exception ex)
            {
                // Dos pestañas pueden enviar el primer latido a la vez: la PK evita duplicados.
                _logger.LogDebug(ex, "Presencia: inserción simultánea para el usuario {Id}", id);
            }
        }

        public async Task<Dictionary<int, Estado>> EstadosAsync(IEnumerable<int> ids)
        {
            var lista = ids.Distinct().ToList();
            if (lista.Count == 0) return new();
            var ultimo = await _db.PresenciaUsuarios.AsNoTracking()
                .Where(x => lista.Contains(x.IdUsuario))
                .ToDictionaryAsync(x => x.IdUsuario, x => x.UltimaActividad);
            DateTime ahora = DateTime.Now;
            return lista.ToDictionary(id => id, id =>
            {
                bool existe = ultimo.TryGetValue(id, out DateTime fecha);
                return new Estado(id, existe && fecha >= ahora.Subtract(Ventana) && fecha <= ahora.AddSeconds(30), existe ? fecha : null);
            });
        }
    }
}
