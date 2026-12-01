using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using AtilsonCargoSpa.Models;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System;
using AtilsonCargoSpa.Services;

namespace AtilsonCargoSpa.Pages.Operaciones
{
    public class TransporteModel : PageModel
    {
        private readonly AtilsonContext _context;
        private readonly EmailService _emailService;

        public TransporteModel(AtilsonContext context, EmailService emailService)
        {
            _context = context;
            _emailService = emailService;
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
            int[] serviciosTerrestres = { 1, 2, 4, 6, 8, 9, 11, 13 };

            var query = _context.Operaciones
                .AsNoTracking()
                .AsSplitQuery()
                .Include(o => o.IdClienteNavigation)
                .Include(o => o.IdNavieraNavigation)
                .Include(o => o.IdPuertoOrigenNavigation)
                .Include(o => o.IdPuertoDestinoNavigation)
                .Include(o => o.OperacionesTerrestres)
                .Include(o => o.Unidadestecnicas)
                .Include(o => o.OperacionesDocumentales).ThenInclude(d => d.IdAgenciaAduanaNavigation)
                .Where(o => !o.IsDeleted && !o.EsHistorica && o.IdTipoServicio.HasValue && serviciosTerrestres.Contains(o.IdTipoServicio.Value))
                .AsQueryable();

            if (!string.IsNullOrEmpty(SearchString))
            {
                string s = SearchString.ToLower();
                query = query.Where(o =>
                    (o.NumeroBooking != null && o.NumeroBooking.ToLower().Contains(s)) ||
                    o.OperacionesTerrestres.Any(t => t.EmpresaTransporte != null && t.EmpresaTransporte.ToLower().Contains(s)) ||
                    o.OperacionesTerrestres.Any(t => (t.NombreConductor != null && t.NombreConductor.ToLower().Contains(s)) ||
                        (t.Patente != null && t.Patente.ToLower().Contains(s)) || (t.PlantaCarga != null && t.PlantaCarga.ToLower().Contains(s)) ||
                        (t.DepositoRetiro != null && t.DepositoRetiro.ToLower().Contains(s))) ||
                    (o.IdClienteNavigation != null && o.IdClienteNavigation.RazonSocial != null && o.IdClienteNavigation.RazonSocial.ToLower().Contains(s))
                );
            }

            // 20-nov: los indicadores (KPI) se calculan sobre todas las operaciones de la vista
            // y el filtro rápido se aplica antes de paginar.
            var todas = await query.OrderByDescending(o => o.Id).ToListAsync();
            var resultado = AtilsonCargoSpa.Helpers.PanelServicioHelper.Aplicar("transporte", todas, Filtro, Pagina, TamanoPagina);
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
        }

        public async Task<IActionResult> OnPostUpdateTransporteAsync(int id)
        {
            var opDb = await _context.Operaciones
                .Include(o => o.OperacionesTerrestres)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (opDb != null)
            {
                var terrDb = opDb.OperacionesTerrestres.FirstOrDefault();
                if (terrDb == null)
                {
                    terrDb = new OperacionesTerrestre
                    {
                        FechaCreacion = DateTime.Now,
                        UsuarioCreador = User.Identity?.Name ?? "Sistema",
                        Activo = true
                    };
                    opDb.OperacionesTerrestres.Add(terrDb);
                }

                terrDb.EmpresaTransporte = Request.Form["ModEmpresa"];
                terrDb.RutTransporte = Request.Form["ModRut"];
                terrDb.CorreoTransporte = Request.Form["ModCorreo"];
                terrDb.NombreConductor = Request.Form["ModConductor"];
                terrDb.TelefonoConductor = Request.Form["ModTelefono"];
                terrDb.Patente = Request.Form["ModPatente"];
                terrDb.TipoUnidadTransporte = Request.Form["ModTipoUnidad"];
                terrDb.DepositoRetiro = Request.Form["ModDeposito"];
                terrDb.PlantaCarga = Request.Form["ModPlanta"];
                terrDb.ZonaEmbarque = Request.Form["ModZona"];
                terrDb.LinkTracking = Request.Form["ModTracking"];

                if (DateTime.TryParse(Request.Form["ModFechaCarga"], out DateTime dtCarga)) terrDb.FechaCarga = dtCarga; else terrDb.FechaCarga = null;
                if (DateTime.TryParse(Request.Form["ModLlegadaPlanta"], out DateTime dtInPlanta)) terrDb.LlegadaPlanta = dtInPlanta; else terrDb.LlegadaPlanta = null;
                if (DateTime.TryParse(Request.Form["ModSalidaPlanta"], out DateTime dtOutPlanta)) terrDb.SalidaPlanta = dtOutPlanta; else terrDb.SalidaPlanta = null;
                if (DateTime.TryParse(Request.Form["ModLlegadaPuerto"], out DateTime dtInPuerto)) terrDb.LlegadaPuerto = dtInPuerto; else terrDb.LlegadaPuerto = null;
                if (DateTime.TryParse(Request.Form["ModSalidaPuerto"], out DateTime dtOutPuerto)) terrDb.SalidaPuerto = dtOutPuerto; else terrDb.SalidaPuerto = null;

                terrDb.SorteoEscaner = Request.Form.TryGetValue("ModEscaner", out var eScan) && eScan == "true";

                opDb.FechaModificacion = DateTime.Now;
                opDb.UsuarioModificador = User.Identity?.Name ?? "Sistema";

                await _context.SaveChangesAsync();
                TempData["SuccessMsg"] = "Datos de logística guardados exitosamente.";
            }
            return RedirectToPage("./Transporte");
        }

        // ====================================================================
        // GESTOR UNIFICADO DE CORREOS (SOLICITUD, PRELIMINAR, COMPLETA)
        // ====================================================================
        public async Task<IActionResult> OnPostSendCorreosTransporteAsync(int idOperacion, string tipoCorreo, string destinatario, string cc, string asunto, string cuerpo, int? idUnidadTecnica)
        {
            try
            {
                // 18-nov: mismo recuadro que en el Detalle, con el título según el correo.
                string htmlCuerpo = AtilsonCargoSpa.Services.CorreoComun.Envolver(tipoCorreo, cuerpo ?? "");

                if (string.IsNullOrWhiteSpace(destinatario))
                {
                    TempData["ErrorMsg"] = "No se puede enviar: falta el correo del destinatario.";
                    return RedirectToPage("./Transporte");
                }
                if (tipoCorreo == "solicitud" && (cuerpo ?? "").Contains(AtilsonCargoSpa.Services.CorreoTransporte.MarcaTarifa))
                {
                    TempData["ErrorMsg"] = "No se envió: falta la tarifa pactada con el transportista en el correo.";
                    return RedirectToPage("./Transporte");
                }

                var opDb = await _context.Operaciones
                    .Include(o => o.OperacionesTerrestres)
                    .FirstOrDefaultAsync(o => o.Id == idOperacion);

                // 18-nov: la solicitud al transportista lleva el booking adjunto.
                var terrUnidad = opDb?.OperacionesTerrestres.FirstOrDefault(x => x.IdUnidadTecnica == idUnidadTecnica)
                                 ?? opDb?.OperacionesTerrestres.FirstOrDefault();
                var adjuntos = new List<(string NombreArchivo, byte[] Contenido, string TipoMime)>();
                if (tipoCorreo == "solicitud" && !string.IsNullOrWhiteSpace(terrUnidad?.RutaBookingTransporte))
                {
                    string webRoot = HttpContext.RequestServices.GetRequiredService<IWebHostEnvironment>().WebRootPath;
                    string rutaFisica = System.IO.Path.Combine(webRoot, terrUnidad!.RutaBookingTransporte!.TrimStart('/').Replace('/', System.IO.Path.DirectorySeparatorChar));
                    if (System.IO.File.Exists(rutaFisica))
                    {
                        string ext = System.IO.Path.GetExtension(rutaFisica);
                        string mime = ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase) ? "application/pdf" : "application/octet-stream";
                        adjuntos.Add(("Booking_BK_" + (opDb!.NumeroBooking ?? "SN").Trim().ToUpperInvariant() + ext, await System.IO.File.ReadAllBytesAsync(rutaFisica), mime));
                    }
                }

                await _emailService.EnviarCorreoAsync(destinatario, asunto, htmlCuerpo, cc, adjuntos.Count > 0 ? adjuntos : null);

                if (opDb != null)
                {
                    var terrDb = terrUnidad;
                    if (terrDb == null)
                    {
                        terrDb = new OperacionesTerrestre { FechaCreacion = DateTime.Now, UsuarioCreador = User.Identity?.Name ?? "Sistema", Activo = true };
                        opDb.OperacionesTerrestres.Add(terrDb);
                    }

                    // Lógica de Estados y Alertas
                    if (tipoCorreo == "solicitud" || tipoCorreo == "preliminar")
                    {
                        terrDb.SolicitudEnviada = true; // Activa la alerta roja visual "Falta Asignación Completa"
                    }
                    else if (tipoCorreo == "completa")
                    {
                        terrDb.SolicitudEnviada = true;
                        terrDb.AsignacionEnviada = true; // Apaga la alerta roja, el proceso fue completado
                    }

                    opDb.FechaModificacion = DateTime.Now;
                    await _context.SaveChangesAsync();
                }

                string tipoFormat = tipoCorreo == "solicitud" ? "Solicitud al Proveedor" : (tipoCorreo == "preliminar" ? "Asignación Preliminar" : "Asignación Completa");
                TempData["SuccessMsg"] = $"Correo de <strong>{tipoFormat}</strong> procesado y registrado con éxito.";
            }
            catch (Exception ex)
            {
                TempData["ErrorMsg"] = $"No se pudo enviar el correo. Revisa la configuración SMTP y el destinatario. ({ex.Message})";
            }
            return RedirectToPage("./Transporte");
        }

        public async Task<IActionResult> OnPostDeleteAsync(int? id)
        {
            if (id == null) return NotFound();
            // Bookings cancelados: nunca se eliminan (minuta Roleos/Cancelaciones oct-2026).
            if (await AtilsonCargoSpa.Helpers.BookingCanceladoHelper.EstaCanceladoAsync(_context, id.Value)) return RedirectToPage("./Transporte");
            var operacion = await _context.Operaciones.FindAsync(id);
            if (operacion != null) { operacion.IsDeleted = true; await _context.SaveChangesAsync(); }
            return RedirectToPage("./Transporte");
        }
    }
}