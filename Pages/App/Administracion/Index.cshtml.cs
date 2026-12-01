using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AtilsonCargoSpa.Models;
using AtilsonCargoSpa.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtilsonCargoSpa.Pages.App.Administracion
{
    /// <summary>
    /// Centro administrativo: acceso a las herramientas existentes, sin duplicar
    /// los formularios ni las acciones de permisos, registros o cuentas del equipo.
    /// La carpeta usa la política SoloAdmin de Program.cs.
    /// </summary>
    public class IndexModel : PageModel
    {
        private readonly AtilsonContext _context;
        private readonly PresenciaEquipoService _presencia;
        public IndexModel(AtilsonContext context, PresenciaEquipoService presencia)
        {
            _context = context;
            _presencia = presencia;
        }

        public int UsuariosActivos { get; private set; }
        public int UsuariosEnLinea { get; private set; }
        public int SolicitudesClientesPendientes { get; private set; }
        public int SolicitudesEquipoPendientes { get; private set; }
        public List<HistorialCambiosComercial> UltimosCambios { get; private set; } = new();
        public bool FaltaHistorial { get; private set; }
        public bool FaltaSolicitudesEquipo { get; private set; }

        public async Task OnGetAsync()
        {
            var ids = await _context.Usuarios.AsNoTracking()
                .Where(x => x.Activo == 1 && x.Rol != "Cliente")
                .Select(x => x.Id).ToListAsync();
            UsuariosActivos = ids.Count;
            var estados = await _presencia.EstadosAsync(ids);
            UsuariosEnLinea = estados.Values.Count(x => x.EnLinea);
            SolicitudesClientesPendientes = await _context.SolicitudesRegistroCliente.AsNoTracking()
                .CountAsync(x => x.Estado == SolicitudRegistroCliente.EstadoPendiente);
            try
            {
                SolicitudesEquipoPendientes = await _context.SolicitudesRegistroEquipo.AsNoTracking()
                    .CountAsync(x => x.Estado == SolicitudRegistroEquipo.EstadoPendiente);
            }
            catch { FaltaSolicitudesEquipo = true; }
            try
            {
                UltimosCambios = await _context.HistorialCambiosComercial.AsNoTracking()
                    .Where(x => x.TipoEntidad.StartsWith("Maestro:"))
                    .OrderByDescending(x => x.FechaCambio).ThenByDescending(x => x.Id)
                    .Take(12).ToListAsync();
            }
            catch { FaltaHistorial = true; }
        }
    }
}