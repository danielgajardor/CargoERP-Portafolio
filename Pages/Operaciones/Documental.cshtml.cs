using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using AtilsonCargoSpa.Models;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System;

namespace AtilsonCargoSpa.Pages.Operaciones
{
    public class DocumentalModel : PageModel
    {
        private readonly AtilsonContext _context;

        public DocumentalModel(AtilsonContext context)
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
        /// <summary>20-nov: filtro por modalidad: sag, sernapesca o ninguna (vacío = todas).</summary>
        [BindProperty(SupportsGet = true)]
        public string? Modalidad { get; set; }
        public List<AtilsonCargoSpa.Helpers.PanelServicioHelper.Kpi> Kpis { get; set; } = new();

        /// <summary>1-dic: apuntes por operación visible y total de notas activas (tarjeta «Notas»).</summary>
        public Dictionary<int, List<AtilsonCargoSpa.Helpers.NotasDocumental.Item>> NotasPorOperacion { get; set; } = new();
        public int NotasActivas { get; set; }

        public async Task OnGetAsync()
        {
            int[] serviciosDoc = { 1, 3, 4, 7, 8, 10, 11, 14 };

            var query = _context.Operaciones
                .AsNoTracking()
                .AsSplitQuery()
                .Include(o => o.IdClienteNavigation)
                .Include(o => o.OperacionesDocumentales).ThenInclude(d => d.IdAgenciaAduanaNavigation)
                .Include(o => o.OperacionesTerrestres)
                .Include(o => o.IdNavieraNavigation)
                .Include(o => o.IdPuertoOrigenNavigation)
                .Include(o => o.IdPuertoDestinoNavigation)
                .Include(o => o.Unidadestecnicas)
                .Where(o => !o.IsDeleted && !o.EsHistorica && o.IdTipoServicio.HasValue && serviciosDoc.Contains(o.IdTipoServicio.Value))
                .AsQueryable();

            if (!string.IsNullOrEmpty(SearchString))
            {
                string s = SearchString.ToLower();
                query = query.Where(o =>
                    (o.NumeroBooking != null && o.NumeroBooking.ToLower().Contains(s)) ||
                    (o.IdClienteNavigation != null && o.IdClienteNavigation.RazonSocial != null && o.IdClienteNavigation.RazonSocial.ToLower().Contains(s)) ||
                    o.OperacionesDocumentales.Any(d => d.DusDin != null && d.DusDin.ToLower().Contains(s)) ||
                    o.OperacionesDocumentales.Any(d => d.AgenciaAduana != null && d.AgenciaAduana.ToLower().Contains(s)) ||
                    o.OperacionesDocumentales.Any(d => d.IdAgenciaAduanaNavigation != null && d.IdAgenciaAduanaNavigation.NombreAgencia.ToLower().Contains(s))
                );
            }

            // 20-nov: los indicadores (KPI) se calculan sobre todas las operaciones de la vista
            // y el filtro rápido se aplica antes de paginar.
            var todas = await query.OrderByDescending(o => o.Id).ToListAsync();
            Modalidad = Modalidad?.Trim().ToLowerInvariant() switch { "sag" => "sag", "sernapesca" => "sernapesca", "ninguna" => "ninguna", _ => null };
            if (Modalidad != null)
            {
                bool Es(Operacione o, string m)
                {
                    bool serna = o.OperacionesDocumentales.Any(x => x.AplicaSernapesca), sag = o.OperacionesDocumentales.Any(x => x.AplicaSag);
                    return m switch { "sag" => sag, "sernapesca" => serna, _ => !sag && !serna };
                }
                todas = todas.Where(o => Es(o, Modalidad)).ToList();
            }
            var resultado = AtilsonCargoSpa.Helpers.PanelServicioHelper.Aplicar("documental", todas, Filtro, Pagina, TamanoPagina);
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

            var (notas, _) = await AtilsonCargoSpa.Services.NotasDocumentalConsulta.TodasAsync(_context);
            NotasActivas = notas.Count(n => !n.Archivada);
            NotasPorOperacion = notas.Where(n => idsVisibles.Contains(n.IdOperacion))
                .GroupBy(n => n.IdOperacion)
                .ToDictionary(g => g.Key, g => AtilsonCargoSpa.Helpers.NotasDocumental.Ordenar(g).ToList());
        }

        // HANDLER PARA GUARDAR LA EDICIÓN DESDE EL MODAL RÁPIDO DOCUMENTAL
        public async Task<IActionResult> OnPostUpdateDocumentalAsync(int id)
        {
            var opDb = await _context.Operaciones
                .Include(o => o.OperacionesDocumentales)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (opDb != null)
            {
                var docDb = opDb.OperacionesDocumentales.FirstOrDefault();
                if (docDb == null)
                {
                    docDb = new OperacionesDocumentale
                    {
                        FechaCreacion = DateTime.Now,
                        UsuarioCreador = User.Identity?.Name ?? "Sistema",
                        Activo = true
                    };
                    opDb.OperacionesDocumentales.Add(docDb);
                }

                // Actualizar campos documentales desde el Modal
                docDb.AgenciaAduana = Request.Form["ModAgencia"];
                docDb.DusDin = Request.Form["ModDus"];
                docDb.EstadoDocumental = Request.Form["ModEstadoDoc"];

                docDb.MatrizPresentada = Request.Form.TryGetValue("ModMatriz", out var mVal) && mVal == "true";
                docDb.GuiaVisado = Request.Form.TryGetValue("ModVisado", out var vVal) && vVal == "true";
                docDb.ExtensionDocumental = Request.Form.TryGetValue("ModExtension", out var eVal) && eVal == "true";

                opDb.FechaModificacion = DateTime.Now;
                opDb.UsuarioModificador = User.Identity?.Name ?? "Sistema";

                await _context.SaveChangesAsync();
            }
            return RedirectToPage("./Documental");
        }

        public async Task<IActionResult> OnPostDeleteAsync(int? id)
        {
            if (id == null) return NotFound();
            // Bookings cancelados: nunca se eliminan (minuta Roleos/Cancelaciones oct-2026).
            if (await AtilsonCargoSpa.Helpers.BookingCanceladoHelper.EstaCanceladoAsync(_context, id.Value)) return RedirectToPage("./Documental");
            var operacion = await _context.Operaciones.FindAsync(id);
            if (operacion != null) { operacion.IsDeleted = true; await _context.SaveChangesAsync(); }
            return RedirectToPage("./Documental");
        }
    }
}