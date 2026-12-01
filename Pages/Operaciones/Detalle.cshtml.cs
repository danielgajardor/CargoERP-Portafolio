using AtilsonCargoSpa.Models;
using AtilsonCargoSpa.Services;
using Microsoft.Extensions.DependencyInjection;
using AtilsonCargoSpa.Helpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.IO;
using System.IO.Compression;
using Microsoft.AspNetCore.Hosting;


namespace AtilsonCargoSpa.Pages.Operaciones
{
    // NOTA (auditoría oct-2026): este archivo comparte ~20 handlers "OnPost*" de nombre
    // idéntico con Pages/Operaciones/Index.cshtml.cs. Se revisó línea por línea cada par —
    // ver la nota completa en IndexModel (Pages/Operaciones/Index.cshtml.cs) para el detalle
    // de qué se encontró y por qué la unificación real queda pendiente para una sesión con
    // compilador disponible.
    public class DetalleModel : PageModel, AtilsonCargoSpa.Models.IOperacionesConsultaPageModel
    {
        private readonly AtilsonContext _context;
        private readonly FinanzasSyncService _finanzasSync;

        private readonly IWebHostEnvironment _env;
        private readonly EmailService _emailService;
        private readonly ILogger<DetalleModel> _logger;
        private readonly AtilsonCargoSpa.Services.SeguimientoCamionService _seguimientoGps;

        public List<SelectListItem> ListaCadenasAlmacen { get; set; } = new();
        public List<ConductorAutoDto> ChoferesHistorialAlmacen { get; set; } = new();

        public class ConductorAutoDto
        {
            public string? Nombre { get; set; }
            public string? Rut { get; set; }
            public string? Telefono { get; set; }
            public string? Patente { get; set; }
        }
        public DetalleModel(AtilsonContext context, FinanzasSyncService finanzasSync, IWebHostEnvironment env, EmailService emailService, ILogger<DetalleModel> logger, AtilsonCargoSpa.Services.SeguimientoCamionService seguimientoGps)
        {
            _context = context;
            _finanzasSync = finanzasSync;
            _env = env;
            _emailService = emailService;
            _logger = logger;
            _seguimientoGps = seguimientoGps;
        }

        public Operacione Op { get; set; } = default!;
        public List<AgenciasAduana> AgenciasAduanasDocumental { get; set; } = new();
        public List<DocumentoAdicionalOperacion> DocumentosAdicionales { get; set; } = new();
        public List<NotaInternaOperacion> NotasInternas { get; set; } = new();
        public bool NotasHabilitadas { get; set; } = true;

        public bool ReqMaritimo { get; set; }
        public bool ReqTerrestre { get; set; }
        public bool ReqDocumental { get; set; }
        public bool ReqMatriz { get; set; }
        public string NombreServicio { get; set; } = "";

        // Mismo criterio que IndexModel.OperacionCerradaPorRetiro — con varios
        // contenedores, todos deben tener su FechaRetiroDestino registrada.
        public bool OperacionCerrada { get; set; }
        public DateTime? FechaCierreMasReciente { get; set; }

        // Acuerdo Collect que aplica a este booking (oct-2026): naviera y cliente.
        public TarifaCollect? AcuerdoCollectNaviera { get; set; }
        public TarifaCollect? AcuerdoCollectCliente { get; set; }

        // Costo sugerido para la próxima Corrección de BL (catálogo de la naviera).
        public RecargoNavieraHelper.SugerenciaRecargo? SugerenciaCorreccionBl { get; set; }

        // Tarifas de penalidad (Roleo / Cancelación / No-Show) de Comercial para la naviera
        // del booking (nov-2026). Las usa el modal "Registrar Roleo / Cancelación / No Show".
        public Dictionary<string, RecargoNavieraHelper.SugerenciaRecargo?> TarifasPenalidad { get; set; } = new();

        /// <summary>Archivo de respaldo de la última reapertura (si se adjuntó).</summary>
        public (string Ruta, string Nombre)? RespaldoReapertura { get; set; }

        // GPS opcional para el transporte del booking. Solo accesible desde el
        // detalle interno autenticado; el conductor utiliza el enlace secreto público.
        public async Task<IActionResult> OnPostCrearEnlaceGpsAsync(int id, int? unidad)
        {
            var op = await _context.Operaciones.AsNoTracking()
                .Include(o => o.Unidadestecnicas)
                .FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted && !o.EsHistorica);
            if (op == null || (unidad.HasValue && !op.Unidadestecnicas.Any(u => u.Id == unidad.Value)))
                return NotFound();

            var sesion = _seguimientoGps.Crear(op.Id, unidad, op.NumeroBooking);
            Response.Headers["Cache-Control"] = "no-store";
            return new JsonResult(new
            {
                ok = true,
                enlace = Url.Page("/Seguimiento/Camion", null, new { token = sesion.Token }, Request.Scheme),
                expira = sesion.Expira
            });
        }

        public async Task<IActionResult> OnGetUbicacionGpsAsync(int id, int? unidad)
        {
            Response.Headers["Cache-Control"] = "no-store";
            var existe = await _context.Operaciones.AsNoTracking()
                .AnyAsync(o => o.Id == id && !o.IsDeleted && !o.EsHistorica &&
                    (!unidad.HasValue || o.Unidadestecnicas.Any(u => u.Id == unidad.Value)));
            if (!existe) return NotFound();

            var estado = _seguimientoGps.Consultar(id, unidad);
            return new JsonResult(new
            {
                ok = true,
                habilitado = estado.Habilitado,
                enLinea = estado.EnLinea,
                lat = estado.Posicion?.Lat,
                lon = estado.Posicion?.Lon,
                precisionMetros = estado.Posicion?.PrecisionMetros,
                velocidadKmh = estado.Posicion?.VelocidadKmh,
                fechaUtc = estado.Posicion?.FechaUtc,
                expira = estado.Expira
            });
        }

        public async Task<IActionResult> OnPostRevocarEnlaceGpsAsync(int id, int? unidad)
        {
            var existe = await _context.Operaciones.AsNoTracking()
                .AnyAsync(o => o.Id == id && !o.IsDeleted && !o.EsHistorica &&
                    (!unidad.HasValue || o.Unidadestecnicas.Any(u => u.Id == unidad.Value)));
            if (!existe) return NotFound();

            _seguimientoGps.Revocar(id, unidad);
            Response.Headers["Cache-Control"] = "no-store";
            return new JsonResult(new { ok = true });
        }

        public async Task<IActionResult> OnGetAsync(int id)
        {
            var op = await _context.Operaciones
                .AsNoTracking()
                .AsSplitQuery()
                .Where(o => o.Id == id && !o.IsDeleted)
                .Include(o => o.IdClienteNavigation)
                .Include(o => o.IdNavieraNavigation)
                .Include(o => o.IdPuertoOrigenNavigation)
                .Include(o => o.IdPuertoDestinoNavigation)
                .Include(o => o.RoleosCancelaciones)
                .Include(o => o.OperacionesTerrestres)
                .Include(o => o.OperacionesDocumentales)
                .Include(o => o.Unidadestecnicas)
                .Include(o => o.ExtracostosOperacions)
                .Include(o => o.TransaccionesFinancieras)
                .Include(o => o.SolicitudesDesbloqueos)
                .Include(o => o.OperacionesAlmacenamientos)
    .ThenInclude(a => a.IdProveedorNavigation)
.Include(o => o.GestionTransbordo)
.FirstOrDefaultAsync();

            if (op == null) return NotFound();

            Op = op;
            DocumentosAdicionales = await _context.DocumentosAdicionalesOperacion.AsNoTracking()
                .Where(x => x.IdOperacion == id)
                .OrderBy(x => x.FechaRegistro).ToListAsync();
            // El mural tiene su propia tabla: no extrae bitácoras como si fueran notas.
            // Mientras se aplica el script de activación a una BD existente, el resto
            // de Documental sigue funcionando normalmente.
            try
            {
                NotasInternas = await _context.NotasInternasOperacion.AsNoTracking()
                    .Where(x => x.IdOperacion == id)
                    .OrderByDescending(x => x.Fijada).ThenByDescending(x => x.CreadaUtc)
                    .Take(300).ToListAsync();
            }
            catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == 208)
            {
                NotasHabilitadas = false;
                NotasInternas = new();
            }
            TarifasPenalidad = await RecargoNavieraHelper.PenalidadesAsync(_context, op.IdNaviera);
            if (TraspasoFinanzas.EstaReabierta(op)
                && (await new TraspasoFinanzasService(_context).RespaldosUltimaReaperturaAsync(new[] { op.Id })).TryGetValue(op.Id, out var respaldo))
                RespaldoReapertura = respaldo;

            int s = op.IdTipoServicio ?? 0;
            ReqMaritimo = new[] { 1, 2, 3, 5, 8, 9, 10, 12 }.Contains(s);
            ReqTerrestre = new[] { 1, 2, 4, 6, 8, 9, 11, 13 }.Contains(s);
            ReqDocumental = new[] { 1, 3, 4, 7, 8, 10, 11, 14 }.Contains(s);
            ReqMatriz = ReqMaritimo || ReqDocumental;

            NombreServicio = s switch
            {
                1 => "EXP INTEGRAL",
                2 => "EXP MAR + TER",
                3 => "EXP MAR + DOC",
                4 => "EXP TER + DOC",
                5 => "EXP MAR",
                6 => "EXP TER",
                7 => "EXP DOC",
                8 => "IMP INTEGRAL",
                9 => "IMP MAR + TER",
                10 => "IMP MAR + DOC",
                11 => "IMP TER + DOC",
                12 => "IMP MAR",
                13 => "IMP TER",
                14 => "IMP DOC",
                _ => "POR CONFIRMAR"
            };

            ViewData["PaisesCourier"] = new SelectList(
    await _context.Puertos.AsNoTracking().Where(p => p.Activo == 1 && p.Pais != null)
        .Select(p => p.Pais!.ToUpper()).Distinct().OrderBy(x => x).ToListAsync()
);
            ViewData["TarifasMaritimo"] = await _context.TarifasMaestras.AsNoTracking().Where(t => t.EsActiva && t.Categoria == "Marítimo").OrderBy(t => t.Concepto).ToListAsync();
            ViewData["TarifasTerrestre"] = await _context.TarifasMaestras.AsNoTracking().Where(t => t.EsActiva && t.Categoria == "Terrestre").OrderBy(t => t.Concepto).ToListAsync();
            ViewData["TarifasDocumental"] = await _context.TarifasMaestras.AsNoTracking().Where(t => t.EsActiva && t.Categoria == "Documental").OrderBy(t => t.Concepto).ToListAsync();
            await ExtracostoFormulario.CargarListasAsync(_context, ViewData);
            // Navieras operativas en orden alfabético; si la operación tiene una que ya no
            // está activa, se incluye igual para no perderla al editar.
            ViewData["IdNaviera"] = new SelectList(await _context.Navieras.AsNoTracking()
                .Where(n => n.Activo == 1 || n.Id == op.IdNaviera)
                .OrderBy(n => n.NombreNaviera)
                .ToListAsync(), "Id", "NombreNaviera");
            ViewData["PuertosList"] = await _context.Puertos.AsNoTracking().Where(p => p.Activo == 1).OrderBy(p => p.NombrePuerto).ToListAsync();
            AgenciasAduanasDocumental = await _context.AgenciasAduanas.AsNoTracking()
                .OrderBy(a => a.NombreAgencia).ToListAsync();
            ViewData["IdAgenciaAduana"] = new SelectList(AgenciasAduanasDocumental, "Id", "NombreAgencia");
            ViewData["DepositosList"] = await _context.Depositos.AsNoTracking().Where(d => d.Activo == 1).OrderBy(d => d.NombreDeposito).ToListAsync();
            ViewData["PlantasList"] = await _context.Plantas.AsNoTracking().Include(p => p.Ciudad).Where(p => p.Activo).ToListAsync();
            // Transportistas: todos los proveedores activos menos los depósitos (tipo 12).
            ViewData["ProveedoresTransporteList"] = await TransportistaHelper.ListarAsync(_context);
            var cadenasAlmacen = await _context.Proveedores.AsNoTracking()
    .Include(p => p.IdCiudadNavigation)
    .Where(p => p.IdTipoProveedor == 12 && p.Activo == 1)
    .ToListAsync();
            var ordenCiudadesAlmacen = new List<string> { "VALPARAÍSO", "SAN ANTONIO", "LIRQUÉN" };
            var gruposPorCiudadAlmacen = new Dictionary<string, SelectListGroup>();
            SelectListGroup ObtenerGrupoAlmacen(string ciudad)
            {
                if (!gruposPorCiudadAlmacen.TryGetValue(ciudad, out var grupo)) { grupo = new SelectListGroup { Name = ciudad }; gruposPorCiudadAlmacen[ciudad] = grupo; }
                return grupo;
            }
            ListaCadenasAlmacen = cadenasAlmacen
                .Select(p => new { p.Id, Nombre = p.NombreProveedor ?? "S/N", Ciudad = (p.IdCiudadNavigation?.Nombre ?? "SIN CIUDAD ASIGNADA").ToUpper() })
                .OrderBy(x => ordenCiudadesAlmacen.Contains(x.Ciudad) ? ordenCiudadesAlmacen.IndexOf(x.Ciudad) : int.MaxValue)
                .ThenBy(x => x.Ciudad).ThenBy(x => x.Nombre)
                .Select(x => new SelectListItem { Value = x.Id.ToString(), Text = x.Nombre, Group = ObtenerGrupoAlmacen(x.Ciudad) })
                .ToList();
            ChoferesHistorialAlmacen = await _context.Conductores
                .Where(c => c.Activo == true)
                .Select(c => new ConductorAutoDto { Nombre = c.Nombre, Rut = c.Rut, Telefono = c.Telefono, Patente = c.Patente })
                .ToListAsync();

            OperacionCerrada = Op.Unidadestecnicas != null && Op.Unidadestecnicas.Any()
    ? Op.FechaRetiroDestino.HasValue && Op.Unidadestecnicas.All(u => u.FechaRetiroDestino.HasValue)
    : Op.FechaRetiroDestino.HasValue;

            if (OperacionCerrada)
            {
                var fechas = new List<DateTime>();
                if (Op.FechaRetiroDestino.HasValue) fechas.Add(Op.FechaRetiroDestino.Value);
                if (Op.Unidadestecnicas != null) fechas.AddRange(Op.Unidadestecnicas.Where(u => u.FechaRetiroDestino.HasValue).Select(u => u.FechaRetiroDestino!.Value));
                FechaCierreMasReciente = fechas.Any() ? fechas.Max() : null;
            }

            if (ReqMaritimo)
                SugerenciaCorreccionBl = await CorreccionBlHelper.SugerirCostoAsync(_context, op, DateTime.Now);

            if (ReqMaritimo && AcuerdoCollectHelper.EsCollect(op))
            {
                try
                {
                    var tarifasCollect = await _context.TarifasCollect.AsNoTracking().Where(t => t.EsActiva && t.IdNaviera == op.IdNaviera).ToListAsync();
                    DateTime fechaCollect = op.EtdPol ?? DateTime.Now;
                    AcuerdoCollectNaviera = AcuerdoCollectHelper.Elegir(tarifasCollect, TarifaCollect.TipoNaviera, null, op.IdNaviera, op.IdPuertoOrigenNavigation?.NombrePuerto, op.IdPuertoDestinoNavigation?.NombrePuerto, op.Commodity, fechaCollect);
                    AcuerdoCollectCliente = AcuerdoCollectHelper.Elegir(tarifasCollect, TarifaCollect.TipoCliente, op.IdCliente, op.IdNaviera, op.IdPuertoOrigenNavigation?.NombrePuerto, op.IdPuertoDestinoNavigation?.NombrePuerto, op.Commodity, fechaCollect);
                }
                catch (Exception) { /* falta el script de TarifasCollect */ }
            }

            return Page();
        }

        /// <summary>
        /// Refresca únicamente el panel Documental tras una acción AJAX: el cliente
        /// conserva pestaña, desplegables y posición sin recargar Detalle completo.
        /// Se reutiliza la preparación de datos del GET para que los estados,
        /// bloqueos y evidencias sean idénticos a los de una carga normal.
        /// </summary>
        public async Task<IActionResult> OnGetPanelDocumentalAsync(int id)
        {
            if (User.Identity?.IsAuthenticated != true) return Unauthorized();
            var carga = await OnGetAsync(id);
            if (carga is not PageResult) return carga;
            if (!ReqDocumental) return BadRequest("Esta operación no tiene módulo Documental.");

            Response.Headers["Cache-Control"] = "no-store";
            var op = Op;
            var docsPorUnidad = (op.OperacionesDocumentales ?? new List<OperacionesDocumentale>())
                .GroupBy(x => x.IdUnidadTecnica ?? 0)
                .ToDictionary(g => g.Key, g => g.OrderBy(x => x.Id).First());
            docsPorUnidad.TryGetValue(0, out var dPrincipal);
            var contenedores = new List<ContenedorDocVm>
            {
                new ContenedorDocVm {
                    Suffix = "principal",
                    Label = ContenedorEtiquetaHelper.Etiqueta(op.NumeroContenedor, 1),
                    IdUnidad = null,
                    Doc = dPrincipal
                }
            };
            if (op.Unidadestecnicas != null)
            {
                foreach (var unidad in op.Unidadestecnicas.OrderBy(x => x.Id))
                {
                    docsPorUnidad.TryGetValue(unidad.Id, out var docUnidad);
                    contenedores.Add(new ContenedorDocVm {
                        Suffix = "u" + unidad.Id,
                        Label = ContenedorEtiquetaHelper.Etiqueta(unidad.NroContenedor, contenedores.Count + 1),
                        IdUnidad = unidad.Id,
                        Doc = docUnidad
                    });
                }
            }
            return Partial("_PanelDocumental", new DocumentalPanelVm
            {
                Op = op,
                Doc = dPrincipal,
                IdUnidadTecnica = null,
                IdSuffix = op.Id.ToString(),
                ReqTerrestre = ReqTerrestre,
                PageModel = this,
                Contenedores = contenedores,
                DocumentosAdicionales = DocumentosAdicionales,
                AgenciasDisponibles = AgenciasAduanasDocumental,
                NotasInternas = NotasInternas,
                NotasHabilitadas = NotasHabilitadas,
                AcuerdoOrigenSugerido = ObtenerAcuerdoSugerido(op)
            });
        }

        public async Task<IActionResult> OnPostQuickEditCourierAsync(int IdOperacion, int? IdUnidadTecnica, IFormFile? UploadFullSet, IFormFile? UploadDhl)
        {
            var op = await _context.Operaciones
                .Include(o => o.OperacionesDocumentales)
                .Include(o => o.IdPuertoOrigenNavigation)
                .Include(o => o.IdPuertoDestinoNavigation)
                .FirstOrDefaultAsync(o => o.Id == IdOperacion);
            if (op == null) return NotFound();

            var docDb = op.OperacionesDocumentales.FirstOrDefault(x => x.IdUnidadTecnica == IdUnidadTecnica);
            if (docDb == null)
            {
                docDb = new OperacionesDocumentale { IdUnidadTecnica = IdUnidadTecnica, FechaCreacion = DateTime.Now, UsuarioCreador = User.Identity?.Name ?? "Sistema", Activo = true };
                op.OperacionesDocumentales.Add(docDb);
            }

            // Documentos base Full Set / DHL remitidos a Finanzas quedan protegidos,
            // aunque el usuario entre desde la pestaña Courier.
            var locksCourierBase = (docDb.CertsBloqueados ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (locksCourierBase.Contains("base-fullset") &&
                ((Request.Form.ContainsKey("docUpdates.NumFullSet") &&
                  !string.Equals(Request.Form["docUpdates.NumFullSet"].ToString().Trim(), docDb.NumFullSet ?? "", StringComparison.Ordinal))
                  || UploadFullSet is { Length: > 0 }))
                return new JsonResult(new { success = false, message = "Full Set remitido a Finanzas: solicita desbloqueo antes de modificarlo." });
            if (locksCourierBase.Contains("base-dhl") &&
                ((Request.Form.ContainsKey("docUpdates.TrackingDhl") &&
                  !string.Equals(Request.Form["docUpdates.TrackingDhl"].ToString().Trim(), (docDb.TrackingDhl ?? docDb.DhlTracking ?? ""), StringComparison.Ordinal))
                  || UploadDhl is { Length: > 0 }))
                return new JsonResult(new { success = false, message = "DHL remitido a Finanzas: solicita desbloqueo antes de modificarlo." });

            // 30-nov: la pestaña Courier está siempre desplegada (sin casilla «Aplica»). El envío
            // existe cuando hay empresa, tracking o país de destino; solo entonces va a Finanzas.
            // Solo se actualizan los campos que vienen en el envío (los bloqueados no viajan).
            bool Trae(string campo) => Request.Form.ContainsKey("docUpdates." + campo);
            string? Valor(string campo) => Request.Form["docUpdates." + campo].FirstOrDefault()?.Trim();
            bool teniaEnvio = !string.IsNullOrWhiteSpace(docDb.EmpresaCourier)
                || !string.IsNullOrWhiteSpace(docDb.TrackingCourier) || !string.IsNullOrWhiteSpace(docDb.PaisCourier);

            string tipoCourier = (Trae("TipoCourier") ? Valor("TipoCourier") : docDb.TipoCourier) == "Internacional" ? "Internacional" : "Nacional";
            // 18-nov: el país de destino del courier es manual; no se hereda del puerto de la operación.
            string? paisCourier = tipoCourier == "Internacional" ? (Trae("PaisCourier") ? Valor("PaisCourier") : docDb.PaisCourier) : null;
            if (string.IsNullOrWhiteSpace(paisCourier)) paisCourier = null;
            string? empresaCourier = Trae("EmpresaCourier")
                ? AtilsonCargoSpa.Helpers.CourierHelper.Normalizar(Valor("EmpresaCourier")) : docDb.EmpresaCourier;
            string? trackingCourier = Trae("TrackingCourier") ? Valor("TrackingCourier") : docDb.TrackingCourier;
            if (string.IsNullOrWhiteSpace(trackingCourier)) trackingCourier = null;

            bool hayEnvio = !string.IsNullOrWhiteSpace(empresaCourier) || trackingCourier != null || paisCourier != null;
            if (tipoCourier == "Internacional" && hayEnvio && paisCourier == null)
            {
                const string faltaPais = "Selecciona el país de destino del courier internacional.";
                if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = false, message = faltaPais });
                TempData["ErrorMsg"] = faltaPais;
                return RedirectToPage(new { id = IdOperacion });
            }

            // Un registro antiguo marcado como «aplica» sin datos conserva su cobro.
            docDb.AplicaCourier = hayEnvio || (docDb.AplicaCourier == true && !teniaEnvio);
            docDb.TipoCourier = tipoCourier;
            docDb.PaisCourier = paisCourier;
            docDb.ZonaCourier = tipoCourier == "Internacional" ? CourierZonas.ObtenerZona(paisCourier) : null;
            docDb.EmpresaCourier = empresaCourier;
            docDb.TrackingCourier = trackingCourier;
            if (docDb.AplicaCourier == true)
            {
                string baseConcept = tipoCourier == "Internacional" ? $"COURIER INTERNACIONAL {docDb.ZonaCourier}" : "COURIER NACIONAL";
                // Tarifa de la empresa de courier asignada (DHL/FedEx/Chilexpress); si no hay, la general.
                var tarifasCourierConcepto = await _context.TarifasMaestras.Where(t => t.EsActiva && t.Categoria == "Courier" && t.Concepto.ToUpper() == baseConcept.ToUpper()).ToListAsync();
                var tarifaCourier = AtilsonCargoSpa.Helpers.CourierHelper.ElegirTarifaCosto(tarifasCourierConcepto, baseConcept, docDb.EmpresaCourier);
                docDb.ValorCourier = tarifaCourier?.ValorNeto;
            }
            else docDb.ValorCourier = null;

            if (Trae("NumFullSet")) docDb.NumFullSet = Valor("NumFullSet");
            if (Trae("TrackingDhl")) docDb.TrackingDhl = Valor("TrackingDhl");
            if (Trae("LogFullSet")) docDb.LogFullSet = DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogFullSet"].FirstOrDefault());
            if (Trae("LogDhl")) docDb.LogDhl = DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogDhl"].FirstOrDefault());

            if (UploadFullSet is { Length: > 0 } || UploadDhl is { Length: > 0 })
            {
                string uploadsFolderCourier = Path.Combine(_env.WebRootPath, "uploads", "documentos");
                Directory.CreateDirectory(uploadsFolderCourier);
                if (UploadFullSet is { Length: > 0 })
                {
                    string fileNameFs = $"{op.Id}_{DateTime.Now.Ticks}_{Path.GetFileName(UploadFullSet.FileName).Replace(" ", "_")}";
                    using (var streamFs = new FileStream(Path.Combine(uploadsFolderCourier, fileNameFs), FileMode.Create)) { await UploadFullSet.CopyToAsync(streamFs); }
                    docDb.RutaFullSet = $"/uploads/documentos/{fileNameFs}";
                }
                if (UploadDhl is { Length: > 0 })
                {
                    string fileNameDhl = $"{op.Id}_{DateTime.Now.Ticks}_{Path.GetFileName(UploadDhl.FileName).Replace(" ", "_")}";
                    using (var streamDhl = new FileStream(Path.Combine(uploadsFolderCourier, fileNameDhl), FileMode.Create)) { await UploadDhl.CopyToAsync(streamDhl); }
                    docDb.RutaDhl = $"/uploads/documentos/{fileNameDhl}";
                }
            }
            op.FechaModificacion = DateTime.Now;
            op.UsuarioModificador = User.Identity?.Name ?? "Sistema";
            RegistrarHito(op, "DOCUMENTAL", $"Courier actualizado — Tipo: {docDb.TipoCourier ?? "-"} | País: {docDb.PaisCourier ?? "-"} | Zona: {docDb.ZonaCourier ?? "-"} | Valor: {docDb.ValorCourier?.ToString("N0") ?? "-"}");
            await _context.SaveChangesAsync();
            await _finanzasSync.SincronizarAsync(IdOperacion, User.Identity?.Name ?? "Sistema");

            if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = true });
            TempData["SuccessMsg"] = "Courier registrado correctamente.";
            return RedirectToPage(new { id = IdOperacion });
        }
        // Replica de IndexModel.ObtenerEstadoConcepto — misma señal que usa
        // ControlFinanciero para "Pendiente cierre Acuerdo".
        public (string? PagadoPor, string? Responsable, bool PendienteTarifa, string ConceptoReal) ObtenerEstadoConcepto(Operacione op, string conceptoBusqueda)
        {
            var tx = op.TransaccionesFinancieras?
                .FirstOrDefault(t => t.TipoMovimiento == "EGRESO" && (t.Concepto ?? "").Contains(conceptoBusqueda));
            if (tx == null) return (null, null, false, conceptoBusqueda);
            bool pendiente = AtilsonCargoSpa.Helpers.TransaccionesHelper.EsTarifaPendiente(tx);
            return (tx.ResponsablePago, tx.Responsable, pendiente, tx.Concepto);
        }

        public async Task<IActionResult> OnPostQuickEditTransporteAsync(
    int IdOperacion, int? IdUnidadTecnica, string? EmpresaTransporte, string? RutTransporte, string? CorreoTransporte,
    string? NombreConductor, string? RutConductor, string? TelefonoConductor, string? Patente, string? PatenteRampla,
    DateTime? FechaCarga, string? DepositoRetiro, string? PlantaCarga, string? ZonaCarga, string? LinkTracking,
    string? PuertoEntrega, string? TerminalTerrestreStr, string? NumeroContenedor, string? NumeroSello,
    bool AplicaInterplanta, string? PlantaCarga2, string? LinkMaps2, string? PlantaCarga3, string? LinkMaps3,
    string? FolioRetiro, DateTime? FechaRetiroVacio, IFormFile? UploadFolioRetiro,
    IFormFile? FotoContenedor, IFormFile? FotoSello, IFormFile? UploadBookingTransporte, IFormFile? FotoTara = null)
        {
            var operacion = await _context.Operaciones
                .Include(o => o.OperacionesTerrestres)
                .Include(o => o.Unidadestecnicas)
                .FirstOrDefaultAsync(o => o.Id == IdOperacion);

            if (operacion != null)
            {
                var terrDb = operacion.OperacionesTerrestres.FirstOrDefault(x => x.IdUnidadTecnica == IdUnidadTecnica);
                if (terrDb == null)
                {
                    terrDb = new OperacionesTerrestre { IdOperacion = operacion.Id, IdUnidadTecnica = IdUnidadTecnica, FechaCreacion = DateTime.Now, UsuarioCreador = User.Identity?.Name ?? "Sistema", Activo = true };
                    _context.OperacionesTerrestres.Add(terrDb);
                }

                if (Request.Form.ContainsKey("EmpresaTransporte")) terrDb.EmpresaTransporte = EmpresaTransporte;
                if (Request.Form.ContainsKey("RutTransporte")) terrDb.RutTransporte = RutTransporte;
                if (Request.Form.ContainsKey("CorreoTransporte")) terrDb.CorreoTransporte = CorreoTransporte;
                if (Request.Form.ContainsKey("NombreConductor")) terrDb.NombreConductor = NombreConductor;
                if (Request.Form.ContainsKey("RutConductor")) terrDb.RutConductor = RutConductor;
                if (Request.Form.ContainsKey("TelefonoConductor")) terrDb.TelefonoConductor = TelefonoConductor;
                if (Request.Form.ContainsKey("Patente")) terrDb.Patente = Patente;
                if (Request.Form.ContainsKey("PatenteRampla")) terrDb.PatenteRampla = PatenteRampla;
                if (Request.Form.ContainsKey("FechaCarga")) terrDb.FechaCarga = FechaCarga;
                if (Request.Form.ContainsKey("DepositoRetiro")) terrDb.DepositoRetiro = DepositoRetiro;
                if (Request.Form.ContainsKey("PlantaCarga")) terrDb.PlantaCarga = PlantaCarga;
                if (Request.Form.ContainsKey("ZonaCarga")) terrDb.ZonaCarga = ZonaCarga;
                if (Request.Form.ContainsKey("LinkTracking")) terrDb.LinkTracking = LinkTracking;
                if (Request.Form.ContainsKey("FolioRetiro")) terrDb.FolioRetiro = FolioRetiro;
                if (Request.Form.ContainsKey("FechaRetiroVacio")) terrDb.FechaRetiroVacio = FechaRetiroVacio;

                terrDb.AplicaInterplanta = AplicaInterplanta;
                if (Request.Form.ContainsKey("PlantaCarga2")) terrDb.PlantaCarga2 = PlantaCarga2;
                if (Request.Form.ContainsKey("LinkMaps2")) terrDb.LinkMaps2 = LinkMaps2;
                if (Request.Form.ContainsKey("PlantaCarga3")) terrDb.PlantaCarga3 = PlantaCarga3;
                if (Request.Form.ContainsKey("LinkMaps3")) terrDb.LinkMaps3 = LinkMaps3;

                if (Request.Form.ContainsKey("PuertoEntrega")) terrDb.PuertoEntrega = PuertoEntrega;
                if (Request.Form.ContainsKey("TerminalTerrestreStr")) terrDb.TerminalTerrestreStr = TerminalTerrestreStr;

                // 18-nov: tara del contenedor (kg), entre el N° de contenedor y el sello. Antes este
                // guardado (el que usa Detalle) no la leía y por eso no quedaba ni salía en el correo.
                bool traeTara = Request.Form.ContainsKey("Tara");
                if (traeTara && !AtilsonCargoSpa.Helpers.TaraHelper.Valida(Request.Form["Tara"].ToString()))
                    return new JsonResult(new { success = false, message = $"La tara «{Request.Form["Tara"]}» no es un número de kilos (ej. 3.750). No se guardó." });
                decimal? taraLeida = traeTara ? AtilsonCargoSpa.Helpers.TaraHelper.Leer(Request.Form["Tara"].ToString()) : null;
                if (IdUnidadTecnica.HasValue)
                {
                    var unidad = operacion.Unidadestecnicas.FirstOrDefault(u => u.Id == IdUnidadTecnica.Value);
                    if (unidad != null)
                    {
                        if (Request.Form.ContainsKey("NumeroContenedor")) unidad.NroContenedor = NumeroContenedor;
                        if (Request.Form.ContainsKey("NumeroSello")) unidad.NumeroSello = NumeroSello;
                        if (traeTara) unidad.Tara = taraLeida;
                    }
                }
                else
                {
                    if (Request.Form.ContainsKey("NumeroContenedor")) operacion.NumeroContenedor = NumeroContenedor;
                    if (Request.Form.ContainsKey("NumeroSello")) operacion.NumeroSello = NumeroSello;
                    if (traeTara) operacion.Tara = taraLeida;
                }

                string uploadsFolder = Path.Combine(_env.WebRootPath, "uploads", "evidencias");
                if (!Directory.Exists(uploadsFolder)) Directory.CreateDirectory(uploadsFolder);

                if (FotoContenedor != null && FotoContenedor.Length > 0)
                {
                    string uNameConte = $"{operacion.Id}_Conte_{DateTime.Now.Ticks}_{Path.GetFileName(FotoContenedor.FileName).Replace(" ", "_")}";
                    using (var stream = new FileStream(Path.Combine(uploadsFolder, uNameConte), FileMode.Create)) { await FotoContenedor.CopyToAsync(stream); }
                    string rutaFoto = $"/uploads/evidencias/{uNameConte}";
                    if (IdUnidadTecnica.HasValue)
                    {
                        var unidad = operacion.Unidadestecnicas.FirstOrDefault(u => u.Id == IdUnidadTecnica.Value);
                        if (unidad != null) unidad.FotoContenedor = rutaFoto;
                    }
                    else operacion.FotoContenedor = rutaFoto;
                }
                if (FotoSello != null && FotoSello.Length > 0)
                {
                    string uNameSello = $"{operacion.Id}_Sello_{DateTime.Now.Ticks}_{Path.GetFileName(FotoSello.FileName).Replace(" ", "_")}";
                    using (var stream = new FileStream(Path.Combine(uploadsFolder, uNameSello), FileMode.Create)) { await FotoSello.CopyToAsync(stream); }
                    string rutaFotoSello = $"/uploads/evidencias/{uNameSello}";
                    if (IdUnidadTecnica.HasValue)
                    {
                        var unidad = operacion.Unidadestecnicas.FirstOrDefault(u => u.Id == IdUnidadTecnica.Value);
                        if (unidad != null) unidad.FotoSello = rutaFotoSello;
                    }
                    else operacion.FotoSello = rutaFotoSello;
                }
                // 18-nov: respaldo de la tara (foto de la placa del contenedor o documento).
                if (FotoTara != null && FotoTara.Length > 0)
                {
                    string uNameTara = $"{operacion.Id}_Tara_{DateTime.Now.Ticks}_{Path.GetFileName(FotoTara.FileName).Replace(" ", "_")}";
                    using (var stream = new FileStream(Path.Combine(uploadsFolder, uNameTara), FileMode.Create)) { await FotoTara.CopyToAsync(stream); }
                    string rutaFotoTara = $"/uploads/evidencias/{uNameTara}";
                    if (IdUnidadTecnica.HasValue)
                    {
                        var unidad = operacion.Unidadestecnicas.FirstOrDefault(u => u.Id == IdUnidadTecnica.Value);
                        if (unidad != null) unidad.FotoTara = rutaFotoTara;
                    }
                    else operacion.FotoTara = rutaFotoTara;
                }
                if (UploadBookingTransporte != null && UploadBookingTransporte.Length > 0)
                {
                    string uNameBooking = $"{operacion.Id}_BookingTransporte_{DateTime.Now.Ticks}_{Path.GetFileName(UploadBookingTransporte.FileName).Replace(" ", "_")}";
                    using (var stream = new FileStream(Path.Combine(uploadsFolder, uNameBooking), FileMode.Create)) { await UploadBookingTransporte.CopyToAsync(stream); }
                    terrDb.RutaBookingTransporte = $"/uploads/evidencias/{uNameBooking}";
                    RegistrarHito(operacion, "TRANSPORTE", $"Archivo de Booking adjuntado en Solicitud de Servicio" + (IdUnidadTecnica.HasValue ? $" (U{IdUnidadTecnica})" : "") + $": {UploadBookingTransporte.FileName}");
                }
                if (UploadFolioRetiro != null && UploadFolioRetiro.Length > 0)
                {
                    string uNameFolio = $"{operacion.Id}_Folio_{DateTime.Now.Ticks}_{Path.GetFileName(UploadFolioRetiro.FileName).Replace(" ", "_")}";
                    using (var stream = new FileStream(Path.Combine(uploadsFolder, uNameFolio), FileMode.Create)) { await UploadFolioRetiro.CopyToAsync(stream); }
                    terrDb.RutaFolioRetiro = $"/uploads/evidencias/{uNameFolio}";
                }

                operacion.FechaModificacion = DateTime.Now;
                operacion.UsuarioModificador = User.Identity?.Name ?? "Sistema";
                operacion.CorreoClienteEnviado = false;

                await _context.SaveChangesAsync();
                await _finanzasSync.SincronizarAsync(IdOperacion, User.Identity?.Name ?? "Sistema");

                if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = true });
                TempData["SuccessMsg"] = "Datos de transporte actualizados exitosamente.";
            }
            else if (Request.Headers["X-Requested-With"] == "XMLHttpRequest")
            {
                return new JsonResult(new { success = false, message = "Operación no encontrada" });
            }

            return RedirectToPage(new { id = IdOperacion });
        }

        /// <summary>
        /// 30-nov: N° de contenedor, tara y sello desde la pestaña Documental, para los servicios sin
        /// transporte (antes solo se podían registrar en Transporte › Asignación final).
        /// </summary>
        public async Task<IActionResult> OnPostGuardarDatosContenedorAsync(
            int idOperacion, int? idUnidadTecnica, string? numeroContenedor, string? tara, string? numeroSello,
            IFormFile? fotoContenedor, IFormFile? fotoTara, IFormFile? fotoSello)
        {
            if (User.Identity?.IsAuthenticated != true) return Unauthorized();
            var op = await _context.Operaciones.Include(o => o.Unidadestecnicas)
                .FirstOrDefaultAsync(o => o.Id == idOperacion && !o.IsDeleted);
            if (op == null) return NotFound(new { success = false, message = "Operación no encontrada." });
            if (op.LockFinanzas)
                return BadRequest(new { success = false, message = "La operación está bloqueada por Finanzas." });
            Unidadestecnica? unidad = null;
            if (idUnidadTecnica.HasValue)
            {
                unidad = op.Unidadestecnicas.FirstOrDefault(u => u.Id == idUnidadTecnica.Value);
                if (unidad == null) return BadRequest(new { success = false, message = "El contenedor no pertenece a esta operación." });
            }

            string? Limpio(string? v) { var t = (v ?? "").Trim().ToUpperInvariant(); return t.Length == 0 ? null : t; }
            string? numero = Limpio(numeroContenedor), sello = Limpio(numeroSello);
            int maximoNumero = unidad != null ? 15 : 50;
            if (numero?.Length > maximoNumero)
                return BadRequest(new { success = false, message = $"El N° de contenedor admite hasta {maximoNumero} caracteres." });
            if (sello?.Length > 45)
                return BadRequest(new { success = false, message = "El N° de sello admite hasta 45 caracteres." });
            if (!AtilsonCargoSpa.Helpers.TaraHelper.Valida(tara))
                return BadRequest(new { success = false, message = $"La tara «{tara}» no es un número de kilos (ej. 3.750)." });
            if (unidad != null && numero != null && numero != unidad.NroContenedor &&
                await _context.Unidadestecnicas.AnyAsync(u => u.Id != unidad.Id && u.NroContenedor == numero))
                return BadRequest(new { success = false, message = $"El contenedor {numero} ya está registrado en otra unidad." });

            var fotos = new (IFormFile? Archivo, string Tipo)[] { (fotoContenedor, "Conte"), (fotoTara, "Tara"), (fotoSello, "Sello") };
            foreach (var (archivo, _) in fotos)
            {
                if (archivo == null || archivo.Length == 0) continue;
                string ext = Path.GetExtension(archivo.FileName).ToLowerInvariant();
                if (ext is not (".pdf" or ".jpg" or ".jpeg" or ".png" or ".webp" or ".heic"))
                    return BadRequest(new { success = false, message = "Las fotos deben ser PDF o imagen (JPG, PNG, WEBP, HEIC)." });
                if (archivo.Length > 15L * 1024 * 1024)
                    return BadRequest(new { success = false, message = "Cada archivo puede pesar hasta 15 MB." });
            }

            decimal? taraLeida = AtilsonCargoSpa.Helpers.TaraHelper.Leer(tara);
            string carpeta = Path.Combine(_env.WebRootPath, "uploads", "evidencias");
            Directory.CreateDirectory(carpeta);
            var rutas = new Dictionary<string, string>();
            foreach (var (archivo, tipo) in fotos)
            {
                if (archivo == null || archivo.Length == 0) continue;
                string nombre = $"{op.Id}_{tipo}_{DateTime.Now.Ticks}_{Path.GetFileName(archivo.FileName).Replace(" ", "_")}";
                using (var stream = new FileStream(Path.Combine(carpeta, nombre), FileMode.Create)) { await archivo.CopyToAsync(stream); }
                rutas[tipo] = $"/uploads/evidencias/{nombre}";
            }

            if (unidad != null)
            {
                unidad.NroContenedor = numero;
                unidad.NumeroSello = sello;
                unidad.Tara = taraLeida;
                if (rutas.TryGetValue("Conte", out var rc)) unidad.FotoContenedor = rc;
                if (rutas.TryGetValue("Tara", out var rt)) unidad.FotoTara = rt;
                if (rutas.TryGetValue("Sello", out var rs)) unidad.FotoSello = rs;
                unidad.FechaModificacion = DateTime.Now;
                unidad.UsuarioModificador = User.Identity?.Name ?? "Sistema";
            }
            else
            {
                op.NumeroContenedor = numero;
                op.NumeroSello = sello;
                op.Tara = taraLeida;
                if (rutas.TryGetValue("Conte", out var rc)) op.FotoContenedor = rc;
                if (rutas.TryGetValue("Tara", out var rt)) op.FotoTara = rt;
                if (rutas.TryGetValue("Sello", out var rs)) op.FotoSello = rs;
            }
            op.FechaModificacion = DateTime.Now;
            op.UsuarioModificador = User.Identity?.Name ?? "Sistema";
            op.CorreoClienteEnviado = false;
            RegistrarHito(op, "DOCUMENTAL", $"Datos del contenedor guardados desde Documental: {numero ?? "sin N°"} · tara {(taraLeida.HasValue ? taraLeida.Value.ToString("0.##") + " kg" : "sin dato")} · sello {sello ?? "sin dato"}.");
            await _context.SaveChangesAsync();
            await _finanzasSync.SincronizarAsync(op.Id, User.Identity?.Name ?? "Sistema");
            return new JsonResult(new { success = true, message = "Datos del contenedor guardados." });
        }

        public async Task<IActionResult> OnPostGuardarAlmacenamientoAsync(
    int IdOperacion, int? IdProveedor, int? IdProveedorRetiro, string? EstadoContenedor,
    DateTime? FechaIngreso, string? ConductorIngresoNombre, string? ConductorIngresoRut, string? ConductorIngresoTelefono, string? CamionIngresoPatente, string? Comentarios,
    DateTime? FechaSalida, string? ConductorSalidaNombre, string? ConductorSalidaRut, string? ConductorSalidaTelefono, string? CamionSalidaPatente)
        {
            var operacion = await _context.Operaciones.Include(o => o.OperacionesAlmacenamientos).FirstOrDefaultAsync(o => o.Id == IdOperacion);
            if (operacion == null) return new JsonResult(new { success = false, message = "Operación no encontrada" });

            var almacen = operacion.OperacionesAlmacenamientos.FirstOrDefault();
            if (almacen == null)
            {
                almacen = new OperacionesAlmacenamiento { IdOperacion = IdOperacion, FechaCreacion = DateTime.Now, UsuarioCreador = User.Identity?.Name ?? "Sistema" };
                _context.OperacionesAlmacenamientos.Add(almacen);
            }

            int? proveedorFinal = IdProveedorRetiro ?? IdProveedor;
            if (Request.Form.ContainsKey("IdProveedorRetiro") || Request.Form.ContainsKey("IdProveedor")) almacen.IdProveedor = proveedorFinal;
            if (Request.Form.ContainsKey("EstadoContenedor")) almacen.EstadoContenedor = EstadoContenedor;

            if (Request.Form.ContainsKey("FechaIngreso")) almacen.FechaIngreso = FechaIngreso;
            if (Request.Form.ContainsKey("ConductorIngresoNombre")) almacen.ConductorIngresoNombre = ConductorIngresoNombre;
            if (Request.Form.ContainsKey("ConductorIngresoRut")) almacen.ConductorIngresoRut = ConductorIngresoRut;
            if (Request.Form.ContainsKey("ConductorIngresoTelefono")) almacen.ConductorIngresoTelefono = ConductorIngresoTelefono;
            if (Request.Form.ContainsKey("CamionIngresoPatente")) almacen.CamionIngresoPatente = CamionIngresoPatente;
            if (Request.Form.ContainsKey("Comentarios")) almacen.Comentarios = Comentarios;

            if (Request.Form.ContainsKey("FechaSalida")) almacen.FechaSalida = FechaSalida;
            if (Request.Form.ContainsKey("ConductorSalidaNombre")) almacen.ConductorSalidaNombre = ConductorSalidaNombre;
            if (Request.Form.ContainsKey("ConductorSalidaRut")) almacen.ConductorSalidaRut = ConductorSalidaRut;
            if (Request.Form.ContainsKey("ConductorSalidaTelefono")) almacen.ConductorSalidaTelefono = ConductorSalidaTelefono;
            if (Request.Form.ContainsKey("CamionSalidaPatente")) almacen.CamionSalidaPatente = CamionSalidaPatente;

            var op = await _context.Operaciones.FindAsync(IdOperacion);
            if (op != null)
            {
                RegistrarHito(op, "GENERAL", $"Almacenamiento actualizado — Depósito: {proveedorFinal?.ToString() ?? "Sin asignar"} | Ingreso: {FechaIngreso?.ToString("dd/MM HH:mm") ?? "-"} | Salida: {FechaSalida?.ToString("dd/MM HH:mm") ?? "-"}");
            }

            await _context.SaveChangesAsync();
            await SincronizarAlmacenamientoAFinanzasAsync(IdOperacion);

            if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = true });
            TempData["SuccessMsg"] = "Almacenamiento actualizado correctamente.";
            return RedirectToPage(new { id = IdOperacion });
        }

        public async Task<IActionResult> OnPostSubirRespaldoAlmacenAsync(int IdOperacion, IFormFile? ArchivoTransferenciaAlmacen)
        {
            try
            {
                var operacion = await _context.Operaciones.Include(o => o.OperacionesAlmacenamientos).FirstOrDefaultAsync(o => o.Id == IdOperacion);
                if (operacion == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });

                var almacen = operacion.OperacionesAlmacenamientos.FirstOrDefault();
                if (almacen == null)
                {
                    almacen = new OperacionesAlmacenamiento { IdOperacion = IdOperacion, FechaCreacion = DateTime.Now, UsuarioCreador = User.Identity?.Name ?? "Sistema" };
                    _context.OperacionesAlmacenamientos.Add(almacen);
                }

                if (ArchivoTransferenciaAlmacen != null && ArchivoTransferenciaAlmacen.Length > 0)
                {
                    string uploadsFolder = Path.Combine(_env.WebRootPath, "uploads", "evidencias");
                    if (!Directory.Exists(uploadsFolder)) Directory.CreateDirectory(uploadsFolder);
                    string uniqueFileName = $"{IdOperacion}_ComprobantePatio_{DateTime.Now.Ticks}_{Path.GetFileName(ArchivoTransferenciaAlmacen.FileName).Replace(" ", "_")}";
                    string filePath = Path.Combine(uploadsFolder, uniqueFileName);
                    using (var stream = new FileStream(filePath, FileMode.Create)) { await ArchivoTransferenciaAlmacen.CopyToAsync(stream); }
                    almacen.RutaArchivoTransferencia = $"/uploads/evidencias/{uniqueFileName}";
                    await _context.SaveChangesAsync();
                    return new JsonResult(new { success = true, ruta = almacen.RutaArchivoTransferencia });
                }
                return new JsonResult(new { success = false, message = "No se recibió ningún archivo." });
            }
            catch (Exception ex) { _logger.LogError(ex, "Error no controlado en {Clase}", nameof(DetalleModel)); return new JsonResult(new { success = false, message = ex.Message }); }
        }

        // 18-nov: borrador de los correos de transporte (solicitud al transportista y asignación
        // preliminar / final al cliente) armado en el servidor con los datos guardados: tipo de
        // unidad, carga, tarifa pactada, Google Maps de la planta, chofer, contenedor, sello y tara.
        public async Task<IActionResult> OnGetBorradorCorreoTransporteAsync(int id, int? idUnidadTecnica, string tipo, string? correoCliente)
        {
            var op = await _context.Operaciones.AsNoTracking().AsSplitQuery()
                .Include(o => o.OperacionesTerrestres).Include(o => o.Unidadestecnicas).Include(o => o.IdClienteNavigation)
                .Include(o => o.IdNavieraNavigation).Include(o => o.TransaccionesFinancieras)
                .FirstOrDefaultAsync(o => o.Id == id);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });
            var plantas = await _context.Plantas.AsNoTracking().Where(p => p.UrlGoogleMaps != null && p.UrlGoogleMaps != "")
                .Select(p => new { p.Nombre, p.UrlGoogleMaps, p.IdCliente }).ToListAsync();
            string? UrlPlanta(string? nombre)
            {
                if (string.IsNullOrWhiteSpace(nombre)) return null;
                string n = nombre.Trim();
                var candidatas = plantas.Where(p => string.Equals((p.Nombre ?? "").Trim(), n, StringComparison.OrdinalIgnoreCase)).ToList();
                return (candidatas.FirstOrDefault(p => p.IdCliente == op.IdCliente) ?? candidatas.FirstOrDefault())?.UrlGoogleMaps?.Trim();
            }
            var b = AtilsonCargoSpa.Services.CorreoTransporte.Construir(op, idUnidadTecnica, tipo ?? "", UrlPlanta, null, correoCliente);
            if (!b.Ok) return new JsonResult(new { success = false, message = b.Error });
            return new JsonResult(new
            {
                success = true, titulo = b.Titulo, para = b.Para, cc = b.Cc, asunto = b.Asunto, cuerpo = b.Cuerpo,
                adjunto = b.Respaldos.Count > 0 ? string.Join(", ", b.Respaldos.Select(r => r.Nombre))
                        : (string.IsNullOrWhiteSpace(b.AdjuntoBooking) ? null : System.IO.Path.GetFileName(b.AdjuntoBooking)),
                marcaTarifa = AtilsonCargoSpa.Services.CorreoTransporte.MarcaTarifa
            });
        }

        public async Task<IActionResult> OnPostEnviarCorreoTransporteAsync(int id, string correoDestino, string copiaCc, string asunto, string cuerpoHtml, string tipoCorreo, int? idUnidadTecnica, IFormFile? ArchivoAdjunto = null)
        {
            try
            {
                var op = await _context.Operaciones.Include(o => o.OperacionesTerrestres).Include(o => o.OperacionesDocumentales).FirstOrDefaultAsync(o => o.Id == id);
                if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada" });

                if (string.IsNullOrWhiteSpace(correoDestino))
                    return new JsonResult(new { success = false, message = "Falta el correo del destinatario." });
                if (tipoCorreo == "solicitud" && (cuerpoHtml ?? "").Contains(AtilsonCargoSpa.Services.CorreoTransporte.MarcaTarifa))
                    return new JsonResult(new { success = false, message = "Falta la tarifa pactada: escríbela en el correo (reemplaza «" + AtilsonCargoSpa.Services.CorreoTransporte.MarcaTarifa + "») antes de enviar." });

                // 18-nov: el título del recuadro depende del correo (solicitud / asignación…).
                string htmlFinal = AtilsonCargoSpa.Services.CorreoComun.Envolver(tipoCorreo, cuerpoHtml ?? "");

                // 18-nov: la solicitud al transportista lleva el booking adjunto (antes no se enviaba).
                var adjuntos = new List<(string NombreArchivo, byte[] Contenido, string TipoMime)>();
                var terr = op.OperacionesTerrestres.FirstOrDefault(x => x.IdUnidadTecnica == idUnidadTecnica)
                           ?? (idUnidadTecnica.HasValue ? null : op.OperacionesTerrestres.FirstOrDefault());
                if (tipoCorreo == "solicitud" && !string.IsNullOrWhiteSpace(terr?.RutaBookingTransporte))
                {
                    string rutaFisica = Path.Combine(_env.WebRootPath, terr!.RutaBookingTransporte!.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
                    if (System.IO.File.Exists(rutaFisica))
                    {
                        string nombre = Path.GetFileName(rutaFisica);
                        string mime = ArchivosDocumentales.Mime(nombre);
                        adjuntos.Add(("Booking_BK_" + (op.NumeroBooking ?? "SN").Trim().ToUpperInvariant() + Path.GetExtension(nombre), await System.IO.File.ReadAllBytesAsync(rutaFisica), mime));
                    }
                }

                // 20-nov: «Enviar evidencia a naviera» decía «adjuntamos la evidencia» pero no adjuntaba nada.
                // Se adjunta el archivo elegido (y queda guardado como evidencia de la matriz) o el ya guardado.
                if (tipoCorreo == "evidenciaNaviera")
                {
                    var docEvid = op.OperacionesDocumentales.FirstOrDefault(x => x.IdUnidadTecnica == null) ?? op.OperacionesDocumentales.OrderBy(x => x.Id).FirstOrDefault();
                    if (ArchivoAdjunto is { Length: > 0 })
                    {
                        string ext = Path.GetExtension(ArchivoAdjunto.FileName).ToLowerInvariant();
                        var errorEvid = await ArchivosDocumentales.ValidarAsync(ArchivoAdjunto, 15, "La evidencia");
                        if (errorEvid != null) return new JsonResult(new { success = false, message = errorEvid });
                        string carpetaEvid = Path.Combine(_env.WebRootPath, "uploads", "evidencias");
                        Directory.CreateDirectory(carpetaEvid);
                        string nombreEvid = $"{op.Id}_EnvioNaviera_{DateTime.Now.Ticks}{ext}";
                        await using (var fs = new FileStream(Path.Combine(carpetaEvid, nombreEvid), FileMode.CreateNew)) await ArchivoAdjunto.CopyToAsync(fs);
                        if (docEvid != null) docEvid.EvidenciaMatriz = $"/uploads/evidencias/{nombreEvid}";
                    }
                    string? rutaEvid = docEvid?.EvidenciaMatriz;
                    if (string.IsNullOrWhiteSpace(rutaEvid))
                        return new JsonResult(new { success = false, message = "Adjunta primero la evidencia de envío." });
                    string fisicaEvid = Path.Combine(_env.WebRootPath, rutaEvid.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
                    if (!System.IO.File.Exists(fisicaEvid))
                        return new JsonResult(new { success = false, message = "No se encontró el archivo de evidencia en el servidor. Vuelve a adjuntarlo." });
                    string extEvid = Path.GetExtension(fisicaEvid).ToLowerInvariant();
                    adjuntos.Add(($"Evidencia_BK_{(op.NumeroBooking ?? "SN").Trim().ToUpperInvariant()}{extEvid}", await System.IO.File.ReadAllBytesAsync(fisicaEvid),
                        ArchivosDocumentales.Mime(fisicaEvid)));
                }

                // 18-nov: la asignación final lleva los respaldos de contenedor, tara y sello.
                if (tipoCorreo == "completa")
                {
                    var opResp = await _context.Operaciones.AsNoTracking().Include(o => o.Unidadestecnicas).FirstOrDefaultAsync(o => o.Id == id);
                    foreach (var (nombreResp, rutaResp) in AtilsonCargoSpa.Services.CorreoTransporte.RespaldosFinal(opResp!, idUnidadTecnica))
                    {
                        string fisica = Path.Combine(_env.WebRootPath, rutaResp.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
                        if (!System.IO.File.Exists(fisica)) continue;
                        string mime = ArchivosDocumentales.Mime(fisica);
                        adjuntos.Add((nombreResp, await System.IO.File.ReadAllBytesAsync(fisica), mime));
                    }
                }

                await _emailService.EnviarCorreoAsync(correoDestino, asunto, htmlFinal, copiaCc, adjuntos.Count > 0 ? adjuntos : null);
                if (tipoCorreo == "evidenciaNaviera")
                {
                    bool esCorreccion = (asunto ?? "").StartsWith("Corrección BL", StringComparison.OrdinalIgnoreCase);
                    var fichaMbl = op.OperacionesDocumentales.FirstOrDefault(x => x.IdUnidadTecnica == null) ?? op.OperacionesDocumentales.OrderBy(x => x.Id).FirstOrDefault();
                    _context.DocumentosAdicionalesOperacion.Add(EventosDocumentales.Crear(op.Id, fichaMbl?.IdUnidadTecnica,
                        esCorreccion ? EventosDocumentales.MatrizCambios : EventosDocumentales.MatrizSolicitud,
                        esCorreccion ? $"Corrección solicitada a la naviera ({correoDestino})" : $"Evidencia enviada a la naviera ({correoDestino})",
                        User.Identity?.Name, fichaMbl?.EvidenciaMatriz));
                }
                if (terr != null && tipoCorreo == "solicitud") terr.SolicitudEnviada = true;
                if (terr != null && (tipoCorreo == "preliminar" || tipoCorreo == "completa")) terr.AsignacionEnviada = true;
                // 18-nov: con el Full Set / DHL enviado al cliente se apaga la alerta «Documentos post-zarpe».
                if (tipoCorreo == "fullsetCliente" || tipoCorreo == "dhlCliente")
                {
                    var docCourier = op.OperacionesDocumentales.FirstOrDefault(x => x.IdUnidadTecnica == null) ?? op.OperacionesDocumentales.FirstOrDefault();
                    if (docCourier != null) docCourier.DhlEnviadoCliente = true;
                }
                RegistrarHito(op, "TRANSPORTE", $"Correo de transporte ({tipoCorreo}) enviado a: {correoDestino}" +
                    (string.IsNullOrWhiteSpace(copiaCc) ? "" : $" · CC: {copiaCc}") + (adjuntos.Count > 0 ? " · adjuntos: " + string.Join(", ", adjuntos.Select(x => x.NombreArchivo)) : ""));
                await _context.SaveChangesAsync();
                return new JsonResult(new { success = true });
            }
            catch (Exception ex) { _logger.LogError(ex, "Error no controlado en {Clase}", nameof(DetalleModel)); return new JsonResult(new { success = false, message = ex.Message }); }
        }
        // Mismo motor de sincronización que ya usa IndexModel — trasladado tal cual,
        // con el fix de match por depósito+tamaño+tipo+Full/Vacío que ya aplicamos
        // en una sesión anterior.
        private async Task SincronizarAlmacenamientoAFinanzasAsync(int idOperacion)
        {
            var op = await _context.Operaciones
                .Include(o => o.OperacionesAlmacenamientos)
                .Include(o => o.TransaccionesFinancieras)
                .FirstOrDefaultAsync(o => o.Id == idOperacion);

            if (op == null) return;

            var almacen = op.OperacionesAlmacenamientos.FirstOrDefault();
            int? idProveedor = almacen?.IdProveedor;
            int? idCliente = op.IdCliente;

            string usuario = User.Identity?.Name ?? "Sistema";
            DateTime ahora = DateTime.Now;

            // 16-nov: solo se recalculan o quitan las líneas sin respaldo (sin factura, OC, pago ni
            // confirmación de valor); lo ya facturado o pagado no se toca.
            var txsEgresoActuales = op.TransaccionesFinancieras.Where(t => t.TipoMovimiento == "EGRESO" && t.GrupoCobro == "Almacenamiento").ToList();
            var txsIngresoActuales = op.TransaccionesFinancieras.Where(t => t.TipoMovimiento == "INGRESO" && t.GrupoCobro == "Almacenamiento").ToList();

            if (idProveedor.HasValue)
            {
                var tarifasCosto = await _context.TarifasAlmacenamientos.Where(t => t.IdProveedor == idProveedor.Value && t.EsActiva).ToListAsync();
                var tarifasVenta = await _context.TarifasClientes.Where(t => t.IdCliente == idCliente && t.GrupoCobro == "Almacenamiento" && t.EsActiva).ToListAsync();

                decimal montoCostoBase = 0m; decimal montoCostoReefer = 0m; string conceptoCostoBase = "Tarifa Base Almacenaje";

                string tcAlmOp = (op.TipoContenedor ?? "").ToUpper();
                string tamAlm = tcAlmOp.Contains("40") ? "40" : (tcAlmOp.Contains("20") ? "20" : "");
                bool esRfAlm = tcAlmOp.Contains("RF") || tcAlmOp.Contains("REEFER") || op.IdTipoCarga == 2;
                string tipoCargaAlm = esRfAlm ? "RF" : "DRY";
                string? estadoAlm = almacen?.EstadoContenedor;

                TarifasAlmacenamientoDetalle? detalleMatch = null;
                if (!string.IsNullOrWhiteSpace(estadoAlm))
                {
                    var detallesProveedor = await _context.TarifasAlmacenamientoDetalles
                        .Where(d => d.IdProveedor == idProveedor.Value && d.EsActiva && d.EstadoContenedor == estadoAlm)
                        .ToListAsync();

                    detalleMatch = detallesProveedor.FirstOrDefault(d => d.TipoContenedor == tamAlm && d.TipoCarga == tipoCargaAlm)
                                 ?? detallesProveedor.FirstOrDefault(d => d.TipoContenedor == null && d.TipoCarga == tipoCargaAlm)
                                 ?? detallesProveedor.FirstOrDefault(d => d.TipoContenedor == tamAlm && d.TipoCarga == null)
                                 ?? detallesProveedor.FirstOrDefault(d => d.TipoContenedor == null && d.TipoCarga == null);
                }

                if (detalleMatch != null)
                {
                    montoCostoBase = detalleMatch.ValorNeto;
                    conceptoCostoBase = $"{detalleMatch.Concepto} ({(tarifasCosto.FirstOrDefault()?.DiasLibres ?? 0)} Días Libres)";
                    montoCostoReefer = tarifasCosto.FirstOrDefault()?.TarifaConexionReefer ?? 0m;
                }
                else if (tarifasCosto.Any())
                {
                    var costoPrincipal = tarifasCosto.First();
                    montoCostoBase = costoPrincipal.TarifaBase;
                    montoCostoReefer = costoPrincipal.TarifaConexionReefer;
                    conceptoCostoBase = $"Tarifa Almacenaje ({costoPrincipal.DiasLibres} Días Libres)";
                }

                var txEgresoBase = txsEgresoActuales.FirstOrDefault(t => (t.Concepto ?? "").Contains("Tarifa Almacenaje") || t.Concepto == "Tarifa Base Almacenaje");
                if (txEgresoBase == null)
                {
                    _context.TransaccionesFinancieras.Add(new TransaccionesFinanciera { IdOperacion = op.Id, GrupoCobro = "Almacenamiento", TipoMovimiento = "EGRESO", Concepto = conceptoCostoBase, MontoNeto = montoCostoBase, Moneda = "CLP", EstadoFila = montoCostoBase > 0 ? "PROVISIÓN" : "PENDIENTE VALORIZAR", FechaCreacion = ahora, UsuarioCreador = usuario, IdProveedor = idProveedor.Value });
                }
                else if (AtilsonCargoSpa.Services.FinanzasSyncService.ProvisionalSinRespaldo(txEgresoBase))
                {
                    txEgresoBase.Concepto = conceptoCostoBase; txEgresoBase.MontoNeto = montoCostoBase; txEgresoBase.IdProveedor = idProveedor.Value; txEgresoBase.EstadoFila = montoCostoBase > 0 ? "PROVISIÓN" : "PENDIENTE VALORIZAR";
                }

                decimal montoVentaBase = 0m; string monedaVentaBase = "CLP"; string conceptoVentaBase = "Servicio de Almacenaje";
                var ventaPrincipal = tarifasVenta.FirstOrDefault(v => !(v.Concepto ?? "").ToUpper().Contains("REEFER"));
                if (ventaPrincipal != null) { montoVentaBase = ventaPrincipal.PrecioPactado; monedaVentaBase = ventaPrincipal.Moneda ?? "CLP"; conceptoVentaBase = ventaPrincipal.Concepto; }

                var txIngresoBase = txsIngresoActuales.FirstOrDefault(t => t.Concepto == conceptoVentaBase || (t.Concepto ?? "").Contains("Almacenaje"));
                if (txIngresoBase == null)
                {
                    _context.TransaccionesFinancieras.Add(new TransaccionesFinanciera { IdOperacion = op.Id, GrupoCobro = "Almacenamiento", TipoMovimiento = "INGRESO", Concepto = conceptoVentaBase, MontoNeto = montoVentaBase, Moneda = monedaVentaBase, EstadoFila = montoVentaBase > 0 ? "PROVISIÓN" : "PENDIENTE VALORIZAR", FechaCreacion = ahora, UsuarioCreador = usuario, IdCliente = idCliente });
                }
                else if (AtilsonCargoSpa.Services.FinanzasSyncService.ProvisionalSinRespaldo(txIngresoBase))
                {
                    txIngresoBase.Concepto = conceptoVentaBase; txIngresoBase.MontoNeto = montoVentaBase; txIngresoBase.Moneda = monedaVentaBase; txIngresoBase.EstadoFila = montoVentaBase > 0 ? "PROVISIÓN" : "PENDIENTE VALORIZAR";
                }

                if (op.IdTipoCarga == 2)
                {
                    string conceptoReeferCosto = "Conexión Reefer Almacén (x Hora)";
                    var txEgresoReefer = txsEgresoActuales.FirstOrDefault(t => (t.Concepto ?? "").Contains("Reefer"));
                    if (txEgresoReefer == null)
                        _context.TransaccionesFinancieras.Add(new TransaccionesFinanciera { IdOperacion = op.Id, GrupoCobro = "Almacenamiento", TipoMovimiento = "EGRESO", Concepto = conceptoReeferCosto, MontoNeto = montoCostoReefer, Moneda = "CLP", EstadoFila = montoCostoReefer > 0 ? "PROVISIÓN" : "PENDIENTE VALORIZAR", FechaCreacion = ahora, UsuarioCreador = usuario, IdProveedor = idProveedor.Value });
                    else if (AtilsonCargoSpa.Services.FinanzasSyncService.ProvisionalSinRespaldo(txEgresoReefer)) { txEgresoReefer.MontoNeto = montoCostoReefer; txEgresoReefer.EstadoFila = montoCostoReefer > 0 ? "PROVISIÓN" : "PENDIENTE VALORIZAR"; }

                    decimal montoVentaReefer = 0m; string monedaVentaReefer = "CLP"; string conceptoVentaReefer = "Conexión Reefer Almacén (Venta x Hora)";
                    var ventaReefer = tarifasVenta.FirstOrDefault(v => (v.Concepto ?? "").ToUpper().Contains("REEFER"));
                    if (ventaReefer != null) { montoVentaReefer = ventaReefer.PrecioPactado; monedaVentaReefer = ventaReefer.Moneda ?? "CLP"; conceptoVentaReefer = ventaReefer.Concepto; }

                    var txIngresoReefer = txsIngresoActuales.FirstOrDefault(t => (t.Concepto ?? "").Contains("Reefer"));
                    if (txIngresoReefer == null)
                        _context.TransaccionesFinancieras.Add(new TransaccionesFinanciera { IdOperacion = op.Id, GrupoCobro = "Almacenamiento", TipoMovimiento = "INGRESO", Concepto = conceptoVentaReefer, MontoNeto = montoVentaReefer, Moneda = monedaVentaReefer, EstadoFila = montoVentaReefer > 0 ? "PROVISIÓN" : "PENDIENTE VALORIZAR", FechaCreacion = ahora, UsuarioCreador = usuario, IdCliente = idCliente });
                    else if (AtilsonCargoSpa.Services.FinanzasSyncService.ProvisionalSinRespaldo(txIngresoReefer)) { txIngresoReefer.Concepto = conceptoVentaReefer; txIngresoReefer.MontoNeto = montoVentaReefer; txIngresoReefer.Moneda = monedaVentaReefer; txIngresoReefer.EstadoFila = montoVentaReefer > 0 ? "PROVISIÓN" : "PENDIENTE VALORIZAR"; }
                }
            }
            else
            {
                foreach (var tx in txsEgresoActuales.Where(AtilsonCargoSpa.Services.FinanzasSyncService.ProvisionalSinRespaldo)) _context.TransaccionesFinancieras.Remove(tx);
                foreach (var tx in txsIngresoActuales.Where(AtilsonCargoSpa.Services.FinanzasSyncService.ProvisionalSinRespaldo)) _context.TransaccionesFinancieras.Remove(tx);
            }

            await _context.SaveChangesAsync();
        }

        public async Task<IActionResult> OnPostEnviarBorradorBLAsync(string idOperacion, string correoDestino, IFormFile? ArchivoBL)
        {
            try
            {
                int realId = int.Parse(idOperacion.Replace("sub-", ""));
                var op = await _context.Operaciones.Include(o => o.OperacionesDocumentales).FirstOrDefaultAsync(o => o.Id == realId);
                if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada" });

                var doc = op.OperacionesDocumentales.OrderBy(x => x.IdUnidadTecnica.HasValue).ThenBy(x => x.Id).FirstOrDefault();
                if (doc == null)
                    return new JsonResult(new { success = false, message = "Primero crea la ficha documental de esta operación." });
                if (ArchivoBL is { Length: > 0 })
                {
                    var errorBl = await ArchivosDocumentales.ValidarAsync(ArchivoBL, 15, "El borrador BL");
                    if (errorBl != null) return new JsonResult(new { success = false, message = errorBl });
                    string ruta = Path.Combine(_env.WebRootPath, "uploads", "evidencias");
                    Directory.CreateDirectory(ruta);
                    string nombre = $"{op.Id}_BorradorBL_{Guid.NewGuid():N}{Path.GetExtension(ArchivoBL.FileName).ToLowerInvariant()}";
                    await using (var stream = new FileStream(Path.Combine(ruta, nombre), FileMode.CreateNew))
                        await ArchivoBL.CopyToAsync(stream);
                    doc.RutaBL = $"/uploads/evidencias/{nombre}";
                }
                if (string.IsNullOrWhiteSpace(doc.RutaBL))
                    return new JsonResult(new { success = false, message = "Adjunta primero el borrador BL para que el cliente pueda revisarlo." });
                if (doc.EstadoDocumental != "B/L APROBADO" && doc.EstadoDocumental != "CAMBIOS B/L")
                    doc.EstadoDocumental = "BORRADOR ENVIADO";

                // El correo no debe ofrecer acciones GET bajo /Operaciones: esa
                // carpeta requiere rol interno y el cliente no puede entrar.
                // El Portal Cliente valida IdCliente y confirma por POST autenticado.
                // 20-nov: con Sitio:UrlPublica el enlace funciona fuera de la oficina (igual que la
                // revisión de certificados); sin esa clave se usa la dirección del servidor.
                string? urlPublica = HttpContext.RequestServices.GetService<Microsoft.Extensions.Configuration.IConfiguration>()?["Sitio:UrlPublica"];
                string urlRevision = !string.IsNullOrWhiteSpace(urlPublica)
                    ? urlPublica.TrimEnd('/') + (Url.Page("/PortalCliente/AprobarBL", new { id = op.Id }) ?? $"/PortalCliente/AprobarBL/{op.Id}")
                    : Url.Page("/PortalCliente/AprobarBL", null, new { id = op.Id }, HttpContext.Request.Scheme) ?? $"/PortalCliente/AprobarBL/{op.Id}";
                string html = $@"<div style='font-family: Arial, sans-serif; color: #333; max-width: 600px; margin: 0 auto; border: 1px solid #e2e8f0; border-radius: 8px;'><div style='background: linear-gradient(135deg, #0f172a 0%, #6d2d9e 100%); padding: 25px; text-align: center; border-radius: 8px 8px 0 0;'><h2 style='color: #fff; margin: 0;'>Revisión de Borrador de B/L</h2><p style='color:#cbd5e1; margin-top:5px;'>Booking: <strong>{System.Net.WebUtility.HtmlEncode(op.NumeroBooking)}</strong></p></div><div style='padding: 30px; background-color: #ffffff;'><p>Estimado cliente, junto con saludar,</p><p>El borrador BL está disponible para revisión en el Portal Cliente. Ingresa con tu cuenta para ver el documento, aprobarlo o solicitar modificaciones.</p><div style='text-align: center; margin-top: 40px; margin-bottom: 20px;'><a href='{System.Net.WebUtility.HtmlEncode(urlRevision)}' style='background-color: #0f172a; color: white; padding: 14px 28px; text-decoration: none; border-radius: 6px; font-weight: bold; display: inline-block;'>REVISAR BORRADOR EN EL PORTAL</a></div><hr style='border: 0; border-top: 1px solid #e2e8f0; margin: 30px 0;'><p style='font-size: 11px; color: #94a3b8; text-align: center; margin: 0;'>Atilson Cargo SpA.</p></div></div>";

                await _emailService.EnviarCorreoAsync(correoDestino, $"[ATILSON CARGO] Borrador BL para Revisión - BK {op.NumeroBooking?.ToUpperInvariant()}", html);
                RegistrarHito(op, "DOCUMENTAL", $"Borrador de BL enviado al cliente para revisión a: {correoDestino}");
                _context.DocumentosAdicionalesOperacion.Add(EventosDocumentales.Crear(op.Id, doc.IdUnidadTecnica,
                    EventosDocumentales.MatrizEnvioCliente, $"Borrador de B/L enviado a {correoDestino}", User.Identity?.Name, doc.RutaBL));
                await _context.SaveChangesAsync();
                return new JsonResult(new { success = true });
            }
            catch (Exception ex) { _logger.LogError(ex, "Error no controlado en {Clase}", nameof(DetalleModel)); return new JsonResult(new { success = false, message = ex.Message }); }
        }

        // Documentos Base: guardar datos/archivo NO equivale a enviar a Finanzas.
        // Los documentos base son informativos: no crean conceptos ni cobros.
        public async Task<IActionResult> OnPostGuardarDocBaseAsync(
            int IdOperacion, string Campo, string? Valor, IFormFile? Archivo, int? IdUnidadTecnica = null, bool? PackingIncluido = null)
        {
            if (User.Identity?.IsAuthenticated != true) return Unauthorized();
            var validos = new[] { "instructivo", "capturaAga", "booking", "guia", "factura",
                "packing", "extra", "libreven", "fullset", "dhl" };
            if (!validos.Contains(Campo))
                return new JsonResult(new { success = false, message = "Documento base no reconocido." });
            if ((Valor?.Trim().Length ?? 0) > 150)
                return new JsonResult(new { success = false, message = "La referencia no puede superar 150 caracteres." });

            var op = await _context.Operaciones.Include(o => o.OperacionesDocumentales)
                .FirstOrDefaultAsync(o => o.Id == IdOperacion && !o.IsDeleted);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });
            var docDb = op.OperacionesDocumentales.FirstOrDefault(x => x.IdUnidadTecnica == IdUnidadTecnica);
            if (docDb == null)
            {
                docDb = new OperacionesDocumentale
                {
                    IdUnidadTecnica = IdUnidadTecnica, FechaCreacion = DateTime.Now,
                    UsuarioCreador = User.Identity?.Name ?? "Sistema", Activo = true
                };
                op.OperacionesDocumentales.Add(docDb);
            }

            string claveBloqueo = $"base-{Campo}";
            if ((docDb.CertsBloqueados ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Contains(claveBloqueo, StringComparer.OrdinalIgnoreCase))
                return new JsonResult(new { success = false, message = "Documento ya remitido a Finanzas. Solicita su desbloqueo antes de editarlo." });

            if (Archivo is { Length: > 0 })
            {
                var errorArchivo = await ArchivosDocumentales.ValidarAsync(Archivo, 12);
                if (errorArchivo != null) return new JsonResult(new { success = false, message = errorArchivo });
            }

            string? rutaGuardada = null;
            if (Archivo is { Length: > 0 })
            {
                string carpeta = Path.Combine(_env.WebRootPath, "uploads", "documentos");
                Directory.CreateDirectory(carpeta);
                string ext = Path.GetExtension(Archivo.FileName).ToLowerInvariant();
                string nombre = $"{IdOperacion}_base_{Campo}_{Guid.NewGuid():N}{ext}";
                await using (var stream = new FileStream(Path.Combine(carpeta, nombre), FileMode.CreateNew))
                    await Archivo.CopyToAsync(stream);
                rutaGuardada = $"/uploads/documentos/{nombre}";
            }

            string? referencia = string.IsNullOrWhiteSpace(Valor) ? null : Valor.Trim();
            switch (Campo)
            {
                case "instructivo":
                    docDb.InstructivoCliente = referencia;
                    if (rutaGuardada != null)
                    {
                        bool estabaIncluido = PackingInstructivo.Incluido(docDb);
                        docDb.RutaInstructivo = rutaGuardada;
                        bool packingBloqueado = (docDb.CertsBloqueados ?? "").Split(',').Contains("base-packing");
                        // Respuesta a «¿El packing list viene en este instructivo?».
                        if (!packingBloqueado && PackingIncluido == true && (estabaIncluido || string.IsNullOrWhiteSpace(docDb.RutaPacking)))
                            MarcarPackingEnInstructivo(op, docDb, true, "Indicado al cargar el instructivo");
                        else if (estabaIncluido && !packingBloqueado && PackingIncluido == false)
                            MarcarPackingEnInstructivo(op, docDb, false, "El nuevo instructivo no incluye el packing list");
                        else if (estabaIncluido) docDb.RutaPacking = rutaGuardada;
                    }
                    break;
                case "capturaAga":
                    docDb.NumCapturaAga = referencia;
                    if (rutaGuardada != null) docDb.RutaCapturaAga = rutaGuardada;
                    break;
                case "booking":
                    docDb.BookingAtilson = referencia;
                    if (rutaGuardada != null) docDb.RutaBookingAtilson = rutaGuardada;
                    break;
                case "guia":
                    docDb.GuiaDespacho = referencia; docDb.NumGuiaDespacho = referencia;
                    if (rutaGuardada != null) docDb.RutaGuia = rutaGuardada;
                    break;
                case "factura":
                    docDb.FacturaExportacion = referencia;
                    if (rutaGuardada != null) docDb.RutaFactura = rutaGuardada;
                    break;
                case "packing":
                    docDb.NotificarA = referencia;
                    if (rutaGuardada != null) docDb.RutaPacking = rutaGuardada;
                    break;
                case "extra":
                    docDb.CertExtra = referencia;
                    if (rutaGuardada != null) docDb.RutaCertExtra = rutaGuardada;
                    break;
                case "libreven":
                    docDb.CertLibreVenta = referencia;
                    if (rutaGuardada != null) docDb.RutaLibreVenta = rutaGuardada;
                    break;
                case "fullset":
                    docDb.NumFullSet = referencia;
                    if (rutaGuardada != null) docDb.RutaFullSet = rutaGuardada;
                    break;
                case "dhl":
                    docDb.TrackingDhl = referencia; docDb.DhlTracking = referencia;
                    if (rutaGuardada != null) docDb.RutaDhl = rutaGuardada;
                    break;
            }

            op.FechaModificacion = DateTime.Now;
            op.UsuarioModificador = User.Identity?.Name ?? "Sistema";
            RegistrarHito(op, "DOCUMENTAL", $"Documento base [{Campo.ToUpperInvariant()}] guardado como borrador" +
                (rutaGuardada != null ? " con archivo adjunto." : "."));
            try
            {
                await _context.SaveChangesAsync();
            }
            catch
            {
                if (rutaGuardada != null)
                {
                    try { System.IO.File.Delete(Path.Combine(_env.WebRootPath, rutaGuardada.TrimStart('/').Replace('/', Path.DirectorySeparatorChar))); }
                    catch { /* no sustituir el error de persistencia */ }
                }
                throw;
            }
            return new JsonResult(new { success = true, ruta = rutaGuardada });
        }

        // Traspaso explícito de un documento base. Visible en la bandeja de bloqueos
        // de Finanzas y en Control Financiero; NO crea movimientos económicos.
        public async Task<IActionResult> OnPostEnviarDocumentoBaseFinanzasAsync(
            int IdOperacion, string Campo, int? IdUnidadTecnica = null)
        {
            if (User.Identity?.IsAuthenticated != true) return Unauthorized();
            var validos = new[] { "instructivo", "capturaAga", "booking", "guia", "factura",
                "packing", "extra", "libreven", "fullset", "dhl" };
            if (!validos.Contains(Campo))
                return new JsonResult(new { success = false, message = "Documento base no reconocido." });
            var op = await _context.Operaciones.Include(x => x.OperacionesDocumentales)
                .FirstOrDefaultAsync(x => x.Id == IdOperacion && !x.IsDeleted);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });
            var doc = op.OperacionesDocumentales.FirstOrDefault(x => x.IdUnidadTecnica == IdUnidadTecnica);
            if (doc == null) return new JsonResult(new { success = false, message = "Guarda el documento antes de enviarlo a Finanzas." });

            var tieneReferenciaOArchivo = Campo switch
            {
                "instructivo" => !string.IsNullOrWhiteSpace(doc.InstructivoCliente) || !string.IsNullOrWhiteSpace(doc.RutaInstructivo),
                "capturaAga" => !string.IsNullOrWhiteSpace(doc.NumCapturaAga) || !string.IsNullOrWhiteSpace(doc.RutaCapturaAga),
                "booking" => !string.IsNullOrWhiteSpace(doc.BookingAtilson) || !string.IsNullOrWhiteSpace(doc.RutaBookingAtilson),
                "guia" => !string.IsNullOrWhiteSpace(doc.GuiaDespacho) || !string.IsNullOrWhiteSpace(doc.RutaGuia),
                "factura" => !string.IsNullOrWhiteSpace(doc.FacturaExportacion) || !string.IsNullOrWhiteSpace(doc.RutaFactura),
                "packing" => !string.IsNullOrWhiteSpace(doc.NotificarA) || !string.IsNullOrWhiteSpace(doc.RutaPacking),
                "extra" => !string.IsNullOrWhiteSpace(doc.CertExtra) || !string.IsNullOrWhiteSpace(doc.RutaCertExtra),
                "libreven" => !string.IsNullOrWhiteSpace(doc.CertLibreVenta) || !string.IsNullOrWhiteSpace(doc.RutaLibreVenta),
                "fullset" => !string.IsNullOrWhiteSpace(doc.NumFullSet) || !string.IsNullOrWhiteSpace(doc.RutaFullSet),
                "dhl" => !string.IsNullOrWhiteSpace(doc.TrackingDhl ?? doc.DhlTracking) || !string.IsNullOrWhiteSpace(doc.RutaDhl),
                _ => false
            };
            if (!tieneReferenciaOArchivo)
            {
                string adjClave = Campo == "capturaAga" ? "capturaaga" : Campo;
                tieneReferenciaOArchivo = await _context.DocumentosAdicionalesOperacion.AnyAsync(a =>
                    a.IdOperacion == IdOperacion && a.IdUnidadTecnica == IdUnidadTecnica &&
                    a.SlotDocumento == 1 && a.ClaveDocumento == adjClave);
            }
            if (!tieneReferenciaOArchivo)
                return new JsonResult(new { success = false, message = "Guarda al menos una referencia o un respaldo antes de remitirlo a Finanzas." });
            string bloqueo = $"base-{Campo}";
            var bloqueados = (doc.CertsBloqueados ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (bloqueados.Contains(bloqueo))
                return new JsonResult(new { success = true, yaEnviado = true });
            bloqueados.Add(bloqueo);
            doc.CertsBloqueados = string.Join(",", bloqueados);
            op.FechaModificacion = DateTime.Now;
            op.UsuarioModificador = User.Identity?.Name ?? "Sistema";
            RegistrarHito(op, "DOCUMENTAL", $"Documento base [{Campo.ToUpperInvariant()}] remitido a Finanzas para revisión; sin generar cargos.");
            await _context.SaveChangesAsync();
            return new JsonResult(new { success = true, enviado = true });
        }

        // ===== Gest. LAR — portado de IndexModel =====
        public async Task<IActionResult> OnPostUpdateLarAsync(int IdOperacion, int? IdUnidadTecnica, string? EstadoLar, DateTime? LateArrival, DateTime? ElarDate, bool ContenedorIngresado, DateTime? LlegadaPuertoReal, IFormFile? EvidenciaLar)
        {
            var op = await _context.Operaciones
                .Include(o => o.ExtracostosOperacions)
                .Include(o => o.OperacionesTerrestres)
                .Include(o => o.Unidadestecnicas)
                .FirstOrDefaultAsync(o => o.Id == IdOperacion);
            if (op == null) return NotFound();

            string? evidenciaGuardada = null;
            if (EvidenciaLar != null && EvidenciaLar.Length > 0)
            {
                string uploadsFolder = Path.Combine(_env.WebRootPath, "uploads", "evidencias");
                if (!Directory.Exists(uploadsFolder)) Directory.CreateDirectory(uploadsFolder);
                string uniqueLar = $"{op.Id}_LAR_{DateTime.Now.Ticks}_{Path.GetFileName(EvidenciaLar.FileName).Replace(" ", "_")}";
                using (var stream = new FileStream(Path.Combine(uploadsFolder, uniqueLar), FileMode.Create)) { await EvidenciaLar.CopyToAsync(stream); }
                evidenciaGuardada = $"/uploads/evidencias/{uniqueLar}";
            }

            if (IdUnidadTecnica.HasValue)
            {
                var unidad = op.Unidadestecnicas.FirstOrDefault(u => u.Id == IdUnidadTecnica.Value);
                if (unidad == null) return NotFound();

                unidad.EstadoLar = EstadoLar;
                unidad.LateArrival = LateArrival;
                unidad.ElarDate = ElarDate;
                unidad.ContenedorIngresado = ContenedorIngresado;
                if (evidenciaGuardada != null) unidad.EvidenciaLar = evidenciaGuardada;
                unidad.FechaModificacion = DateTime.Now;
                unidad.UsuarioModificador = User.Identity?.Name ?? "Sistema";

                if (LlegadaPuertoReal.HasValue)
                {
                    var terrUnidad = op.OperacionesTerrestres.FirstOrDefault(x => x.IdUnidadTecnica == IdUnidadTecnica.Value);
                    if (terrUnidad == null) { terrUnidad = new OperacionesTerrestre { IdUnidadTecnica = IdUnidadTecnica.Value, FechaCreacion = DateTime.Now, UsuarioCreador = User.Identity?.Name ?? "Sistema", Activo = true }; op.OperacionesTerrestres.Add(terrUnidad); }
                    terrUnidad.LlegadaPuerto = LlegadaPuertoReal.Value;
                }

                RegistrarHito(op, "MARITIMO", $"LAR/ELAR actualizado (Contenedor {unidad.NroContenedor ?? ("U" + unidad.Id)}) — Estado: {EstadoLar ?? "Sin estado"} | LAR: {LateArrival?.ToString("dd/MM HH:mm") ?? "-"} | ELAR: {ElarDate?.ToString("dd/MM HH:mm") ?? "-"} | Ingresado: {(ContenedorIngresado ? "Sí" : "No")}");
            }
            else
            {
                op.EstadoLar = EstadoLar; op.LateArrival = LateArrival; op.ElarDate = ElarDate; op.ContenedorIngresado = ContenedorIngresado;
                if (evidenciaGuardada != null) op.EvidenciaLar = evidenciaGuardada;

                if (LlegadaPuertoReal.HasValue)
                {
                    var terrDb = op.OperacionesTerrestres.FirstOrDefault(x => x.IdUnidadTecnica == null);
                    if (terrDb == null) { terrDb = new OperacionesTerrestre { FechaCreacion = DateTime.Now, UsuarioCreador = User.Identity?.Name ?? "Sistema", Activo = true }; op.OperacionesTerrestres.Add(terrDb); }
                    terrDb.LlegadaPuerto = LlegadaPuertoReal.Value;
                }

                RegistrarHito(op, "MARITIMO", $"LAR/ELAR actualizado — Estado: {EstadoLar ?? "Sin estado"} | LAR: {LateArrival?.ToString("dd/MM HH:mm") ?? "-"} | ELAR: {ElarDate?.ToString("dd/MM HH:mm") ?? "-"} | Ingresado: {(ContenedorIngresado ? "Sí" : "No")}");
            }

            if (EstadoLar == "AUTORIZADO LAR" || EstadoLar == "INGRESADO CON LAR" || ElarDate.HasValue)
            {
                // Late Arrival POR CONTENEDOR (nov-2026): cada contenedor atrasado tiene su propio
                // cobro, con la etiqueta del contenedor en el motivo (antes era uno por booking).
                string elarMsg = ElarDate.HasValue ? $" | ELAR: {ElarDate.Value.ToString("dd/MM/yyyy HH:mm")}" : "";
                var costoLar = await RecargoNavieraHelper.AsegurarLateArrivalAsync(_context, op, IdUnidadTecnica,
                    $"LAR {(EstadoLar == "AUTORIZADO LAR" ? "Autorizado" : EstadoLar == "INGRESADO CON LAR" ? "Ingresado" : "por ELAR")}. Nuevo Cut-Off: {LateArrival?.ToString("dd/MM/yyyy HH:mm") ?? "N/A"}{elarMsg}",
                    evidenciaGuardada ?? op.EvidenciaLar, User.Identity?.Name ?? "Sistema");
                if (ElarDate.HasValue && !(costoLar.Motivo ?? "").Contains("ELAR") && (costoLar.Motivo ?? "").Length + elarMsg.Length <= 500)
                    costoLar.Motivo += elarMsg;
                // ELAR: genera su propio cobro Marítimo, también por contenedor.
                await RecargoNavieraHelper.AsegurarExtraLateArrivalAsync(_context, op, ElarDate, evidenciaGuardada ?? op.EvidenciaLar, User.Identity?.Name ?? "Sistema", IdUnidadTecnica);
            }

            op.FechaModificacion = DateTime.Now; op.CorreoClienteEnviado = false;

            await _context.SaveChangesAsync();
            await _finanzasSync.SincronizarAsync(IdOperacion, User.Identity?.Name ?? "Sistema");

            if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = true });
            TempData["SuccessMsg"] = "Gestión de Late Arrival registrada. Si fue autorizado, se notificó a Finanzas.";
            return RedirectToPage(new { id = IdOperacion });
        }

        // ===== Documental completo — portado de IndexModel (faltaba por completo) =====
        public async Task<IActionResult> OnPostQuickEditDocumentalAsync(int IdOperacion, int? IdUnidadTecnica,
            IFormFile? UploadFactura, IFormFile? UploadGuia, IFormFile? UploadInstructivo, IFormFile? UploadPacking, IFormFile? UploadCertExtra, IFormFile? UploadLibreVenta, IFormFile? UploadDhl, IFormFile? UploadBookingAtilson, IFormFile? UploadFullSet,
            IFormFile? UploadOri1, IFormFile? UploadOri2, IFormFile? UploadOri3, IFormFile? UploadOri4,
            IFormFile? UploadCertFito, IFormFile? UploadFit2, IFormFile? UploadFit3, IFormFile? UploadFit4,
            IFormFile? UploadCertSanitario, IFormFile? UploadSan2, IFormFile? UploadSan3, IFormFile? UploadSan4,
            IFormFile? UploadCod1, IFormFile? UploadCod2, IFormFile? UploadCod3, IFormFile? UploadCod4,
            IFormFile? UploadCla1, IFormFile? UploadCla2, IFormFile? UploadCla3, IFormFile? UploadCla4,
            IFormFile? UploadNep1, IFormFile? UploadNep2, IFormFile? UploadNep3, IFormFile? UploadNep4,
            IFormFile? UploadCap1, IFormFile? UploadCap2, IFormFile? UploadCap3, IFormFile? UploadCap4,
            IFormFile? UploadCoa, IFormFile? UploadDt, IFormFile? UploadCapturaAga)
        {
            try
            {
                var op = await _context.Operaciones
                    .Include(o => o.OperacionesDocumentales)
                    .Include(o => o.ExtracostosOperacions)
                    .FirstOrDefaultAsync(o => o.Id == IdOperacion);

                if (op == null) return NotFound();

                // Todos los respaldos del formulario se revisan antes de guardar cualquiera.
                foreach (var adjunto in Request.Form.Files.Where(f => f.Length > 0))
                {
                    var errorAdjunto = await AtilsonCargoSpa.Helpers.ArchivosDocumentales.ValidarAsync(adjunto, 25, $"El archivo «{Path.GetFileName(adjunto.FileName)}»");
                    if (errorAdjunto != null) return new JsonResult(new { success = false, message = errorAdjunto });
                }

                var docDb = op.OperacionesDocumentales.FirstOrDefault(x => x.IdUnidadTecnica == IdUnidadTecnica);
                if (docDb == null)
                {
                    docDb = new OperacionesDocumentale { IdUnidadTecnica = IdUnidadTecnica, FechaCreacion = DateTime.Now, UsuarioCreador = User.Identity?.Name ?? "Sistema", Activo = true };
                    op.OperacionesDocumentales.Add(docDb);
                }

                // 26-nov: los documentos base remitidos a Finanzas no pueden sobrescribirse
                // al guardar otro certificado mediante el formulario documental global.
                var bloqueosBase = (docDb.CertsBloqueados ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var camposBase = new (string Clave, string Campo, string? Actual, IFormFile? Archivo)[]
                {
                    ("instructivo", "docUpdates.InstructivoCliente", docDb.InstructivoCliente, UploadInstructivo),
                    ("capturaAga", "docUpdates.NumCapturaAga", docDb.NumCapturaAga, UploadCapturaAga),
                    ("booking", "docUpdates.BookingAtilson", docDb.BookingAtilson, UploadBookingAtilson),
                    ("guia", "docUpdates.GuiaDespacho", docDb.GuiaDespacho ?? docDb.NumGuiaDespacho, UploadGuia),
                    ("factura", "docUpdates.FacturaExportacion", docDb.FacturaExportacion, UploadFactura),
                    ("packing", "docUpdates.NotificarA", docDb.NotificarA, UploadPacking),
                    ("extra", "docUpdates.CertExtra", docDb.CertExtra, UploadCertExtra),
                    ("libreven", "docUpdates.CertLibreVenta", docDb.CertLibreVenta, UploadLibreVenta),
                    ("fullset", "docUpdates.NumFullSet", docDb.NumFullSet, UploadFullSet),
                    ("dhl", "docUpdates.TrackingDhl", docDb.TrackingDhl ?? docDb.DhlTracking, UploadDhl)
                };
                foreach (var cb in camposBase)
                {
                    if (!bloqueosBase.Contains("base-" + cb.Clave)) continue;
                    bool valorAlterado = Request.Form.ContainsKey(cb.Campo) &&
                        !string.Equals(Request.Form[cb.Campo].ToString().Trim(), cb.Actual ?? "", StringComparison.Ordinal);
                    if (valorAlterado || cb.Archivo is { Length: > 0 })
                        return new JsonResult(new { success = false,
                            message = $"El documento {cb.Clave} ya fue remitido a Finanzas. Solicita desbloqueo antes de modificarlo." });
                }

                // nov-2026: cada campo se actualiza solo si viene en el formulario. Antes, un campo
                // que no viajaba (un <select> deshabilitado en modo vista, como el Acuerdo Comercial,
                // o campos que ya no existen en la vista) se guardaba vacío y se perdía el dato al
                // marcar SAG/Sernapesca o al guardar Documentos Base.
                string? F(string key) { var val = Request.Form[key].FirstOrDefault(); return string.IsNullOrWhiteSpace(val) ? null : val.Trim(); }
                bool FBoolPreserve(string key, bool valorActual) => Request.Form.ContainsKey(key) ? Request.Form[key].Any(v => v == "true" || v == "on") : valorActual;
                int? FInt(string key) { var val = Request.Form[key].FirstOrDefault(); return int.TryParse(val, out var r) ? r : null; }
                int? ParseDinero(string key) => AtilsonCargoSpa.Helpers.MontoHelper.ParseEntero(Request.Form[key].FirstOrDefault()); // nov-2026: "25000,00" ya no queda en 2.500.000

                docDb.AplicaSag = Request.Form["docUpdates.AplicaSag"].Contains("true");
                docDb.AplicaSernapesca = Request.Form["docUpdates.AplicaSernapesca"].Contains("true");

                string? sagModalidadAnterior = docDb.SagModalidad;
                string? sagModalidadNueva = Request.Form.ContainsKey("docUpdates.SagModalidad") ? F("docUpdates.SagModalidad") : sagModalidadAnterior;
                bool sagModalidadCambio = !string.IsNullOrEmpty(sagModalidadNueva) && sagModalidadNueva != sagModalidadAnterior;
                if (Request.Form.ContainsKey("docUpdates.SagModalidad")) docDb.SagModalidad = sagModalidadNueva;

                bool isReqDocumental = new[] { 1, 3, 4, 7, 8, 10, 11, 14 }.Contains(op.IdTipoServicio ?? 0);
                docDb.CertificadoOrigen = !docDb.OrigenAutovisativo && (isReqDocumental || docDb.AplicaSag || docDb.AplicaSernapesca);

                if (Request.Form.ContainsKey("docUpdates.IdAgenciaAduana"))
                {
                    int? idAgenciaElegida = FInt("docUpdates.IdAgenciaAduana");
                    // Un selector vacío por re-renderización no puede borrar una
                    // agencia que ya está guardada ni deshabilitar los certificados.
                    if (idAgenciaElegida.HasValue && idAgenciaElegida.Value > 0)
                    {
                        string? nombreAgenciaSeleccionada = await _context.AgenciasAduanas.AsNoTracking()
                            .Where(x => x.Id == idAgenciaElegida.Value).Select(x => x.NombreAgencia).FirstOrDefaultAsync();
                        if (string.IsNullOrWhiteSpace(nombreAgenciaSeleccionada))
                            return new JsonResult(new { success = false, message = "La agencia seleccionada no existe en el maestro. Selecciónala nuevamente." });
                        docDb.IdAgenciaAduana = idAgenciaElegida.Value;
                        docDb.AgenciaAduana = nombreAgenciaSeleccionada;
                    }
                }
                if (Request.Form.ContainsKey("docUpdates.Dus"))
                {
                    string? numeroSolicitado = F("docUpdates.Dus");
                    if (!string.Equals(numeroSolicitado, docDb.DusDin, StringComparison.OrdinalIgnoreCase) &&
                        await _context.DocumentosAdicionalesOperacion.AnyAsync(x =>
                            x.IdOperacion == IdOperacion && x.IdUnidadTecnica == IdUnidadTecnica &&
                            (x.ClaveDocumento == "dus-primer" || x.ClaveDocumento == "dus-legalizado")))
                        return new JsonResult(new { success = false,
                            message = "El DUS tiene un envío documentado. No es posible cambiar el número sin un proceso de rectificación." });
                    docDb.DusDin = numeroSolicitado;
                }
                if (Request.Form.ContainsKey("docUpdates.Din")) docDb.Din = F("docUpdates.Din");
                if (Request.Form.ContainsKey("docUpdates.ValorDus")) docDb.ValorDus = ParseDinero("docUpdates.ValorDus"); // campo quitado de la vista (nov-2026): no se borra el dato
                if (Request.Form.ContainsKey("docUpdates.ValorDin")) docDb.ValorDin = ParseDinero("docUpdates.ValorDin");
                if (Request.Form.ContainsKey("docUpdates.ValorAclaracion")) docDb.ValorAclaracion = ParseDinero("docUpdates.ValorAclaracion");
                if (Request.Form.ContainsKey("docUpdates.ValorCancelacion")) docDb.ValorCancelacion = ParseDinero("docUpdates.ValorCancelacion");
                if (Request.Form.ContainsKey("docUpdates.ValorRoleo")) docDb.ValorRoleo = ParseDinero("docUpdates.ValorRoleo");

                if (Request.Form.ContainsKey("docUpdates.EstadoDocumental")) docDb.EstadoDocumental = F("docUpdates.EstadoDocumental");
                docDb.ExtensionDocumental = FBoolPreserve("docUpdates.ExtensionDocumental", docDb.ExtensionDocumental == true);
                docDb.GuiaVisado = FBoolPreserve("docUpdates.GuiaVisado", docDb.GuiaVisado == true);
                docDb.Roleo = FBoolPreserve("docUpdates.Roleo", docDb.Roleo == true);
                docDb.GeneracionIvv = FBoolPreserve("docUpdates.GeneracionIvv", docDb.GeneracionIvv == true);

                if (Request.Form.ContainsKey("docUpdates.AcuerdoOrigen")) docDb.AcuerdoOrigen = F("docUpdates.AcuerdoOrigen");
                if (Request.Form.ContainsKey("docUpdates.NumOri1")) docDb.RemisionOrigen1 = F("docUpdates.NumOri1"); if (Request.Form.ContainsKey("docUpdates.NumOri2")) docDb.RemisionOrigen2 = F("docUpdates.NumOri2"); if (Request.Form.ContainsKey("docUpdates.NumOri3")) docDb.NumOri3 = F("docUpdates.NumOri3"); if (Request.Form.ContainsKey("docUpdates.NumOri4")) docDb.NumOri4 = F("docUpdates.NumOri4");
                if (Request.Form.ContainsKey("docUpdates.ValOri1")) docDb.ValOri1 = ParseDinero("docUpdates.ValOri1"); if (Request.Form.ContainsKey("docUpdates.ValOri2")) docDb.ValOri2 = ParseDinero("docUpdates.ValOri2"); if (Request.Form.ContainsKey("docUpdates.ValOri3")) docDb.ValOri3 = ParseDinero("docUpdates.ValOri3"); if (Request.Form.ContainsKey("docUpdates.ValOri4")) docDb.ValOri4 = ParseDinero("docUpdates.ValOri4");

                if (Request.Form.ContainsKey("docUpdates.NumFit1")) docDb.CertFitosanitario = F("docUpdates.NumFit1"); if (Request.Form.ContainsKey("docUpdates.NumFit2")) docDb.NumFit2 = F("docUpdates.NumFit2"); if (Request.Form.ContainsKey("docUpdates.NumFit3")) docDb.NumFit3 = F("docUpdates.NumFit3"); if (Request.Form.ContainsKey("docUpdates.NumFit4")) docDb.NumFit4 = F("docUpdates.NumFit4");
                if (Request.Form.ContainsKey("docUpdates.ValFit1")) docDb.ValFit1 = ParseDinero("docUpdates.ValFit1"); if (Request.Form.ContainsKey("docUpdates.ValFit2")) docDb.ValFit2 = ParseDinero("docUpdates.ValFit2"); if (Request.Form.ContainsKey("docUpdates.ValFit3")) docDb.ValFit3 = ParseDinero("docUpdates.ValFit3"); if (Request.Form.ContainsKey("docUpdates.ValFit4")) docDb.ValFit4 = ParseDinero("docUpdates.ValFit4");

                if (Request.Form.ContainsKey("docUpdates.NumSan1")) docDb.CertSanitario = F("docUpdates.NumSan1"); if (Request.Form.ContainsKey("docUpdates.NumSan2")) docDb.NumSan2 = F("docUpdates.NumSan2"); if (Request.Form.ContainsKey("docUpdates.NumSan3")) docDb.NumSan3 = F("docUpdates.NumSan3"); if (Request.Form.ContainsKey("docUpdates.NumSan4")) docDb.NumSan4 = F("docUpdates.NumSan4");
                if (Request.Form.ContainsKey("docUpdates.ValSan1")) docDb.ValSan1 = ParseDinero("docUpdates.ValSan1"); if (Request.Form.ContainsKey("docUpdates.ValSan2")) docDb.ValSan2 = ParseDinero("docUpdates.ValSan2"); if (Request.Form.ContainsKey("docUpdates.ValSan3")) docDb.ValSan3 = ParseDinero("docUpdates.ValSan3"); if (Request.Form.ContainsKey("docUpdates.ValSan4")) docDb.ValSan4 = ParseDinero("docUpdates.ValSan4");

                if (Request.Form.ContainsKey("docUpdates.NumCod1")) docDb.NumCod1 = F("docUpdates.NumCod1"); if (Request.Form.ContainsKey("docUpdates.NumCla1")) docDb.NumCla1 = F("docUpdates.NumCla1"); if (Request.Form.ContainsKey("docUpdates.NumNep1")) docDb.NumNep1 = F("docUpdates.NumNep1");

                if (Request.Form.ContainsKey("docUpdates.FacturaExportacion")) docDb.FacturaExportacion = F("docUpdates.FacturaExportacion");
                if (Request.Form.ContainsKey("docUpdates.InstructivoCliente")) docDb.InstructivoCliente = F("docUpdates.InstructivoCliente");
                if (Request.Form.ContainsKey("docUpdates.NotificarA")) docDb.NotificarA = F("docUpdates.NotificarA");
                if (Request.Form.ContainsKey("docUpdates.CertExtra")) docDb.CertExtra = F("docUpdates.CertExtra");
                if (Request.Form.ContainsKey("docUpdates.CertLibreVenta")) docDb.CertLibreVenta = F("docUpdates.CertLibreVenta");
                if (Request.Form.ContainsKey("docUpdates.BookingAtilson")) docDb.BookingAtilson = F("docUpdates.BookingAtilson");
                if (Request.Form.ContainsKey("docUpdates.NumGuiaDespacho")) docDb.NumGuiaDespacho = F("docUpdates.NumGuiaDespacho");
                // 20-nov: la tarjeta «Guía de Despacho» envía docUpdates.GuiaDespacho; antes no se leía y el
                // número se perdía al guardar. Se guarda en ambas columnas para que coincidan en todas las vistas.
                if (Request.Form.ContainsKey("docUpdates.GuiaDespacho")) { docDb.GuiaDespacho = F("docUpdates.GuiaDespacho"); docDb.NumGuiaDespacho = docDb.GuiaDespacho; }
                // 20-nov: N° y actividad de «Cert. Captura AGA» tampoco se leían.
                if (Request.Form.ContainsKey("docUpdates.NumCapturaAga")) docDb.NumCapturaAga = F("docUpdates.NumCapturaAga");
                if (Request.Form.ContainsKey("docUpdates.LogCapturaAga")) docDb.LogCapturaAga = F("docUpdates.LogCapturaAga");
                if (Request.Form.ContainsKey("docUpdates.NumFullSet")) docDb.NumFullSet = F("docUpdates.NumFullSet");
                if (Request.Form.ContainsKey("docUpdates.TrackingDhl")) docDb.TrackingDhl = F("docUpdates.TrackingDhl");

                if (Request.Form.ContainsKey("docUpdates.LogGuia")) docDb.LogGuia = F("docUpdates.LogGuia");
                if (Request.Form.ContainsKey("docUpdates.LogInstructivo")) docDb.LogInstructivo = F("docUpdates.LogInstructivo");
                if (Request.Form.ContainsKey("docUpdates.LogBookingAtilson")) docDb.LogBookingAtilson = F("docUpdates.LogBookingAtilson");
                if (Request.Form.ContainsKey("docUpdates.LogFullSet")) docDb.LogFullSet = F("docUpdates.LogFullSet");
                if (Request.Form.ContainsKey("docUpdates.LogDhl")) docDb.LogDhl = F("docUpdates.LogDhl");
                if (Request.Form.ContainsKey("docUpdates.LogFactura")) docDb.LogFactura = F("docUpdates.LogFactura");
                if (Request.Form.ContainsKey("docUpdates.LogPacking")) docDb.LogPacking = F("docUpdates.LogPacking");
                if (Request.Form.ContainsKey("docUpdates.LogExtra")) docDb.LogExtra = F("docUpdates.LogExtra");
                if (Request.Form.ContainsKey("docUpdates.LogLibreVenta")) docDb.LogLibreVenta = DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogLibreVenta"].FirstOrDefault());

                if (Request.Form.ContainsKey("docUpdates.NumCap1")) docDb.NumCap1 = F("docUpdates.NumCap1"); if (Request.Form.ContainsKey("docUpdates.NumCap2")) docDb.NumCap2 = F("docUpdates.NumCap2"); if (Request.Form.ContainsKey("docUpdates.NumCap3")) docDb.NumCap3 = F("docUpdates.NumCap3"); if (Request.Form.ContainsKey("docUpdates.NumCap4")) docDb.NumCap4 = F("docUpdates.NumCap4");
                if (Request.Form.ContainsKey("docUpdates.NumCoa1")) docDb.NumCoa1 = F("docUpdates.NumCoa1"); if (Request.Form.ContainsKey("docUpdates.NumDt1")) docDb.NumDt1 = F("docUpdates.NumDt1");

                string uploadsFolder = Path.Combine(_env.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"), "uploads", "documentos");
                if (!Directory.Exists(uploadsFolder)) Directory.CreateDirectory(uploadsFolder);

                async Task SaveFile(IFormFile? file, Action<string> setPath)
                {
                    if (file == null || file.Length == 0) return;
                    string fileName = $"{op.Id}_{DateTime.Now.Ticks}_{Path.GetFileName(file.FileName).Replace(" ", "_")}";
                    using var stream = new FileStream(Path.Combine(uploadsFolder, fileName), FileMode.Create);
                    await file.CopyToAsync(stream);
                    setPath($"/uploads/documentos/{fileName}");
                }

                bool packingIncluidoAntes = PackingInstructivo.Incluido(docDb);
                string? instructivoAntes = docDb.RutaInstructivo;
                await SaveFile(UploadFactura, p => docDb.RutaFactura = p);
                await SaveFile(UploadGuia, p => docDb.RutaGuia = p);
                await SaveFile(UploadInstructivo, p => docDb.RutaInstructivo = p);
                await SaveFile(UploadPacking, p => docDb.RutaPacking = p);
                await SaveFile(UploadCertExtra, p => docDb.RutaCertExtra = p);
                await SaveFile(UploadLibreVenta, p => docDb.RutaLibreVenta = p);
                await SaveFile(UploadDhl, p => docDb.RutaDhl = p);
                await SaveFile(UploadOri1, p => docDb.EvidenciaOrigen1 = p);
                await SaveFile(UploadOri2, p => docDb.EvidenciaOrigen2 = p);
                await SaveFile(UploadOri3, p => docDb.EvidenciaOrigen3 = p);
                await SaveFile(UploadOri4, p => docDb.EvidenciaOrigen4 = p);
                await SaveFile(UploadCertFito, p => docDb.EvidenciaFito1 = p);
                await SaveFile(UploadFit2, p => docDb.EvidenciaFito2 = p);
                await SaveFile(UploadFit3, p => docDb.EvidenciaFito3 = p);
                await SaveFile(UploadFit4, p => docDb.EvidenciaFito4 = p);
                await SaveFile(UploadCertSanitario, p => docDb.EvidenciaSanitario1 = p);
                await SaveFile(UploadSan2, p => docDb.EvidenciaSanitario2 = p);
                await SaveFile(UploadSan3, p => docDb.EvidenciaSanitario3 = p);
                await SaveFile(UploadSan4, p => docDb.EvidenciaSanitario4 = p);
                await SaveFile(UploadCod1, p => docDb.EvidenciaCod1 = p);
                await SaveFile(UploadCod2, p => docDb.EvidenciaCod2 = p);
                await SaveFile(UploadCod3, p => docDb.EvidenciaCod3 = p);
                await SaveFile(UploadCod4, p => docDb.EvidenciaCod4 = p);
                await SaveFile(UploadCla1, p => docDb.EvidenciaCla1 = p);
                await SaveFile(UploadCla2, p => docDb.EvidenciaCla2 = p);
                await SaveFile(UploadCla3, p => docDb.EvidenciaCla3 = p);
                await SaveFile(UploadCla4, p => docDb.EvidenciaCla4 = p);
                await SaveFile(UploadNep1, p => docDb.EvidenciaNep1 = p);
                await SaveFile(UploadNep2, p => docDb.EvidenciaNep2 = p);
                await SaveFile(UploadNep3, p => docDb.EvidenciaNep3 = p);
                await SaveFile(UploadNep4, p => docDb.EvidenciaNep4 = p);
                await SaveFile(UploadCap1, p => docDb.EvidenciaCap1 = p);
                await SaveFile(UploadCap2, p => docDb.EvidenciaCap2 = p);
                await SaveFile(UploadCap3, p => docDb.EvidenciaCap3 = p);
                await SaveFile(UploadCap4, p => docDb.EvidenciaCap4 = p);
                await SaveFile(UploadCoa, p => docDb.EvidenciaCoa1 = p);
                await SaveFile(UploadDt, p => docDb.EvidenciaDt1 = p);
                await SaveFile(UploadBookingAtilson, p => docDb.RutaBookingAtilson = p);
                await SaveFile(UploadFullSet, p => docDb.RutaFullSet = p);
                await SaveFile(UploadCapturaAga, p => docDb.RutaCapturaAga = p);
                PackingInstructivo.Revincular(docDb, packingIncluidoAntes, instructivoAntes);

                if (Request.Form.ContainsKey("docUpdates.ObsOrigen")) docDb.ObsOrigen = F("docUpdates.ObsOrigen");
                if (Request.Form.ContainsKey("docUpdates.ObsCaptura")) docDb.ObsCaptura = F("docUpdates.ObsCaptura");
                if (Request.Form.ContainsKey("docUpdates.LogOrigen")) docDb.LogOrigen = AtilsonCargoSpa.Helpers.OrigenTrazabilidad.ConservarRevisiones(docDb.LogOrigen,
                    DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogOrigen"].FirstOrDefault()));
                if (Request.Form.ContainsKey("docUpdates.LogFitosanitario")) docDb.LogFitosanitario = AtilsonCargoSpa.Helpers.OrigenTrazabilidad.ConservarRevisiones(docDb.LogFitosanitario,
                    DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogFitosanitario"].FirstOrDefault()));
                if (Request.Form.ContainsKey("docUpdates.LogSanitario")) docDb.LogSanitario = AtilsonCargoSpa.Helpers.OrigenTrazabilidad.ConservarRevisiones(docDb.LogSanitario,
                    DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogSanitario"].FirstOrDefault()));
                if (Request.Form.ContainsKey("docUpdates.LogCaptura")) docDb.LogCaptura = AtilsonCargoSpa.Helpers.OrigenTrazabilidad.ConservarRevisiones(docDb.LogCaptura,
                    DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogCaptura"].FirstOrDefault()));
                if (Request.Form.ContainsKey("docUpdates.LogCoa")) docDb.LogCoa = DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogCoa"].FirstOrDefault());
                if (Request.Form.ContainsKey("docUpdates.LogDt")) docDb.LogDt = DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogDt"].FirstOrDefault());
                if (Request.Form.ContainsKey("docUpdates.LogCodaut")) docDb.LogCodaut = DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogCodaut"].FirstOrDefault());
                if (Request.Form.ContainsKey("docUpdates.LogClave")) docDb.LogClave = DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogClave"].FirstOrDefault());
                if (Request.Form.ContainsKey("docUpdates.LogNeppex")) docDb.LogNeppex = DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogNeppex"].FirstOrDefault());

                if (sagModalidadCambio) RegistrarLogSagModalidad(docDb, sagModalidadNueva!, User.Identity?.Name ?? "Sistema");

                op.FechaModificacion = DateTime.Now;
                op.UsuarioModificador = User.Identity?.Name ?? "Sistema";
                RegistrarHito(op, "DOCUMENTAL", $"Documentación guardada — DUS: {docDb.DusDin ?? "-"} | SAG: {(docDb.AplicaSag ? "Sí" : "No")} | Sernapesca: {(docDb.AplicaSernapesca ? "Sí" : "No")}");
                op.CorreoClienteEnviado = false;

                await _context.SaveChangesAsync();
                await _finanzasSync.SincronizarAsync(IdOperacion, User.Identity?.Name ?? "Sistema");

                if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = true });
                TempData["SuccessMsg"] = "Progreso documental guardado correctamente.";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error no controlado en {Clase}", nameof(DetalleModel));
                if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = false, message = ex.Message });
                TempData["ErrorMsg"] = "Error al guardar: " + ex.Message;
            }
            return RedirectToPage(new { id = IdOperacion });
        }

        // ===== Envío de Certificado Sanitario/Captura al cliente — portado de IndexModel =====
        public async Task<IActionResult> OnPostEnviarCertificadoClienteAsync(string idOperacion, string tipo,
            string correoDestino, int? idUnidadTecnica)
        {
            // Enviar desde la ruta vigente, pero con vínculo público de aprobación seguro.
            if (!int.TryParse((idOperacion ?? "").Replace("sub-", "").Replace("v3-", ""), out int id))
                return new JsonResult(new { success = false, message = "Número de operación inválido." });
            var servicio = HttpContext.RequestServices.GetRequiredService<RevisionCertificadoCorreoService>();
            var (ok, mensaje) = await servicio.EnviarAsync(id, tipo, correoDestino,
                $"{Request.Scheme}://{Request.Host}", idUnidadTecnica);
            return new JsonResult(new { success = ok, message = mensaje });
        }

        private void RegistrarLogSagModalidad(OperacionesDocumentale doc, string nuevaModalidad, string usuario)
        {
            string fecha = DateTime.Now.ToString("dd/MM/yyyy HH:mm");
            string texto = nuevaModalidad == "Planta"
                ? "SAG definido como EN PLANTA — sin costo para Atilson, Agencia ni Cliente."
                : "SAG definido como FUERA DE PLANTA (Puerto) — se activa el cobro para Atilson, Agencia y Cliente.";
            string color = nuevaModalidad == "Planta" ? "#16a34a" : "#d97706";
            string bg = nuevaModalidad == "Planta" ? "#f0fdf4" : "#fffbeb";
            string borde = nuevaModalidad == "Planta" ? "#bbf7d0" : "#fde68a";
            string entrada = $"<div style='border-left:2px solid {color}; padding:6px; margin-bottom:6px; background:{bg}; border-top:1px solid {borde}; border-right:1px solid {borde}; border-bottom:1px solid {borde};'><div style='display:flex; justify-content:space-between; align-items:center; margin-bottom:4px;'><span style='font-weight:800; color:{color}; text-transform:uppercase; font-size:10px;'>MODALIDAD SAG</span><span style='color:#64748b; font-size:9px;'>{fecha}</span></div><div style='color:#475569; font-size:10px; margin-bottom:3px;'>Por: <strong>{usuario}</strong></div><div style='color:#1e293b; font-size:11px; line-height:1.2;'>{texto}</div></div>\n";
            doc.LogFitosanitario = entrada + (doc.LogFitosanitario ?? "");
        }

        // ===== Gestión de Transbordo =====
        public async Task<IActionResult> OnPostGuardarTransbordoAsync(int IdOperacion, DateTime? FechaArriboTransbordo, int? DiasLibres)
        {
            var op = await _context.Operaciones.Include(o => o.GestionTransbordo).FirstOrDefaultAsync(o => o.Id == IdOperacion);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });

            var trans = op.GestionTransbordo;
            if (trans == null)
            {
                trans = new GestionTransbordo { IdOperacion = IdOperacion, FechaCreacion = DateTime.Now, UsuarioCreador = User.Identity?.Name ?? "Sistema" };
                _context.GestionesTransbordo.Add(trans);
            }

            trans.FechaArriboTransbordo = FechaArriboTransbordo;
            trans.DiasLibres = DiasLibres;
            trans.FechaModificacion = DateTime.Now;
            trans.UsuarioModificador = User.Identity?.Name ?? "Sistema";

            RegistrarHito(op, "MARITIMO", $"Transbordo — Puerto: {op.Transbordo ?? "-"} | Arribo: {FechaArriboTransbordo?.ToString("dd/MM/yyyy HH:mm") ?? "-"} | Días libres: {DiasLibres?.ToString() ?? "-"}");
            op.FechaModificacion = DateTime.Now;

            await _context.SaveChangesAsync();

            if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = true });
            TempData["SuccessMsg"] = "Gestión de transbordo actualizada.";
            return RedirectToPage(new { id = IdOperacion });
        }

        public async Task<IActionResult> OnPostConfirmarNuevaNaveTransbordoAsync(int IdOperacion, string? NuevaNaveConfirmada, DateTime? NuevoEtdTransbordo, DateTime? NuevoEtaDestinoFinal, bool SincronizarEtaOperacion)
        {
            var op = await _context.Operaciones
                .Include(o => o.GestionTransbordo)
                .Include(o => o.ExtracostosOperacions)
                .FirstOrDefaultAsync(o => o.Id == IdOperacion);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });

            var trans = op.GestionTransbordo;
            if (trans == null)
            {
                trans = new GestionTransbordo { IdOperacion = IdOperacion, FechaCreacion = DateTime.Now, UsuarioCreador = User.Identity?.Name ?? "Sistema" };
                _context.GestionesTransbordo.Add(trans);
            }

            bool esReconfirmacion = trans.NuevoEtdTransbordo.HasValue;

            trans.NuevaNaveConfirmada = NuevaNaveConfirmada;
            trans.NuevoEtdTransbordo = NuevoEtdTransbordo;
            trans.NuevoEtaDestinoFinal = NuevoEtaDestinoFinal;
            trans.FechaModificacion = DateTime.Now;
            trans.UsuarioModificador = User.Identity?.Name ?? "Sistema";

            if (SincronizarEtaOperacion && NuevoEtaDestinoFinal.HasValue)
            {
                op.EtaPod = NuevoEtaDestinoFinal;
            }

            RegistrarHito(op, "MARITIMO", $"Nueva nave de transbordo confirmada — Nave: {NuevaNaveConfirmada ?? "-"} | ETD: {NuevoEtdTransbordo?.ToString("dd/MM/yyyy HH:mm") ?? "-"} | ETA Final: {NuevoEtaDestinoFinal?.ToString("dd/MM/yyyy HH:mm") ?? "-"}");
            op.FechaModificacion = DateTime.Now;
            op.CorreoClienteEnviado = false;

            // Primera confirmación: se deja un extracosto en $0 para que Comercial/Finanzas
            // valide si el cambio de nave implica ajuste de tarifa — mismo patrón que LAR.
            if (!esReconfirmacion)
            {
                op.ExtracostosOperacions.Add(new ExtracostosOperacion
                {
                    TipoCosto = "Ajuste Nave Transbordo",
                    Motivo = $"Nave de transbordo confirmada: {NuevaNaveConfirmada ?? "-"}. Validar si corresponde ajuste de tarifa marítima.",
                    Monto = 0,
                    Moneda = "USD",
                    Evidencia = "Generado automáticamente por sistema",
                    FechaCreacion = DateTime.Now,
                    UsuarioCreador = User.Identity?.Name ?? "Sistema"
                });
            }

            await _context.SaveChangesAsync();
            await _finanzasSync.SincronizarAsync(IdOperacion, User.Identity?.Name ?? "Sistema");

            if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = true });
            TempData["SuccessMsg"] = "Nueva nave de transbordo confirmada.";
            return RedirectToPage(new { id = IdOperacion });
        }

        // ===== Marítimo — copiado tal cual del handler real de Index.cshtml.cs =====

        // ===== Marítimo — copiado tal cual del handler real de Index.cshtml.cs =====
        public async Task<IActionResult> OnPostQuickEditMaritimoAsync(
    int IdOperacion, int? IdNaviera, string? Nave, string? TipoTarifaMaritima, string? Transbordo,
    int? IdPuertoOrigen, int? IdPuertoDestino, string? TerminalTerrestreStr,
    DateTime? EtdPol, DateTime? EtaPod, DateTime? FechaStacking, DateTime? CutOffMatriz,
    DateTime? LateArrival, DateTime? ElarDate, DateTime? EtdReal, DateTime? EtaReal,
    int? CondicionPago, string? PropietarioContrato)
        {
            var operacion = await _context.Operaciones
                .Include(o => o.OperacionesTerrestres)
                .FirstOrDefaultAsync(o => o.Id == IdOperacion);

            if (operacion == null)
            {
                if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = false, message = "Operación no encontrada" });
                return RedirectToPage(new { id = IdOperacion });
            }

            int? salidaAntes = operacion.IdItinerario;
            DateTime? etdRealAntes = operacion.EtdReal;
            // Zarpe Real y Arribo Efectivo (30-nov): son de la NAVE. La pantalla es de fecha sin hora:
            // guardar el mismo día no cuenta como cambio (y no borra la hora ya registrada).
            bool cambiaZarpe = Request.Form.ContainsKey("EtdReal") && EtdReal?.Date != operacion.EtdReal?.Date;
            bool cambiaArribo = Request.Form.ContainsKey("EtaReal") && EtaReal?.Date != operacion.EtaReal?.Date;
            DateTime? zarpeFinal = cambiaZarpe ? EtdReal : operacion.EtdReal, arriboFinal = cambiaArribo ? EtaReal : operacion.EtaReal;
            string? errorReal =
                  cambiaZarpe && EtdReal?.Date > DateTime.Today ? "El Zarpe Real no puede ser una fecha futura."
                : cambiaArribo && EtaReal?.Date > DateTime.Today ? "El Arribo Efectivo no puede ser una fecha futura."
                : (cambiaZarpe || cambiaArribo) && zarpeFinal != null && arriboFinal != null && arriboFinal.Value.Date < zarpeFinal.Value.Date
                    ? "El Arribo Efectivo no puede ser anterior al Zarpe Real."
                : null;
            if (errorReal != null) return RechazarMaritimo(IdOperacion, errorReal);
            int? polAntesRuta = operacion.IdPuertoOrigen, podAntesRuta = operacion.IdPuertoDestino;
            var fotoNave = AtilsonCargoSpa.Services.FechasNave.De(operacion);
            if (Request.Form.ContainsKey("IdNaviera") && IdNaviera.HasValue) operacion.IdNaviera = IdNaviera.Value;
            if (Request.Form.ContainsKey("Nave"))
            {
                operacion.Nave = string.IsNullOrWhiteSpace(Nave) ? null : Nave.Trim().ToUpper();
                operacion.IdItinerario = await IdItinerarioValidoAsync(Request.Form["IdItinerario"].FirstOrDefault(), operacion.Nave, operacion.IdNaviera);
            }
            if (Request.Form.ContainsKey("TipoTarifaMaritima")) operacion.TipoTarifaMaritima = TipoTarifaMaritima;
            if (Request.Form.ContainsKey("Transbordo")) operacion.Transbordo = Transbordo;
            if (Request.Form.ContainsKey("IdPuertoOrigen") && IdPuertoOrigen.HasValue) operacion.IdPuertoOrigen = IdPuertoOrigen.Value;
            if (Request.Form.ContainsKey("IdPuertoDestino") && IdPuertoDestino.HasValue) operacion.IdPuertoDestino = IdPuertoDestino.Value;
            // nov-2026: si se cambian los puertos, origen y destino no pueden ser del mismo país.
            if ((operacion.IdPuertoOrigen != polAntesRuta || operacion.IdPuertoDestino != podAntesRuta)
                && await AtilsonCargoSpa.Helpers.PuertosHelper.MismoPaisAsync(_context, operacion.IdPuertoOrigen, operacion.IdPuertoDestino) is string paisRuta)
            {
                string msgRuta = AtilsonCargoSpa.Helpers.PuertosHelper.MensajeMismoPais(paisRuta);
                if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = false, message = msgRuta });
                TempData["ErrorMsg"] = msgRuta;
                return RedirectToPage(new { id = IdOperacion });
            }
            if (Request.Form.ContainsKey("EtdPol")) operacion.EtdPol = AtilsonCargoSpa.Services.FechasNave.ConservarHora(EtdPol, operacion.EtdPol);
            if (Request.Form.ContainsKey("EtaPod")) operacion.EtaPod = AtilsonCargoSpa.Services.FechasNave.ConservarHora(EtaPod, operacion.EtaPod);
            if (Request.Form.ContainsKey("FechaStacking")) operacion.FechaStacking = FechaStacking;
            if (Request.Form.ContainsKey("CutOffMatriz")) operacion.CutOffMatriz = CutOffMatriz;
            if (Request.Form.ContainsKey("LateArrival")) operacion.LateArrival = LateArrival;
            if (Request.Form.ContainsKey("ElarDate")) operacion.ElarDate = ElarDate;
            // Cambió la salida elegida en Nave / Viaje: el zarpe copiado de la anterior no aplica.
            await ItinerariosHelper.AjustarZarpeAlCambiarSalidaAsync(_context, operacion, salidaAntes, etdRealAntes);
            // Modalidad Collect/No Prepaid: cambiar esto re-sincroniza automáticamente
            // (SincronizarAsync corre abajo) y pasa de generar "Flete Marítimo" a
            // generar "Rebate Marítimo (Naviera/Cliente)" en TransaccionesFinanciera.
            if (Request.Form.ContainsKey("CondicionPago") && CondicionPago.HasValue) operacion.CondicionPago = CondicionPago.Value;
            // Propietario de Contrato (oct-2026): solo valores de la lista; "Otros" con texto.
            if (Request.Form.ContainsKey("PropietarioContrato"))
                AplicarPropietarioContrato(operacion, PropietarioContrato, Request.Form["PropietarioContratoOtro"].ToString());

            // Depósito de retiro vacío (oct-2026): con tramo marítimo se define aquí y se
            // replica a Terrestre (que lo muestra solo como información).
            if (Request.Form.ContainsKey("DepositoRetiro"))
                AplicarDepositoRetiro(operacion, Request.Form["DepositoRetiro"].ToString(), "MARITIMO");

            if (Request.Form.ContainsKey("TerminalTerrestreStr"))
            {
                var terrPrincipal = operacion.OperacionesTerrestres.FirstOrDefault(x => x.IdUnidadTecnica == null);
                if (terrPrincipal == null)
                {
                    terrPrincipal = new OperacionesTerrestre { IdOperacion = operacion.Id, FechaCreacion = DateTime.Now, UsuarioCreador = User.Identity?.Name ?? "Sistema", Activo = true };
                    operacion.OperacionesTerrestres.Add(terrPrincipal);
                }
                terrPrincipal.TerminalTerrestreStr = TerminalTerrestreStr;
            }

            operacion.FechaModificacion = DateTime.Now;
            operacion.UsuarioModificador = User.Identity?.Name ?? "Sistema";
            operacion.CorreoClienteEnviado = false;
            RegistrarHito(operacion, "MARITIMO", $"Datos marítimos actualizados — Naviera: {IdNaviera?.ToString() ?? "-"} | Nave: {Nave ?? "-"} | Tarifa: {TipoTarifaMaritima ?? "-"} | ETD: {EtdPol?.ToString("dd/MM HH:mm") ?? "-"} | Cond. Pago: {CondicionPago?.ToString() ?? "-"}");

            // Salida donde se registra cada fecha real (con la nave ya aplicada) y control contra su otro dato real.
            var fechasReales = new List<FechaRealPedida>();
            foreach (var (esZarpe, cambia, fecha) in new[] { (true, cambiaZarpe, EtdReal?.Date), (false, cambiaArribo, EtaReal?.Date) })
            {
                if (!cambia) continue;
                var (salida, motivo) = fecha == null
                    ? ((ItinerarioNave?)null, "")
                    : await AtilsonCargoSpa.Services.CicloNave.SalidaParaFechaRealAsync(_context, operacion, esZarpe);
                if (salida != null && esZarpe && !cambiaArribo && salida.ArriboEfectivo != null && fecha > salida.ArriboEfectivo.Value.Date)
                    return RechazarMaritimo(IdOperacion, $"El Zarpe Real no puede ser posterior al arribo efectivo de la salida ({salida.ArriboEfectivo:dd/MM/yyyy}).");
                if (salida != null && !esZarpe && !cambiaZarpe && salida.ZarpeEfectivo != null && fecha < salida.ZarpeEfectivo.Value.Date)
                    return RechazarMaritimo(IdOperacion, $"El Arribo Efectivo no puede ser anterior al zarpe efectivo de la salida ({salida.ZarpeEfectivo:dd/MM/yyyy}).");
                fechasReales.Add(new FechaRealPedida(esZarpe, fecha, salida, motivo));
            }

            await _context.SaveChangesAsync();
            // Correo a los clientes solo si el usuario lo pidió en la confirmación.
            bool notificarNave = string.Equals(Request.Form["NotificarNave"].FirstOrDefault(), "true", StringComparison.OrdinalIgnoreCase);
            string avisoReal = await RegistrarFechasRealesAsync(IdOperacion, fechasReales, notificarNave);
            await _finanzasSync.SincronizarAsync(IdOperacion, User.Identity?.Name ?? "Sistema");
            // Fechas de la nave (ETD, ETA, stacking, corte): lo que cambió aquí pasa a la salida y a todos sus bookings.
            var fechasNave = await AtilsonCargoSpa.Services.FechasNave.DesdeBookingAsync(_context, operacion, fotoNave, User.Identity?.Name ?? "Sistema", "Detalle");
            string mensajeNave = $"{avisoReal} {fechasNave.Mensaje().Trim()}".Trim();

            if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = true, stackingOtros = fechasNave.Otros, mensajeNave });
            TempData["SuccessMsg"] = "Información marítima actualizada. " + mensajeNave;
            return RedirectToPage(new { id = IdOperacion });
        }

        private IActionResult RechazarMaritimo(int idOperacion, string mensaje)
        {
            if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = false, message = mensaje });
            TempData["ErrorMsg"] = mensaje;
            return RedirectToPage(new { id = idOperacion });
        }

        // Fecha real escrita en Detalle y la salida del maestro donde corresponde registrarla.
        private sealed record FechaRealPedida(bool EsZarpe, DateTime? Fecha, ItinerarioNave? Salida, string Motivo);

        // Mismo registro que el Mainboard e Itinerarios (Services/CicloNaveServicio.cs): con salida, queda en
        // la nave y en sus operaciones; sin salida, solo en este booking. Borrar corrige solo este booking.
        private async Task<string> RegistrarFechasRealesAsync(int idOperacion, List<FechaRealPedida> pedidas, bool notificar)
        {
            if (pedidas.Count == 0) return "";
            var op = await _context.Operaciones
                .Include(o => o.IdClienteNavigation)
                .Include(o => o.IdNavieraNavigation)
                .Include(o => o.IdPuertoOrigenNavigation)
                .Include(o => o.IdPuertoDestinoNavigation)
                .Include(o => o.Unidadestecnicas)
                .FirstAsync(o => o.Id == idOperacion);
            string usuario = User.Identity?.Name ?? "Sistema";
            string? copia = User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;
            var partes = new List<string>();

            foreach (var p in pedidas)
            {
                string nombre = p.EsZarpe ? "Zarpe Real" : "Arribo Efectivo";
                if (p.Fecha != null && p.Salida != null)
                {
                    // Mismo día que ya tenía la salida: se conserva su hora.
                    var valor = AtilsonCargoSpa.Services.FechasNave.ConservarHora(p.Fecha, p.EsZarpe ? p.Salida.ZarpeEfectivo : p.Salida.ArriboEfectivo);
                    var res = await AtilsonCargoSpa.Services.CicloNave.RegistrarEnSalidaAsync(_context, _emailService, p.Salida, valor, p.EsZarpe,
                        notificar, usuario, copia, $"Detalle, booking {op.NumeroBooking}", op.Id);
                    partes.Add(res.Resumen(nombre, p.Salida.NaveViaje, op.Id, notificar));
                    continue;
                }
                bool cambio = p.EsZarpe
                    ? AtilsonCargoSpa.Services.CicloNave.AplicarZarpe(op, p.Fecha, usuario, "Detalle")
                    : AtilsonCargoSpa.Services.CicloNave.AplicarArribo(op, p.Fecha, usuario, "Detalle");
                if (!cambio) continue;
                if (p.Fecha == null) { partes.Add($"{nombre} borrado solo en este booking."); continue; }
                string texto = $"{nombre} registrado solo en este booking: {p.Motivo}.";
                if (notificar)
                {
                    var error = await AtilsonCargoSpa.Services.CicloNave.NotificarAsync(_emailService, op, p.EsZarpe, usuario, copia);
                    texto += error == null ? " Confirmación enviada al cliente." : $" No se envió el correo: {error}.";
                }
                partes.Add(texto);
            }
            await _context.SaveChangesAsync();
            return string.Join(" ", partes);
        }

        // ===== Gate — copiado tal cual del handler real de Index.cshtml.cs =====
        public async Task<IActionResult> OnPostUpdateGateAsync(int IdOperacion, string? GestionaGate, string? PagoGate, string? TipoGate)
        {
            var op = await _context.Operaciones.FindAsync(IdOperacion);
            if (op != null)
            {
                if (op.GateBloqueado)
                {
                    if (Request.Headers["X-Requested-With"] == "XMLHttpRequest")
                        return new JsonResult(new { success = false, message = "Gate bloqueado: solicita el desbloqueo a Finanzas." });
                    TempData["ErrorMsg"] = "Gate bloqueado: solicita el desbloqueo a Finanzas.";
                    return RedirectToPage(new { id = IdOperacion });
                }

                op.GestionaGate = GestionaGate; op.PagoGate = PagoGate; op.TipoGate = TipoGate; op.CorreoClienteEnviado = false;
                op.GateBloqueado = true;
                RegistrarHito(op, "GENERAL", $"Gate guardado y bloqueado — Tipo: {TipoGate ?? "-"} | Gestiona: {GestionaGate ?? "-"} | Pago: {PagoGate ?? "-"}");
                await _context.SaveChangesAsync();
                await _finanzasSync.SincronizarAsync(IdOperacion, User.Identity?.Name ?? "Sistema");
                await SincronizarResponsabilidadGateAsync(IdOperacion, GestionaGate, PagoGate);

                if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = true });
                TempData["SuccessMsg"] = "Configuración de Gate guardada y bloqueada con éxito.";
            }
            else if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = false, message = "Operación no encontrada" });
            return RedirectToPage(new { id = IdOperacion });
        }

        private async Task SincronizarResponsabilidadGateAsync(int idOperacion, string? gestionaGate, string? pagoGate)
        {
            string responsablePago;
            string responsable;

            if (gestionaGate == "Cliente gestiona directo")
            {
                responsablePago = "CLIENTE";
                responsable = "CLIENTE";
            }
            else
            {
                responsablePago = (pagoGate ?? "").Contains("Agencia", StringComparison.OrdinalIgnoreCase) ? "AGENCIA" : "ATILSON";
                responsable = "CLIENTE";
            }
            // "Gate out incluido para cliente": el Gate OUT lo asume Atilson (el Gate IN se cobra igual).
            bool gateOutIncluido = gestionaGate == "Gate out incluido para cliente" || gestionaGate == "Atilson entrega concesión incluido para cliente";

            var txsGate = await _context.TransaccionesFinancieras
                .Where(t => t.IdOperacion == idOperacion && t.TipoMovimiento == "EGRESO" &&
                            ((t.Concepto ?? "").Contains("Gate OUT Contenedor") || (t.Concepto ?? "").Contains("Gate IN Contenedor")))
                .ToListAsync();

            if (!txsGate.Any()) return;

            foreach (var tx in txsGate)
            {
                tx.ResponsablePago = responsablePago;
                tx.Responsable = gateOutIncluido && (tx.Concepto ?? "").Contains("Gate OUT Contenedor") ? "ATILSON" : responsable;
                tx.FechaModificacion = DateTime.Now;
                tx.UsuarioModificador = User.Identity?.Name ?? "Sistema";
            }
            await _context.SaveChangesAsync();
        }

        public string? ObtenerAcuerdoSugerido(Operacione op)
        {
            // Esta sugerencia (y el "no cobro" que implica) es una condición comercial
            // exclusiva del cliente especial (Promar) — nunca se ofrece a un cliente
            // estándar, aunque el puerto de destino coincida con una regla de ReglasTlc.
            if (op.IdClienteNavigation?.EsClienteEspecial != true) return null;

            string? pais = op.IdPuertoDestinoNavigation?.Pais?.Trim().ToUpper();
            if (string.IsNullOrEmpty(pais)) return null;

            string? puerto = op.IdPuertoDestinoNavigation?.NombrePuerto?.Trim().ToUpper();

            var reglas = _context.ReglasTlc
                .Where(r => r.EsActiva && r.Pais.ToUpper() == pais)
                .ToList();

            // Prioriza una regla específica de puerto sobre una regla general de país.
            var reglaEspecifica = reglas.FirstOrDefault(r => !string.IsNullOrEmpty(r.Puerto) && r.Puerto.Trim().ToUpper() == puerto);
            var reglaGeneral = reglas.FirstOrDefault(r => string.IsNullOrEmpty(r.Puerto));

            return (reglaEspecifica ?? reglaGeneral)?.AcuerdoOrigenKey;
        }

        // ===== Matriz y B/L =====
        // oct-2026: el Tipo de emisión (y el Lugar de emisión si es Originales) se
        // maneja en "Gestión de Matriz" y es obligatorio. La "Corrección de BL" ya no se
        // guarda acá: tiene su propio botón y handler (OnPostRegistrarCorreccionBlAsync),
        // porque puede haber varias correcciones y cada una genera su costo.
        public async Task<IActionResult> OnPostUpdateMatrizAsync(int IdOperacion, bool MatrizPresentada, IFormFile? EvidenciaMatriz, IFormFile? EvidenciaEnvioNaviera, string? NumeroBL, IFormFile? ArchivoBL, IFormFile? RespaldoMatriz = null)
        {
            bool esAjax = Request.Headers["X-Requested-With"] == "XMLHttpRequest";
            IActionResult Error(string mensaje)
            {
                if (esAjax) return new JsonResult(new { success = false, message = mensaje });
                TempData["ErrorMsg"] = mensaje;
                return RedirectToPage(new { id = IdOperacion });
            }

            var op = await _context.Operaciones.Include(o => o.OperacionesDocumentales).FirstOrDefaultAsync(o => o.Id == IdOperacion);
            if (op == null) return Error("Operación no encontrada.");

            // 1) Validar todo antes de tocar nada.
            EmisionBlHelper.Seleccion? emisionMatriz = null;
            if (Request.Form.ContainsKey("TipoEmisionBlMarker"))
            {
                emisionMatriz = EmisionBlHelper.LeerFormulario(Request.Form);
                var errEmision = EmisionBlHelper.Validar(emisionMatriz, tipoObligatorio: true);
                if (errEmision != null) return Error($"Gestión de Matriz: {errEmision}");
            }

            // Archivos de la matriz y el B/L: cualquier formato de documento, máx. 15 MB.
            foreach (var (archivo, nombreCampo) in new[] { (EvidenciaMatriz, "La evidencia de la matriz"), (EvidenciaEnvioNaviera, "La evidencia de envío a naviera"), (RespaldoMatriz, "El respaldo de matriz"), (ArchivoBL, "El B/L") })
            {
                if (archivo == null || archivo.Length == 0) continue;
                var errorMatriz = await ArchivosDocumentales.ValidarAsync(archivo, 15, nombreCampo);
                if (errorMatriz != null) return Error(errorMatriz);
            }

            // 2) Guardar Matriz / B/L. 20-nov: en la ficha principal (la que muestran Documental y el Detalle).
            var docDb = op.OperacionesDocumentales.FirstOrDefault(x => x.IdUnidadTecnica == null)
                        ?? op.OperacionesDocumentales.OrderBy(x => x.Id).FirstOrDefault();
            if (docDb == null) { docDb = new OperacionesDocumentale { FechaCreacion = DateTime.Now, UsuarioCreador = User.Identity?.Name ?? "Sistema", Activo = true }; op.OperacionesDocumentales.Add(docDb); }
            docDb.MatrizPresentada = MatrizPresentada;
            if (!string.IsNullOrWhiteSpace(NumeroBL)) docDb.NumeroBL = NumeroBL.Trim();
            if (Request.Form.ContainsKey("docUpdates.LogMatriz")) docDb.LogMatriz = DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogMatriz"].FirstOrDefault());

            string emisionAntes = EmisionBlHelper.Resumen(op);
            if (emisionMatriz != null) EmisionBlHelper.Aplicar(op, emisionMatriz);

            string uploadsFolder = Path.Combine(_env.WebRootPath, "uploads", "evidencias");
            if (!Directory.Exists(uploadsFolder)) Directory.CreateDirectory(uploadsFolder);
            if (EvidenciaMatriz != null && EvidenciaMatriz.Length > 0) { string uNameMatriz = $"{op.Id}_Matriz_{DateTime.Now.Ticks}_{Path.GetFileName(EvidenciaMatriz.FileName).Replace(" ", "_")}"; using (var stream = new FileStream(Path.Combine(uploadsFolder, uNameMatriz), FileMode.Create)) await EvidenciaMatriz.CopyToAsync(stream); docDb.EvidenciaMatriz = $"/uploads/evidencias/{uNameMatriz}"; }
            // 20-nov: la evidencia de envío a naviera se guardaba en disco pero no quedaba asociada a la
            // operación (por eso «no se guardaba»). Ahora queda como evidencia de la matriz.
            if (EvidenciaEnvioNaviera != null && EvidenciaEnvioNaviera.Length > 0) { string uNameEnvio = $"{op.Id}_EnvioNaviera_{DateTime.Now.Ticks}_{Path.GetFileName(EvidenciaEnvioNaviera.FileName).Replace(" ", "_")}"; using (var stream = new FileStream(Path.Combine(uploadsFolder, uNameEnvio), FileMode.Create)) await EvidenciaEnvioNaviera.CopyToAsync(stream); if (EvidenciaMatriz == null || EvidenciaMatriz.Length == 0) docDb.EvidenciaMatriz = $"/uploads/evidencias/{uNameEnvio}"; }
            if (ArchivoBL != null && ArchivoBL.Length > 0) { string uNameBL = $"{op.Id}_BL_{DateTime.Now.Ticks}_{Path.GetFileName(ArchivoBL.FileName).Replace(" ", "_")}"; using (var stream = new FileStream(Path.Combine(uploadsFolder, uNameBL), FileMode.Create)) await ArchivoBL.CopyToAsync(stream); docDb.RutaBL = $"/uploads/evidencias/{uNameBL}"; }

            if (RespaldoMatriz != null && RespaldoMatriz.Length > 0)
            {
                string nombreRespaldo = $"{op.Id}_RespaldoMatriz_{Guid.NewGuid():N}_{ArchivosDocumentales.NombreSeguro(RespaldoMatriz.FileName)}";
                await using (var stream = new FileStream(Path.Combine(uploadsFolder, nombreRespaldo), FileMode.CreateNew))
                    await RespaldoMatriz.CopyToAsync(stream);
                _context.DocumentosAdicionalesOperacion.Add(EventosDocumentales.Crear(op.Id, docDb.IdUnidadTecnica, EventosDocumentales.MatrizRespaldo,
                    Path.GetFileName(RespaldoMatriz.FileName), User.Identity?.Name, $"/uploads/evidencias/{nombreRespaldo}"));
            }

            string emisionDespues = EmisionBlHelper.Resumen(op);
            if (emisionAntes != emisionDespues)
                _context.DocumentosAdicionalesOperacion.Add(EventosDocumentales.Crear(op.Id, docDb.IdUnidadTecnica, EventosDocumentales.MatrizBl,
                    $"Emisión del B/L: {(emisionAntes == "" ? "sin definir" : emisionAntes)} → {(emisionDespues == "" ? "sin definir" : emisionDespues)}", User.Identity?.Name));
            op.FechaModificacion = DateTime.Now; op.UsuarioModificador = User.Identity?.Name ?? "Sistema";
            string archivosGuardados = string.Join(", ", new[] {
                (EvidenciaEnvioNaviera?.Length > 0 || EvidenciaMatriz?.Length > 0) ? "evidencia matriz" : null,
                RespaldoMatriz?.Length > 0 ? "respaldo matriz" : null,
                ArchivoBL?.Length > 0 ? "archivo B/L" : null }.Where(x => x != null));
            RegistrarHito(op, "DOCUMENTAL", $"Matriz actualizada — Presentada: {(MatrizPresentada ? "✓ Confirmada" : "Pendiente")} | B/L: {NumeroBL ?? "-"} | Emisión: {(emisionDespues == "" ? "-" : emisionDespues)}" + (archivosGuardados == "" ? "" : $" | Archivos: {archivosGuardados}"));
            if (emisionAntes != emisionDespues)
                RegistrarHito(op, "MARITIMO", $"Emisión B/L actualizada desde Matriz — {(emisionAntes == "" ? "Sin emisión" : emisionAntes)} → {emisionDespues}");
            op.CorreoClienteEnviado = false;

            await _context.SaveChangesAsync();
            await _finanzasSync.SincronizarAsync(IdOperacion, User.Identity?.Name ?? "Sistema");

            if (esAjax) return new JsonResult(new { success = true });
            TempData["SuccessMsg"] = "Documentación de Matriz y B/L actualizada correctamente.";
            return RedirectToPage(new { id = IdOperacion });
        }

        // Corrección de BL (oct-2026). Puede haber varias por booking ("Primera corrección",
        // "Segunda corrección"...), cada una con uno o más motivos. Cada corrección queda
        // guardada como un extracosto Marítimo propio (fecha, hora, usuario, motivos,
        // evidencia y costo de la naviera) y FinanzasSyncService la refleja en Control
        // Financiero como una línea nueva. Si entre los motivos está "Cambio emisión" o
        // "Cambio lugar de emisión", el valor nuevo se aplica a la operación (Matriz,
        // Documental y Finanzas), igual que antes.
        public async Task<IActionResult> OnPostRegistrarCorreccionBlAsync(int IdOperacion, List<string>? MotivosCorreccionBl, string? CorreccionBlComentario, IFormFile? EvidenciaCorreccionBl)
        {
            IActionResult Error(string mensaje) => new JsonResult(new { success = false, message = $"Corrección de BL: {mensaje}" });

            var op = await _context.Operaciones
                .Include(o => o.ExtracostosOperacions)
                .FirstOrDefaultAsync(o => o.Id == IdOperacion && !o.IsDeleted);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });

            // Motivos marcados, en el mismo orden de la lista.
            var marcados = (MotivosCorreccionBl ?? new List<string>())
                .Select(EmisionBlHelper.NormalizarMotivo)
                .Where(m => m != null).Select(m => m!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var motivos = EmisionBlHelper.MotivosCorreccion.Where(m => marcados.Contains(m))
                .Concat(marcados.Where(m => !EmisionBlHelper.MotivosCorreccion.Contains(m)))
                .ToList();
            if (motivos.Count == 0) return Error("marca al menos un motivo.");

            string? comentario = string.IsNullOrWhiteSpace(CorreccionBlComentario) ? null : CorreccionBlComentario.Trim();
            if (comentario != null && comentario.Length > 400) comentario = comentario.Substring(0, 400);
            bool cambioEmision = motivos.Contains(EmisionBlHelper.MotivoCambioEmision);
            bool cambioLugar = motivos.Contains(EmisionBlHelper.MotivoCambioLugar);
            var vigente = EmisionBlHelper.DesdeOperacion(op);

            // "Cambio emisión" (pasar a otro tipo) y "Cambio lugar de emisión" (mismo
            // Originales, otro lugar) se excluyen entre sí.
            if (cambioEmision && cambioLugar)
                return Error("marca solo uno entre \"Cambio emisión\" y \"Cambio lugar de emisión\".");

            EmisionBlHelper.Seleccion? emisionCorregida = null;
            string? lugarCorregido = null;
            if (cambioEmision)
            {
                // Si el nuevo tipo es Originales, el lugar se elige en el mismo bloque.
                emisionCorregida = EmisionBlHelper.LeerFormulario(Request.Form, "CorreccionTipoEmisionBl", "CorreccionTipoEmisionBlOtro", "CorreccionLugarEmision");
                var errCorr = EmisionBlHelper.Validar(emisionCorregida, tipoObligatorio: true);
                if (errCorr != null) return Error(errCorr);
                if (emisionCorregida.Tipo == vigente.Tipo && emisionCorregida.Tipo != EmisionBlHelper.Otro)
                    return Error("el nuevo tipo de emisión es igual al actual.");
            }
            else if (cambioLugar)
            {
                if (!vigente.TieneOriginales)
                    return Error("\"Cambio lugar de emisión\" solo aplica cuando la emisión es Originales.");
                lugarCorregido = EmisionBlHelper.NormalizarNombre(Request.Form["CorreccionLugarEmision"].ToString());
                if (string.IsNullOrWhiteSpace(lugarCorregido) || !EmisionBlHelper.LugaresEmision.Contains(lugarCorregido))
                    return Error("selecciona el nuevo Lugar de emisión.");
                if (lugarCorregido == vigente.Lugar)
                    return Error("el nuevo Lugar de emisión es igual al actual.");
            }
            if (motivos.Contains(EmisionBlHelper.MotivoOtros) && comentario == null)
                return Error("con el motivo \"Otros\" debes escribir las observaciones.");

            // Costo (nov-2026): siempre la tarifa de Comercial (catálogo de la naviera o tarifa
            // general). Operaciones no lo escribe; sin tarifa queda en 0 "por valorizar" en
            // Finanzas. Una excepción puntual se ajusta en Comercial › Acuerdos Operativos.
            DateTime ahora = DateTime.Now;
            string usuario = User.Identity?.Name ?? "Sistema";
            var sugerencia = await CorreccionBlHelper.SugerirCostoAsync(_context, op, ahora);
            decimal monto = sugerencia?.Monto ?? 0m;
            string moneda = string.IsNullOrWhiteSpace(sugerencia?.Moneda) ? "USD" : sugerencia!.Moneda!;
            string notaCosto = sugerencia?.NotaCatalogo ?? "Por valorizar en Finanzas";

            string uploadsFolder = Path.Combine(_env.WebRootPath, "uploads", "evidencias");
            if (!Directory.Exists(uploadsFolder)) Directory.CreateDirectory(uploadsFolder);
            string? rutaEvidencia = null;
            if (EvidenciaCorreccionBl != null && EvidenciaCorreccionBl.Length > 0)
            {
                string uNameCorrBl = $"{op.Id}_CorreccionBL_{ahora.Ticks}_{Path.GetFileName(EvidenciaCorreccionBl.FileName).Replace(" ", "_")}";
                using (var stream = new FileStream(Path.Combine(uploadsFolder, uNameCorrBl), FileMode.Create)) await EvidenciaCorreccionBl.CopyToAsync(stream);
                rutaEvidencia = $"/uploads/evidencias/{uNameCorrBl}";
            }

            // Cambios de emisión / lugar que trae la corrección.
            string detalleCambio = "";
            if (emisionCorregida != null)
            {
                string antes = EmisionBlHelper.Resumen(op);
                EmisionBlHelper.Aplicar(op, emisionCorregida);
                detalleCambio = $"Emisión {(antes == "" ? "sin definir" : antes)} → {EmisionBlHelper.Resumen(op)}";
                op.CorreccionBlNuevoValor = op.TipoEmisionBl;
            }
            else if (lugarCorregido != null)
            {
                detalleCambio = $"Lugar de emisión {op.UbicacionOriginalesDestino ?? "-"} → {lugarCorregido}";
                op.UbicacionOriginalesDestino = lugarCorregido;
                op.CorreccionBlNuevoValor = lugarCorregido;
            }
            else op.CorreccionBlNuevoValor = null;

            int numero = CorreccionBlHelper.SiguienteNumero(op);
            string ordinal = CorreccionBlHelper.Ordinal(numero);
            op.ExtracostosOperacions.Add(new ExtracostosOperacion
            {
                TipoCosto = CorreccionBlHelper.TipoCosto(numero),
                Motivo = CorreccionBlHelper.ArmarMotivo(motivos, detalleCambio, comentario, notaCosto),
                Monto = monto,
                Moneda = moneda,
                GrupoOperativo = CorreccionBlHelper.GrupoOperativo,
                Evidencia = rutaEvidencia ?? CorreccionBlHelper.EvidenciaSinArchivo,
                FechaCreacion = ahora,
                UsuarioCreador = usuario
            });

            // La última corrección también queda en los campos de la operación (los usa el
            // asunto del correo a la naviera). TipoCorreccionBl guarda un solo motivo, como antes.
            op.TipoCorreccionBl = motivos[0];
            op.CorreccionBlComentario = comentario;
            if (rutaEvidencia != null) op.EvidenciaCorreccionBl = rutaEvidencia;

            string obs = comentario == null ? "" : $" · Obs: {LimpiarParaHistorial(comentario)}";
            string costoHito = monto > 0 ? $" · Costo: {CorreccionBlHelper.FormatearMonto(monto, moneda)} + IVA" : " · Costo: por valorizar";
            RegistrarHito(op, "MARITIMO", $"{ordinal} de BL registrada — Motivos: {string.Join(", ", motivos)}{(detalleCambio == "" ? "" : $" — {detalleCambio}")}{obs}{costoHito}");
            _context.DocumentosAdicionalesOperacion.Add(EventosDocumentales.Crear(op.Id, null, EventosDocumentales.MatrizCambios,
                $"{ordinal}: {string.Join(", ", motivos)}{(detalleCambio == "" ? "" : $" · {detalleCambio}")}{(comentario == null ? "" : $" · {comentario}")}",
                usuario, rutaEvidencia, fecha: ahora));
            op.FechaModificacion = ahora; op.UsuarioModificador = usuario;
            if (detalleCambio != "") op.CorreoClienteEnviado = false;

            await _context.SaveChangesAsync();
            await _finanzasSync.SincronizarAsync(IdOperacion, usuario);

            return new JsonResult(new { success = true, numero, message = $"{ordinal} registrada." });
        }

        // Compatibilidad con clientes antiguos: Documental ya no puede modificar la emisión B/L.
        // Su origen editable es exclusivamente Marítimo > Gestión de Matriz y B/L.
        public IActionResult OnPostGuardarEmisionBl(int IdOperacion) =>
            BadRequest(new { success = false, message = "La emisión de B/L es informativa en Documental. Modifícala desde Marítimo > Gestión de Matriz y B/L." });

        // ===== Depósito de retiro vacío (oct-2026) =====
        // Dónde se define según el servicio: con tramo marítimo, en Marítimo; solo
        // terrestre, en Terrestre (como siempre); solo documental, en Documental. Siempre
        // se guarda en el registro terrestre principal (DepositoRetiro), que es el que usa
        // FinanzasSyncService para la tarifa del Gate del depósito, y se replica a los
        // contenedores que no tenían uno distinto.
        private bool AplicarDepositoRetiro(Operacione op, string? deposito, string modulo)
        {
            string? nuevo = string.IsNullOrWhiteSpace(deposito) ? null : deposito.Trim();
            var principal = op.OperacionesTerrestres.FirstOrDefault(x => x.IdUnidadTecnica == null);
            if (principal == null)
            {
                if (nuevo == null) return false;
                principal = new OperacionesTerrestre { IdOperacion = op.Id, FechaCreacion = DateTime.Now, UsuarioCreador = User.Identity?.Name ?? "Sistema", Activo = true };
                op.OperacionesTerrestres.Add(principal);
            }
            string? anterior = string.IsNullOrWhiteSpace(principal.DepositoRetiro) ? null : principal.DepositoRetiro.Trim();
            if (string.Equals(anterior, nuevo, StringComparison.OrdinalIgnoreCase)) return false;

            principal.DepositoRetiro = nuevo;
            principal.FechaModificacion = DateTime.Now;
            principal.UsuarioModificador = User.Identity?.Name ?? "Sistema";
            foreach (var terrUnidad in op.OperacionesTerrestres.Where(x => x.IdUnidadTecnica != null))
            {
                if (string.IsNullOrWhiteSpace(terrUnidad.DepositoRetiro) || string.Equals(terrUnidad.DepositoRetiro.Trim(), anterior, StringComparison.OrdinalIgnoreCase))
                    terrUnidad.DepositoRetiro = nuevo;
            }
            RegistrarHito(op, modulo, $"Depósito retiro vacío: {anterior ?? "sin definir"} → {nuevo ?? "sin definir"}");
            return true;
        }

        // Depósito de retiro vacío desde Documental (servicio solo documental).
        public async Task<IActionResult> OnPostGuardarDepositoRetiroAsync(int IdOperacion, string? DepositoRetiro)
        {
            var op = await _context.Operaciones.Include(o => o.OperacionesTerrestres).FirstOrDefaultAsync(o => o.Id == IdOperacion && !o.IsDeleted);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });
            if (string.IsNullOrWhiteSpace(DepositoRetiro)) return new JsonResult(new { success = false, message = "Selecciona el depósito de retiro vacío." });

            if (AplicarDepositoRetiro(op, DepositoRetiro, "DOCUMENTAL"))
            {
                op.FechaModificacion = DateTime.Now;
                op.UsuarioModificador = User.Identity?.Name ?? "Sistema";
                await _context.SaveChangesAsync();
                await _finanzasSync.SincronizarAsync(IdOperacion, User.Identity?.Name ?? "Sistema");
            }
            return new JsonResult(new { success = true });
        }

        public const string PrefijoHitoCorreccionBl = "Corrección de BL — ";

        private static string LimpiarParaHistorial(string texto) =>
            texto.Replace("|", "/").Replace("\r", " ").Replace("\n", " ").Trim();

        // ===== Responsabilidad (Pagado Por / Responsable) — copiado tal cual =====
        public async Task<IActionResult> OnPostGuardarResponsabilidadAsync(int idOperacion, string concepto, string pagadoPor, string responsable)
        {
            // El flete marítimo va por contenedor (oct-2026): "Flete Marítimo (MSC)" aplica también a
            // "Flete Marítimo (Uxx) (MSC)" de los demás contenedores.
            bool esFleteMar = (concepto ?? "").StartsWith("Flete Marítimo");
            var transacciones = (await _context.TransaccionesFinancieras
                .Where(t => t.IdOperacion == idOperacion && (t.Concepto == concepto || (esFleteMar && t.Concepto.StartsWith("Flete Marítimo"))))
                .ToListAsync())
                .Where(t => t.Concepto == concepto || System.Text.RegularExpressions.Regex.Replace(t.Concepto ?? "", @"\s*\(U\d+\)", "") == concepto)
                .ToList();

            if (!transacciones.Any())
                return new JsonResult(new { success = false, message = "No se encontró el concepto." });

            foreach (var tx in transacciones)
            {
                tx.ResponsablePago = pagadoPor;
                tx.Responsable = responsable;
                tx.FechaModificacion = DateTime.Now;
                tx.UsuarioModificador = User.Identity?.Name ?? "Operaciones";
            }
            // 16-nov: si el concepto es un extracosto (EXT-n), se guarda también en el extracosto, que
            // es de donde la sincronización toma «Pagado por» y «Responsable».
            await ExtracostosResponsabilidad.CopiarAlExtracostoAsync(_context, idOperacion, concepto, pagadoPor, responsable);
            await _context.SaveChangesAsync();
            await _finanzasSync.SincronizarAsync(idOperacion, User.Identity?.Name ?? "Sistema");

            return new JsonResult(new { success = true });
        }

        // 16-nov: selectores «Pagado por» y «Responsable» de la tabla de extracostos. Solo indican quién
        // paga y quién responde (se ven en las columnas de Finanzas); el cobro al cliente sigue igual
        // al costo y Finanzas lo puede cambiar en Ingresos. Con Atilson, la fila sale en rojo «T/A».
        public async Task<IActionResult> OnPostGuardarResponsabilidadExtracostoAsync(int idCosto, string? pagadoPor, string? responsable)
        {
            var ext = await _context.ExtracostosOperacions.FirstOrDefaultAsync(e => e.Id == idCosto);
            if (ext == null) return new JsonResult(new { success = false, message = "No se encontró el extracosto." });
            string? pagado = ExtracostosResponsabilidad.Normalizar(pagadoPor);
            string? resp = ExtracostosResponsabilidad.Normalizar(responsable);
            if ((!string.IsNullOrWhiteSpace(pagadoPor) && pagado == null) || (!string.IsNullOrWhiteSpace(responsable) && resp == null))
                return new JsonResult(new { success = false, message = "Valor no válido." });
            if (pagadoPor != null) ext.ResponsableGestion = pagado;
            if (responsable != null) ext.Responsable = resp;
            await _context.SaveChangesAsync();
            await _finanzasSync.SincronizarAsync(ext.IdOperacion, User.Identity?.Name ?? "Sistema");
            return new JsonResult(new { success = true, atilson = string.Equals(ext.Responsable, "Atilson", StringComparison.OrdinalIgnoreCase) });
        }

        public async Task<IActionResult> OnPostAddCostoAsync(int id)
        {
            // Ventana "Reportar extracosto" (oct-2026): lectura y validación en ExtracostoFormulario.
            bool isAjax = Request.Headers["X-Requested-With"] == "XMLHttpRequest";
            var r = await ExtracostoFormulario.CrearAsync(_context, _env, Request.Form, id, User.Identity?.Name ?? "Sistema");
            if (!r.Ok)
            {
                if (isAjax) return new JsonResult(new { success = false, message = r.Mensaje });
                TempData["ErrorMsg"] = r.Mensaje;
                return RedirectToPage(new { id });
            }
            var opCosto = await _context.Operaciones.FindAsync(id);
            if (opCosto != null) RegistrarHito(opCosto, "GENERAL", r.TextoHito);
            await _context.SaveChangesAsync();
            await _finanzasSync.SincronizarAsync(id, User.Identity?.Name ?? "Sistema");

            if (isAjax) return new JsonResult(new { success = true, message = r.Mensaje });
            TempData["SuccessMsg"] = r.Mensaje;
            return RedirectToPage(new { id });
        }

        // ===== Roleo / Cancelación — copiado tal cual (incluye el helper de penalidad) =====
        private (bool sugiere, int? dias) CalcularPenalidadSugerida(Naviera? naviera, DateTime? etd, string? tipoTarifa)
        {
            if (naviera == null || !etd.HasValue) return (false, null);
            int dias = (int)Math.Ceiling((etd.Value - DateTime.Now).TotalDays);
            int umbral = naviera.DiasPenalidadRoleo;
            if (dias > umbral) return (false, dias);
            if (naviera.PenalidadRoleoSiempreAplica) return (true, dias);
            bool esSpot = (tipoTarifa ?? "").ToUpper() == "SPOT";
            return (esSpot, dias);
        }

        // oct-2026 (minuta Roleos/Cancelaciones/No Show):
        //  - La condición de tarifa (Spot/Contrato) se confirma en el mismo registro y
        //    queda guardada en la operación.
        //  - Spot: con "DiasPenalidadRoleo" días o menos al ETD (7 por defecto) la
        //    penalidad es automática; la ejecutiva puede indicar el monto USD por
        //    contenedor (por defecto el de la naviera).
        //  - Contrato: sin costo (salvo naviera marcada "aplica a todo evento").
        //  - El extracosto queda en USD y Finanzas no lo convierte a CLP.
        //  - Nunca se elimina nada: cada registro queda en el historial del booking.
        public async Task<IActionResult> OnPostRegistrarRoleoCancelacionAsync(
            int idOperacion, int? idUnidadTecnica, string tipo, string? penalidadOverride, string? comentario,
            int cantidadContenedoresAfectados,
            string? nuevaNave, DateTime? nuevoEtd, DateTime? nuevoEta, DateTime? nuevoStacking, DateTime? nuevoCierreDocumental,
            bool datosNuevosPendientes, string? tipoTarifa)
        {
            if (!RecargoNavieraHelper.TipoRegistroValido(tipo))
                return new JsonResult(new { success = false, message = "Tipo no reconocido." });

            var op = await _context.Operaciones
                .Include(o => o.ExtracostosOperacions)
                .Include(o => o.IdNavieraNavigation)
                .FirstOrDefaultAsync(o => o.Id == idOperacion);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });

            string usuario = User.Identity?.Name ?? "Operaciones";

            string tarifaNormalizada = (tipoTarifa ?? "").Trim().ToUpperInvariant();
            if (tarifaNormalizada == "SPOT" || tarifaNormalizada == "CONTRATO")
            {
                if (op.TipoTarifaMaritima != tarifaNormalizada)
                {
                    RegistrarHito(op, "MARITIMO", $"Condición de tarifa: {op.TipoTarifaMaritima ?? "-"} → {tarifaNormalizada} (al registrar roleo/cancelación)");
                    op.TipoTarifaMaritima = tarifaNormalizada;
                }
            }
            else if (string.IsNullOrWhiteSpace(op.TipoTarifaMaritima))
            {
                return new JsonResult(new { success = false, message = "Indica la condición de tarifa (Spot o Contrato)." });
            }

            var (sugerida, dias) = CalcularPenalidadSugerida(op.IdNavieraNavigation, op.EtdPol, op.TipoTarifaMaritima);
            bool contratoSinCosto = op.TipoTarifaMaritima == "CONTRATO" && op.IdNavieraNavigation?.PenalidadRoleoSiempreAplica != true;

            string penalidadFinal = contratoSinCosto
                ? "NO"
                : (!string.IsNullOrWhiteSpace(penalidadOverride) && penalidadOverride != "AUTOMATICO"
                    ? penalidadOverride
                    : (sugerida ? "SI" : "NO"));

            // nov-2026: el monto sale SIEMPRE de la tarifa de Comercial (Roleo / Cancelación /
            // No-Show, USD 50 por contenedor salvo tarifa propia de la naviera). Si no hay tarifa,
            // el monto de la naviera en Maestros. Operaciones no lo escribe: una excepción de un
            // booking se ajusta en Comercial › Acuerdos Operativos.
            bool dentroDelPlazo = dias.HasValue && dias.Value <= (op.IdNavieraNavigation?.DiasPenalidadRoleo ?? 7);
            var tarifaPenalidad = await RecargoNavieraHelper.SugerirPenalidadAsync(_context, op.IdNaviera, RecargoNavieraHelper.GrupoPenalidad(tipo, dentroDelPlazo));
            decimal? montoUnitarioUsd = tarifaPenalidad?.Monto ?? op.IdNavieraNavigation?.MontoPenalidadRoleoUsd;
            string monedaPenalidad = tarifaPenalidad?.Moneda ?? "USD";
            // Cancelación / No Show no cambia de nave: no hay itinerario nuevo.
            if (tipo != "ROLEO")
            {
                datosNuevosPendientes = false;
                nuevaNave = null; nuevoEtd = null; nuevoEta = null; nuevoStacking = null; nuevoCierreDocumental = null;
            }

            var registro = new RoleoCancelacion
            {
                IdOperacion = idOperacion,
                IdUnidadTecnica = idUnidadTecnica,
                Tipo = tipo,
                FechaSolicitud = DateTime.Now,
                EtdOriginal = op.EtdPol,
                DiasAnticipacion = dias,
                NavieraTipoTarifa = op.TipoTarifaMaritima,
                PenalidadSistemaSugiere = sugerida,
                PenalidadConfirmada = penalidadFinal,
                CantidadContenedoresAfectados = cantidadContenedoresAfectados < 1 ? 1 : cantidadContenedoresAfectados,
                MontoPenalidadUnitarioUsd = montoUnitarioUsd,
                Comentario = comentario?.Trim(),
                NuevaNave = nuevaNave,
                NuevoEtd = nuevoEtd,
                NuevoEta = nuevoEta,
                NuevoStacking = nuevoStacking,
                NuevoCierreDocumental = nuevoCierreDocumental,
                DatosNuevosPendientes = datosNuevosPendientes,
                Usuario = usuario,
                FechaCreacion = DateTime.Now
            };
            _context.RoleosCancelaciones.Add(registro);

            var fotoNaveRoleo = AtilsonCargoSpa.Services.FechasNave.De(op);
            if (!datosNuevosPendientes)
            {
                if (!string.IsNullOrWhiteSpace(nuevaNave)) { op.Nave = nuevaNave; await ItinerariosHelper.AlinearConNaveAsync(_context, op); }
                if (nuevoEtd.HasValue) op.EtdPol = nuevoEtd;
                if (nuevoEta.HasValue) op.EtaPod = nuevoEta;
                if (nuevoStacking.HasValue) op.FechaStacking = nuevoStacking;
                if (nuevoCierreDocumental.HasValue) op.CutOffMatriz = nuevoCierreDocumental;
                // Cambió el itinerario del booking: queda pendiente reenviar la confirmación al cliente.
                if (!string.IsNullOrWhiteSpace(nuevaNave) || nuevoEtd.HasValue || nuevoEta.HasValue || nuevoStacking.HasValue || nuevoCierreDocumental.HasValue)
                    op.CorreoClienteEnviado = false;
            }

            string nombreTipo = RecargoNavieraHelper.NombreExtracostoPenalidad(tipo);
            string textoPenalidad = penalidadFinal switch { "SI" => "CON penalidad.", "NO" => "SIN penalidad.", _ => "Penalidad por determinar." };
            string textoDias = dias.HasValue ? $" (a {dias} días del zarpe" + (op.IdNavieraNavigation?.PenalidadRoleoSiempreAplica == true ? ", naviera con umbral especial)" : $", umbral {op.IdNavieraNavigation?.DiasPenalidadRoleo ?? 7} días)") : "";

            decimal montoTotal = 0;
            if (penalidadFinal == "SI" && registro.MontoPenalidadUnitarioUsd.HasValue)
                montoTotal = registro.MontoPenalidadUnitarioUsd.Value * registro.CantidadContenedoresAfectados;

            op.ExtracostosOperacions.Add(new ExtracostosOperacion
            {
                TipoCosto = nombreTipo,
                Motivo = $"{textoPenalidad}{textoDias} — {registro.CantidadContenedoresAfectados} contenedor(es) afectado(s).{(string.IsNullOrWhiteSpace(comentario) ? "" : $" {comentario.Trim()}")}",
                Monto = montoTotal,
                Moneda = monedaPenalidad,
                GrupoOperativo = "Marítimo",
                Evidencia = "Generado automáticamente por sistema",
                FechaCreacion = DateTime.Now,
                UsuarioCreador = usuario
            });

            string textoItinerario = tipo != "ROLEO"
                ? " · Booking cancelado: queda visible en el registro operativo."
                : (datosNuevosPendientes ? " · Nuevo itinerario PENDIENTE de confirmar." : $" · Nueva nave: {nuevaNave ?? "-"}");
            string textoMonto = penalidadFinal == "SI" ? (montoTotal > 0 ? $" {monedaPenalidad} {montoTotal:0.##}." : " Monto por valorizar.") : "";
            RegistrarHito(op, "MARITIMO", $"{nombreTipo} registrado ({op.TipoTarifaMaritima}) — {textoPenalidad}{textoMonto}{textoDias}{textoItinerario}");

            await _context.SaveChangesAsync();
            await _finanzasSync.SincronizarAsync(idOperacion, User.Identity?.Name ?? "Sistema");
            if (!datosNuevosPendientes)
                await AtilsonCargoSpa.Services.FechasNave.DesdeBookingAsync(_context, op, fotoNaveRoleo, User.Identity?.Name ?? "Sistema", $"roleo {op.NumeroBooking}");

            return new JsonResult(new { success = true, idRegistro = registro.Id, penalidadSugerida = sugerida, penalidadConfirmada = penalidadFinal, dias, fecha = registro.FechaCreacion.ToString("dd/MM/yyyy HH:mm") });
        }

        public async Task<IActionResult> OnPostConfirmarItinerarioRoleoAsync(int idRegistro, string? nuevaNave, DateTime? nuevoEtd, DateTime? nuevoEta, DateTime? nuevoStacking, DateTime? nuevoCierreDocumental)
        {
            var registro = await _context.RoleosCancelaciones.Include(r => r.IdOperacionNavigation).FirstOrDefaultAsync(r => r.Id == idRegistro);
            if (registro == null) return new JsonResult(new { success = false, message = "Registro no encontrado." });

            registro.NuevaNave = nuevaNave;
            registro.NuevoEtd = nuevoEtd;
            registro.NuevoEta = nuevoEta;
            registro.NuevoStacking = nuevoStacking;
            registro.NuevoCierreDocumental = nuevoCierreDocumental;
            registro.DatosNuevosPendientes = false;

            var op = registro.IdOperacionNavigation;
            var fotoNaveRoleo = op != null ? AtilsonCargoSpa.Services.FechasNave.De(op) : null;
            if (op != null)
            {
                if (!string.IsNullOrWhiteSpace(nuevaNave)) { op.Nave = nuevaNave; await ItinerariosHelper.AlinearConNaveAsync(_context, op); }
                if (nuevoEtd.HasValue) op.EtdPol = nuevoEtd;
                if (nuevoEta.HasValue) op.EtaPod = nuevoEta;
                if (nuevoStacking.HasValue) op.FechaStacking = nuevoStacking;
                if (nuevoCierreDocumental.HasValue) op.CutOffMatriz = nuevoCierreDocumental;
                // Cambió el itinerario del booking: queda pendiente reenviar la confirmación al cliente.
                if (!string.IsNullOrWhiteSpace(nuevaNave) || nuevoEtd.HasValue || nuevoEta.HasValue || nuevoStacking.HasValue || nuevoCierreDocumental.HasValue)
                    op.CorreoClienteEnviado = false;
                RegistrarHito(op, "MARITIMO", $"Itinerario de roleo confirmado — Nueva nave: {nuevaNave ?? "-"} | ETD: {nuevoEtd?.ToString("dd/MM HH:mm") ?? "-"}");
            }

            await _context.SaveChangesAsync();
            if (op != null) await _finanzasSync.SincronizarAsync(op.Id, User.Identity?.Name ?? "Sistema");
            if (op != null && fotoNaveRoleo != null)
                await AtilsonCargoSpa.Services.FechasNave.DesdeBookingAsync(_context, op, fotoNaveRoleo, User.Identity?.Name ?? "Sistema", $"roleo {op.NumeroBooking}");

            return new JsonResult(new { success = true });
        }

        public async Task<IActionResult> OnPostActualizarPenalidadRoleoAsync(int idRegistro, string penalidad)
        {
            var registro = await _context.RoleosCancelaciones
                .Include(r => r.IdOperacionNavigation).ThenInclude(op => op.ExtracostosOperacions)
                .FirstOrDefaultAsync(r => r.Id == idRegistro);
            if (registro == null) return new JsonResult(new { success = false, message = "Registro no encontrado." });

            registro.PenalidadConfirmada = penalidad;
            // Con penalidad: el monto es siempre la tarifa de Comercial (nov-2026).
            string? monedaPen = null;
            if (penalidad == "SI" && registro.IdOperacionNavigation != null)
            {
                bool dentro = registro.DiasAnticipacion.HasValue && registro.DiasAnticipacion.Value <= 10;
                var navPen = await _context.Navieras.AsNoTracking().FirstOrDefaultAsync(n => n.Id == registro.IdOperacionNavigation.IdNaviera);
                if (navPen != null) dentro = registro.DiasAnticipacion.HasValue && registro.DiasAnticipacion.Value <= navPen.DiasPenalidadRoleo;
                var tarifaPen = await RecargoNavieraHelper.SugerirPenalidadAsync(_context, registro.IdOperacionNavigation.IdNaviera, RecargoNavieraHelper.GrupoPenalidad(registro.Tipo, dentro));
                registro.MontoPenalidadUnitarioUsd = tarifaPen?.Monto ?? registro.MontoPenalidadUnitarioUsd ?? navPen?.MontoPenalidadRoleoUsd;
                monedaPen = tarifaPen?.Moneda;
            }
            var op = registro.IdOperacionNavigation;

            if (op != null)
            {
                string nombreTipo = registro.Tipo == "ROLEO" ? "Roleo Marítimo" : "Cancelación / No Show Marítimo";
                string textoPenalidad = penalidad switch { "SI" => "CON penalidad.", "NO" => "SIN penalidad.", _ => "Penalidad por determinar." };
                decimal montoTotal = 0;
                if (penalidad == "SI" && registro.MontoPenalidadUnitarioUsd.HasValue)
                    montoTotal = registro.MontoPenalidadUnitarioUsd.Value * registro.CantidadContenedoresAfectados;

                var extracosto = op.ExtracostosOperacions
                    .Where(e => e.TipoCosto == nombreTipo)
                    .FirstOrDefault(e => Math.Abs((e.FechaCreacion - registro.FechaCreacion).TotalMinutes) < 5);

                if (extracosto != null)
                {
                    extracosto.Monto = montoTotal;
                    if (!string.IsNullOrWhiteSpace(monedaPen)) extracosto.Moneda = monedaPen;
                    extracosto.Motivo = $"{textoPenalidad} — {registro.CantidadContenedoresAfectados} contenedor(es) afectado(s).{(string.IsNullOrWhiteSpace(registro.Comentario) ? "" : $" {registro.Comentario}")}";
                }

                RegistrarHito(op, "MARITIMO", $"{nombreTipo}: penalidad actualizada — {textoPenalidad}");
                await _finanzasSync.SincronizarAsync(op.Id, User.Identity?.Name ?? "Sistema");
            }

            await _context.SaveChangesAsync();
            return new JsonResult(new { success = true, penalidad = registro.PenalidadConfirmada });
        }
        private static void AplicarPropietarioContrato(Operacione op, string? valor, string? otro)
        {
            op.PropietarioContrato = Operacione.NormalizarPropietarioContrato(valor);
            op.PropietarioContratoOtro = op.PropietarioContrato == "OTROS" && !string.IsNullOrWhiteSpace(otro)
                ? otro.Trim().ToUpper()
                : null;
        }

        // Salida del maestro de itinerarios elegida en Nave / Viaje (nov-2026): se guarda solo si
        // existe y corresponde a la nave elegida; si la nave no está en el maestro, queda null.
        private Task<int?> IdItinerarioValidoAsync(string? idTexto, string? nave, int? idNaviera) =>
            ItinerariosHelper.ResolverSalidaAsync(_context, int.TryParse(idTexto, out int id) ? id : null, nave, idNaviera);

        // Datos del embarque (Booking, Naviera, Nave, Propietario de Contrato) desde el
        // encabezado de Detalle: sirve para TODOS los servicios, también los que no
        // tienen pestaña Marítimo (Terrestre / Documental).
        public async Task<IActionResult> OnPostEditarEmbarqueAsync(int idOperacion, string? numeroBooking, int? idNaviera, string? nave, string? propietarioContrato, string? propietarioContratoOtro, string? commodity, int? condicionPago, string? numeroInstructivo)
        {
            var op = await _context.Operaciones.Include(o => o.IdNavieraNavigation).FirstOrDefaultAsync(o => o.Id == idOperacion);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });

            if (string.IsNullOrWhiteSpace(numeroBooking)) return new JsonResult(new { success = false, message = "El Booking es obligatorio." });
            if (!idNaviera.HasValue || !await _context.Navieras.AnyAsync(n => n.Id == idNaviera.Value))
                return new JsonResult(new { success = false, message = "Selecciona la Naviera." });
            var propietario = Operacione.NormalizarPropietarioContrato(propietarioContrato);
            if (propietario == null) return new JsonResult(new { success = false, message = "Selecciona el Propietario de Contrato." });
            if (propietario == "OTROS" && string.IsNullOrWhiteSpace(propietarioContratoOtro))
                return new JsonResult(new { success = false, message = "Especifica el Propietario de Contrato (Otros)." });

            string antes = $"{op.NumeroBooking} / {op.IdNavieraNavigation?.NombreNaviera} / {op.Nave ?? "-"} / {op.PropietarioContratoTexto}";
            var fotoNaveEmbarque = AtilsonCargoSpa.Services.FechasNave.De(op);
            op.NumeroBooking = numeroBooking.Trim().ToUpper();
            op.IdNaviera = idNaviera.Value;
            op.Nave = string.IsNullOrWhiteSpace(nave) ? null : nave.Trim().ToUpper();
            if (Request.Form.ContainsKey("idItinerario"))
            {
                int? salidaAntes = op.IdItinerario;
                DateTime? etdRealAntes = op.EtdReal;
                op.IdItinerario = await IdItinerarioValidoAsync(Request.Form["idItinerario"].FirstOrDefault(), op.Nave, op.IdNaviera);
                await ItinerariosHelper.AjustarZarpeAlCambiarSalidaAsync(_context, op, salidaAntes, etdRealAntes);
            }
            else
                await ItinerariosHelper.AlinearConNaveAsync(_context, op);
            AplicarPropietarioContrato(op, propietario, propietarioContratoOtro);
            // Commodity y Condición de pago (oct-2026): definen el acuerdo Collect que aplica.
            string antesCollect = $"{AcuerdoCollectHelper.TextoCondicionPago(op.CondicionPago)} / {op.Commodity ?? "-"}";
            if (Request.Form.ContainsKey("commodity") && !string.IsNullOrWhiteSpace(commodity)) op.Commodity = CommodityHelper.Normalizar(commodity);
            if (Request.Form.ContainsKey("condicionPago") && condicionPago is >= 1 and <= 5) op.CondicionPago = condicionPago.Value;
            string despuesCollect = $"{AcuerdoCollectHelper.TextoCondicionPago(op.CondicionPago)} / {op.Commodity ?? "-"}";
            if (antesCollect != despuesCollect) RegistrarHito(op, "MARITIMO", $"Condición de pago / commodity: {antesCollect} → {despuesCollect}");

            // N° de instructivo (oct-2026): editable desde la cabecera del Detalle.
            if (Request.Form.ContainsKey("numeroInstructivo"))
            {
                string? instr = string.IsNullOrWhiteSpace(numeroInstructivo) ? null : numeroInstructivo.Trim().ToUpper();
                if (instr != null && instr.Length > 60) instr = instr.Substring(0, 60);
                if (instr != op.NumeroInstructivo)
                {
                    RegistrarHito(op, "GENERAL", $"N° instructivo: {op.NumeroInstructivo ?? "-"} → {instr ?? "-"}");
                    op.NumeroInstructivo = instr;
                }
            }

            string nombreNaviera = await _context.Navieras.Where(n => n.Id == op.IdNaviera).Select(n => n.NombreNaviera).FirstOrDefaultAsync() ?? "-";
            RegistrarHito(op, "GENERAL", $"Datos del embarque: {antes} → {op.NumeroBooking} / {nombreNaviera} / {op.Nave ?? "-"} / {op.PropietarioContratoTexto}");
            op.FechaModificacion = DateTime.Now;
            op.UsuarioModificador = User.Identity?.Name ?? "Sistema";
            op.CorreoClienteEnviado = false;

            await _context.SaveChangesAsync();
            await _finanzasSync.SincronizarAsync(idOperacion, User.Identity?.Name ?? "Sistema");
            // Cambio de nave: ETD, ETA, corte y stacking que no se tocaron se toman de la nueva salida.
            var fechasNave = await AtilsonCargoSpa.Services.FechasNave.DesdeBookingAsync(_context, op, fotoNaveEmbarque, User.Identity?.Name ?? "Sistema", "Detalle");
            return new JsonResult(new { success = true, mensajeNave = fechasNave.Mensaje().Trim() });
        }

        private void RegistrarHito(Operacione op, string modulo, string descripcion)
        {
            string usuario = User.Identity?.Name ?? "Sistema";
            string fecha = DateTime.Now.ToString("dd/MM/yyyy HH:mm");
            string linea = $"{fecha}|{usuario}|{modulo}|{descripcion}\n";
            op.HistorialCorreos = linea + (op.HistorialCorreos ?? "");
        }
        public (string? PagadoPor, string? Responsable, bool PendienteTarifa, string ConceptoReal) ObtenerEstadoConcepto(Operacione op, string conceptoBusqueda, int idUnidadTecnica)
        {
            string conceptoExacto = $"{conceptoBusqueda} (U{idUnidadTecnica})";
            var tx = op.TransaccionesFinancieras?.FirstOrDefault(t => t.TipoMovimiento == "EGRESO" && t.Concepto == conceptoExacto);
            if (tx == null) return (null, null, false, conceptoExacto);
            bool pendiente = AtilsonCargoSpa.Helpers.TransaccionesHelper.EsTarifaPendiente(tx);
            return (tx.ResponsablePago, tx.Responsable, pendiente, tx.Concepto);
        }

        /// <summary>
        /// Indicador de solo lectura del Gate Out (oct-2026): si tiene costo para Atilson y si se
        /// le cobra al cliente, según las filas "Gate OUT Contenedor" que genera Finanzas.
        /// Clase: "con" | "sin" | "pend" | "na".
        /// </summary>
        public (string Clase, string Titulo, string Detalle) EstadoCostoGateOut(Operacione op)
        {
            if (op.TipoGate != "OUT" && op.TipoGate != "IN/OUT")
                return ("na", "Gate Out no aplica", string.IsNullOrWhiteSpace(op.TipoGate) ? "Elige el tipo de movimiento y guarda el Gate." : "Este booking solo tiene Gate IN.");
            var filas = (op.TransaccionesFinancieras ?? new List<TransaccionesFinanciera>())
                .Where(t => (t.Concepto ?? "").StartsWith("Gate OUT Contenedor")).ToList();
            var egresos = filas.Where(t => t.TipoMovimiento == "EGRESO").ToList();
            var ingresos = filas.Where(t => t.TipoMovimiento == "INGRESO").ToList();
            string cobro = op.GestionaGate == "Cliente gestiona directo" ? "El cliente lo gestiona y paga directo."
                : op.GestionaGate == "Gate out incluido para cliente" ? "Incluido para el cliente: no se le cobra aparte."
                : ingresos.Any(t => t.MontoNeto > 0) ? $"Se cobra al cliente {MontoTexto(ingresos.First(t => t.MontoNeto > 0))} por contenedor."
                : ingresos.Any() && ingresos.All(t => t.EstadoFila == "NO FACTURABLE" || (t.MontoNeto == 0 && AcuerdoCollectHelper.EsMarcaSinCosto(t.JustificacionManual))) ? "No se cobra al cliente."
                : "Cobro al cliente por definir.";
            if (!egresos.Any())
                return ("pend", "Gate Out sin calcular", "Guarda el Gate para que Finanzas calcule el costo.");
            // 20-nov: con mandato de pago la agencia de aduanas paga el Gate; no se muestran valores.
            if (op.PagoGate == "Mandato de pago agencia aduana" && op.GestionaGate != "Cliente gestiona directo")
            {
                bool sinCostoTarifa = ingresos.Any() && ingresos.All(t => AcuerdoCollectHelper.EsMarcaSinCosto(t.JustificacionManual) && t.MontoNeto == 0
                    && t.JustificacionManual!.StartsWith(AcuerdoCollectHelper.MarcaSinCostoTarifa));
                return sinCostoTarifa
                    ? ("sin", "Gate Out SIN costo", "La tarifa de este depósito/naviera es $ 0.")
                    : ("con", "Gate Out CON costo", "Lo paga la agencia de aduanas con mandato de pago: no es egreso de ATILSON ni se cobra al cliente.");
            }
            if (egresos.Any(t => t.MontoNeto > 0))
            {
                var e = egresos.First(t => t.MontoNeto > 0);
                return ("con", "Gate Out CON costo", $"{MontoTexto(e)} por contenedor ({egresos.Count} contenedor{(egresos.Count == 1 ? "" : "es")}). {cobro}");
            }
            if (egresos.All(t => t.EstadoFila == "PENDIENTE VALORIZAR" && !t.TarifaManual))
                return ("pend", "Gate Out sin tarifa", $"No hay tarifa para este depósito/naviera: queda por asignar en Finanzas. {cobro}");
            return ("sin", "Gate Out SIN costo", $"La tarifa de este depósito/naviera es $ 0. {cobro}");
        }

        private static string MontoTexto(TransaccionesFinanciera t)
        {
            string m = string.IsNullOrWhiteSpace(t.Moneda) ? "CLP" : t.Moneda!;
            string v = t.MontoNeto.MontoFmt(m == "CLP" ? "N0" : "N2", new System.Globalization.CultureInfo("es-CL"));
            string txt = m == "CLP" ? "$ " + v : m + " " + v;
            if (t.MontoOriginalUsd is > 0) txt += $" (USD {t.MontoOriginalUsd.Value.MontoFmt("N2", new System.Globalization.CultureInfo("es-CL"))})";
            return txt;
        }

        public bool HayTarifaPendiente(Operacione op, params string[] conceptosBusqueda)
        {
            if (op.TransaccionesFinancieras == null) return false;
            return conceptosBusqueda.Any(cb => op.TransaccionesFinancieras.Any(t =>
                t.TipoMovimiento == "EGRESO" && (t.Concepto ?? "").Contains(cb) && AtilsonCargoSpa.Helpers.TransaccionesHelper.EsTarifaPendiente(t)));
        }

        public bool HayTarifaPendiente(Operacione op, int idUnidadTecnica, params string[] conceptosBusqueda)
        {
            if (op.TransaccionesFinancieras == null) return false;
            return conceptosBusqueda.Any(cb =>
            {
                string conceptoExacto = $"{cb} (U{idUnidadTecnica})";
                return op.TransaccionesFinancieras.Any(t => t.TipoMovimiento == "EGRESO" && t.Concepto == conceptoExacto && AtilsonCargoSpa.Helpers.TransaccionesHelper.EsTarifaPendiente(t));
            });
        }

        public (string? PagadoPor, string? Responsable, bool PendienteTarifa, string ConceptoReal) ObtenerEstadoConceptoExacto(Operacione op, string conceptoExacto)
        {
            var tx = op.TransaccionesFinancieras?.FirstOrDefault(t => t.TipoMovimiento == "EGRESO" && t.Concepto == conceptoExacto);
            if (tx == null) return (null, null, false, conceptoExacto);
            bool pendiente = AtilsonCargoSpa.Helpers.TransaccionesHelper.EsTarifaPendiente(tx);
            return (tx.ResponsablePago, tx.Responsable, pendiente, tx.Concepto);
        }

        public bool ModalidadCertBloqueada(Operacione op, string certKey)
        {
            if (op.OperacionesDocumentales == null) return false;
            if (op.OperacionesDocumentales.Count > 1)
                return op.OperacionesDocumentales.Any(x => TieneDatosCert(x, certKey));
            var principal = op.OperacionesDocumentales.FirstOrDefault();
            return principal != null && TieneDatosCert(principal, certKey);
        }

        private bool TieneDatosCert(OperacionesDocumentale x, string certKey) => certKey switch
        {
            "ori" => !string.IsNullOrWhiteSpace(x.RemisionOrigen1),
            "fit" => !string.IsNullOrWhiteSpace(x.CertFitosanitario),
            "san" => !string.IsNullOrWhiteSpace(x.CertSanitario),
            "cap" => !string.IsNullOrWhiteSpace(x.NumCap1),
            _ => false
        };

        public async Task<IActionResult> OnPostGuardarCertificadoAsync(
            int IdOperacion, int? IdUnidadTecnica, string CertKey, bool EnviarFinanzas, bool SinNumero,
            IFormFile? UploadCertA1, IFormFile? UploadCertA2, IFormFile? UploadCertA3, IFormFile? UploadCertA4)
        {
            var op = await _context.Operaciones.Include(o => o.OperacionesDocumentales).FirstOrDefaultAsync(o => o.Id == IdOperacion);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada" });

            var docDb = op.OperacionesDocumentales.FirstOrDefault(x => x.IdUnidadTecnica == IdUnidadTecnica);
            if (docDb == null)
            {
                docDb = new OperacionesDocumentale { IdUnidadTecnica = IdUnidadTecnica, FechaCreacion = DateTime.Now, UsuarioCreador = User.Identity?.Name ?? "Sistema", Activo = true };
                op.OperacionesDocumentales.Add(docDb);
            }

            string? F(string key) { var v = Request.Form[key].FirstOrDefault(); return string.IsNullOrWhiteSpace(v) ? null : v.Trim(); }
            bool FBoolPreserve(string key, bool valorActual) { if (Request.Form.TryGetValue(key, out var vals)) return vals.Any(v => v == "true" || v == "on"); return valorActual; }
            int? FInt(string key) { var val = Request.Form[key].FirstOrDefault(); return int.TryParse(val, out var r) ? r : null; }
            int? ParseDinero(string key) => AtilsonCargoSpa.Helpers.MontoHelper.ParseEntero(Request.Form[key].FirstOrDefault()); // nov-2026: "25000,00" ya no queda en 2.500.000

            if (CertKey == "ori" && docDb.OrigenAutovisativo)
                return new JsonResult(new { success = false, message = "Origen marcado como No aplica / Autovisativo. Desactiva esa opción para guardar un certificado físico." });
            // Los subcertificados sólo corresponden al trámite de Sernapesca.
            if (new[] { "coa", "dt", "cod", "cla", "nep" }.Contains(CertKey) && !docDb.AplicaSernapesca)
                return new JsonResult(new { success = false, message = "Los subcertificados están disponibles solo con modalidad Sernapesca." });

            // Validación uniforme: referencias Sernapesca sin enviar automáticamente a Finanzas.
            if (new[] { "coa", "dt", "cod", "cla", "nep" }.Contains(CertKey))
            {
                if ((docDb.CertsBloqueados ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Contains(CertKey, StringComparer.OrdinalIgnoreCase))
                    return new JsonResult(new { success = false, message = "Este subcertificado está bloqueado por Finanzas. Solicita su desbloqueo." });

                var campoSub = CertKey switch
                {
                    "coa" => "docUpdates.NumCoa1", "dt" => "docUpdates.NumDt1",
                    "cod" => "docUpdates.NumCod1", "cla" => "docUpdates.NumCla1",
                    _ => "docUpdates.NumNep1"
                };
                var referenciaSub = F(campoSub);
                if (string.IsNullOrWhiteSpace(referenciaSub) && !SinNumero)
                    return new JsonResult(new { success = false, message = "Ingresa el número de referencia antes de guardar." });
                if ((CertKey == "cod" || CertKey == "cla") &&
                    !string.IsNullOrWhiteSpace(referenciaSub) && !referenciaSub.All(char.IsDigit))
                    return new JsonResult(new { success = false, message = "CODAUT y CLAVE deben contener solamente dígitos." });
                if (CertKey == "nep" &&
                    (string.IsNullOrWhiteSpace(docDb.NumCod1) || string.IsNullOrWhiteSpace(docDb.NumCla1)))
                    return new JsonResult(new { success = false, message = "Guarda primero los números CODAUT y CLAVE para registrar NEPPEX." });
            }

            bool esCertConReemisiones = CertKey == "ori" || CertKey == "fit" || CertKey == "san" || CertKey == "cap";
            int targetSlot = esCertConReemisiones ? DocumentalHelpers.SiguienteSlotEditable(docDb, CertKey) : 1;
            if (esCertConReemisiones && targetSlot > 4)
                return new JsonResult(new { success = false, message = "Ya se alcanzó el máximo de 3 reemisiones para este certificado." });

            string CampoNumParaSlot(string certKey, int slot) => certKey switch
            {
                "ori" => slot switch { 1 => "docUpdates.NumOri1", 2 => "docUpdates.NumOri2", 3 => "docUpdates.NumOri3", _ => "docUpdates.NumOri4" },
                "fit" => slot switch { 1 => "docUpdates.NumFit1", 2 => "docUpdates.NumFit2", 3 => "docUpdates.NumFit3", _ => "docUpdates.NumFit4" },
                "san" => slot switch { 1 => "docUpdates.NumSan1", 2 => "docUpdates.NumSan2", 3 => "docUpdates.NumSan3", _ => "docUpdates.NumSan4" },
                "cap" => slot switch { 1 => "docUpdates.NumCap1", 2 => "docUpdates.NumCap2", 3 => "docUpdates.NumCap3", _ => "docUpdates.NumCap4" },
                "coa" => "docUpdates.NumCoa1",
                "dt" => "docUpdates.NumDt1",
                "cod" => "docUpdates.NumCod1",
                "cla" => "docUpdates.NumCla1",
                "nep" => "docUpdates.NumNep1",
                _ => ""
            };

            // Protección de versiones cerradas: una reemisión no puede sobrescribir
            // el N° de una versión que ya fue confirmada en Finanzas.
            if (esCertConReemisiones)
            {
                string? NumeroYaGuardado(int slot) => (CertKey, slot) switch
                {
                    ("ori", 1) => docDb.RemisionOrigen1, ("ori", 2) => docDb.RemisionOrigen2,
                    ("ori", 3) => docDb.NumOri3, ("ori", 4) => docDb.NumOri4,
                    ("fit", 1) => docDb.CertFitosanitario, ("fit", 2) => docDb.NumFit2,
                    ("fit", 3) => docDb.NumFit3, ("fit", 4) => docDb.NumFit4,
                    ("san", 1) => docDb.CertSanitario, ("san", 2) => docDb.NumSan2,
                    ("san", 3) => docDb.NumSan3, ("san", 4) => docDb.NumSan4,
                    ("cap", 1) => docDb.NumCap1, ("cap", 2) => docDb.NumCap2,
                    ("cap", 3) => docDb.NumCap3, ("cap", 4) => docDb.NumCap4,
                    _ => null
                };
                for (int version = 1; version <= 4; version++)
                {
                    if (!DocumentalHelpers.SlotBloqueado(docDb, CertKey, version)) continue;
                    string campo = CampoNumParaSlot(CertKey, version);
                    if (Request.Form.ContainsKey(campo) &&
                        !string.Equals(F(campo) ?? "", NumeroYaGuardado(version) ?? "", StringComparison.Ordinal))
                        return new JsonResult(new { success = false,
                            message = $"La versión {version} está bloqueada por Finanzas. Solicita desbloqueo para modificar su número." });
                }
            }
            string campoNumPrincipal = CampoNumParaSlot(CertKey, targetSlot);

            bool esUnoDeEstosCuatro = CertKey == "ori" || CertKey == "fit" || CertKey == "san" || CertKey == "cap";
            if (EnviarFinanzas && !SinNumero && esUnoDeEstosCuatro && string.IsNullOrWhiteSpace(F(campoNumPrincipal)))
                return new JsonResult(new { success = false, message = "Falta N° de documento. Marca 'Enviar sin número' si corresponde." });

            if (Request.Form.ContainsKey("docUpdates.AplicaSag")) docDb.AplicaSag = FBoolPreserve("docUpdates.AplicaSag", docDb.AplicaSag);
            if (Request.Form.ContainsKey("docUpdates.AplicaSernapesca")) docDb.AplicaSernapesca = FBoolPreserve("docUpdates.AplicaSernapesca", docDb.AplicaSernapesca);

            bool isReqDocumental = new[] { 1, 3, 4, 7, 8, 10, 11, 14 }.Contains(op.IdTipoServicio ?? 0);
            docDb.CertificadoOrigen = !docDb.OrigenAutovisativo && (isReqDocumental || docDb.AplicaSag || docDb.AplicaSernapesca);

            switch (CertKey)
            {
                case "ori":
                    if (Request.Form.ContainsKey("docUpdates.NumOri1")) docDb.RemisionOrigen1 = F("docUpdates.NumOri1"); if (Request.Form.ContainsKey("docUpdates.NumOri2")) docDb.RemisionOrigen2 = F("docUpdates.NumOri2"); if (Request.Form.ContainsKey("docUpdates.NumOri3")) docDb.NumOri3 = F("docUpdates.NumOri3"); if (Request.Form.ContainsKey("docUpdates.NumOri4")) docDb.NumOri4 = F("docUpdates.NumOri4");
                    if (Request.Form.ContainsKey("docUpdates.ValOri1")) docDb.ValOri1 = ParseDinero("docUpdates.ValOri1"); if (Request.Form.ContainsKey("docUpdates.ValOri2")) docDb.ValOri2 = ParseDinero("docUpdates.ValOri2"); if (Request.Form.ContainsKey("docUpdates.ValOri3")) docDb.ValOri3 = ParseDinero("docUpdates.ValOri3"); if (Request.Form.ContainsKey("docUpdates.ValOri4")) docDb.ValOri4 = ParseDinero("docUpdates.ValOri4");
                    // 30-nov: solo se actualiza lo que viene en el envío (la ficha por contenedor no trae observaciones).
                    if (Request.Form.ContainsKey("docUpdates.ObsOrigen")) docDb.ObsOrigen = F("docUpdates.ObsOrigen"); if (Request.Form.ContainsKey("docUpdates.AcuerdoOrigen")) docDb.AcuerdoOrigen = F("docUpdates.AcuerdoOrigen"); docDb.CertificadoOrigen = !docDb.OrigenAutovisativo;
                    break;
                case "fit":
                    if (Request.Form.ContainsKey("docUpdates.NumFit1")) docDb.CertFitosanitario = F("docUpdates.NumFit1"); if (Request.Form.ContainsKey("docUpdates.NumFit2")) docDb.NumFit2 = F("docUpdates.NumFit2"); if (Request.Form.ContainsKey("docUpdates.NumFit3")) docDb.NumFit3 = F("docUpdates.NumFit3"); if (Request.Form.ContainsKey("docUpdates.NumFit4")) docDb.NumFit4 = F("docUpdates.NumFit4");
                    if (Request.Form.ContainsKey("docUpdates.ValFit1")) docDb.ValFit1 = ParseDinero("docUpdates.ValFit1"); if (Request.Form.ContainsKey("docUpdates.ValFit2")) docDb.ValFit2 = ParseDinero("docUpdates.ValFit2"); if (Request.Form.ContainsKey("docUpdates.ValFit3")) docDb.ValFit3 = ParseDinero("docUpdates.ValFit3"); if (Request.Form.ContainsKey("docUpdates.ValFit4")) docDb.ValFit4 = ParseDinero("docUpdates.ValFit4");
                    docDb.AplicaSag = true;
                    docDb.CertificadoOrigen = !docDb.OrigenAutovisativo;
                    if (Request.Form.ContainsKey("docUpdates.SagModalidad")) docDb.SagModalidad = F("docUpdates.SagModalidad");
                    break;
                case "san":
                    if (Request.Form.ContainsKey("docUpdates.NumSan1")) docDb.CertSanitario = F("docUpdates.NumSan1"); if (Request.Form.ContainsKey("docUpdates.NumSan2")) docDb.NumSan2 = F("docUpdates.NumSan2"); if (Request.Form.ContainsKey("docUpdates.NumSan3")) docDb.NumSan3 = F("docUpdates.NumSan3"); if (Request.Form.ContainsKey("docUpdates.NumSan4")) docDb.NumSan4 = F("docUpdates.NumSan4");
                    if (Request.Form.ContainsKey("docUpdates.ValSan1")) docDb.ValSan1 = ParseDinero("docUpdates.ValSan1"); if (Request.Form.ContainsKey("docUpdates.ValSan2")) docDb.ValSan2 = ParseDinero("docUpdates.ValSan2"); if (Request.Form.ContainsKey("docUpdates.ValSan3")) docDb.ValSan3 = ParseDinero("docUpdates.ValSan3"); if (Request.Form.ContainsKey("docUpdates.ValSan4")) docDb.ValSan4 = ParseDinero("docUpdates.ValSan4");
                    docDb.AplicaSernapesca = true;
                    docDb.CertificadoOrigen = !docDb.OrigenAutovisativo;
                    break;
                case "cap":
                    if (Request.Form.ContainsKey("docUpdates.NumCap1")) docDb.NumCap1 = F("docUpdates.NumCap1"); if (Request.Form.ContainsKey("docUpdates.NumCap2")) docDb.NumCap2 = F("docUpdates.NumCap2"); if (Request.Form.ContainsKey("docUpdates.NumCap3")) docDb.NumCap3 = F("docUpdates.NumCap3"); if (Request.Form.ContainsKey("docUpdates.NumCap4")) docDb.NumCap4 = F("docUpdates.NumCap4");
                    if (Request.Form.ContainsKey("docUpdates.ValCap1")) docDb.ValCap1 = ParseDinero("docUpdates.ValCap1"); if (Request.Form.ContainsKey("docUpdates.ValCap2")) docDb.ValCap2 = ParseDinero("docUpdates.ValCap2"); if (Request.Form.ContainsKey("docUpdates.ValCap3")) docDb.ValCap3 = ParseDinero("docUpdates.ValCap3"); if (Request.Form.ContainsKey("docUpdates.ValCap4")) docDb.ValCap4 = ParseDinero("docUpdates.ValCap4");
                    if (Request.Form.ContainsKey("docUpdates.ObsCaptura")) docDb.ObsCaptura = F("docUpdates.ObsCaptura"); docDb.AplicaSernapesca = true;
                    docDb.CertificadoOrigen = !docDb.OrigenAutovisativo;
                    break;
                case "coa": docDb.NumCoa1 = F("docUpdates.NumCoa1"); break;
                case "dt": docDb.NumDt1 = F("docUpdates.NumDt1"); break;
                case "cod": docDb.NumCod1 = F("docUpdates.NumCod1"); break;
                case "cla": docDb.NumCla1 = F("docUpdates.NumCla1"); break;
                case "nep": docDb.NumNep1 = F("docUpdates.NumNep1"); break;
                case "aduana":
                    if (!docDb.IdAgenciaAduana.HasValue &&
                        (!Request.Form.ContainsKey("docUpdates.IdAgenciaAduana") ||
                         !FInt("docUpdates.IdAgenciaAduana").HasValue))
                        return new JsonResult(new { success = false, message = "Selecciona una Agencia de Aduanas antes de guardar." });
                    if (Request.Form.ContainsKey("docUpdates.IdAgenciaAduana"))
                {
                    int? idAgenciaElegida = FInt("docUpdates.IdAgenciaAduana");
                    // Un selector vacío por re-renderización no puede borrar una
                    // agencia que ya está guardada ni deshabilitar los certificados.
                    if (idAgenciaElegida.HasValue && idAgenciaElegida.Value > 0)
                    {
                        string? nombreAgenciaSeleccionada = await _context.AgenciasAduanas.AsNoTracking()
                            .Where(x => x.Id == idAgenciaElegida.Value).Select(x => x.NombreAgencia).FirstOrDefaultAsync();
                        if (string.IsNullOrWhiteSpace(nombreAgenciaSeleccionada))
                            return new JsonResult(new { success = false, message = "La agencia seleccionada no existe en el maestro. Selecciónala nuevamente." });
                        docDb.IdAgenciaAduana = idAgenciaElegida.Value;
                        docDb.AgenciaAduana = nombreAgenciaSeleccionada;
                    }
                }
                    if (Request.Form.ContainsKey("docUpdates.Dus") || Request.Form.ContainsKey("docUpdates.Din"))
                    {
                        string? numeroSolicitado = Request.Form.ContainsKey("docUpdates.Dus") ? F("docUpdates.Dus") : docDb.DusDin;
                        string? dinSolicitado = Request.Form.ContainsKey("docUpdates.Din") ? F("docUpdates.Din") : docDb.Din;
                        bool afectaDus = !string.Equals(numeroSolicitado, docDb.DusDin, StringComparison.OrdinalIgnoreCase)
                            || !string.Equals(dinSolicitado, docDb.Din, StringComparison.OrdinalIgnoreCase);
                        if (afectaDus && await _context.DocumentosAdicionalesOperacion.AnyAsync(x =>
                            x.IdOperacion == IdOperacion && x.IdUnidadTecnica == IdUnidadTecnica &&
                            (x.ClaveDocumento == "dus-primer" || x.ClaveDocumento == "dus-legalizado")))
                            return new JsonResult(new { success = false,
                                message = "El DUS ya fue enviado a la agencia. Sus datos están protegidos para conservar la trazabilidad." });
                        docDb.DusDin = numeroSolicitado;
                        docDb.Din = dinSolicitado;
                    }
                    if (Request.Form.ContainsKey("docUpdates.ValorDus")) docDb.ValorDus = ParseDinero("docUpdates.ValorDus"); if (Request.Form.ContainsKey("docUpdates.ValorDin")) docDb.ValorDin = ParseDinero("docUpdates.ValorDin");
                    if (Request.Form.ContainsKey("docUpdates.EstadoDocumental")) docDb.EstadoDocumental = F("docUpdates.EstadoDocumental");
                    docDb.ExtensionDocumental = FBoolPreserve("docUpdates.ExtensionDocumental", docDb.ExtensionDocumental == true);
                    docDb.GuiaVisado = FBoolPreserve("docUpdates.GuiaVisado", docDb.GuiaVisado == true);
                    docDb.Roleo = FBoolPreserve("docUpdates.Roleo", docDb.Roleo == true);
                    docDb.GeneracionIvv = FBoolPreserve("docUpdates.GeneracionIvv", docDb.GeneracionIvv == true);
                    break;
                default: return new JsonResult(new { success = false, message = "Certificado no reconocido (en esta fase solo Aduana/Origen)." });
            }

            string uploadsFolder = Path.Combine(_env.WebRootPath, "uploads", "documentos");
            if (!Directory.Exists(uploadsFolder)) Directory.CreateDirectory(uploadsFolder);
            async Task SaveFile(IFormFile? file, Action<string> setPath)
            {
                if (file == null || file.Length == 0) return;
                string fileName = $"{op.Id}_{DateTime.Now.Ticks}_{Path.GetFileName(file.FileName).Replace(" ", "_")}";
                using var stream = new FileStream(Path.Combine(uploadsFolder, fileName), FileMode.Create);
                await file.CopyToAsync(stream);
                setPath($"/uploads/documentos/{fileName}");
            }

            string slotEsActiva = targetSlot.ToString();
            Action<string> setEvidencia = (CertKey, slotEsActiva) switch
            {
                ("ori", "1") => p => docDb.EvidenciaOrigen1 = p,
                ("ori", "2") => p => docDb.EvidenciaOrigen2 = p,
                ("ori", "3") => p => docDb.EvidenciaOrigen3 = p,
                ("ori", "4") => p => docDb.EvidenciaOrigen4 = p,
                ("fit", "1") => p => docDb.EvidenciaFito1 = p,
                ("fit", "2") => p => docDb.EvidenciaFito2 = p,
                ("fit", "3") => p => docDb.EvidenciaFito3 = p,
                ("fit", "4") => p => docDb.EvidenciaFito4 = p,
                ("san", "1") => p => docDb.EvidenciaSanitario1 = p,
                ("san", "2") => p => docDb.EvidenciaSanitario2 = p,
                ("san", "3") => p => docDb.EvidenciaSanitario3 = p,
                ("san", "4") => p => docDb.EvidenciaSanitario4 = p,
                ("cap", "1") => p => docDb.EvidenciaCap1 = p,
                ("cap", "2") => p => docDb.EvidenciaCap2 = p,
                ("cap", "3") => p => docDb.EvidenciaCap3 = p,
                ("cap", "4") => p => docDb.EvidenciaCap4 = p,
                ("coa", _) => p => docDb.EvidenciaCoa1 = p,
                ("dt", _) => p => docDb.EvidenciaDt1 = p,
                ("cod", _) => p => docDb.EvidenciaCod1 = p,
                ("cla", _) => p => docDb.EvidenciaCla1 = p,
                ("nep", _) => p => docDb.EvidenciaNep1 = p,
                _ => p => { }
            };
            var archivo = Request.Form.Files.GetFile("UploadCertA1");
            if (archivo is { Length: > 0 })
            {
                var errorCert = await ArchivosDocumentales.ValidarAsync(archivo, 15, "El respaldo principal");
                if (errorCert != null) return new JsonResult(new { success = false, message = errorCert });
            }

            await SaveFile(archivo, setEvidencia);
            // 30-nov: trazabilidad del origen. Un respaldo posterior al envío a la entidad es el
            // certificado final; antes de eso, una versión nueva vuelve a requerir revisión.
            string? marcaOrigen = null;
            if (archivo?.Length > 0 && CertKey == "ori")
            {
                var traza = AtilsonCargoSpa.Helpers.OrigenTrazabilidad.Leer(docDb.LogOrigen);
                if (traza.EnviadoEntidad)
                    marcaOrigen = AtilsonCargoSpa.Helpers.OrigenTrazabilidad.Entrada(AtilsonCargoSpa.Helpers.OrigenTrazabilidad.MarcaFinal,
                        "Se adjuntó el certificado de origen final.", "#16a34a", "#f0fdf4");
                else if (!traza.SinActividad)
                {
                    marcaOrigen = AtilsonCargoSpa.Helpers.OrigenTrazabilidad.Entrada(AtilsonCargoSpa.Helpers.OrigenTrazabilidad.MarcaNuevaVersion,
                        "Respaldo reemplazado: requiere una nueva revisión del cliente.", "#d97706", "#fffbeb");
                    var revisionesOrigen = await _context.RevisionesCertificadosCliente
                        .Where(r => r.IdOperacion == IdOperacion && r.IdUnidadTecnica == IdUnidadTecnica &&
                            r.Tipo == "ori" && r.Estado == "PENDIENTE").ToListAsync();
                    foreach (var revision in revisionesOrigen) revision.Estado = "REEMPLAZADA";
                }
            }
            if (archivo?.Length > 0 && (CertKey == "san" || CertKey == "cap"))
            {
                // Un nuevo respaldo reemplaza la versión enviada a aprobación.
                // V°B° anterior no debe colorear de verde el nuevo documento.
                if (CertKey == "san") { docDb.EstadoRevisionSanitario = "SIN_ENVIAR"; docDb.FechaVBSanitario = null; docDb.FechaEnvioSanitario = null; }
                else { docDb.EstadoRevisionCaptura = "SIN_ENVIAR"; docDb.FechaVBCaptura = null; docDb.FechaEnvioCaptura = null; }
                var revisionesPendientes = await _context.RevisionesCertificadosCliente
                    .Where(r => r.IdOperacion == IdOperacion && r.IdUnidadTecnica == IdUnidadTecnica &&
                        r.Tipo == CertKey && r.Estado == "PENDIENTE").ToListAsync();
                foreach (var revision in revisionesPendientes) revision.Estado = "REEMPLAZADA";
            }

            string sufijoLog = CertKey switch { "ori" => "Origen", "fit" => "Fitosanitario", "san" => "Sanitario", "cap" => "Captura", "coa" => "Coa", "dt" => "Dt", "cod" => "Codaut", "cla" => "Clave", "nep" => "Neppex", _ => "" };
            string? logEntrante = Request.Form[$"docUpdates.Log{sufijoLog}"].FirstOrDefault();
            if (logEntrante != null)
            {
                var conservar = (Func<string?, string?, string?>)AtilsonCargoSpa.Helpers.OrigenTrazabilidad.ConservarRevisiones;
                switch (CertKey)
                {
                    case "ori": docDb.LogOrigen = conservar(docDb.LogOrigen, logEntrante); break;
                    case "fit": docDb.LogFitosanitario = conservar(docDb.LogFitosanitario, logEntrante); break;
                    case "san": docDb.LogSanitario = conservar(docDb.LogSanitario, logEntrante); break;
                    case "cap": docDb.LogCaptura = conservar(docDb.LogCaptura, logEntrante); break;
                    case "coa": docDb.LogCoa = logEntrante; break;
                    case "dt": docDb.LogDt = logEntrante; break;
                    case "cod": docDb.LogCodaut = logEntrante; break;
                    case "cla": docDb.LogClave = logEntrante; break;
                    case "nep": docDb.LogNeppex = logEntrante; break;
                }
            }
            if (marcaOrigen != null) docDb.LogOrigen = marcaOrigen + (docDb.LogOrigen ?? "");

            if (esCertConReemisiones)
            {
                var set2 = (docDb.CertsSinNumero ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
                string clave = $"{CertKey}{targetSlot}";
                if (SinNumero) set2.Add(clave); else set2.Remove(clave);
                docDb.CertsSinNumero = string.Join(",", set2);

                if (EnviarFinanzas)
                {
                    var setBloq = (docDb.CertsBloqueados ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
                    setBloq.Add(CertKey);
                    setBloq.Add($"{CertKey}{targetSlot}");
                    docDb.CertsBloqueados = string.Join(",", setBloq);
                }
            }
            else if (EnviarFinanzas && new[] { "coa", "dt", "cod", "cla", "nep" }.Contains(CertKey))
            {
                // El número se guarda normalmente como borrador. Solo una acción explícita
                // de "Enviar a Finanzas" bloquea el subcertificado.
                var setBloq = (docDb.CertsBloqueados ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
                setBloq.Add(CertKey);
                docDb.CertsBloqueados = string.Join(",", setBloq);
            }

            op.FechaModificacion = DateTime.Now;
            op.UsuarioModificador = User.Identity?.Name ?? "Sistema";
            RegistrarHito(op, "DOCUMENTAL", $"Certificado [{CertKey.ToUpper()}] guardado" + (EnviarFinanzas ? " y enviado a Finanzas." : " como borrador.") + (SinNumero ? " Enviado SIN número." : ""));

            await _context.SaveChangesAsync();
            await _finanzasSync.SincronizarAsync(IdOperacion, User.Identity?.Name ?? "Sistema");

            return new JsonResult(new
            {
                success = true, bloqueado = EnviarFinanzas, sinNumero = SinNumero,
                agenciaId = CertKey == "aduana" ? docDb.IdAgenciaAduana : null,
                agenciaNombre = CertKey == "aduana" ? docDb.AgenciaAduana : null
            });
        }


        // Notas del equipo: datos separados de los historiales y certificados.
        // No crea cobros ni modifica estados/reemisiones. Validar todo en servidor.
        private static readonly string[] ColoresNota = { "amarillo", "azul", "verde", "rosa", "lila" };
        private static readonly string[] CategoriasNota =
            { "general", "dus", "ori", "fit", "san", "cap", "coa", "dt", "cod", "cla", "nep", "base",
              "instructivo", "capturaaga", "booking", "guia", "factura", "packing", "extra", "libreven", "dhl" };

        public async Task<IActionResult> OnPostAgregarNotaDocumentalAsync(
            int idOperacion, int? idUnidadTecnica, string? categoria, string? titulo,
            string? nota, string? color, bool fijada = false)
        {
            if (User.Identity?.IsAuthenticated != true) return Unauthorized();
            string texto = (nota ?? "").Trim();
            string asunto = (titulo ?? "").Trim();
            string tipo = (categoria ?? "general").Trim().ToLowerInvariant();
            string fondo = (color ?? "amarillo").Trim().ToLowerInvariant();
            if (texto.Length < 1 || texto.Length > 1500 || asunto.Length > 90 ||
                !CategoriasNota.Contains(tipo) || !ColoresNota.Contains(fondo))
                return new JsonResult(new { success = false,
                    message = "Revisa el título, el contenido (máximo 1500 caracteres), el documento y el color." });
            bool existe = await _context.Operaciones.AsNoTracking()
                .AnyAsync(x => x.Id == idOperacion && !x.IsDeleted);
            if (!existe) return new JsonResult(new { success = false, message = "Operación no encontrada." });
            if (idUnidadTecnica.HasValue && !await _context.Unidadestecnicas.AsNoTracking()
                .AnyAsync(x => x.Id == idUnidadTecnica.Value && x.IdOperacion == idOperacion))
                return new JsonResult(new { success = false, message = "Contenedor no corresponde a la operación." });

            var nueva = new NotaInternaOperacion {
                IdOperacion = idOperacion,
                IdUnidadTecnica = idUnidadTecnica,
                Categoria = tipo, Titulo = asunto, Texto = texto,
                Color = fondo, Fijada = fijada, Autor = User.Identity?.Name ?? "Equipo ATILSON",
                CreadaUtc = DateTime.UtcNow
            };
            try {
                _context.NotasInternasOperacion.Add(nueva);
                await _context.SaveChangesAsync();
                return new JsonResult(new { success = true, idNota = nueva.Id, message = "Apunte creado." });
            }
            catch (DbUpdateException ex) when (ex.InnerException is Microsoft.Data.SqlClient.SqlException sql && sql.Number == 208) {
                return new JsonResult(new { success = false,
                    message = "Falta activar el mural. Ejecuta Sql/2026-11-26_notas_internas_documental.sql en la base de datos local." });
            }
        }

        public async Task<IActionResult> OnPostEditarNotaDocumentalAsync(
            int idOperacion, int idNota, string? categoria, string? titulo,
            string? nota, string? color)
        {
            if (User.Identity?.IsAuthenticated != true) return Unauthorized();
            string texto = (nota ?? "").Trim();
            string asunto = (titulo ?? "").Trim();
            string tipo = (categoria ?? "general").Trim().ToLowerInvariant();
            string fondo = (color ?? "amarillo").Trim().ToLowerInvariant();
            if (texto.Length < 1 || texto.Length > 1500 || asunto.Length > 90 ||
                !CategoriasNota.Contains(tipo) || !ColoresNota.Contains(fondo))
                return new JsonResult(new { success = false,
                    message = "Título, texto, documento o color inválido." });
            var existente = await _context.NotasInternasOperacion.FirstOrDefaultAsync(x =>
                x.Id == idNota && x.IdOperacion == idOperacion && !x.Archivada);
            if (existente == null) return new JsonResult(new { success = false,
                message = "Apunte no encontrado o archivado." });
            existente.Categoria = tipo;
            existente.Titulo = asunto;
            existente.Texto = texto;
            existente.Color = fondo;
            existente.EditadaUtc = DateTime.UtcNow;
            existente.Editor = User.Identity?.Name ?? "Equipo ATILSON";
            await _context.SaveChangesAsync();
            return new JsonResult(new { success = true, message = "Apunte actualizado." });
        }

        public async Task<IActionResult> OnPostCambiarEstadoNotaDocumentalAsync(
            int idOperacion, int idNota, string? accion)
        {
            if (User.Identity?.IsAuthenticated != true) return Unauthorized();
            if (!new[] { "fijar", "desfijar", "archivar", "restaurar" }.Contains(accion))
                return new JsonResult(new { success = false, message = "Acción no permitida." });
            var nota = await _context.NotasInternasOperacion.FirstOrDefaultAsync(x =>
                x.Id == idNota && x.IdOperacion == idOperacion);
            if (nota == null) return new JsonResult(new { success = false, message = "Apunte no encontrado." });
            switch (accion) {
                case "fijar": if (!nota.Archivada) nota.Fijada = true; break;
                case "desfijar": nota.Fijada = false; break;
                case "archivar": nota.Archivada = true; nota.Fijada = false; break;
                case "restaurar": nota.Archivada = false; break;
            }
            nota.EditadaUtc = DateTime.UtcNow;
            nota.Editor = User.Identity?.Name ?? "Equipo ATILSON";
            await _context.SaveChangesAsync();
            return new JsonResult(new { success = true });
        }

        /// <summary>
        /// Retira un respaldo antes de la confirmación financiera. No elimina números
        /// ni estados de certificados y conserva el hito para auditoría.
        /// No borra archivos físicos que pueden estar asociados a otros certificados.
        /// </summary>
        public async Task<IActionResult> OnPostQuitarRespaldoDocumentalAsync(
            int idOperacion, int? idUnidadTecnica, string certKey, int slot = 1, int? idAdjunto = null)
        {
            if (User.Identity?.IsAuthenticated != true) return Unauthorized();
            string clave = (certKey ?? "").Trim();
            if (slot < 1 || slot > 4)
                return new JsonResult(new { success = false, message = "Versión documental inválida." });

            // Lista cerrada: nunca aceptar nombres arbitrarios de propiedades.
            string? propiedadRuta = clave.ToLowerInvariant() switch
            {
                "ori" => $"EvidenciaOrigen{slot}",
                "fit" => $"EvidenciaFito{slot}",
                "san" => $"EvidenciaSanitario{slot}",
                "cap" => $"EvidenciaCap{slot}",
                "coa" when slot == 1 => "EvidenciaCoa1",
                "dt" when slot == 1 => "EvidenciaDt1",
                "cod" when slot == 1 => "EvidenciaCod1",
                "cla" when slot == 1 => "EvidenciaCla1",
                "nep" when slot == 1 => "EvidenciaNep1",
                "base-instructivo" when slot == 1 => "RutaInstructivo",
                "base-capturaaga" when slot == 1 => "RutaCapturaAga",
                "base-booking" when slot == 1 => "RutaBookingAtilson",
                "base-guia" when slot == 1 => "RutaGuia",
                "base-factura" when slot == 1 => "RutaFactura",
                "base-packing" when slot == 1 => "RutaPacking",
                "base-extra" when slot == 1 => "RutaCertExtra",
                "base-libreven" when slot == 1 => "RutaLibreVenta",
                "base-fullset" when slot == 1 => "RutaFullSet",
                "base-dhl" when slot == 1 => "RutaDhl",
                _ => null
            };
            if (propiedadRuta == null)
                return new JsonResult(new { success = false, message = "Tipo de respaldo no reconocido." });

            var op = await _context.Operaciones.Include(o => o.OperacionesDocumentales)
                .FirstOrDefaultAsync(o => o.Id == idOperacion && !o.IsDeleted);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });
            if (op.LockFinanzas)
                return new JsonResult(new { success = false, message = "La operación está bloqueada por Finanzas." });

            var doc = op.OperacionesDocumentales.FirstOrDefault(d => d.IdUnidadTecnica == idUnidadTecnica);
            if (doc == null) return new JsonResult(new { success = false, message = "No hay ficha documental registrada." });
            var bloqueos = (doc.CertsBloqueados ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool bloqueado = clave.StartsWith("base-", StringComparison.OrdinalIgnoreCase)
                ? bloqueos.Contains(clave)
                : DocumentalHelpers.SlotBloqueado(doc, clave.ToLowerInvariant(), slot) ||
                  bloqueos.Contains(clave) || bloqueos.Contains($"{clave}{slot}");
            if (bloqueado)
                return new JsonResult(new { success = false, message = "Respaldo confirmado en Finanzas. Solicita su desbloqueo antes de retirarlo." });

            if (idAdjunto.HasValue)
            {
                var adjunto = await _context.DocumentosAdicionalesOperacion
                    .FirstOrDefaultAsync(a => a.Id == idAdjunto.Value && a.IdOperacion == idOperacion);
                string claveAdicional = clave.StartsWith("base-", StringComparison.OrdinalIgnoreCase)
                    ? clave[5..] : clave;
                if (string.Equals(claveAdicional, "capturaAga", StringComparison.OrdinalIgnoreCase))
                    claveAdicional = "capturaaga";
                if (adjunto == null || adjunto.IdUnidadTecnica != idUnidadTecnica ||
                    adjunto.SlotDocumento != slot ||
                    !string.Equals(adjunto.ClaveDocumento, claveAdicional, StringComparison.OrdinalIgnoreCase))
                    return new JsonResult(new { success = false, message = "El respaldo adicional no corresponde a este documento." });
                _context.DocumentosAdicionalesOperacion.Remove(adjunto);
            }
            else
            {
                var property = typeof(OperacionesDocumentale).GetProperty(propiedadRuta);
                if (property == null || property.PropertyType != typeof(string) || !property.CanWrite)
                    return new JsonResult(new { success = false, message = "El archivo no se puede modificar." });
                var ruta = property.GetValue(doc) as string;
                if (string.IsNullOrWhiteSpace(ruta))
                    return new JsonResult(new { success = false, message = "El documento ya no tiene un archivo asignado." });
                bool packingIncluido = PackingInstructivo.Incluido(doc);
                property.SetValue(doc, null);
                if (packingIncluido && propiedadRuta == "RutaPacking")
                    MarcarPackingEnInstructivo(op, doc, false, "Marca retirada en Documentos base");
                else if (packingIncluido && propiedadRuta == "RutaInstructivo" && !bloqueos.Contains("base-packing"))
                    MarcarPackingEnInstructivo(op, doc, false, "Se retiró el instructivo");
                if (propiedadRuta == "RutaFullSet")
                    _context.DocumentosAdicionalesOperacion.Add(EventosDocumentales.Crear(idOperacion, idUnidadTecnica,
                        EventosDocumentales.FullSetRetiro, "Archivo del Full Set retirado", User.Identity?.Name));
                // El archivo de certificado enviado al cliente deja de estar disponible.
                // No conservar una aprobación activa para un respaldo que ya fue retirado.
                if (slot == 1 && (clave.Equals("san", StringComparison.OrdinalIgnoreCase) ||
                                  clave.Equals("cap", StringComparison.OrdinalIgnoreCase)))
                {
                    if (clave.Equals("san", StringComparison.OrdinalIgnoreCase))
                    {
                        doc.EstadoRevisionSanitario = "SIN_ENVIAR";
                        doc.FechaVBSanitario = null;
                        doc.FechaEnvioSanitario = null;
                    }
                    else
                    {
                        doc.EstadoRevisionCaptura = "SIN_ENVIAR";
                        doc.FechaVBCaptura = null;
                        doc.FechaEnvioCaptura = null;
                    }
                    var revisionesVigentes = await _context.RevisionesCertificadosCliente
                        .Where(x => x.IdOperacion == idOperacion && x.IdUnidadTecnica == idUnidadTecnica &&
                            x.Tipo == clave && x.Estado == "PENDIENTE").ToListAsync();
                    foreach (var revision in revisionesVigentes) revision.Estado = "REEMPLAZADA";
                }
                if (clave.Equals("ori", StringComparison.OrdinalIgnoreCase) &&
                    !AtilsonCargoSpa.Helpers.OrigenTrazabilidad.Leer(doc.LogOrigen).SinActividad)
                {
                    doc.LogOrigen = AtilsonCargoSpa.Helpers.OrigenTrazabilidad.Entrada(AtilsonCargoSpa.Helpers.OrigenTrazabilidad.MarcaNuevaVersion,
                        "Respaldo retirado: la revisión comienza nuevamente.", "#d97706", "#fffbeb") + doc.LogOrigen;
                    var revisionesOrigen = await _context.RevisionesCertificadosCliente
                        .Where(x => x.IdOperacion == idOperacion && x.IdUnidadTecnica == idUnidadTecnica &&
                            x.Tipo == "ori" && x.Estado == "PENDIENTE").ToListAsync();
                    foreach (var revision in revisionesOrigen) revision.Estado = "REEMPLAZADA";
                }
            }

            op.FechaModificacion = DateTime.Now;
            op.UsuarioModificador = User.Identity?.Name ?? "Operaciones";
            RegistrarHito(op, "DOCUMENTAL",
                $"Respaldo {(idAdjunto.HasValue ? "adicional" : "principal")} retirado de [{clave.ToUpperInvariant()}] versión {slot} antes de Finanzas.");
            await _context.SaveChangesAsync();
            return new JsonResult(new { success = true });
        }

        // Un único PDF para COA / DT / NEPPEX: referencia común, una sola copia física.
        public async Task<IActionResult> OnPostGuardarRespaldoSubcertCompartidoAsync(
            int idOperacion, int? idUnidadTecnica, IFormFile? archivo, string[] destinos)
        {
            if (User.Identity?.IsAuthenticated != true) return Unauthorized();
            var errorSubcert = await ArchivosDocumentales.ValidarAsync(archivo, 15);
            if (archivo == null || errorSubcert != null)
                return new JsonResult(new { success = false, message = errorSubcert ?? "Selecciona un archivo." });
            string extensionArchivo = Path.GetExtension(archivo.FileName).ToLowerInvariant();

            var elegidos = (destinos ?? Array.Empty<string>())
                .Where(x => x == "coa" || x == "dt" || x == "nep")
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (elegidos.Length == 0)
                return new JsonResult(new { success = false, message = "Selecciona al menos un subcertificado." });

            var op = await _context.Operaciones.Include(x => x.OperacionesDocumentales)
                .FirstOrDefaultAsync(x => x.Id == idOperacion && !x.IsDeleted);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });
            var doc = op.OperacionesDocumentales.FirstOrDefault(x => x.IdUnidadTecnica == idUnidadTecnica);
            if (doc == null || !doc.AplicaSernapesca)
                return new JsonResult(new { success = false, message = "Los subcertificados requieren la modalidad Sernapesca." });

            var bloqueados = (doc.CertsBloqueados ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (op.LockFinanzas || elegidos.Any(bloqueados.Contains))
                return new JsonResult(new { success = false, message = "Uno de los subcertificados está bloqueado por Finanzas. Solicita desbloqueo antes de reemplazar su respaldo." });
            if (elegidos.Contains("nep") && (string.IsNullOrWhiteSpace(doc.NumCod1) || string.IsNullOrWhiteSpace(doc.NumCla1)))
                return new JsonResult(new { success = false, message = "Para asignar el respaldo a NEPPEX, guarda antes CODAUT y CLAVE." });


            var carpeta = Path.Combine(_env.WebRootPath, "uploads", "documentos");
            Directory.CreateDirectory(carpeta);
            var nombreArchivo = $"{idOperacion}_subcert_{Guid.NewGuid():N}{extensionArchivo}";
            var rutaFisica = Path.Combine(carpeta, nombreArchivo);
            await using (var stream = new FileStream(rutaFisica, FileMode.CreateNew))
                await archivo.CopyToAsync(stream);

            var ruta = $"/uploads/documentos/{nombreArchivo}";
            try
            {
                if (elegidos.Contains("coa")) doc.EvidenciaCoa1 = ruta;
                if (elegidos.Contains("dt")) doc.EvidenciaDt1 = ruta;
                if (elegidos.Contains("nep")) doc.EvidenciaNep1 = ruta;
                op.FechaModificacion = DateTime.Now;
                op.UsuarioModificador = User.Identity?.Name ?? "Sistema";
                RegistrarHito(op, "DOCUMENTAL", $"Respaldo compartido asignado a: {string.Join(", ", elegidos.Select(x => x.ToUpperInvariant()))}.");
                await _context.SaveChangesAsync();
                return new JsonResult(new { success = true, ruta });
            }
            catch
            {
                try { System.IO.File.Delete(rutaFisica); } catch { /* no bloquear respuesta por limpieza */ }
                throw;
            }
        }

        /// <summary>
        /// Un número documental adicional NO es una reemisión: se almacena por separado
        /// con su PDF/foto y no crea movimientos adicionales en Finanzas.
        /// </summary>
        /// <summary>
        /// Descargar todos los archivos ya guardados en una carpeta ZIP, por booking.
        /// No reemplaza ni modifica el PDF Full Set externo ni los documentos originales.
        /// </summary>
        public async Task<IActionResult> OnGetFullSetPaqueteAsync(int id)
        {
            var op = await _context.Operaciones.AsNoTracking()
                .Include(x => x.OperacionesDocumentales).Include(x => x.Unidadestecnicas)
                .FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
            if (op == null) return NotFound();
            var adicionales = await _context.DocumentosAdicionalesOperacion.AsNoTracking()
                .Where(x => x.IdOperacion == id).ToListAsync();
            var archivos = AtilsonCargoSpa.Helpers.DocumentalFullSetHelper.Construir(op, adicionales);
            string root = Path.GetFullPath(Path.Combine(_env.WebRootPath, "uploads"));
            var existentes = new List<(AtilsonCargoSpa.Helpers.DocumentalFullSetHelper.Archivo Item, string Fisico)>();
            long totalBytes = 0;
            foreach (var item in archivos.Take(250))
            {
                if (!item.Ruta.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase)) continue;
                string relativa = item.Ruta.Substring("/uploads/".Length).Replace('/', Path.DirectorySeparatorChar);
                string real = Path.GetFullPath(Path.Combine(root, relativa));
                if (!real.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                if (!System.IO.File.Exists(real)) continue;
                long bytes = new FileInfo(real).Length;
                if (bytes <= 0 || bytes > 40L * 1024 * 1024 || totalBytes + bytes > 160L * 1024 * 1024)
                    return BadRequest("El Full Set excede el tamaño máximo de paquete. Descarga los archivos individualmente.");
                totalBytes += bytes;
                existentes.Add((item, real));
            }
            var opPdf = archivos.Any(x => x.Automatico) ? await OperacionParaPdfReservaAsync(id) : null;
            if (existentes.Count == 0 && opPdf == null) return NotFound("No hay archivos disponibles para generar el paquete.");
            using var buffer = new MemoryStream();
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            {
                int idx = 0;
                foreach (var (item, real) in existentes)
                {
                    idx++;
                    string baseNombre = (item.Categoria + "_" + item.Documento + "_" +
                        (item.Slot == 1 ? "Principal" : "R" + (item.Slot - 1)) + "_" +
                        (item.Contenedor ?? "booking"))
                        .Replace(' ', '_');
                    baseNombre = System.Text.RegularExpressions.Regex.Replace(baseNombre, @"[^A-Za-z0-9_-]", "");
                    string nombre = $"{idx:000}_{baseNombre}_{Path.GetFileName(real)}";
                    var entrada = zip.CreateEntry(nombre, CompressionLevel.Fastest);
                    await using var archivo = new FileStream(real, FileMode.Open, FileAccess.Read, FileShare.Read);
                    using var destino = entrada.Open();
                    await archivo.CopyToAsync(destino);
                }
                if (opPdf != null)
                {
                    var entradaPdf = zip.CreateEntry($"000_Embarque_{AtilsonCargoSpa.Services.ReservaPdfService.NombreArchivo(opPdf)}", CompressionLevel.Fastest);
                    using var destinoPdf = entradaPdf.Open();
                    await destinoPdf.WriteAsync(AtilsonCargoSpa.Services.ReservaPdfService.Generar(opPdf));
                }
            }
            string booking = System.Text.RegularExpressions.Regex.Replace(op.NumeroBooking ?? "Operacion", @"[^A-Za-z0-9_-]", "_");
            Response.Headers["Cache-Control"] = "no-store";
            return File(buffer.ToArray(), "application/zip", $"ATILSON_FullSet_{booking}.zip");
        }

        /// <summary>
        /// 20-nov: envía al cliente el Full Set con SOLO los documentos elegidos en «Seleccionar documentos».
        /// Cada ruta recibida se valida contra el inventario real del Full Set (no se aceptan rutas libres).
        /// Marca el envío al cliente (apaga la alerta post-zarpe) y lo registra en la actividad del Full Set.
        /// </summary>
        public async Task<IActionResult> OnPostEnviarFullSetSeleccionAsync(int id, string? correoDestino, string? copiaCc,
            string? asunto, string? mensaje, List<string>? documentos)
        {
            try
            {
                var destinos = (correoDestino ?? "").Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
                if (destinos.Count == 0) return new JsonResult(new { success = false, message = "Ingresa el correo del cliente." });
                foreach (var dest in destinos)
                    if (!System.Net.Mail.MailAddress.TryCreate(dest, out _)) return new JsonResult(new { success = false, message = $"El correo «{dest}» no es válido." });
                var elegidos = (documentos ?? new List<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (elegidos.Count == 0) return new JsonResult(new { success = false, message = "Selecciona al menos un documento." });

                var op = await _context.Operaciones.Include(x => x.OperacionesDocumentales).Include(x => x.Unidadestecnicas)
                    .FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
                if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });
                var adicionales = await _context.DocumentosAdicionalesOperacion.AsNoTracking().Where(x => x.IdOperacion == id).ToListAsync();
                var inventario = AtilsonCargoSpa.Helpers.DocumentalFullSetHelper.Construir(op, adicionales)
                    .GroupBy(x => x.Ruta, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

                string raiz = Path.GetFullPath(Path.Combine(_env.WebRootPath, "uploads"));
                var adjuntos = new List<(string NombreArchivo, byte[] Contenido, string TipoMime)>();
                var nombresUsados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                long total = 0;
                foreach (var ruta in elegidos)
                {
                    if (inventario.TryGetValue(ruta, out var automatico) && automatico.Automatico)
                    {
                        var opPdf = await OperacionParaPdfReservaAsync(id);
                        if (opPdf == null) return new JsonResult(new { success = false, message = "No se pudo generar el Booking ATILSON." });
                        byte[] pdf = AtilsonCargoSpa.Services.ReservaPdfService.Generar(opPdf);
                        string nombrePdf = AtilsonCargoSpa.Services.ReservaPdfService.NombreArchivo(opPdf);
                        nombresUsados.Add(nombrePdf);
                        total += pdf.Length;
                        adjuntos.Add((nombrePdf, pdf, "application/pdf"));
                        continue;
                    }
                    if (!inventario.TryGetValue(ruta, out var item) || !ruta.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase))
                        return new JsonResult(new { success = false, message = "Uno de los documentos elegidos ya no pertenece a la operación. Recarga la página." });
                    string fisica = Path.GetFullPath(Path.Combine(raiz, ruta.Substring("/uploads/".Length).Replace('/', Path.DirectorySeparatorChar)));
                    if (!fisica.StartsWith(raiz + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !System.IO.File.Exists(fisica))
                        return new JsonResult(new { success = false, message = $"No se encontró el archivo de «{item.Documento}» en el servidor." });
                    byte[] bytes = await System.IO.File.ReadAllBytesAsync(fisica);
                    total += bytes.Length;
                    string ext = Path.GetExtension(fisica).ToLowerInvariant();
                    string mime = ArchivosDocumentales.Mime(fisica);
                    string baseNombre = item.Documento + (item.Slot > 1 && !item.Adicional ? $" R{item.Slot - 1}" : "")
                        + (!string.IsNullOrWhiteSpace(item.Numero) ? " " + item.Numero : "") + (item.Contenedor != null ? " " + item.Contenedor : "");
                    baseNombre = System.Text.RegularExpressions.Regex.Replace(baseNombre.Trim(), @"[^\p{L}\p{Nd}_\- ]", "").Replace(' ', '_');
                    if (baseNombre.Length == 0) baseNombre = "Documento";
                    string nombre = baseNombre + ext;
                    for (int n = 2; !nombresUsados.Add(nombre); n++) nombre = $"{baseNombre}_{n}{ext}";
                    adjuntos.Add((nombre, bytes, mime));
                }
                long limite = _emailService.LimiteAdjuntosBytes;
                if (total > limite)
                    return new JsonResult(new { success = false, message = $"Los documentos elegidos suman {total / 1048576.0:0.0} MB y el máximo por correo es {limite / 1048576.0:0.0} MB. Envíalos en dos correos." });

                string asuntoFinal = string.IsNullOrWhiteSpace(asunto) ? $"ENVÍO FULL SET // BK: {op.NumeroBooking?.ToUpperInvariant()}" : asunto.Trim();
                string lista = string.Join("", adjuntos.Select(a => "\n• " + a.NombreArchivo));
                string cuerpo = System.Net.WebUtility.HtmlEncode((mensaje ?? "").Trim() + "\n\nDocumentos adjuntos (" + adjuntos.Count + "):" + lista);
                await _emailService.EnviarCorreoAsync(string.Join(";", destinos), asuntoFinal,
                    AtilsonCargoSpa.Services.CorreoComun.Envolver("fullsetCliente", cuerpo), string.IsNullOrWhiteSpace(copiaCc) ? null : copiaCc.Trim(), adjuntos);

                DateTime ahora = DateTime.Now;
                var docPrincipal = op.OperacionesDocumentales.FirstOrDefault(x => x.IdUnidadTecnica == null) ?? op.OperacionesDocumentales.FirstOrDefault();
                if (docPrincipal != null)
                {
                    docPrincipal.DhlEnviadoCliente = true;
                    docPrincipal.LogFullSet = $"<div style='border-left:2px solid #eab308;padding:6px;margin-bottom:6px;background:#fefce8'><span style='font-weight:800;color:#a16207;font-size:10px'>ENVIADO AL CLIENTE (FULL SET)</span> <span style='color:#64748b;font-size:9px'>{ahora:dd-MM-yyyy HH:mm}</span><div style='font-size:11px;color:#1e293b'>{System.Net.WebUtility.HtmlEncode(string.Join("; ", destinos))} · {adjuntos.Count} documento(s): {System.Net.WebUtility.HtmlEncode(string.Join(", ", adjuntos.Select(a => a.NombreArchivo)))}</div></div>"
                        + (docPrincipal.LogFullSet ?? "");
                    docPrincipal.FechaModificacion = ahora;
                }
                // 30-nov: si el Full Set llevaba el DUS legalizado, queda registrado como enviado.
                foreach (var dusLegal in adicionales.Where(x => x.ClaveDocumento == "dus-legalizado" &&
                    elegidos.Contains(x.RutaArchivo, StringComparer.OrdinalIgnoreCase)))
                {
                    string destinoDus = "Full Set · " + string.Join("; ", destinos);
                    _context.DocumentosAdicionalesOperacion.Add(new DocumentoAdicionalOperacion
                    {
                        IdOperacion = id, IdUnidadTecnica = dusLegal.IdUnidadTecnica, ClaveDocumento = "dus-envio",
                        SlotDocumento = adicionales.Count(x => x.ClaveDocumento == "dus-envio" && x.IdUnidadTecnica == dusLegal.IdUnidadTecnica) + 1,
                        Numero = dusLegal.Numero ?? "", RutaArchivo = "",
                        NombreOriginal = destinoDus.Length > 240 ? destinoDus[..240] : destinoDus,
                        FechaRegistro = ahora, UsuarioRegistro = User.Identity?.Name ?? "Operaciones"
                    });
                }
                // Full Set de un solo archivo: queda el registro de a quién, cuándo y quién lo envió.
                foreach (var externo in elegidos.Where(r => op.OperacionesDocumentales.Any(d =>
                    string.Equals(d.RutaFullSet, r, StringComparison.OrdinalIgnoreCase))))
                    _context.DocumentosAdicionalesOperacion.Add(EventosDocumentales.Crear(id, null, EventosDocumentales.FullSetEnvio,
                        string.Join("; ", destinos), User.Identity?.Name, externo, fecha: ahora));
                op.FechaModificacion = ahora;
                RegistrarHito(op, "DOCUMENTAL", $"Full Set enviado al cliente ({string.Join("; ", destinos)}) con {adjuntos.Count} documento(s): {string.Join(", ", adjuntos.Select(a => a.NombreArchivo))}");
                await _context.SaveChangesAsync();
                return new JsonResult(new { success = true, message = $"Full Set enviado con {adjuntos.Count} documento(s)." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error enviando Full Set seleccionado {Id}", id);
                return new JsonResult(new { success = false, message = ex.Message });
            }
        }

        // Packing list dentro del instructivo (1-dic-2026): queda cargado con el mismo archivo y con registro.
        private void MarcarPackingEnInstructivo(Operacione op, OperacionesDocumentale doc, bool incluido, string detalle)
        {
            doc.RutaPacking = incluido ? doc.RutaInstructivo : null;
            _context.DocumentosAdicionalesOperacion.Add(EventosDocumentales.Crear(op.Id, doc.IdUnidadTecnica,
                EventosDocumentales.PackingEnInstructivo, detalle, User.Identity?.Name, numero: incluido ? "SI" : "NO"));
            RegistrarHito(op, "DOCUMENTAL", incluido
                ? "Packing list marcado como cargado: viene en el instructivo."
                : $"Packing list ya no se toma del instructivo ({detalle.ToLowerInvariant()}).");
        }

        public async Task<IActionResult> OnPostPackingEnInstructivoAsync(int IdOperacion, int? IdUnidadTecnica, bool incluido)
        {
            if (User.Identity?.IsAuthenticated != true) return Unauthorized();
            var op = await _context.Operaciones.Include(o => o.OperacionesDocumentales)
                .FirstOrDefaultAsync(o => o.Id == IdOperacion && !o.IsDeleted);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });
            var doc = op.OperacionesDocumentales.FirstOrDefault(x => x.IdUnidadTecnica == IdUnidadTecnica);
            if (doc == null || string.IsNullOrWhiteSpace(doc.RutaInstructivo))
                return new JsonResult(new { success = false, message = "Primero guarda el archivo del instructivo." });
            if ((doc.CertsBloqueados ?? "").Split(',').Contains("base-packing"))
                return new JsonResult(new { success = false, message = "El packing list ya fue remitido a Finanzas. Solicita su desbloqueo." });
            bool estabaIncluido = PackingInstructivo.Incluido(doc);
            if (incluido && !estabaIncluido && !string.IsNullOrWhiteSpace(doc.RutaPacking))
                return new JsonResult(new { success = false, message = "Ya hay un packing list cargado aparte. Quítalo antes de marcarlo en el instructivo." });
            if (incluido == estabaIncluido) return new JsonResult(new { success = true });
            MarcarPackingEnInstructivo(op, doc, incluido, incluido ? "Marcado en Documentos base" : "Marca retirada en Documentos base");
            op.FechaModificacion = DateTime.Now;
            op.UsuarioModificador = User.Identity?.Name ?? "Sistema";
            await _context.SaveChangesAsync();
            return new JsonResult(new { success = true });
        }

        // Booking ATILSON: el mismo PDF que se adjunta al correo de la reserva, generado al momento.
        public async Task<IActionResult> OnGetBookingAtilsonPdfAsync(int id)
        {
            if (User.Identity?.IsAuthenticated != true) return Unauthorized();
            var op = await OperacionParaPdfReservaAsync(id);
            if (op == null) return NotFound();
            Response.Headers["Cache-Control"] = "private, no-store";
            Response.Headers["Content-Disposition"] =
                $"inline; filename=\"{AtilsonCargoSpa.Services.ReservaPdfService.NombreArchivo(op)}\"";
            return File(AtilsonCargoSpa.Services.ReservaPdfService.Generar(op), "application/pdf");
        }

        private Task<Operacione?> OperacionParaPdfReservaAsync(int id) =>
            _context.Operaciones.AsNoTracking().AsSplitQuery()
                .Include(o => o.IdClienteNavigation).Include(o => o.IdNavieraNavigation)
                .Include(o => o.IdPuertoOrigenNavigation).Include(o => o.IdPuertoDestinoNavigation)
                .Include(o => o.OperacionesTerrestres).Include(o => o.Unidadestecnicas)
                .FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted);

        // Full Set en un solo archivo (1-dic-2026): el que se arma fuera del sistema. Queda en la
        // ficha principal, registrado con fecha, hora y usuario, y se envía desde la misma pantalla.
        public async Task<IActionResult> OnPostSubirFullSetArchivoAsync(int idOperacion, IFormFile? archivo, string? referencia)
        {
            if (User.Identity?.IsAuthenticated != true) return Unauthorized();
            var error = await ArchivosDocumentales.ValidarAsync(archivo, 25, "El Full Set");
            if (archivo == null || error != null)
                return new JsonResult(new { success = false, message = error ?? "Selecciona el archivo del Full Set." });
            referencia = referencia?.Trim();
            if ((referencia?.Length ?? 0) > 100)
                return new JsonResult(new { success = false, message = "La referencia no puede superar 100 caracteres." });

            var op = await _context.Operaciones.Include(o => o.OperacionesDocumentales)
                .FirstOrDefaultAsync(o => o.Id == idOperacion && !o.IsDeleted);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });
            string usuario = User.Identity?.Name ?? "Operaciones";
            var doc = op.OperacionesDocumentales.FirstOrDefault(x => x.IdUnidadTecnica == null);
            if (doc == null)
            {
                doc = new OperacionesDocumentale { FechaCreacion = DateTime.Now, UsuarioCreador = usuario, Activo = true };
                op.OperacionesDocumentales.Add(doc);
            }
            if ((doc.CertsBloqueados ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Contains("base-fullset", StringComparer.OrdinalIgnoreCase))
                return new JsonResult(new { success = false, message = "El Full Set ya fue remitido a Finanzas. Solicita su desbloqueo antes de reemplazarlo." });

            bool reemplazo = !string.IsNullOrWhiteSpace(doc.RutaFullSet);
            string original = Path.GetFileName(archivo.FileName.Replace('\\', '/')).Replace('|', '-');
            string carpeta = Path.Combine(_env.WebRootPath, "uploads", "documentos");
            Directory.CreateDirectory(carpeta);
            string nombre = $"{op.Id}_fullset_{Guid.NewGuid().ToString("N")[..8]}_{ArchivosDocumentales.NombreSeguro(original)}";
            string fisica = Path.Combine(carpeta, nombre);
            await using (var stream = new FileStream(fisica, FileMode.CreateNew))
                await archivo.CopyToAsync(stream);

            doc.RutaFullSet = $"/uploads/documentos/{nombre}";
            if (!string.IsNullOrEmpty(referencia)) doc.NumFullSet = referencia;
            _context.DocumentosAdicionalesOperacion.Add(EventosDocumentales.Crear(op.Id, null, EventosDocumentales.FullSetCarga,
                original, usuario, doc.RutaFullSet, referencia));
            op.FechaModificacion = DateTime.Now;
            op.UsuarioModificador = usuario;
            RegistrarHito(op, "DOCUMENTAL", $"Full Set {(reemplazo ? "reemplazado" : "cargado")} en un solo archivo: {original}.");
            try { await _context.SaveChangesAsync(); }
            catch
            {
                try { System.IO.File.Delete(fisica); } catch { /* no ocultar el error de guardado */ }
                throw;
            }
            return new JsonResult(new { success = true, reemplazo });
        }

        // DUS (30-nov): el primer DUS solo se registra (número y agencia), sin archivo.
        // El archivo y el envío corresponden únicamente al DUS legalizado.
        // Usa la tabla existente de respaldos documentales: sin migraciones ni movimientos en Finanzas.
        // Cada etapa es inmutable: se conserva su fecha y autor originales.
        public async Task<IActionResult> OnPostGestionDusAsync(
            int idOperacion, int? idUnidadTecnica, string? etapa, string? numeroDus, IFormFile? archivo)
        {
            if (User.Identity?.IsAuthenticated != true)
                return new JsonResult(new { success = false, message = "Tu sesión expiró. Inicia sesión nuevamente." }) { StatusCode = 401 };

            string accionDus = (etapa ?? "").Trim().ToLowerInvariant();
            if (accionDus is not ("primer" or "legalizado"))
                return BadRequest(new { success = false, message = "Etapa DUS no reconocida." });

            var opDus = await _context.Operaciones
                .Include(o => o.OperacionesDocumentales)
                .Include(o => o.Unidadestecnicas)
                .FirstOrDefaultAsync(o => o.Id == idOperacion && !o.IsDeleted);
            if (opDus == null)
                return NotFound(new { success = false, message = "Operación no encontrada." });
            if (opDus.LockFinanzas)
                return BadRequest(new { success = false, message = "La operación está bloqueada por Finanzas." });
            if (idUnidadTecnica.HasValue &&
                !opDus.Unidadestecnicas.Any(u => u.Id == idUnidadTecnica.Value))
                return BadRequest(new { success = false, message = "El contenedor no pertenece a esta operación." });

            var docDus = opDus.OperacionesDocumentales
                .FirstOrDefault(d => d.IdUnidadTecnica == idUnidadTecnica);
            if (!string.IsNullOrWhiteSpace(docDus?.Din))
                return BadRequest(new { success = false, message = "El trámite seleccionado es DIN. Selecciona DUS para gestionar su legalización." });

            // La etapa se determina solo a partir de los respaldos verdaderamente guardados.
            // Nunca se infiere de una notificación, un estado visual ni de un número DUS.
            var respaldosDus = await _context.DocumentosAdicionalesOperacion
                .Where(x => x.IdOperacion == idOperacion && x.IdUnidadTecnica == idUnidadTecnica &&
                            (x.ClaveDocumento == "dus-primer" || x.ClaveDocumento == "dus-legalizado"))
                .ToListAsync();
            bool primerEnviado = respaldosDus.Any(x => x.ClaveDocumento == "dus-primer");
            bool yaLegalizado = respaldosDus.Any(x => x.ClaveDocumento == "dus-legalizado");

            if (yaLegalizado)
                return BadRequest(new { success = false, message = "El DUS ya está legalizado y respaldado. No se puede sobrescribir su evidencia." });
            if (accionDus == "primer" && primerEnviado)
                return BadRequest(new { success = false, message = "El primer DUS ya está registrado." });
            if (accionDus == "legalizado" && !primerEnviado)
                return BadRequest(new { success = false, message = "Primero registra el primer DUS (número y agencia)." });
            var agenciaDus = docDus?.IdAgenciaAduana ??
                opDus.OperacionesDocumentales.FirstOrDefault(d => d.IdUnidadTecnica == null)?.IdAgenciaAduana;
            if (accionDus == "primer" && !agenciaDus.HasValue)
                return BadRequest(new { success = false, message = "Selecciona y guarda primero la Agencia de Aduanas." });

            string numero = (numeroDus ?? "").Trim().ToUpperInvariant();
            if (accionDus == "legalizado") numero = (docDus?.DusDin ?? "").Trim().ToUpperInvariant();
            if (numero.Length == 0 || numero.Length > 100)
                return BadRequest(new { success = false, message = "Indica un número DUS válido (máximo 100 caracteres)." });
            if (numero.Any(c => !char.IsLetterOrDigit(c) &&
                c != '-' && c != '/' && c != '.' && c != '_' && c != ' '))
                return BadRequest(new { success = false, message = "El número DUS solo admite letras, números, guiones, puntos y barras." });
            // El primer DUS no lleva archivo: si llegara alguno, se ignora.
            bool conArchivo = accionDus == "legalizado";
            byte[] bytes = Array.Empty<byte>();
            string original = "", extension = "";
            if (conArchivo)
            {
                if (archivo == null || archivo.Length == 0)
                    return BadRequest(new { success = false, message = "Adjunta el DUS legalizado antes de continuar." });
                var errorDus = await ArchivosDocumentales.ValidarAsync(archivo, 12, "El respaldo");
                if (errorDus != null) return BadRequest(new { success = false, message = errorDus });

                original = Path.GetFileName(archivo.FileName.Replace('\\', '/')).Trim();
                if (string.IsNullOrWhiteSpace(original)) original = "DUS";
                if (original.Length > 240) original = original[..240];
                extension = Path.GetExtension(original).ToLowerInvariant();

                using (var memoriaDus = new MemoryStream())
                {
                    await archivo.CopyToAsync(memoriaDus);
                    bytes = memoriaDus.ToArray();
                }
            }

            var fechaDus = DateTime.Now;
            var usuarioDus = User.Identity?.Name ?? "Operaciones";
            string claveDus = accionDus == "primer" ? "dus-primer" : "dus-legalizado";
            string carpetaDus = Path.Combine(_env.WebRootPath, "uploads", "documentos");
            Directory.CreateDirectory(carpetaDus);
            string nombreInterno = conArchivo ? "dus-" + Guid.NewGuid().ToString("N") + extension : "";
            string? destinoFisico = conArchivo ? Path.Combine(carpetaDus, nombreInterno) : null;

            try
            {
                if (destinoFisico != null) await System.IO.File.WriteAllBytesAsync(destinoFisico, bytes);
                if (docDus == null)
                {
                    docDus = new OperacionesDocumentale
                    {
                        IdOperacion = opDus.Id,
                        IdUnidadTecnica = idUnidadTecnica,
                        Activo = true,
                        FechaCreacion = fechaDus,
                        UsuarioCreador = usuarioDus
                    };
                    opDus.OperacionesDocumentales.Add(docDus);
                }
                if (accionDus == "primer")
                {
                    docDus.DusDin = numero;
                    // En operaciones multiconducto el selector puede estar en la
                    // ficha principal: conservar esa agencia cuando la unidad no la tiene.
                    if (!docDus.IdAgenciaAduana.HasValue) docDus.IdAgenciaAduana = agenciaDus;
                }
                docDus.FechaModificacion = fechaDus;
                docDus.UsuarioModificador = usuarioDus;
                opDus.FechaModificacion = fechaDus;
                opDus.UsuarioModificador = usuarioDus;

                _context.DocumentosAdicionalesOperacion.Add(new DocumentoAdicionalOperacion
                {
                    IdOperacion = opDus.Id,
                    IdUnidadTecnica = idUnidadTecnica,
                    ClaveDocumento = claveDus,
                    SlotDocumento = 1,
                    Numero = numero,
                    RutaArchivo = conArchivo ? "/uploads/documentos/" + nombreInterno : "",
                    NombreOriginal = original,
                    FechaRegistro = fechaDus,
                    UsuarioRegistro = usuarioDus
                });
                RegistrarHito(opDus, "DOCUMENTAL", accionDus == "primer"
                    ? $"DUS N° {numero}: primer DUS registrado con la Agencia de Aduanas (sin archivo)."
                    : $"DUS N° {numero}: DUS legalizado cargado. Pendiente de envío al cliente.");
                await _context.SaveChangesAsync();
                // No invocar FinanzasSync: son hitos documentales, no cobros ni facturas.
                return new JsonResult(new
                {
                    success = true,
                    etapa = accionDus,
                    numeroDus = numero,
                    registroId = $"DUS-{opDus.Id}-{idUnidadTecnica?.ToString() ?? "principal"}-{claveDus}-{fechaDus.Ticks}",
                    message = accionDus == "primer" ? "Primer DUS registrado." :
                        "DUS legalizado guardado. Falta enviarlo al cliente."
                });
            }
            catch (Exception ex)
            {
                if (destinoFisico != null && System.IO.File.Exists(destinoFisico))
                {
                    try { System.IO.File.Delete(destinoFisico); } catch { /* preserva error principal */ }
                }
                _logger.LogError(ex, "No se pudo guardar la etapa {Etapa} del DUS de operación {Operacion}",
                    accionDus, idOperacion);
                return StatusCode(500, new { success = false, message = "No se pudo guardar el DUS. No se confirmó la etapa." });
            }
        }

        /// <summary>
        /// 30-nov: envío del DUS legalizado (el único DUS que se envía). Manda el archivo por correo
        /// o registra que se envió por otro medio. Queda como hito «dus-envio» con destinatario y fecha.
        /// </summary>
        public async Task<IActionResult> OnPostEnviarDusLegalizadoAsync(
            int idOperacion, int? idUnidadTecnica, string? correoDestino, string? copiaCc, string? mensaje, bool registroManual)
        {
            if (User.Identity?.IsAuthenticated != true)
                return new JsonResult(new { success = false, message = "Tu sesión expiró. Inicia sesión nuevamente." }) { StatusCode = 401 };
            var op = await _context.Operaciones.Include(o => o.IdClienteNavigation)
                .FirstOrDefaultAsync(o => o.Id == idOperacion && !o.IsDeleted);
            if (op == null) return NotFound(new { success = false, message = "Operación no encontrada." });
            if (op.LockFinanzas)
                return BadRequest(new { success = false, message = "La operación está bloqueada por Finanzas." });

            var respaldos = await _context.DocumentosAdicionalesOperacion.AsNoTracking()
                .Where(x => x.IdOperacion == idOperacion && x.IdUnidadTecnica == idUnidadTecnica &&
                            (x.ClaveDocumento == "dus-legalizado" || x.ClaveDocumento == "dus-envio"))
                .ToListAsync();
            var legal = respaldos.Where(x => x.ClaveDocumento == "dus-legalizado")
                .OrderByDescending(x => x.FechaRegistro).FirstOrDefault();
            if (legal == null)
                return BadRequest(new { success = false, message = "Primero carga el DUS legalizado." });

            var destinos = (correoDestino ?? "").Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            if (!registroManual)
            {
                if (destinos.Count == 0) return BadRequest(new { success = false, message = "Ingresa el correo del destinatario." });
                foreach (var dest in destinos)
                    if (!System.Net.Mail.MailAddress.TryCreate(dest, out _))
                        return BadRequest(new { success = false, message = $"El correo «{dest}» no es válido." });

                string raiz = Path.GetFullPath(Path.Combine(_env.WebRootPath, "uploads"));
                if (!legal.RutaArchivo.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase))
                    return BadRequest(new { success = false, message = "La ruta del DUS legalizado no es válida." });
                string fisica = Path.GetFullPath(Path.Combine(raiz, legal.RutaArchivo.Substring("/uploads/".Length).Replace('/', Path.DirectorySeparatorChar)));
                if (!fisica.StartsWith(raiz + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !System.IO.File.Exists(fisica))
                    return BadRequest(new { success = false, message = "No se encontró el archivo del DUS legalizado en el servidor." });
                byte[] contenido = await System.IO.File.ReadAllBytesAsync(fisica);
                long limite = _emailService.LimiteAdjuntosBytes;
                if (contenido.Length > limite)
                    return BadRequest(new { success = false, message = $"El archivo pesa {contenido.Length / 1048576.0:0.0} MB y el máximo por correo es {limite / 1048576.0:0.0} MB." });
                string ext = Path.GetExtension(fisica).ToLowerInvariant();
                string mime = ArchivosDocumentales.Mime(fisica);
                string numeroArchivo = System.Text.RegularExpressions.Regex.Replace(legal.Numero ?? "", @"[^\p{L}\p{Nd}_\-]", "_");
                var adjuntos = new List<(string NombreArchivo, byte[] Contenido, string TipoMime)>
                    { ($"DUS_legalizado_{numeroArchivo}{ext}", contenido, mime) };
                string cuerpo = string.IsNullOrWhiteSpace(mensaje)
                    ? $"Estimado cliente:\n\nAdjuntamos el DUS legalizado N° {legal.Numero} de su embarque (Booking {op.NumeroBooking}).\n\nSaludos cordiales,\nOperaciones Atilson Cargo"
                    : mensaje.Trim();
                try
                {
                    await _emailService.EnviarCorreoAsync(string.Join(";", destinos),
                        $"DUS LEGALIZADO N° {legal.Numero} // BK: {op.NumeroBooking?.ToUpperInvariant()}",
                        AtilsonCargoSpa.Services.CorreoComun.Envolver("fullsetCliente", System.Net.WebUtility.HtmlEncode(cuerpo)),
                        string.IsNullOrWhiteSpace(copiaCc) ? null : copiaCc.Trim(), adjuntos);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "No se pudo enviar el DUS legalizado de la operación {Operacion}", idOperacion);
                    return StatusCode(500, new { success = false, message = "No se pudo enviar el correo. Revisa la dirección y la configuración de correo." });
                }
            }

            DateTime ahora = DateTime.Now;
            string usuario = User.Identity?.Name ?? "Operaciones";
            string quien = registroManual ? "Registrado como enviado por otro medio" : string.Join("; ", destinos);
            _context.DocumentosAdicionalesOperacion.Add(new DocumentoAdicionalOperacion
            {
                IdOperacion = idOperacion,
                IdUnidadTecnica = idUnidadTecnica,
                ClaveDocumento = "dus-envio",
                SlotDocumento = respaldos.Count(x => x.ClaveDocumento == "dus-envio") + 1,
                Numero = legal.Numero ?? "",
                RutaArchivo = "",
                NombreOriginal = quien.Length > 240 ? quien[..240] : quien,
                FechaRegistro = ahora,
                UsuarioRegistro = usuario
            });
            op.FechaModificacion = ahora;
            op.UsuarioModificador = usuario;
            RegistrarHito(op, "DOCUMENTAL", registroManual
                ? $"DUS legalizado N° {legal.Numero}: registrado como enviado al cliente por otro medio."
                : $"DUS legalizado N° {legal.Numero} enviado a {string.Join("; ", destinos)}.");
            await _context.SaveChangesAsync();
            return new JsonResult(new
            {
                success = true,
                registroId = $"DUS-{idOperacion}-{idUnidadTecnica?.ToString() ?? "principal"}-envio-{ahora.Ticks}",
                message = registroManual ? "Envío del DUS legalizado registrado." : "DUS legalizado enviado."
            });
        }

        public async Task<IActionResult> OnPostAgregarDocumentoAdicionalAsync(
            int idOperacion, int? idUnidadTecnica, string? claveDocumento, int slotDocumento,
            string? numero, IFormFile? archivo)
        {
            var tipos = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "ori", "fit", "san", "cap", "coa", "dt", "cod", "cla", "nep",
                "factura", "packing", "guia", "instructivo", "bl", "booking", "capturaaga",
                "extra", "libreven", "fullset", "dhl"
            };
            string clave = (claveDocumento ?? "").Trim().ToLowerInvariant();
            string num = (numero ?? "").Trim();
            if (!tipos.Contains(clave))
                return BadRequest(new { error = "Tipo documental no reconocido." });
            if (num.Length > 100)
                return BadRequest(new { error = "El número del documento no puede superar 100 caracteres." });
            bool conReemisiones = new[] { "ori", "fit", "san", "cap" }.Contains(clave);
            if (slotDocumento < 1 || (conReemisiones ? slotDocumento > 4 : slotDocumento != 1))
                return BadRequest(new { error = "La versión seleccionada no es válida." });
            if (archivo == null || archivo.Length == 0)
                return BadRequest(new { error = "Debes adjuntar el respaldo del documento." });
            if (archivo.Length > 12L * 1024 * 1024)
                return BadRequest(new { error = "El respaldo no puede superar 12 MB." });

            var op = await _context.Operaciones.Include(o => o.OperacionesDocumentales)
                .Include(o => o.Unidadestecnicas)
                .FirstOrDefaultAsync(o => o.Id == idOperacion && !o.IsDeleted);
            if (op == null) return NotFound();
            if (idUnidadTecnica.HasValue && !op.Unidadestecnicas.Any(u => u.Id == idUnidadTecnica.Value))
                return BadRequest(new { error = "Ese contenedor no pertenece a la operación." });
            var doc = op.OperacionesDocumentales.FirstOrDefault(d => d.IdUnidadTecnica == idUnidadTecnica)
                ?? op.OperacionesDocumentales.FirstOrDefault(d => d.IdUnidadTecnica == null);
            // Respetar el mismo bloqueo financiero para respaldos adicionales.
            string claveBase = clave == "capturaaga" ? "capturaAga" : clave;
            if (new[] { "factura", "packing", "guia", "instructivo", "booking",
                        "capturaAga", "extra", "libreven", "fullset", "dhl" }.Contains(claveBase) &&
                (doc?.CertsBloqueados ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Contains("base-" + claveBase, StringComparer.OrdinalIgnoreCase))
                return BadRequest(new { error = "Documento base remitido a Finanzas. Solicita desbloqueo antes de agregar otro respaldo." });
            // El botón de añadir respaldo no debe reabrir una versión enviada a Finanzas.
            var locksDoc = (doc?.CertsBloqueados ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (op.LockFinanzas ||
                (conReemisiones && (DocumentalHelpers.SlotBloqueado(doc, clave, slotDocumento) ||
                    locksDoc.Contains(clave) || locksDoc.Contains($"{clave}{slotDocumento}"))) ||
                (new[] { "coa", "dt", "cod", "cla", "nep" }.Contains(clave) && locksDoc.Contains(clave)))
                return BadRequest(new { error = "Este documento ya está confirmado en Finanzas y no admite nuevos respaldos sin desbloqueo." });
            if (clave == "ori" && doc?.OrigenAutovisativo == true)
                return BadRequest(new { error = "El origen está declarado autovisativo. No corresponde adjuntar certificado físico." });
            if (clave == "fit" && doc?.AplicaSag != true)
                return BadRequest(new { error = "El certificado fitosanitario requiere modalidad SAG." });
            if ((clave == "san" || clave == "cap" || new[] { "coa", "dt", "cod", "cla", "nep" }.Contains(clave)) && doc?.AplicaSernapesca != true)
                return BadRequest(new { error = "Este documento requiere modalidad Sernapesca." });
            if (conReemisiones && slotDocumento > 1)
            {
                string? numeroSlot = (clave, slotDocumento) switch
                {
                    ("ori",2) => doc?.RemisionOrigen2, ("ori",3) => doc?.NumOri3, ("ori",4) => doc?.NumOri4,
                    ("fit",2) => doc?.NumFit2, ("fit",3) => doc?.NumFit3, ("fit",4) => doc?.NumFit4,
                    ("san",2) => doc?.NumSan2, ("san",3) => doc?.NumSan3, ("san",4) => doc?.NumSan4,
                    ("cap",2) => doc?.NumCap2, ("cap",3) => doc?.NumCap3, ("cap",4) => doc?.NumCap4,
                    _ => null
                };
                bool guardada = !string.IsNullOrWhiteSpace(numeroSlot) || AtilsonCargoSpa.Helpers.DocumentalHelpers.SlotBloqueado(doc, clave, slotDocumento);
                if (!guardada)
                    return BadRequest(new { error = "Primero guarda la reemisión correspondiente; después podrás adjuntarle otros respaldos." });
            }

            string nombreOriginal = Path.GetFileName(archivo.FileName.Replace('\\', '/')).Trim();
            if (nombreOriginal.Length == 0) nombreOriginal = "Respaldo";
            if (nombreOriginal.Length > 240) nombreOriginal = nombreOriginal[..240];
            string extension = Path.GetExtension(nombreOriginal).ToLowerInvariant();
            var errorAdicional = await ArchivosDocumentales.ValidarAsync(archivo, 12, "El respaldo");
            if (errorAdicional != null) return BadRequest(new { error = errorAdicional });

            byte[] bytes;
            using (var memoria = new MemoryStream())
            {
                await archivo.CopyToAsync(memoria);
                bytes = memoria.ToArray();
            }

            string carpeta = Path.Combine(_env.WebRootPath, "uploads", "documentos");
            Directory.CreateDirectory(carpeta);
            string nombreInterno = "adicional-" + Guid.NewGuid().ToString("N") + extension;
            string rutaFisica = Path.Combine(carpeta, nombreInterno);
            try
            {
                await System.IO.File.WriteAllBytesAsync(rutaFisica, bytes);
                _context.DocumentosAdicionalesOperacion.Add(new DocumentoAdicionalOperacion
                {
                    IdOperacion = op.Id,
                    IdUnidadTecnica = idUnidadTecnica,
                    ClaveDocumento = clave,
                    SlotDocumento = slotDocumento,
                    Numero = num,
                    RutaArchivo = "/uploads/documentos/" + nombreInterno,
                    NombreOriginal = nombreOriginal,
                    FechaRegistro = DateTime.Now,
                    UsuarioRegistro = User.Identity?.Name ?? "Operaciones"
                });
                op.FechaModificacion = DateTime.Now;
                op.UsuarioModificador = User.Identity?.Name ?? "Operaciones";
                RegistrarHito(op, "DOCUMENTAL", $"Respaldo adicional [{clave.ToUpperInvariant()}] {(slotDocumento == 1 ? "Principal" : "Reemisión " + (slotDocumento - 1))} {(num.Length > 0 ? "N° " + num : "sin número nuevo")} guardado, sin crear reemisión ni cobro.");
                await _context.SaveChangesAsync();
                return new JsonResult(new { success = true, message = "Documento adicional guardado." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "No se pudo guardar el documento adicional en operación {IdOperacion}", idOperacion);
                try { System.IO.File.Delete(rutaFisica); }
                catch (Exception limpieza) { _logger.LogWarning(limpieza, "No se pudo limpiar respaldo provisional."); }
                return StatusCode(500, new { error = "No se pudo guardar el documento. Intenta nuevamente." });
            }
        }

        /// <summary>
        /// Marca el certificado de origen como no aplicable (declaración autovisada).
        /// No sustituye los slots de reemisión ni los documentos adicionales.
        /// </summary>
        public async Task<IActionResult> OnPostMarcarOrigenAutovisativoAsync(int idOperacion, int? idUnidadTecnica, bool noAplica)
        {

            try
            {
            var op = await _context.Operaciones
                .Include(o => o.OperacionesDocumentales)
                .Include(o => o.Unidadestecnicas)
                .FirstOrDefaultAsync(o => o.Id == idOperacion && !o.IsDeleted);
            if (op == null) return NotFound();
            if (idUnidadTecnica.HasValue && !op.Unidadestecnicas.Any(u => u.Id == idUnidadTecnica.Value))
                return BadRequest(new { success = false, message = "El contenedor indicado no pertenece a la operación." });
            var doc = op.OperacionesDocumentales.FirstOrDefault(d => d.IdUnidadTecnica == idUnidadTecnica);
            if (doc == null)
            {
                doc = new OperacionesDocumentale
                {
                    IdUnidadTecnica = idUnidadTecnica,
                    FechaCreacion = DateTime.Now,
                    UsuarioCreador = User.Identity?.Name ?? "Operaciones",
                    Activo = true
                };
                op.OperacionesDocumentales.Add(doc);
            }
            if (noAplica)
            {
                // Un origen ya emitido, enviado a Finanzas o con evidencia no se anula silenciosamente.
                bool tieneCertificado = new[] { doc.RemisionOrigen1, doc.RemisionOrigen2, doc.NumOri3, doc.NumOri4,
                    doc.EvidenciaOrigen1, doc.EvidenciaOrigen2, doc.EvidenciaOrigen3, doc.EvidenciaOrigen4 }
                    .Any(v => !string.IsNullOrWhiteSpace(v));
                bool bloqueado = (doc.CertsBloqueados ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Any(x => x == "ori" || x.StartsWith("ori", StringComparison.Ordinal));
                bool tieneAdicional = await _context.DocumentosAdicionalesOperacion.AsNoTracking()
                    .AnyAsync(x => x.IdOperacion == idOperacion && x.IdUnidadTecnica == idUnidadTecnica && x.ClaveDocumento == "ori");
                if (tieneCertificado || bloqueado || tieneAdicional)
                    return new JsonResult(new { success = false, message = "Ya hay un certificado de origen, su respaldo o registros en Finanzas. No se puede marcar No aplica sin revisar esa documentación." });
            }

            doc.OrigenAutovisativo = noAplica;
            bool esServicioDocumental = new[] { 1, 3, 4, 7, 8, 10, 11, 14 }.Contains(op.IdTipoServicio ?? 0);
            doc.CertificadoOrigen = !noAplica && (esServicioDocumental || doc.AplicaSag || doc.AplicaSernapesca);
            doc.FechaModificacion = DateTime.Now;
            doc.UsuarioModificador = User.Identity?.Name ?? "Operaciones";
            op.FechaModificacion = DateTime.Now;
            op.UsuarioModificador = User.Identity?.Name ?? "Operaciones";
            RegistrarHito(op, "DOCUMENTAL", noAplica
                ? "Origen: NO APLICA — AUTOVISATIVO. Sin certificado físico requerido."
                : "Origen: se vuelve a requerir certificado físico.");
            await _context.SaveChangesAsync();
            try
            {
                await _finanzasSync.SincronizarAsync(idOperacion, User.Identity?.Name ?? "Operaciones");
            }
            catch (Exception syncEx)
            {
                // El estado documental ya quedó confirmado en SQL.
                // No devolver un error falso: informar que Finanzas requiere resincronización.
                _logger.LogError(syncEx, "Origen autovisativo: sincronización financiera pendiente en operación {IdOperacion}", idOperacion);
                return new JsonResult(new { success = true, noAplica, advertencia = "Estado documental guardado. Revisa la sincronización con Finanzas." });
            }
            return new JsonResult(new { success = true, noAplica });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Origen autovisativo: fallo al guardar en operación {IdOperacion}", idOperacion);
                return StatusCode(500, new { success = false, message = "No se pudo guardar. Revisa que la migración SQL esté aplicada y que la conexión a Finanzas esté disponible.", errorType = ex.GetType().Name });
            }
        }

        /// <summary>
        /// Resolución oficial de SAG/Sernapesca para FIT y Captura.
        /// Es independiente de la revisión del cliente y jamás se limita al DOM.
        /// </summary>
        public async Task<IActionResult> OnPostRegistrarResolucionDocumentalAsync(
            int idOperacion, int? idUnidadTecnica, string? tipo, string? estado, string? observaciones)
        {
            if (User.Identity?.IsAuthenticated != true) return Unauthorized();
            string clave = (tipo ?? "").Trim().ToLowerInvariant();
            string decision = (estado ?? "").Trim().ToLowerInvariant();
            string obs = (observaciones ?? "").Trim();
            if (clave is not ("fit" or "cap") || decision is not ("aprobado" or "rechazado"))
                return BadRequest(new { success = false, message = "Tipo de certificado o resolución inválidos." });
            if (decision == "rechazado" && obs.Length < 4)
                return BadRequest(new { success = false, message = "Escribe el motivo del rechazo (mínimo 4 caracteres)." });
            if (obs.Length > 2000)
                return BadRequest(new { success = false, message = "Las observaciones no pueden superar 2.000 caracteres." });

            var op = await _context.Operaciones.Include(x => x.OperacionesDocumentales)
                .FirstOrDefaultAsync(x => x.Id == idOperacion && !x.IsDeleted);
            if (op == null) return NotFound(new { success = false, message = "Operación no encontrada." });
            var doc = op.OperacionesDocumentales.FirstOrDefault(x => x.IdUnidadTecnica == idUnidadTecnica);
            if (doc == null)
                return BadRequest(new { success = false, message = "No existe ficha documental para este contenedor." });
            if (clave == "fit" && !doc.AplicaSag || clave == "cap" && !doc.AplicaSernapesca)
                return BadRequest(new { success = false, message = "Este certificado no está habilitado en la operación." });

            bool aprobado = decision == "aprobado";
            DateTime ahora = DateTime.Now;
            string estadoOficial = aprobado ? "APROBADO" : "RECHAZADO";
            string entidad = clave == "fit" ? "SAG" : "SERNAPESCA";
            string autor = User.Identity?.Name ?? "Operaciones";
            string color = aprobado ? "#16815c" : "#c64b55";
            string fondo = aprobado ? "#f0fdf4" : "#fef2f2";
            string detalle = aprobado ? "Resolución aprobada." : System.Net.WebUtility.HtmlEncode(obs);
            string entrada = $"<div style='border-left:3px solid {color};padding:8px;margin:6px 0;background:{fondo}'>" +
                $"RESOLUCIÓN {entidad} ({estadoOficial}) · {ahora:dd-MM-yyyy HH:mm}<br>" +
                $"Registrado por {System.Net.WebUtility.HtmlEncode(autor)}: {detalle}</div>";

            if (clave == "fit")
            {
                doc.FechaVBFito = aprobado ? ahora : null;
                doc.UsuarioVBFito = aprobado ? autor : null;
                doc.LogFitosanitario = entrada + (doc.LogFitosanitario ?? "");
            }
            else
            {
                // No modificar EstadoRevisionCaptura/FechaVBCaptura: esos campos
                // representan exclusivamente el V°B° del CLIENTE.
                doc.LogCaptura = entrada + (doc.LogCaptura ?? "");
            }
            doc.FechaModificacion = ahora;
            doc.UsuarioModificador = autor;
            op.FechaModificacion = ahora;
            op.UsuarioModificador = autor;
            RegistrarHito(op, "DOCUMENTAL", $"Resolución {entidad} para {clave.ToUpperInvariant()}: {estadoOficial}" +
                (aprobado ? "." : $" · {obs.Replace('|', '/').Replace('\n', ' ').Replace('\r', ' ')}"));
            await _context.SaveChangesAsync();
            return new JsonResult(new {
                success = true, estado = estadoOficial,
                registroId = $"{idOperacion}-{idUnidadTecnica?.ToString() ?? "principal"}-{clave}-{ahora.Ticks}",
                message = aprobado ? "Aprobación registrada." : "Rechazo y observaciones registrados."
            });
        }

        /// <summary>
        /// Registrar el V°B° dado por WhatsApp/teléfono/otro medio. Persiste estado
        /// y observaciones; no simula aprobación únicamente en el navegador.
        /// </summary>
        public async Task<IActionResult> OnPostRegistrarRevisionManualAsync(
            int idOperacion, int? idUnidadTecnica, string? tipo, string? estado, string? observaciones)
        {
            if (tipo is not ("san" or "cap" or "ori") || estado is not ("aprobado" or "rechazado"))
                return BadRequest(new { success = false, message = "Acción de revisión no reconocida." });
            string obs = (observaciones ?? "").Trim();
            if (estado == "rechazado" && obs.Length < 4)
                return BadRequest(new { success = false, message = "Indica por qué se rechazó el certificado." });
            if (obs.Length > 2000)
                return BadRequest(new { success = false, message = "Máximo 2.000 caracteres de observaciones." });

            var op = await _context.Operaciones.Include(x => x.OperacionesDocumentales)
                .FirstOrDefaultAsync(x => x.Id == idOperacion && !x.IsDeleted);
            if (op == null) return NotFound();
            var doc = op.OperacionesDocumentales.FirstOrDefault(x => x.IdUnidadTecnica == idUnidadTecnica);
            if (tipo == "ori" ? (doc == null || doc.OrigenAutovisativo) : (doc == null || !doc.AplicaSernapesca))
                return BadRequest(new { success = false, message = tipo == "ori"
                    ? "No hay un certificado de origen que revisar en esta ficha." : "Esta operación no tiene ficha Sernapesca." });
            bool aprobado = estado == "aprobado";
            var ahora = DateTime.Now;
            string status = aprobado ? "APROBADO" : "RECHAZADO";
            string entrada = $"<div style='border-left:3px solid {(aprobado ? "#16a34a" : "#dc2626")};padding:8px;margin:6px 0;background:{(aprobado ? "#f0fdf4" : "#fef2f2")}'>RESPUESTA CLIENTE {(aprobado ? "(APROBADO)" : "(RECHAZO)")} · {ahora:dd-MM-yyyy HH:mm}<br>Registrado manualmente por Operaciones: {(aprobado ? "Visto bueno" : System.Net.WebUtility.HtmlEncode(obs))}</div>";
            if (tipo == "san")
            {
                doc.EstadoRevisionSanitario = status;
                doc.FechaVBSanitario = aprobado ? ahora : null;
                doc.LogSanitario = entrada + (doc.LogSanitario ?? "");
            }
            else if (tipo == "ori")
            {
                doc.LogOrigen = entrada + (doc.LogOrigen ?? "");
                var pendientes = await _context.RevisionesCertificadosCliente
                    .Where(r => r.IdOperacion == idOperacion && r.IdUnidadTecnica == idUnidadTecnica &&
                        r.Tipo == "ori" && r.Estado == "PENDIENTE").ToListAsync();
                foreach (var pendiente in pendientes) pendiente.Estado = "REEMPLAZADA";
            }
            else
            {
                doc.EstadoRevisionCaptura = status;
                doc.FechaVBCaptura = aprobado ? ahora : null;
                doc.LogCaptura = entrada + (doc.LogCaptura ?? "");
            }
            doc.FechaModificacion = ahora;
            doc.UsuarioModificador = User.Identity?.Name ?? "Operaciones";
            op.FechaModificacion = ahora;
            op.UsuarioModificador = User.Identity?.Name ?? "Operaciones";
            RegistrarHito(op, "DOCUMENTAL", $"Certificado {tipo.ToUpperInvariant()}: {status} (registro manual de cliente).");
            await _context.SaveChangesAsync();
            return new JsonResult(new { success = true, estado = status });
        }

        /// <summary>
        /// 30-nov: envía el certificado de origen (último respaldo) a la entidad certificadora y lo
        /// deja en la trazabilidad, igual que el envío del sanitario a Aga-Sern.
        /// </summary>
        public async Task<IActionResult> OnPostEnviarOrigenEntidadAsync(
            int idOperacion, int? idUnidadTecnica, string? correoDestino, string? asunto, string? mensaje)
        {
            if (User.Identity?.IsAuthenticated != true) return Unauthorized();
            var destinos = (correoDestino ?? "").Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            if (destinos.Count == 0) return BadRequest(new { success = false, message = "Ingresa el correo de la entidad certificadora." });
            foreach (var dest in destinos)
                if (!System.Net.Mail.MailAddress.TryCreate(dest, out _))
                    return BadRequest(new { success = false, message = $"El correo «{dest}» no es válido." });

            var op = await _context.Operaciones.Include(x => x.OperacionesDocumentales)
                .FirstOrDefaultAsync(x => x.Id == idOperacion && !x.IsDeleted);
            if (op == null) return NotFound(new { success = false, message = "Operación no encontrada." });
            var doc = op.OperacionesDocumentales.FirstOrDefault(x => x.IdUnidadTecnica == idUnidadTecnica);
            if (doc == null || doc.OrigenAutovisativo)
                return BadRequest(new { success = false, message = "No hay un certificado de origen que enviar en esta ficha." });
            var (ruta, _) = RevisionCertificadoCorreoService.UltimoRespaldo(doc, "ori");
            if (string.IsNullOrWhiteSpace(ruta))
                return BadRequest(new { success = false, message = "Guarda primero el respaldo del certificado de origen." });

            string raiz = Path.GetFullPath(Path.Combine(_env.WebRootPath, "uploads"));
            if (!ruta.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase))
                return BadRequest(new { success = false, message = "La ruta del certificado no es válida." });
            string fisica = Path.GetFullPath(Path.Combine(raiz, ruta.Substring("/uploads/".Length).Replace('/', Path.DirectorySeparatorChar)));
            if (!fisica.StartsWith(raiz + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !System.IO.File.Exists(fisica))
                return BadRequest(new { success = false, message = "No se encontró el archivo del certificado en el servidor." });
            byte[] contenido = await System.IO.File.ReadAllBytesAsync(fisica);
            long limite = _emailService.LimiteAdjuntosBytes;
            if (contenido.Length > limite)
                return BadRequest(new { success = false, message = $"El archivo pesa {contenido.Length / 1048576.0:0.0} MB y el máximo por correo es {limite / 1048576.0:0.0} MB." });
            string ext = Path.GetExtension(fisica).ToLowerInvariant();
            string mime = ArchivosDocumentales.Mime(fisica);
            var adjuntos = new List<(string NombreArchivo, byte[] Contenido, string TipoMime)>
                { ($"Certificado_Origen_{System.Text.RegularExpressions.Regex.Replace(op.NumeroBooking ?? "BK", @"[^A-Za-z0-9_-]", "_")}{ext}", contenido, mime) };
            string cuerpo = string.IsNullOrWhiteSpace(mensaje)
                ? $"Estimados:\n\nAdjuntamos el certificado de origen del Booking {op.NumeroBooking} para su gestión.\n\nSaludos cordiales,\nOperaciones Atilson Cargo"
                : mensaje.Trim();
            try
            {
                await _emailService.EnviarCorreoAsync(string.Join(";", destinos),
                    string.IsNullOrWhiteSpace(asunto) ? $"CERTIFICADO DE ORIGEN // BK: {op.NumeroBooking?.ToUpperInvariant()}" : asunto.Trim(),
                    AtilsonCargoSpa.Services.CorreoComun.Envolver("fullsetCliente", System.Net.WebUtility.HtmlEncode(cuerpo)), null, adjuntos);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "No se pudo enviar el certificado de origen a la entidad ({Operacion})", idOperacion);
                return StatusCode(500, new { success = false, message = "No se pudo enviar el correo. Revisa la dirección y la configuración de correo." });
            }

            string destinoTexto = string.Join("; ", destinos);
            doc.LogOrigen = AtilsonCargoSpa.Helpers.OrigenTrazabilidad.Entrada(AtilsonCargoSpa.Helpers.OrigenTrazabilidad.MarcaEntidad,
                $"Certificado de origen enviado a {destinoTexto}.", "#0ea5e9", "#f0f9ff") + (doc.LogOrigen ?? "");
            doc.FechaModificacion = DateTime.Now;
            op.FechaModificacion = DateTime.Now;
            op.UsuarioModificador = User.Identity?.Name ?? "Operaciones";
            RegistrarHito(op, "DOCUMENTAL", $"Certificado de origen enviado a la entidad certificadora ({destinoTexto}).");
            await _context.SaveChangesAsync();
            return new JsonResult(new { success = true, message = "Certificado enviado a la entidad." });
        }

        public async Task<IActionResult> OnPostSolicitarDesbloqueoAsync(int idOperacion, int? idUnidadTecnica, string certKey, string comentario)
        {
            if (string.IsNullOrWhiteSpace(comentario)) return new JsonResult(new { success = false, message = "El comentario es obligatorio." });

            bool yaExiste = await _context.SolicitudesDesbloqueos.AnyAsync(s => s.IdOperacion == idOperacion && s.IdUnidadTecnica == idUnidadTecnica && s.CertKey == certKey && s.Estado == "PENDIENTE");
            if (yaExiste) return new JsonResult(new { success = false, message = "Ya existe una solicitud pendiente para este concepto." });

            var op = await _context.Operaciones.FindAsync(idOperacion);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });

            _context.SolicitudesDesbloqueos.Add(new SolicitudDesbloqueo
            {
                IdOperacion = idOperacion,
                IdUnidadTecnica = idUnidadTecnica,
                CertKey = certKey,
                Comentario = comentario.Trim(),
                UsuarioSolicitante = User.Identity?.Name ?? "Operaciones",
                FechaSolicitud = DateTime.Now,
                Estado = "PENDIENTE"
            });
            RegistrarHito(op, "DOCUMENTAL", $"Solicitud de desbloqueo enviada a Finanzas para [{certKey.ToUpper()}]: {comentario.Trim()}");
            await _context.SaveChangesAsync();
            return new JsonResult(new { success = true });
        }

        // Terminal del ISPS para servicios solo documentales (nov-2026): se guarda en la operación
        // y en el registro terrestre principal (de ahí lo lee FinanzasSyncService) y se recalcula.
        public async Task<IActionResult> OnPostGuardarTerminalIspsAsync(int idOperacion, string? terminal)
        {
            string? term = string.IsNullOrWhiteSpace(terminal) ? null : terminal.Trim().ToUpper();
            if (term != null && term is not ("TPS" or "STI" or "DPW"))
                return new JsonResult(new { success = false, message = "Terminal no reconocido." });
            var op = await _context.Operaciones.Include(o => o.OperacionesTerrestres).FirstOrDefaultAsync(o => o.Id == idOperacion);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });

            string anterior = op.TerminalPortuario ?? "-";
            op.TerminalPortuario = term;
            var terrPrincipal = op.OperacionesTerrestres.FirstOrDefault(t => t.IdUnidadTecnica == null);
            if (terrPrincipal != null) terrPrincipal.TerminalTerrestreStr = term;
            else if (term != null)
                op.OperacionesTerrestres.Add(new OperacionesTerrestre
                {
                    TerminalTerrestreStr = term,
                    FechaCreacion = DateTime.Now,
                    UsuarioCreador = User.Identity?.Name,
                    Activo = true,
                    SorteoEscaner = false
                });
            op.FechaModificacion = DateTime.Now;
            RegistrarHito(op, "DOCUMENTAL", $"Terminal portuario (ISPS): {anterior} → {term ?? "sin ISPS"}");
            await _context.SaveChangesAsync();
            await _finanzasSync.SincronizarAsync(idOperacion, User.Identity?.Name ?? "Sistema");
            return new JsonResult(new { success = true });
        }

        public async Task<IActionResult> OnPostActualizarModalidadCertAsync(int idOperacion, string certKey, string modalidad)
        {
            if (modalidad != "GRUPAL" && modalidad != "INDIVIDUAL") return new JsonResult(new { success = false, message = "Modalidad inválida." });
            var op = await _context.Operaciones.Include(o => o.OperacionesDocumentales).FirstOrDefaultAsync(o => o.Id == idOperacion);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });

            // Cobro al cliente de Honorarios y DUS: no depende de certificados guardados.
            if (certKey == "aga")
            {
                string anterior = op.ModalidadCobroAgencia ?? "INDIVIDUAL";
                op.ModalidadCobroAgencia = modalidad;
                op.FechaModificacion = DateTime.Now;
                RegistrarHito(op, "DOCUMENTAL", $"Cobro al cliente de Honorarios y DUS: {(modalidad == "GRUPAL" ? "por booking (un solo cobro)" : "por contenedor")} (antes: {(anterior == "GRUPAL" ? "por booking" : "por contenedor")})");
                await _context.SaveChangesAsync();
                await _finanzasSync.SincronizarAsync(idOperacion, User.Identity?.Name ?? "Sistema");
                return new JsonResult(new { success = true });
            }

            string? actual = certKey switch { "ori" => op.ModalidadCertOrigen, "fit" => op.ModalidadCertFito, "san" => op.ModalidadCertSanitario, "cap" => op.ModalidadCertCaptura, _ => null };
            if (ModalidadCertBloqueada(op, certKey) && actual != modalidad)
                return new JsonResult(new { success = false, message = "No se puede cambiar: ya hay datos guardados para este certificado." });

            switch (certKey)
            {
                case "ori": op.ModalidadCertOrigen = modalidad; break;
                case "fit": op.ModalidadCertFito = modalidad; break;
                case "san": op.ModalidadCertSanitario = modalidad; break;
                case "cap": op.ModalidadCertCaptura = modalidad; break;
                default: return new JsonResult(new { success = false, message = "Certificado no reconocido." });
            }
            op.FechaModificacion = DateTime.Now;
            RegistrarHito(op, "DOCUMENTAL", $"Certificado {certKey.ToUpper()}: cobro al cliente {(modalidad == "GRUPAL" ? "por booking" : "por contenedor")}.");
            await _context.SaveChangesAsync();
            // Las tarifas deben cambiar en Finanzas inmediatamente, sin que el
            // usuario tenga que guardar por segunda vez los documentos.
            await _finanzasSync.SincronizarAsync(idOperacion, User.Identity?.Name ?? "Sistema");
            return new JsonResult(new { success = true });
        }
    }
}