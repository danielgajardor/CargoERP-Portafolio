using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using AtilsonCargoSpa.Models;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System;

namespace AtilsonCargoSpa.Pages.Operaciones
{
    public class MaritimoModel : PageModel
    {
        private readonly AtilsonContext _context;

        public MaritimoModel(AtilsonContext context)
        {
            _context = context;
        }

        public IList<Operacione> Operaciones { get; set; } = default!;

        [BindProperty(SupportsGet = true)]
        public string? SearchString { get; set; }
        [BindProperty(SupportsGet = true)]
        public int Pagina { get; set; } = 1;
        public const int TamanoPagina = 20;
        public int TotalOperaciones { get; set; }
        public int TotalPaginas { get; set; }
        public Dictionary<int, int> DocumentosAdicionalesPorOperacion { get; set; } = new();
        [BindProperty(SupportsGet = true)]
        public string? Filtro { get; set; }
        public List<AtilsonCargoSpa.Helpers.PanelServicioHelper.Kpi> Kpis { get; set; } = new();

        public async Task OnGetAsync()
        {
            int[] serviciosMaritimos = { 1, 2, 3, 5, 8, 9, 10, 12 };

            var query = _context.Operaciones
                .AsNoTracking()
                .AsSplitQuery()
                .Include(o => o.IdClienteNavigation)
                .Include(o => o.IdNavieraNavigation)
                .Include(o => o.IdViajeNavigation)
                .Include(o => o.IdPuertoOrigenNavigation)
                .Include(o => o.IdPuertoDestinoNavigation)
                .Include(o => o.Unidadestecnicas)
                .Include(o => o.OperacionesTerrestres)
                .Include(o => o.OperacionesDocumentales).ThenInclude(d => d.IdAgenciaAduanaNavigation)
                .Where(o => !o.IsDeleted && !o.EsHistorica && o.IdTipoServicio.HasValue && serviciosMaritimos.Contains(o.IdTipoServicio.Value))
                .AsQueryable();

            if (!string.IsNullOrEmpty(SearchString))
            {
                string s = SearchString.ToLower();
                query = query.Where(o =>
                    (o.NumeroBooking != null && o.NumeroBooking.ToLower().Contains(s)) ||
                    (o.Nave != null && o.Nave.ToLower().Contains(s)) ||
                    (o.IdNavieraNavigation != null && o.IdNavieraNavigation.NombreNaviera != null && o.IdNavieraNavigation.NombreNaviera.ToLower().Contains(s)) ||
                    (o.IdViajeNavigation != null && o.IdViajeNavigation.NumeroViaje != null && o.IdViajeNavigation.NumeroViaje.ToLower().Contains(s)) ||
                    o.OperacionesDocumentales.Any(d => d.NumeroBL != null && d.NumeroBL.ToLower().Contains(s)) ||
                    (o.IdClienteNavigation != null && o.IdClienteNavigation.RazonSocial != null && o.IdClienteNavigation.RazonSocial.ToLower().Contains(s))
                );
            }

            // 20-nov: los indicadores (KPI) se calculan sobre todas las operaciones de la vista
            // y el filtro rápido se aplica antes de paginar.
            var todas = await query.OrderByDescending(o => o.Id).ToListAsync();
            var resultado = AtilsonCargoSpa.Helpers.PanelServicioHelper.Aplicar("maritimo", todas, Filtro, Pagina, TamanoPagina);
            Operaciones = resultado.Pagina;
            TotalOperaciones = resultado.Total;
            TotalPaginas = resultado.TotalPaginas;
            Pagina = resultado.PaginaActual;
            Kpis = resultado.Kpis;
            Filtro = resultado.Filtro;

            // Consulta agregada una vez por página; nunca una consulta por cada tarjeta.
            var idsVisibles = Operaciones.Select(o => o.Id).ToList();
            DocumentosAdicionalesPorOperacion = idsVisibles.Count == 0
                ? new Dictionary<int, int>()
                : await _context.DocumentosAdicionalesOperacion.AsNoTracking()
                    .Where(d => idsVisibles.Contains(d.IdOperacion) && d.RutaArchivo != "" && !d.ClaveDocumento.StartsWith("fs-") && !d.ClaveDocumento.StartsWith("mbl-"))
                    .GroupBy(d => d.IdOperacion)
                    .Select(g => new { Id = g.Key, Total = g.Count() })
                    .ToDictionaryAsync(x => x.Id, x => x.Total);

            // Panel actual es informativo; no requiere catálogos de modal de edición.
        }

        // HANDLER PARA GUARDAR LA EDICIÓN DESDE EL MODAL RÁPIDO
        public async Task<IActionResult> OnPostUpdateMaritimoAsync(int id)
        {
            var opDb = await _context.Operaciones
                .Include(o => o.Unidadestecnicas)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (opDb != null)
            {
                int? polAntesRuta = opDb.IdPuertoOrigen, podAntesRuta = opDb.IdPuertoDestino;
                var fotoNave = AtilsonCargoSpa.Services.FechasNave.De(opDb);
                if (int.TryParse(Request.Form["ModNaviera"], out int idNav)) opDb.IdNaviera = idNav;
                if (int.TryParse(Request.Form["ModPol"], out int idPol)) opDb.IdPuertoOrigen = idPol;
                if (int.TryParse(Request.Form["ModPod"], out int idPod)) opDb.IdPuertoDestino = idPod;
                // nov-2026: si se cambian los puertos, origen y destino no pueden ser del mismo país.
                if ((opDb.IdPuertoOrigen != polAntesRuta || opDb.IdPuertoDestino != podAntesRuta)
                    && await AtilsonCargoSpa.Helpers.PuertosHelper.MismoPaisAsync(_context, opDb.IdPuertoOrigen, opDb.IdPuertoDestino) is string paisRuta)
                {
                    TempData["ToastError"] = AtilsonCargoSpa.Helpers.PuertosHelper.MensajeMismoPais(paisRuta);
                    return RedirectToPage("./Maritimo");
                }

                opDb.TerminalPortuario = Request.Form["ModTerminal"];
                opDb.Nave = Request.Form["ModNave"];
                // La salida del maestro (nov-2026) se conserva solo si sigue siendo la misma nave y viaje.
                await AtilsonCargoSpa.Helpers.ItinerariosHelper.AlinearConNaveAsync(_context, opDb);
                opDb.Transbordo = Request.Form["ModTransbordo"];
                opDb.EstadoLar = Request.Form["ModEstadoLar"];

                opDb.NumeroContenedor = Request.Form["ModNumeroContenedor"];
                if (string.IsNullOrWhiteSpace(opDb.NumeroContenedor)) opDb.NumeroContenedor = null;

                opDb.SelloNaviera = Request.Form["ModSello"];
                if (string.IsNullOrWhiteSpace(opDb.SelloNaviera)) opDb.SelloNaviera = null;

                if (DateTime.TryParse(Request.Form["ModEtd"], out DateTime etd)) opDb.EtdPol = AtilsonCargoSpa.Services.FechasNave.ConservarHora(etd, opDb.EtdPol); else opDb.EtdPol = null;
                if (DateTime.TryParse(Request.Form["ModEta"], out DateTime eta)) opDb.EtaPod = AtilsonCargoSpa.Services.FechasNave.ConservarHora(eta, opDb.EtaPod); else opDb.EtaPod = null;
                if (DateTime.TryParse(Request.Form["ModStacking"], out DateTime stk)) opDb.FechaStacking = stk; else opDb.FechaStacking = null;
                if (DateTime.TryParse(Request.Form["ModCutoff"], out DateTime cut)) opDb.CutOffMatriz = cut; else opDb.CutOffMatriz = null;
                if (DateTime.TryParse(Request.Form["ModLateArrival"], out DateTime lar)) opDb.LateArrival = lar; else opDb.LateArrival = null;

                opDb.ContenedorIngresado = Request.Form.TryGetValue("ModIngresado", out var cIng) && cIng == "true";

                // MAGIA: ACTUALIZAR TODOS LOS CONTENEDORES EXTRAS DESDE EL MODAL
                if (opDb.Unidadestecnicas != null)
                {
                    foreach (var u in opDb.Unidadestecnicas)
                    {
                        if (Request.Form.TryGetValue($"ModExtraCntr_{u.Id}", out var cVal))
                            u.NroContenedor = string.IsNullOrWhiteSpace(cVal) ? null : cVal.ToString();

                        if (Request.Form.TryGetValue($"ModExtraSello_{u.Id}", out var sVal))
                            u.SelloNaviera = string.IsNullOrWhiteSpace(sVal) ? null : sVal.ToString();
                    }
                }

                opDb.FechaModificacion = DateTime.Now;
                opDb.UsuarioModificador = User.Identity?.Name ?? "Sistema";

                await _context.SaveChangesAsync();
                // Fechas de la nave: lo que cambió aquí pasa a la salida y a todos sus bookings.
                var fechasNave = await AtilsonCargoSpa.Services.FechasNave.DesdeBookingAsync(_context, opDb, fotoNave, User.Identity?.Name ?? "Sistema", "Marítimo");
                if (fechasNave.Otros > 0 || fechasNave.CamposSalida.Count > 0) TempData["ToastOk"] = "Gestión guardada." + fechasNave.Mensaje();
            }
            return RedirectToPage("./Maritimo");
        }

        public async Task<IActionResult> OnPostDeleteAsync(int? id)
        {
            if (id == null) return NotFound();
            // Bookings cancelados: nunca se eliminan (minuta Roleos/Cancelaciones oct-2026).
            if (await AtilsonCargoSpa.Helpers.BookingCanceladoHelper.EstaCanceladoAsync(_context, id.Value)) return RedirectToPage("./Maritimo");
            var operacion = await _context.Operaciones.FindAsync(id);
            if (operacion != null)
            {
                operacion.IsDeleted = true;
                await _context.SaveChangesAsync();
            }
            return RedirectToPage("./Maritimo");
        }
    }
}