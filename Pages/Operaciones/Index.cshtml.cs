using AtilsonCargoSpa.Models;
using AtilsonCargoSpa.Services;
using AtilsonCargoSpa.Helpers;
using DocumentFormat.OpenXml.InkML;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace AtilsonCargoSpa.Pages.Operaciones
{
    // NOTA (auditoría oct-2026): este archivo comparte ~20 handlers "OnPost*" de nombre
    // idéntico con Pages/Operaciones/Detalle.cshtml.cs (OnPostQuickEditCourierAsync,
    // OnPostGuardarAlmacenamientoAsync, OnPostRegistrarRoleoCancelacionAsync, etc.) — el
    // mismo riesgo que ya causó una vez el bug de RequiereSag/RequiereSernapesca (un fix
    // se aplica en un archivo y se olvida en el otro).
    //
    // Se comparó línea por línea el cuerpo de los 20 handlers contra su copia en
    // Detalle.cshtml.cs. Ninguno es un duplicado byte a byte: todos difieren al menos en
    // el destino del redirect tras el POST (aquí "RedirectToPage()" porque esta página se
    // queda en el listado/modal; en Detalle.cshtml.cs "RedirectToPage(new { id =
    // IdOperacion })" porque esa página ES la operación), en el "nameof(...)" de los logs
    // de error, y en varios casos en el estilo (aquí con "if (op != null) { ... }"
    // anidado, en Detalle.cshtml.cs con "if (op == null) return NotFound();" temprano) —
    // pero la lógica de negocio dentro de cada par es la misma. No se encontró ningún caso
    // del patrón "fix aplicado en un archivo, olvidado en el otro" al revisar esta vez.
    //
    // No se hizo la unificación real (una clase base o un servicio inyectado del que ambas
    // páginas deleguen, parametrizando el redirect/respuesta) en esta auditoría: son ~20
    // handlers que suben archivos, asignan responsabilidad financiera, registran
    // roleos/cancelaciones y gestionan certificados — mutan datos reales de producción. Sin
    // poder compilar ni ejecutar este proyecto en este entorno, migrarlos a ciegas arriesga
    // romper alguno de forma silenciosa (compila pero guarda/valida distinto). Queda como
    // recomendación para una sesión dedicada, con compilador disponible, migrando handler
    // por handler y verificando cada uno antes de pasar al siguiente.
    public class IndexModel : PageModel, AtilsonCargoSpa.Models.IOperacionesConsultaPageModel
    {
        private readonly AtilsonContext _context;
        private readonly IWebHostEnvironment _env;
        private readonly EmailService _emailService;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly FinanzasSyncService _finanzasSync;
        private readonly ILogger<IndexModel> _logger;
        private readonly IConfiguration _configuration;

        public IndexModel(AtilsonContext context, IWebHostEnvironment env, EmailService emailService, IServiceScopeFactory scopeFactory, FinanzasSyncService finanzasSync, ILogger<IndexModel> logger, IConfiguration configuration)
        {
            _context = context;
            _env = env;
            _emailService = emailService;
            _scopeFactory = scopeFactory;
            _finanzasSync = finanzasSync;
            _logger = logger;
            _configuration = configuration;
        }

        public IList<Operacione> Operaciones { get; set; } = default!;
        public IList<Cotizacion> NuevasCotizaciones { get; set; } = new List<Cotizacion>();

        public class NotificacionPortalDto
        {
            public string Tipo { get; set; } = ""; // COTIZACION o ROLEO
            // true = cotización real (se responde en Operaciones/Cotizaciones);
            // false = solicitud de reserva (se aprueba hacia Create).
            public bool CotEsCotizacionReal { get; set; }
            public DateTime Fecha { get; set; }
            public string Titulo { get; set; } = "";
            public string Subtitulo { get; set; } = "";
            public string Detalle { get; set; } = "";
            public int? IdReferencia { get; set; }
            public int? IdOperacion { get; set; }
            public string? CotCliente { get; set; }
            public string? CotCorreoCliente { get; set; }
            public string? CotTipoServicio { get; set; }
            public string? CotTipoCarga { get; set; }
            public string? CotOrigen { get; set; }
            public string? CotDestino { get; set; }
            public string? CotMercancia { get; set; }
            public string? CotComentarios { get; set; }
            public string? CotPlantaCarga { get; set; }
            public string? CotDepositoRetiro { get; set; }
            public string? CotZonaCarga { get; set; }
            public DateTime? CotFechaCarga { get; set; }
            public int? CotCantidadContenedores { get; set; }
            public DateTime? CotFechaTentativaEmbarque { get; set; }
            public bool? CotRequiereSeguro { get; set; }
            public string? CotTipoCertificado { get; set; }
            public string? CotPaisDestinoFinal { get; set; }
            public bool? CotRequiereSag { get; set; }
            public bool? CotRequiereSernapesca { get; set; }
            // oct-2026: datos de contenedor/reefer que ahora exige SolicitarReserva
            // (ver Sql/2026-10_cotizacion_contenedor_reefer.sql) — se muestran en el
            // modal de revisión para que el ejecutivo los vea antes de aprobar.
            public string? CotTipoContenedor { get; set; }
            public string? CotCondicionReefer { get; set; }
            public decimal? CotTemperatura { get; set; }
            public int? CotHumedad { get; set; }
            public string? CotVentilacion { get; set; }
            public string? CotPol { get; set; }
            public string? CotPod { get; set; }
            public string? CotPuertoTerrestre { get; set; }
            public string? CotZonaEntrega { get; set; }
            public string? CotNaviera { get; set; }
            public string? CotNave { get; set; }
            public string? CotBooking { get; set; }
            public string? CotInstructivo { get; set; }
            public DateTime? CotCorteDocumental { get; set; }
            public DateTime? CotEtaItinerario { get; set; }
            public bool CotDesdeItinerario { get; set; }
            public int? CotIdCotizacionOrigen { get; set; }
        }

        public List<NotificacionPortalDto> NotificacionesPendientes { get; set; } = new();

        // Fuente unificada y liviana para el aviso global. Lectura autorizada cada 30 s;
        // sólo devuelve avisos pendientes, no contenido financiero ni datos sensibles.
        public async Task<IActionResult> OnGetAvisosPendientesAsync()
        {
            if (User.Identity?.IsAuthenticated != true || User.IsInRole("Cliente"))
                return Forbid();

            var usuario = User.Identity?.Name ?? "";
            var descartadas = await _context.NotificacionesDescartadas.AsNoTracking()
                .Where(x => x.Usuario == usuario).Select(x => new { x.Tipo, x.IdReferencia })
                .ToListAsync();
            var ignoradas = descartadas.Select(x => x.Tipo + ":" + x.IdReferencia).ToHashSet();
            var avisos = new List<(string Tipo, int Id, string Titulo, DateTime Fecha, string Url)>();

            var cotizaciones = await _context.Cotizaciones.AsNoTracking()
                .Where(x => x.Estado == "NUEVA SOLICITUD" && x.Activo == true)
                .OrderByDescending(x => x.FechaSolicitud).Take(100)
                .Select(x => new { x.Id, x.TipoSolicitud, x.FechaSolicitud }).ToListAsync();
            foreach (var c in cotizaciones)
                if (!ignoradas.Contains("COTIZACION:" + c.Id))
                    avisos.Add(("c", c.Id, c.TipoSolicitud == Cotizacion.TipoCotizacion
                        ? "Nueva solicitud de cotización" : "Nueva solicitud de reserva",
                        c.FechaSolicitud ?? DateTime.Now,
                        c.TipoSolicitud == Cotizacion.TipoCotizacion && PermisosEquipo.PuedeCotizaciones(User)
                            ? "/Operaciones/Cotizaciones" : "/Operaciones/Index"));

            var roleos = await _context.RoleosCancelaciones.AsNoTracking()
                .Where(x => x.SolicitadoPorCliente && !x.Atendido &&
                    x.IdOperacionNavigation != null &&
                    !x.IdOperacionNavigation.IsDeleted && !x.IdOperacionNavigation.EsHistorica)
                .OrderByDescending(x => x.FechaCreacion).Take(100)
                .Select(x => new { x.Id, x.Tipo, x.FechaCreacion }).ToListAsync();
            foreach (var ro in roleos)
                if (!ignoradas.Contains("ROLEO:" + ro.Id))
                    avisos.Add(("r", ro.Id,
                        ro.Tipo switch
                        {
                            "ROLEO" => "Solicitud de roleo",
                            "NO_SHOW" => "Solicitud de No Show",
                            _ => "Solicitud de cancelación"
                        },
                        ro.FechaCreacion, "/Operaciones/Index"));

            bool admin = PermisosEquipo.EsAdmin(User);
            if (admin || PermisosEquipo.EsJefatura(User) || User.IsInRole("Ventas"))
            {
                var registros = await _context.SolicitudesRegistroCliente.AsNoTracking()
                    .Where(x => x.Estado == SolicitudRegistroCliente.EstadoPendiente)
                    .OrderByDescending(x => x.FechaSolicitud).Take(100)
                    .Select(x => new { x.Id, x.RazonSocial, x.FechaSolicitud }).ToListAsync();
                foreach (var reg in registros)
                    if (!ignoradas.Contains("REGISTRO_CLIENTE:" + reg.Id))
                        avisos.Add(("e", reg.Id, "Registro de empresa: " + reg.RazonSocial,
                            reg.FechaSolicitud, "/App/Clientes/Solicitudes"));
            }
            if (admin)
            {
                var registros = await _context.SolicitudesRegistroEquipo.AsNoTracking()
                    .Where(x => x.Estado == SolicitudRegistroEquipo.EstadoPendiente)
                    .OrderByDescending(x => x.FechaSolicitud).Take(100)
                    .Select(x => new { x.Id, x.NombreCompleto, x.FechaSolicitud }).ToListAsync();
                foreach (var reg in registros)
                    if (!ignoradas.Contains("REGISTRO_EQUIPO:" + reg.Id))
                        avisos.Add(("q", reg.Id, "Registro de equipo: " + reg.NombreCompleto,
                            reg.FechaSolicitud, "/App/Equipo/Index?vista=solicitudes"));
            }

            Response.Headers["Cache-Control"] = "no-store";
            return new JsonResult(avisos.OrderByDescending(x => x.Fecha).Take(100)
                .Select(x => new { tipo = x.Tipo, id = x.Id, titulo = x.Titulo,
                                   fecha = x.Fecha.ToString("dd-MM HH:mm"), url = x.Url }));
        }

        // Sólo archiva el aviso visual de este usuario; no cambia el estado de la solicitud.
        // 20-nov: alertas informativas (camión en planta, citación próxima, logística en proceso):
        // no pintan la fila en rojo y cada usuario puede cerrarlas con la «x» por operación.
        // Las críticas (citación vencida, salida límite a puerto, etc.) no se pueden cerrar.
        public const string TipoAlertaInfo = "ALERTA_INFO";
        public HashSet<int> AlertasInfoDescartadas { get; set; } = new();

        public async Task<IActionResult> OnPostDescartarAlertaInfoAsync(int idOperacion)
        {
            if (User.Identity?.IsAuthenticated != true || User.IsInRole("Cliente")) return Forbid();
            var usuario = User.Identity?.Name;
            if (string.IsNullOrWhiteSpace(usuario) || idOperacion <= 0) return BadRequest();
            if (!await _context.Operaciones.AnyAsync(o => o.Id == idOperacion)) return NotFound();
            if (!await _context.NotificacionesDescartadas.AnyAsync(x => x.Usuario == usuario && x.Tipo == TipoAlertaInfo && x.IdReferencia == idOperacion))
            {
                _context.NotificacionesDescartadas.Add(new NotificacionDescartada { Usuario = usuario, Tipo = TipoAlertaInfo, IdReferencia = idOperacion });
                await _context.SaveChangesAsync();
            }
            return new JsonResult(new { success = true });
        }

        /// <summary>¿El HTML de alertas trae solo avisos informativos?</summary>
        public static bool SoloInformativas(string? html)
        {
            if (string.IsNullOrEmpty(html)) return false;
            int total = System.Text.RegularExpressions.Regex.Matches(html, "<div class='[^']*p-2 mb-1 rounded").Count;
            int info = System.Text.RegularExpressions.Regex.Matches(html, "<div class='alerta-informativa ").Count;
            return total > 0 && total == info;
        }

        public async Task<IActionResult> OnPostDescartarNotificacionAsync(string tipo, int idReferencia)
        {
            if (User.Identity?.IsAuthenticated != true || User.IsInRole("Cliente"))
                return Forbid();
            var usuario = User.Identity?.Name;
            if (string.IsNullOrWhiteSpace(usuario) || idReferencia <= 0 ||
                (tipo != "COTIZACION" && tipo != "ROLEO" && tipo != "REGISTRO_CLIENTE" && tipo != "REGISTRO_EQUIPO"))
                return BadRequest();
            bool esAdminAviso = PermisosEquipo.EsAdmin(User);
            if (tipo == "REGISTRO_CLIENTE" &&
                !(esAdminAviso || PermisosEquipo.EsJefatura(User) || User.IsInRole("Ventas")))
                return Forbid();
            if (tipo == "REGISTRO_EQUIPO" && !esAdminAviso)
                return Forbid();

            bool existe = tipo switch
            {
                "COTIZACION" => await _context.Cotizaciones.AnyAsync(x => x.Id == idReferencia),
                "ROLEO" => await _context.RoleosCancelaciones.AnyAsync(x => x.Id == idReferencia),
                "REGISTRO_CLIENTE" => await _context.SolicitudesRegistroCliente.AnyAsync(x => x.Id == idReferencia),
                "REGISTRO_EQUIPO" => await _context.SolicitudesRegistroEquipo.AnyAsync(x => x.Id == idReferencia),
                _ => false
            };
            if (!existe) return NotFound();

            if (!await _context.NotificacionesDescartadas.AnyAsync(x =>
                x.Usuario == usuario && x.Tipo == tipo && x.IdReferencia == idReferencia))
            {
                _context.NotificacionesDescartadas.Add(new NotificacionDescartada
                {
                    Usuario = usuario, Tipo = tipo, IdReferencia = idReferencia
                });
                await _context.SaveChangesAsync();
            }
            return new JsonResult(new { success = true });
        }

        // Despeje inicial o masivo de la bandeja. No toca estados de negocio.
        public async Task<IActionResult> OnPostDescartarTodasNotificacionesAsync()
        {
            if (User.Identity?.IsAuthenticated != true || User.IsInRole("Cliente"))
                return Forbid();
            var usuario = User.Identity?.Name;
            if (string.IsNullOrWhiteSpace(usuario)) return BadRequest();

            var pares = new List<(string Tipo, int Id)>();
            pares.AddRange((await _context.Cotizaciones.AsNoTracking()
                .Where(x => x.Estado == "NUEVA SOLICITUD" && x.Activo == true)
                .Select(x => x.Id).ToListAsync()).Select(id => ("COTIZACION", id)));
            pares.AddRange((await _context.RoleosCancelaciones.AsNoTracking()
                .Where(x => x.SolicitadoPorCliente && !x.Atendido &&
                    x.IdOperacionNavigation != null &&
                    !x.IdOperacionNavigation.IsDeleted && !x.IdOperacionNavigation.EsHistorica)
                .Select(x => x.Id).ToListAsync()).Select(id => ("ROLEO", id)));

            bool admin = PermisosEquipo.EsAdmin(User);
            if (admin || PermisosEquipo.EsJefatura(User) || User.IsInRole("Ventas"))
                pares.AddRange((await _context.SolicitudesRegistroCliente.AsNoTracking()
                    .Where(x => x.Estado == SolicitudRegistroCliente.EstadoPendiente)
                    .Select(x => x.Id).ToListAsync()).Select(id => ("REGISTRO_CLIENTE", id)));
            if (admin)
                pares.AddRange((await _context.SolicitudesRegistroEquipo.AsNoTracking()
                    .Where(x => x.Estado == SolicitudRegistroEquipo.EstadoPendiente)
                    .Select(x => x.Id).ToListAsync()).Select(id => ("REGISTRO_EQUIPO", id)));

            var yaDescartadas = await _context.NotificacionesDescartadas.AsNoTracking()
                .Where(x => x.Usuario == usuario)
                .Select(x => new { x.Tipo, x.IdReferencia }).ToListAsync();
            var existentes = yaDescartadas.Select(x => x.Tipo + ":" + x.IdReferencia).ToHashSet();
            foreach (var (tipo, id) in pares)
                if (existentes.Add(tipo + ":" + id))
                    _context.NotificacionesDescartadas.Add(new NotificacionDescartada
                    {
                        Usuario = usuario, Tipo = tipo, IdReferencia = id
                    });
            await _context.SaveChangesAsync();
            return new JsonResult(new { success = true });
        }

        public string? PatenteRampla { get; private set; }
        public string? RutConductor { get; private set; }

        public List<SelectListItem> ListaCadenasAlmacen { get; set; } = new();
        public List<ConductorAutoDto> ChoferesHistorialAlmacen { get; set; } = new();

        public class ConductorAutoDto
        {
            public string? Nombre { get; set; }
            public string? Rut { get; set; }
            public string? Telefono { get; set; }
            public string? Patente { get; set; }
        }

        // Reutiliza la MISMA señal que ya usa ControlFinanciero para "Pendiente
        // cierre Acuerdo" (MontoNeto==0 && !TarifaManual): si no hay tarifa
        // asignada, esto es true, y sirve tanto para pre-cargar los selectores
        // de Pagado Por/Responsable como para bloquear la pestaña en Operaciones.
        public (string? PagadoPor, string? Responsable, bool PendienteTarifa, string ConceptoReal) ObtenerEstadoConcepto(Operacione op, string conceptoBusqueda)
        {
            var tx = op.TransaccionesFinancieras?
                .FirstOrDefault(t => t.TipoMovimiento == "EGRESO" && (t.Concepto ?? "").Contains(conceptoBusqueda));
            if (tx == null) return (null, null, false, conceptoBusqueda);
            bool pendiente = AtilsonCargoSpa.Helpers.TransaccionesHelper.EsTarifaPendiente(tx);
            return (tx.ResponsablePago, tx.Responsable, pendiente, tx.Concepto);
        }

        // Para pestañas que agrupan más de un concepto financiero (ej. Aduana:
        // Honorarios Agencia + Legalización DUS): basta con que UNO de ellos esté
        // pendiente para bloquear la pestaña completa.
        public bool HayTarifaPendiente(Operacione op, params string[] conceptosBusqueda)
        {
            if (op.TransaccionesFinancieras == null) return false;
            return conceptosBusqueda.Any(cb => op.TransaccionesFinancieras.Any(t =>
                t.TipoMovimiento == "EGRESO" && (t.Concepto ?? "").Contains(cb) && AtilsonCargoSpa.Helpers.TransaccionesHelper.EsTarifaPendiente(t)));
        }

        // Overloads para modalidad INDIVIDUAL: exigen coincidencia EXACTA con el sufijo
        // " (Uxx)" que genera FinanzasSyncService, para no cruzar el cobro de un
        // contenedor con el de otro. No reemplazan a los de arriba (que siguen
        // usándose tal cual para Grupal / conceptos que no son por-contenedor).
        public (string? PagadoPor, string? Responsable, bool PendienteTarifa, string ConceptoReal) ObtenerEstadoConcepto(Operacione op, string conceptoBusqueda, int idUnidadTecnica)
        {
            string conceptoExacto = $"{conceptoBusqueda} (U{idUnidadTecnica})";
            var tx = op.TransaccionesFinancieras?.FirstOrDefault(t => t.TipoMovimiento == "EGRESO" && t.Concepto == conceptoExacto);
            if (tx == null) return (null, null, false, conceptoExacto);
            bool pendiente = AtilsonCargoSpa.Helpers.TransaccionesHelper.EsTarifaPendiente(tx);
            return (tx.ResponsablePago, tx.Responsable, pendiente, tx.Concepto);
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

        // Exact-match: usada para Responsable/Pagado Por POR SLOT en certificados
        // con reemisiones (Origen, Fitosanitario, Sanitario, Captura). A diferencia
        // de ObtenerEstadoConcepto (que usa .Contains y por eso "Certificado de
        // Origen" hace match también con "Certificado de Origen R1"), aquí el
        // llamador arma el string EXACTO (incluyendo "R1"/"R2"/"R3" y el sufijo
        // "(Uxx)" si aplica) para no cruzar la responsabilidad de un slot con otro.
        public (string? PagadoPor, string? Responsable, bool PendienteTarifa, string ConceptoReal) ObtenerEstadoConceptoExacto(Operacione op, string conceptoExacto)
        {
            var tx = op.TransaccionesFinancieras?.FirstOrDefault(t => t.TipoMovimiento == "EGRESO" && t.Concepto == conceptoExacto);
            if (tx == null) return (null, null, false, conceptoExacto);
            bool pendiente = AtilsonCargoSpa.Helpers.TransaccionesHelper.EsTarifaPendiente(tx);
            return (tx.ResponsablePago, tx.Responsable, pendiente, tx.Concepto);
        }

        // El switch Grupal/Individual (a nivel de todo el booking) se bloquea apenas
        // existe UN certificado guardado — sigue en uso por Index.cshtml mientras
        // esa vista no se reestructure para permitir modalidad independiente por
        // certificado (ver ModalidadCertBloqueada más abajo, reservado para esa fase).
        public bool ModalidadCertificadoBloqueada(Operacione op)
        {
            if (op.OperacionesDocumentales == null) return false;
            if (op.OperacionesDocumentales.Count > 1) return true;
            return op.OperacionesDocumentales.Any(x =>
                !string.IsNullOrWhiteSpace(x.RemisionOrigen1) || !string.IsNullOrWhiteSpace(x.CertFitosanitario) ||
                !string.IsNullOrWhiteSpace(x.CertSanitario) || !string.IsNullOrWhiteSpace(x.NumCap1) ||
                !string.IsNullOrEmpty(x.CertsBloqueados));
        }

        // Bloquea el switch de UN certificado específico: se activa apenas existe
        // más de un registro documental (señal de que ya se guardó en modo Individual)
        // o el registro principal ya tiene datos de ESE certificado en particular.
        // Los otros 3 certificados no se ven afectados.
        public bool ModalidadCertBloqueada(Operacione op, string certKey)
        {
            if (op.OperacionesDocumentales == null) return false;
            if (op.OperacionesDocumentales.Count > 1)
            {
                // Con varios registros documentales, el bloqueo depende de si ALGUNO
                // de ellos ya tiene datos de este certificado en particular.
                return op.OperacionesDocumentales.Any(x => TieneDatosCert(x, certKey));
            }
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
        // Tablero: por defecto oculta las operaciones con el vacío devuelto hace más de
        // DiasCerradasVisibles días; ?Historial=true las muestra todas.
        public const int DiasCerradasVisibles = 30;
        [BindProperty(SupportsGet = true)]
        public bool Historial { get; set; }
        [BindProperty(SupportsGet = true)]
        public string? Buscar { get; set; }
        [BindProperty(SupportsGet = true)]
        public string? FiltroMatriz { get; set; }
        [BindProperty(SupportsGet = true)]
        public string? FiltroStacking { get; set; }
        [BindProperty(SupportsGet = true)]
        public int Pagina { get; set; } = 1;
        public const int TamanoPagina = 20;
        public int TotalOperaciones { get; set; }
        public int TotalPaginas { get; set; }
        public int CerradasOcultas { get; set; }

        public async Task OnGetAsync()
        {
            // Rendimiento (oct-2026): el tablero solo carga lo que muestra. Antes traía también
            // TransaccionesFinancieras, Extracostos, Solicitudes de desbloqueo y Almacenamiento
            // de TODAS las operaciones, sin usarlos en esta vista. Además, las operaciones con el
            // vacío devuelto hace más de 30 días se ocultan salvo que se pida el historial.
            var limiteCerradas = DateTime.Now.AddDays(-DiasCerradasVisibles);
            var consulta = _context.Operaciones.AsNoTracking().Where(o => o.IsDeleted == false && !o.EsHistorica);
            if (!Historial)
            {
                var cerradasAntiguas = consulta.Where(o => o.FechaDevolucionVacio != null && o.FechaDevolucionVacio < limiteCerradas
                    && o.Unidadestecnicas.All(u => u.FechaDevolucionVacio != null && u.FechaDevolucionVacio < limiteCerradas));
                CerradasOcultas = await cerradasAntiguas.CountAsync();
                consulta = consulta.Where(o => !(o.FechaDevolucionVacio != null && o.FechaDevolucionVacio < limiteCerradas
                    && o.Unidadestecnicas.All(u => u.FechaDevolucionVacio != null && u.FechaDevolucionVacio < limiteCerradas)));
            }

            if (!string.IsNullOrWhiteSpace(Buscar))
            {
                string s = Buscar.Trim();
                consulta = consulta.Where(o =>
                    (o.NumeroBooking != null && o.NumeroBooking.Contains(s)) ||
                    (o.Nave != null && o.Nave.Contains(s)) ||
                    (o.NumeroContenedor != null && o.NumeroContenedor.Contains(s)) ||
                    (o.IdClienteNavigation != null &&
                        ((o.IdClienteNavigation.RazonSocial != null && o.IdClienteNavigation.RazonSocial.Contains(s)) ||
                         (o.IdClienteNavigation.NombreCliente != null && o.IdClienteNavigation.NombreCliente.Contains(s)))) ||
                    o.Unidadestecnicas.Any(u => u.NroContenedor != null && u.NroContenedor.Contains(s)));
            }

            // Los filtros rápidos deben operar sobre TODO el conjunto antes de paginar,
            // no solo sobre las 20 filas que el navegador ya recibió.
            int[] serviciosMatriz = { 1, 2, 3, 4, 5, 7, 8, 9, 10, 11, 12, 14 };
            int[] serviciosMaritimos = { 1, 2, 3, 5, 8, 9, 10, 12 };
            DateTime inicioHoy = DateTime.Today;
            DateTime inicioManana = inicioHoy.AddDays(1);

            FiltroMatriz = (FiltroMatriz ?? "all").Trim().ToLowerInvariant();
            if (FiltroMatriz == "pend")
            {
                consulta = consulta.Where(o =>
                    o.IdTipoServicio.HasValue && serviciosMatriz.Contains(o.IdTipoServicio.Value) &&
                    !o.OperacionesDocumentales.Any(d => d.IdUnidadTecnica == null && d.MatrizPresentada == true));
            }
            else if (FiltroMatriz == "today")
            {
                consulta = consulta.Where(o => o.CutOffMatriz.HasValue &&
                    o.CutOffMatriz.Value >= inicioHoy && o.CutOffMatriz.Value < inicioManana);
            }
            else FiltroMatriz = "all";

            FiltroStacking = (FiltroStacking ?? "all").Trim().ToLowerInvariant();
            if (FiltroStacking == "pend")
            {
                consulta = consulta.Where(o =>
                    o.IdTipoServicio.HasValue && serviciosMaritimos.Contains(o.IdTipoServicio.Value) &&
                    !o.ContenedorIngresado);
            }
            else if (FiltroStacking == "today")
            {
                consulta = consulta.Where(o =>
                    (o.LateArrival.HasValue && o.LateArrival.Value >= inicioHoy && o.LateArrival.Value < inicioManana) ||
                    (!o.LateArrival.HasValue && o.CutOffMatriz.HasValue &&
                     o.CutOffMatriz.Value >= inicioHoy && o.CutOffMatriz.Value < inicioManana));
            }
            else FiltroStacking = "all";

            TotalOperaciones = await consulta.CountAsync();
            TotalPaginas = Math.Max(1, (int)Math.Ceiling(TotalOperaciones / (double)TamanoPagina));
            Pagina = Math.Clamp(Pagina, 1, TotalPaginas);

            Operaciones = await consulta
                .OrderByDescending(o => o.Id)
                .Skip((Pagina - 1) * TamanoPagina)
                .Take(TamanoPagina)
                .AsSplitQuery()
                .Include(o => o.IdClienteNavigation)
                .Include(o => o.IdNavieraNavigation)
                .Include(o => o.IdPuertoOrigenNavigation)
                .Include(o => o.IdPuertoDestinoNavigation)
                .Include(o => o.RoleosCancelaciones)
                .Include(o => o.OperacionesTerrestres)
                .Include(o => o.OperacionesDocumentales)
                .Include(o => o.Unidadestecnicas)
                .Include(o => o.GestionTransbordo)
                .ToListAsync();
            // Unificar catálogos de la vista para evitar consultas repetidas a SQL
            // en cada navegación. Los resultados son de lectura: no se persisten.
            ViewData["IdNaviera"] = new SelectList(_context.Navieras.AsNoTracking().Where(n => n.Activo == 1), "Id", "NombreNaviera");
            ViewData["IdTipoServicio"] = new SelectList(_context.Subparametros.AsNoTracking().Where(p => p.Parametro.Categoria == "TipoMovimiento"), "Id", "Valor");
            ViewData["PlantasList"] = await _context.Plantas.AsNoTracking().Include(p => p.Ciudad).Where(p => p.Activo).ToListAsync();
            var puertosActivos = await _context.Puertos.AsNoTracking()
                .Where(p => p.Activo == 1).OrderBy(p => p.NombrePuerto).ToListAsync();
            ViewData["IdPuertoOrigen"] = new SelectList(puertosActivos, "Id", "NombrePuerto");
            ViewData["PuertosList"] = puertosActivos;
            ViewData["DepositosList"] = await _context.Depositos.AsNoTracking()
                .Where(d => d.Activo == 1).OrderBy(d => d.NombreDeposito).ToListAsync();
            ViewData["IdAgenciaAduana"] = new SelectList(
                await _context.AgenciasAduanas.AsNoTracking().ToListAsync(), "Id", "NombreAgencia");
            ViewData["PaisesCourier"] = new SelectList(puertosActivos
                .Where(p => !string.IsNullOrWhiteSpace(p.Pais))
                .Select(p => p.Pais!.ToUpperInvariant())
                .Distinct().OrderBy(p => p).ToList());
            var conceptosActivos = await _context.TarifasMaestras.AsNoTracking()
                .Where(t => t.EsActiva && (t.Categoria == "Marítimo" ||
                     t.Categoria == "Terrestre" || t.Categoria == "Documental"))
                .ToListAsync();
            ViewData["TarifasMaritimo"] = conceptosActivos.Where(t => t.Categoria == "Marítimo")
                .OrderBy(t => t.Concepto).ToList();
            ViewData["TarifasTerrestre"] = conceptosActivos.Where(t => t.Categoria == "Terrestre")
                .OrderBy(t => t.Concepto).ToList();
            ViewData["TarifasDocumental"] = conceptosActivos.Where(t => t.Categoria == "Documental")
                .OrderBy(t => t.Concepto).ToList();
            await ExtracostoFormulario.CargarListasAsync(_context, ViewData);

            NuevasCotizaciones = await _context.Cotizaciones.AsNoTracking()
    .Include(c => c.IdClienteNavigation)
    .Include(c => c.IdPuertoOrigenNavigation)
    .Include(c => c.IdPuertoDestinoNavigation)
    .Include(c => c.IdPuertoTerrestreNavigation)
    .Include(c => c.IdItinerarioNavigation)
    .Include(c => c.IdNavieraNavigation)
    .Where(c => c.Estado == "NUEVA SOLICITUD" && c.Activo == true)
    .OrderByDescending(c => c.FechaSolicitud)
    .ToListAsync();

            var solicitudesRoleoPendientes = await _context.RoleosCancelaciones.AsNoTracking()
    .Include(r => r.IdOperacionNavigation)
    .Where(r => r.SolicitadoPorCliente && !r.Atendido && r.IdOperacionNavigation != null && !r.IdOperacionNavigation.IsDeleted && !r.IdOperacionNavigation.EsHistorica)
    .OrderByDescending(r => r.FechaCreacion)
    .ToListAsync();

            NotificacionesPendientes = new List<NotificacionPortalDto>();
            NotificacionesPendientes.AddRange(NuevasCotizaciones.Select(c => new NotificacionPortalDto
            {
                Tipo = "COTIZACION",
                Fecha = c.FechaSolicitud ?? DateTime.Now,
                // oct-2026: la misma tabla trae dos flujos. Las cotizaciones reales
                // se responden en Operaciones/Cotizaciones; las solicitudes de
                // reserva siguen yendo a Create precargado.
                CotEsCotizacionReal = c.EsCotizacion,
                Titulo = c.EsCotizacion ? $"Cotización solicitada: {c.TipoServicio}" : $"Solicitud de reserva: {c.TipoServicio}",
                Subtitulo = c.EsCotizacion || c.IdPuertoOrigenNavigation != null || c.ZonaEntrega != null
                    ? CotizacionesModel.ResumenRuta(c)
                    : $"{c.Origen} → {c.Destino}",
                Detalle = c.EsCotizacion
                    ? (string.IsNullOrWhiteSpace(c.Comentarios) ? "Sin comentarios" : c.Comentarios)
                    : (string.IsNullOrEmpty(c.Mercancia) ? "Sin mercancía especificada" : c.Mercancia),
                IdReferencia = c.Id,
                CotCliente = !string.IsNullOrWhiteSpace(c.IdClienteNavigation?.NombreCliente) ? c.IdClienteNavigation.NombreCliente : c.IdClienteNavigation?.RazonSocial,
                CotCorreoCliente = c.IdClienteNavigation?.Correo,
                CotTipoServicio = c.TipoServicio,
                CotTipoCarga = c.TipoCarga,
                CotOrigen = c.Origen,
                CotDestino = c.Destino,
                CotMercancia = c.Mercancia,
                CotComentarios = c.Comentarios,
                CotPlantaCarga = c.PlantaCarga,
                CotDepositoRetiro = c.DepositoRetiro,
                CotZonaCarga = c.ZonaCarga,
                CotFechaCarga = c.FechaCarga,
                CotCantidadContenedores = c.CantidadContenedores,
                CotFechaTentativaEmbarque = c.FechaTentativaEmbarque,
                CotRequiereSeguro = c.RequiereSeguro,
                CotTipoCertificado = c.TipoCertificado,
                CotPaisDestinoFinal = c.PaisDestinoFinal,
                CotRequiereSag = c.RequiereSag,
                CotRequiereSernapesca = c.RequiereSernapesca,
                CotTipoContenedor = c.TipoContenedor,
                CotCondicionReefer = c.CondicionReefer,
                CotTemperatura = c.Temperatura,
                CotHumedad = c.Humedad,
                CotVentilacion = c.Ventilacion,
                // Solicitud de Reserva completa (oct-2026)
                CotPol = c.IdPuertoOrigenNavigation?.NombrePuerto,
                CotPod = c.IdPuertoDestinoNavigation?.NombrePuerto,
                CotPuertoTerrestre = c.IdPuertoTerrestreNavigation?.NombrePuerto,
                CotZonaEntrega = c.ZonaEntrega,
                CotNaviera = c.IdNavieraNavigation?.NombreNaviera,
                CotNave = c.Nave,
                CotBooking = c.NumeroBooking,
                CotInstructivo = c.NumeroInstructivo,
                CotCorteDocumental = c.FechaCorteDocumental ?? c.IdItinerarioNavigation?.CorteDocumental,
                CotEtaItinerario = c.IdItinerarioNavigation?.Eta.ToDateTime(TimeOnly.MinValue),
                CotDesdeItinerario = c.IdItinerario != null,
                CotIdCotizacionOrigen = c.IdCotizacionOrigen
            }));
            NotificacionesPendientes.AddRange(solicitudesRoleoPendientes.Select(r => new NotificacionPortalDto
            {
                Tipo = "ROLEO",
                Fecha = r.FechaCreacion,
                Titulo = $"{RecargoNavieraHelper.NombrePenalidad(r.Tipo)} solicitado por el cliente",
                Subtitulo = $"BKG: {r.IdOperacionNavigation?.NumeroBooking ?? "S/N"}",
                Detalle = string.IsNullOrWhiteSpace(r.Comentario) ? "Sin comentario adicional." : r.Comentario,
                IdReferencia = r.Id,
                IdOperacion = r.IdOperacion
            }));
            // El mismo centro incluye solicitudes de registro visibles según rol.
            bool esAdminAvisos = PermisosEquipo.EsAdmin(User);
            if (esAdminAvisos || PermisosEquipo.EsJefatura(User) || User.IsInRole("Ventas"))
            {
                var registrosClientes = await _context.SolicitudesRegistroCliente.AsNoTracking()
                    .Where(x => x.Estado == SolicitudRegistroCliente.EstadoPendiente)
                    .OrderByDescending(x => x.FechaSolicitud).Take(50).ToListAsync();
                NotificacionesPendientes.AddRange(registrosClientes.Select(x => new NotificacionPortalDto
                {
                    Tipo = "REGISTRO_CLIENTE", Fecha = x.FechaSolicitud,
                    Titulo = "Solicitud de registro de empresa",
                    Subtitulo = x.RazonSocial, Detalle = x.NombreContacto, IdReferencia = x.Id
                }));
            }
            if (esAdminAvisos)
            {
                var registrosEquipo = await _context.SolicitudesRegistroEquipo.AsNoTracking()
                    .Where(x => x.Estado == SolicitudRegistroEquipo.EstadoPendiente)
                    .OrderByDescending(x => x.FechaSolicitud).Take(50).ToListAsync();
                NotificacionesPendientes.AddRange(registrosEquipo.Select(x => new NotificacionPortalDto
                {
                    Tipo = "REGISTRO_EQUIPO", Fecha = x.FechaSolicitud,
                    Titulo = "Solicitud de registro de equipo",
                    Subtitulo = x.NombreCompleto, Detalle = x.Correo, IdReferencia = x.Id
                }));
            }

            // El descarte sólo oculta la tarjeta para quien la descartó.
            // No altera Cotizaciones ni RoleosCancelaciones y no se confunde con "Atendido".
            var usuarioAvisos = User.Identity?.Name;
            if (!string.IsNullOrWhiteSpace(usuarioAvisos))
            {
                var descartadas = await _context.NotificacionesDescartadas.AsNoTracking()
                    .Where(x => x.Usuario == usuarioAvisos)
                    .Select(x => new { x.Tipo, x.IdReferencia })
                    .ToListAsync();
                var claves = descartadas.Select(x => x.Tipo + ":" + x.IdReferencia).ToHashSet();
                // 20-nov: alertas informativas de logística que este usuario cerró con la «x».
                AlertasInfoDescartadas = descartadas.Where(x => x.Tipo == TipoAlertaInfo).Select(x => x.IdReferencia).ToHashSet();
                NotificacionesPendientes = NotificacionesPendientes
                    .Where(n => !n.IdReferencia.HasValue || !claves.Contains(n.Tipo + ":" + n.IdReferencia.Value))
                    .ToList();
            }
            NotificacionesPendientes = NotificacionesPendientes.OrderByDescending(n => n.Fecha).ToList();

            // Transportistas: todos los proveedores activos menos los depósitos (tipo 12).
            ViewData["ProveedoresTransporteList"] = await AtilsonCargoSpa.Helpers.TransportistaHelper.ListarAsync(_context);

            // --- ALMACENAMIENTO: depósitos (IdTipoProveedor 12) y choferes recientes ---
            var cadenasAlmacen = await _context.Proveedores.AsNoTracking()
                .Include(p => p.IdCiudadNavigation)
                .Where(p => p.IdTipoProveedor == 12 && p.Activo == 1)
                .ToListAsync();

            var ordenCiudadesAlmacen = new List<string> { "VALPARAÍSO", "SAN ANTONIO", "LIRQUÉN" };
            var gruposPorCiudadAlmacen = new Dictionary<string, SelectListGroup>();
            SelectListGroup ObtenerGrupoAlmacen(string ciudad)
            {
                if (!gruposPorCiudadAlmacen.TryGetValue(ciudad, out var grupo))
                {
                    grupo = new SelectListGroup { Name = ciudad };
                    gruposPorCiudadAlmacen[ciudad] = grupo;
                }
                return grupo;
            }

            ListaCadenasAlmacen = cadenasAlmacen
                .Select(p => new { p.Id, Nombre = p.NombreProveedor ?? "S/N", Ciudad = (p.IdCiudadNavigation?.Nombre ?? "SIN CIUDAD ASIGNADA").ToUpper() })
                .OrderBy(x => ordenCiudadesAlmacen.Contains(x.Ciudad) ? ordenCiudadesAlmacen.IndexOf(x.Ciudad) : int.MaxValue)
                .ThenBy(x => x.Ciudad)
                .ThenBy(x => x.Nombre)
                .Select(x => new SelectListItem { Value = x.Id.ToString(), Text = x.Nombre, Group = ObtenerGrupoAlmacen(x.Ciudad) })
                .ToList();

            ChoferesHistorialAlmacen = await _context.Conductores.AsNoTracking()
                .Where(c => c.Activo == true)
                .Select(c => new ConductorAutoDto { Nombre = c.Nombre, Rut = c.Rut, Telefono = c.Telefono, Patente = c.Patente })
                .ToListAsync();
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            // Bookings cancelados: nunca se eliminan (minuta Roleos/Cancelaciones oct-2026).
            if (await AtilsonCargoSpa.Helpers.BookingCanceladoHelper.EstaCanceladoAsync(_context, id))
                return new JsonResult(new { success = false, message = AtilsonCargoSpa.Helpers.BookingCanceladoHelper.MensajeNoEliminar });

            var operacion = await _context.Operaciones.FindAsync(id);
            if (operacion != null)
            {
                operacion.IsDeleted = true;
                operacion.Activo = 0;
                operacion.FechaModificacion = DateTime.Now;
                operacion.UsuarioModificador = User.Identity?.Name ?? "Sistema";

                await _context.SaveChangesAsync();
                return new JsonResult(new { success = true });
            }
            return new JsonResult(new { success = false, message = "No se encontró la operación." });
        }

        public async Task<IActionResult> OnPostQuickEditGeneralesAsync(int IdOperacion, int? IdTipoServicio, string? PaisOrigen, string? Commodity, string? TipoContenedor, double? Temperatura, double? Ventilacion, double? Humedad, string? NumeroInstructivo)
        {
            var operacion = await _context.Operaciones.FindAsync(IdOperacion);
            if (operacion != null)
            {
                if (IdTipoServicio.HasValue) operacion.IdTipoServicio = IdTipoServicio.Value;
                if (!string.IsNullOrWhiteSpace(Commodity)) operacion.Commodity = Commodity;
                if (!string.IsNullOrWhiteSpace(PaisOrigen)) operacion.PaisOrigen = PaisOrigen;
                if (!string.IsNullOrWhiteSpace(TipoContenedor)) operacion.TipoContenedor = TipoContenedor;

                if (Request.Form.ContainsKey("NumeroInstructivo")) operacion.NumeroInstructivo = NumeroInstructivo;

                operacion.Temperatura = Temperatura;
                operacion.Ventilacion = Ventilacion;
                operacion.Humedad = Humedad;

                operacion.FechaModificacion = DateTime.Now;
                operacion.UsuarioModificador = User.Identity?.Name ?? "Sistema";

                RegistrarHito(operacion, "GENERAL", $"Datos base modificados — Servicio: {IdTipoServicio} | Commodity: {Commodity ?? "-"}");
                operacion.CorreoClienteEnviado = false;

                await _context.SaveChangesAsync();
                await SincronizarTodaOperacionAFinanzasAsync(IdOperacion);

                TempData["SuccessMsg"] = "Información base actualizada.";
            }
            return RedirectToPage();
        }
        public async Task<IActionResult> OnPostQuickEditMaritimoAsync(
int IdOperacion, int? IdNaviera, string? Nave, string? TipoTarifaMaritima, string? Transbordo,
int? IdPuertoOrigen, int? IdPuertoDestino, string? TerminalTerrestreStr,
DateTime? EtdPol, DateTime? EtaPod, DateTime? FechaStacking, DateTime? CutOffMatriz,
DateTime? LateArrival, DateTime? ElarDate)
        {
            var operacion = await _context.Operaciones
                .Include(o => o.OperacionesTerrestres)
                .FirstOrDefaultAsync(o => o.Id == IdOperacion);

            if (operacion == null)
            {
                if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = false, message = "Operación no encontrada" });
                return RedirectToPage();
            }

            int? polAntesRuta = operacion.IdPuertoOrigen, podAntesRuta = operacion.IdPuertoDestino;
            var fotoNave = AtilsonCargoSpa.Services.FechasNave.De(operacion);
            if (Request.Form.ContainsKey("IdNaviera") && IdNaviera.HasValue) operacion.IdNaviera = IdNaviera.Value;
            if (Request.Form.ContainsKey("Nave")) operacion.Nave = Nave;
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
                return RedirectToPage();
            }
            if (Request.Form.ContainsKey("EtdPol")) operacion.EtdPol = AtilsonCargoSpa.Services.FechasNave.ConservarHora(EtdPol, operacion.EtdPol);
            if (Request.Form.ContainsKey("EtaPod")) operacion.EtaPod = AtilsonCargoSpa.Services.FechasNave.ConservarHora(EtaPod, operacion.EtaPod);
            if (Request.Form.ContainsKey("FechaStacking")) operacion.FechaStacking = FechaStacking;
            if (Request.Form.ContainsKey("CutOffMatriz")) operacion.CutOffMatriz = CutOffMatriz;
            if (Request.Form.ContainsKey("LateArrival")) operacion.LateArrival = LateArrival;
            if (Request.Form.ContainsKey("ElarDate")) operacion.ElarDate = ElarDate;
            // Nave escrita a mano: el vínculo con la salida del maestro se conserva solo si coincide.
            if (Request.Form.ContainsKey("Nave") || Request.Form.ContainsKey("IdNaviera"))
                await ItinerariosHelper.AlinearConNaveAsync(_context, operacion);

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
            RegistrarHito(operacion, "MARITIMO", $"Datos marítimos actualizados — Naviera: {IdNaviera?.ToString() ?? "-"} | Nave: {Nave ?? "-"} | Tarifa: {TipoTarifaMaritima ?? "-"} | ETD: {EtdPol?.ToString("dd/MM HH:mm") ?? "-"}");

            await _context.SaveChangesAsync();
            await SincronizarTodaOperacionAFinanzasAsync(IdOperacion);
            // Fechas de la nave (ETD, ETA, stacking, corte): lo que cambió aquí pasa a la salida y a todos sus bookings.
            var fechasNave = await AtilsonCargoSpa.Services.FechasNave.DesdeBookingAsync(_context, operacion, fotoNave, User.Identity?.Name ?? "Sistema", "Mainboard");

            if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = true, stackingOtros = fechasNave.Otros, mensajeNave = fechasNave.Mensaje().Trim() });
            TempData["SuccessMsg"] = "Información marítima actualizada." + fechasNave.Mensaje();
            return RedirectToPage();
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
                .Include(o => o.Finanzasoperacions)
                .Include(o => o.ExtracostosOperacions)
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

                // 18-nov: tara del contenedor (kg), entre el N° de contenedor y el sello.
                bool traeTara = Request.Form.ContainsKey("Tara");
                if (traeTara && !AtilsonCargoSpa.Helpers.TaraHelper.Valida(Request.Form["Tara"].ToString()))
                {
                    string avisoTara = $"La tara «{Request.Form["Tara"]}» no es un número de kilos (ej. 3.750). No se guardó.";
                    if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = false, message = avisoTara });
                    TempData["ErrorMsg"] = avisoTara;
                    return Redirect(Request.Headers["Referer"].ToString() is string refTara && refTara != "" ? refTara : "/Operaciones/Index");
                }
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
                await SincronizarTodaOperacionAFinanzasAsync(IdOperacion);

                if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = true });
                TempData["SuccessMsg"] = "Datos de transporte actualizados exitosamente.";
            }
            else if (Request.Headers["X-Requested-With"] == "XMLHttpRequest")
            {
                return new JsonResult(new { success = false, message = "Operación no encontrada" });
            }

            return RedirectToPage();
        }

        // Regla de negocio: ventana de días antes del zarpe, umbral especial para
        // navieras marcadas como "siempre aplica" (Hapag-Lloyd), y para el resto,
        // solo penaliza si el booking es Spot (los de Contrato quedan exentos
        // dentro del mismo plazo).
        private (bool sugiere, int? dias) CalcularPenalidadSugerida(Naviera? naviera, DateTime? etd, string? tipoTarifa)
        {
            if (naviera == null || !etd.HasValue) return (false, null);

            int dias = (int)Math.Ceiling((etd.Value - DateTime.Now).TotalDays);
            int umbral = naviera.DiasPenalidadRoleo;

            if (dias > umbral) return (false, dias); // fuera de ventana, no aplica

            if (naviera.PenalidadRoleoSiempreAplica) return (true, dias); // Hapag: a todo evento

            // Resto de navieras: solo Spot penaliza dentro de la ventana
            bool esSpot = (tipoTarifa ?? "").ToUpper() == "SPOT";
            return (esSpot, dias);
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
            // Documentos base Full Set / DHL enviados a Finanzas:
            // impedir cambios también desde el modal Courier del Main Board.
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
            docDb.AplicaCourier = Request.Form["docUpdates.AplicaCourier"].Contains("true");
            if (docDb.AplicaCourier == true)
            {
                docDb.TipoCourier = Request.Form["docUpdates.TipoCourier"].FirstOrDefault();

                string? paisFormulario = Request.Form["docUpdates.PaisCourier"].FirstOrDefault();
                if (docDb.TipoCourier == "Internacional")
                {
                    // 18-nov: el país de destino del courier es manual; ya no se hereda del puerto
                    // de la operación (el courier puede ir a otro país que el contenedor).
                    if (string.IsNullOrWhiteSpace(paisFormulario))
                    {
                        TempData["ErrorMsg"] = "Selecciona el país de destino del courier internacional.";
                        return RedirectToPage();
                    }
                    docDb.PaisCourier = paisFormulario.Trim();
                }
                else
                {
                    docDb.PaisCourier = null;
                }

                docDb.ZonaCourier = docDb.TipoCourier == "Internacional" ? CourierZonas.ObtenerZona(docDb.PaisCourier) : null;
                docDb.EmpresaCourier = AtilsonCargoSpa.Helpers.CourierHelper.Normalizar(Request.Form["docUpdates.EmpresaCourier"].FirstOrDefault());
                docDb.TrackingCourier = Request.Form["docUpdates.TrackingCourier"].FirstOrDefault();
                string baseConcept = docDb.TipoCourier == "Internacional" ? $"COURIER INTERNACIONAL {docDb.ZonaCourier}" : "COURIER NACIONAL";
                // Tarifa de la empresa de courier asignada (DHL/FedEx/Chilexpress); si no hay, la general.
                var tarifasCourierConcepto = await _context.TarifasMaestras.Where(t => t.EsActiva && t.Categoria == "Courier" && t.Concepto.ToUpper() == baseConcept.ToUpper()).ToListAsync();
                var tarifaCourier = AtilsonCargoSpa.Helpers.CourierHelper.ElegirTarifaCosto(tarifasCourierConcepto, baseConcept, docDb.EmpresaCourier);
                docDb.ValorCourier = tarifaCourier?.ValorNeto;

                // Full Set y DHL: evidencia documental del envío físico, ahora se
                // gestiona desde esta misma pestaña porque va de la mano con el Courier.
                if (Request.Form.ContainsKey("docUpdates.NumFullSet"))
                    docDb.NumFullSet = Request.Form["docUpdates.NumFullSet"].FirstOrDefault();
                if (Request.Form.ContainsKey("docUpdates.TrackingDhl"))
                    docDb.TrackingDhl = Request.Form["docUpdates.TrackingDhl"].FirstOrDefault();
                if (Request.Form.ContainsKey("docUpdates.LogFullSet"))
                    docDb.LogFullSet = DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogFullSet"].FirstOrDefault());
                if (Request.Form.ContainsKey("docUpdates.LogDhl"))
                    docDb.LogDhl = DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogDhl"].FirstOrDefault());

                string uploadsFolderCourier = Path.Combine(_env.WebRootPath, "uploads", "documentos");
                if (!Directory.Exists(uploadsFolderCourier)) Directory.CreateDirectory(uploadsFolderCourier);

                if (UploadFullSet != null && UploadFullSet.Length > 0)
                {
                    string fileNameFs = $"{op.Id}_{DateTime.Now.Ticks}_{Path.GetFileName(UploadFullSet.FileName).Replace(" ", "_")}";
                    using (var streamFs = new FileStream(Path.Combine(uploadsFolderCourier, fileNameFs), FileMode.Create)) { await UploadFullSet.CopyToAsync(streamFs); }
                    docDb.RutaFullSet = $"/uploads/documentos/{fileNameFs}";
                }
                if (UploadDhl != null && UploadDhl.Length > 0)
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
            await SincronizarTodaOperacionAFinanzasAsync(IdOperacion);
            TempData["SuccessMsg"] = "Courier registrado correctamente.";
            return RedirectToPage();
        }
        public async Task<IActionResult> OnPostQuickEditDocumentalAsync(int IdOperacion, int? IdUnidadTecnica, /* ... mantén los mismos IFormFile que ya tienes ... */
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

                // BÚSQUEDA ESPECÍFICA POR CONTENEDOR (Si viene nulo, asume que es el global)
                var docDb = op.OperacionesDocumentales.FirstOrDefault(x => x.IdUnidadTecnica == IdUnidadTecnica);
                if (docDb == null)
                {
                    docDb = new OperacionesDocumentale
                    {
                        IdUnidadTecnica = IdUnidadTecnica, // Asignamos la unidad técnica
                        FechaCreacion = DateTime.Now,
                        UsuarioCreador = User.Identity?.Name ?? "Sistema",
                        Activo = true
                    };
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

                // Detecta si la modalidad SAG cambió en este guardado. El log de
                // auditoría se agrega más abajo (después de sincronizar el log que
                // llega del cliente), porque ese campo se sobrescribe completo unas
                // líneas después y perdería este registro si se escribiera aquí.
                string? sagModalidadAnterior = docDb.SagModalidad;
                string? sagModalidadNueva = Request.Form.ContainsKey("docUpdates.SagModalidad") ? F("docUpdates.SagModalidad") : sagModalidadAnterior;
                bool sagModalidadCambio = !string.IsNullOrEmpty(sagModalidadNueva) && sagModalidadNueva != sagModalidadAnterior;
                if (Request.Form.ContainsKey("docUpdates.SagModalidad")) docDb.SagModalidad = sagModalidadNueva; // "Planta" o "Puerto"

                // REGLA: ORIGEN 100% AUTOMÁTICO SI ES DOCUMENTAL, SAG O SERNAPESCA
                bool isReqDocumental = new[] { 1, 3, 4, 7, 8, 10, 11, 14 }.Contains(op.IdTipoServicio ?? 0);
                docDb.CertificadoOrigen = !docDb.OrigenAutovisativo && (isReqDocumental || docDb.AplicaSag || docDb.AplicaSernapesca);

                if (Request.Form.ContainsKey("docUpdates.IdAgenciaAduana"))
                {
                    var agenciaSolicitada = FInt("docUpdates.IdAgenciaAduana");
                    // El selector deshabilitado/recargado no puede borrar una agencia
                    // confirmada. Solo actualizamos con un ID que exista en el maestro.
                    if (agenciaSolicitada.HasValue && agenciaSolicitada.Value > 0)
                    {
                        string? nombreAgenciaSeleccionada = await _context.AgenciasAduanas.AsNoTracking()
                            .Where(x => x.Id == agenciaSolicitada.Value).Select(x => x.NombreAgencia).FirstOrDefaultAsync();
                        if (string.IsNullOrWhiteSpace(nombreAgenciaSeleccionada))
                            return new JsonResult(new { success = false, message = "La Agencia de Aduanas seleccionada no existe en el maestro." });
                        docDb.IdAgenciaAduana = agenciaSolicitada;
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

                // ... (El resto del método sigue igual con el bloque await SaveFile(...) de tu código) ...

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

                bool packingIncluidoAntes = AtilsonCargoSpa.Helpers.PackingInstructivo.Incluido(docDb);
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
                AtilsonCargoSpa.Helpers.PackingInstructivo.Revincular(docDb, packingIncluidoAntes, instructivoAntes);

                if (Request.Form.ContainsKey("docUpdates.ObsOrigen")) docDb.ObsOrigen = F("docUpdates.ObsOrigen");
                if (Request.Form.ContainsKey("docUpdates.ObsCaptura")) docDb.ObsCaptura = F("docUpdates.ObsCaptura");
                if (Request.Form.ContainsKey("docUpdates.LogOrigen")) docDb.LogOrigen = AtilsonCargoSpa.Helpers.OrigenTrazabilidad.ConservarRevisiones(docDb.LogOrigen,
                    DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogOrigen"].FirstOrDefault()));
                if (Request.Form.ContainsKey("docUpdates.LogFitosanitario")) docDb.LogFitosanitario = DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogFitosanitario"].FirstOrDefault());
                if (Request.Form.ContainsKey("docUpdates.LogSanitario")) docDb.LogSanitario = AtilsonCargoSpa.Helpers.OrigenTrazabilidad.ConservarRevisiones(docDb.LogSanitario,
                    DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogSanitario"].FirstOrDefault()));
                if (Request.Form.ContainsKey("docUpdates.LogCaptura")) docDb.LogCaptura = AtilsonCargoSpa.Helpers.OrigenTrazabilidad.ConservarRevisiones(docDb.LogCaptura,
                    DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogCaptura"].FirstOrDefault()));
                if (Request.Form.ContainsKey("docUpdates.LogCoa")) docDb.LogCoa = DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogCoa"].FirstOrDefault());
                if (Request.Form.ContainsKey("docUpdates.LogDt")) docDb.LogDt = DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogDt"].FirstOrDefault());
                if (Request.Form.ContainsKey("docUpdates.LogCodaut")) docDb.LogCodaut = DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogCodaut"].FirstOrDefault());
                if (Request.Form.ContainsKey("docUpdates.LogClave")) docDb.LogClave = DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogClave"].FirstOrDefault());
                if (Request.Form.ContainsKey("docUpdates.LogNeppex")) docDb.LogNeppex = DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogNeppex"].FirstOrDefault());

                if (sagModalidadCambio)
                {
                    RegistrarLogSagModalidad(docDb, sagModalidadNueva!, User.Identity?.Name ?? "Sistema");
                }

                op.FechaModificacion = DateTime.Now;
                op.UsuarioModificador = User.Identity?.Name ?? "Sistema";
                RegistrarHito(op, "DOCUMENTAL", $"Documentación guardada — DUS: {docDb.DusDin ?? "-"} | SAG: {(docDb.AplicaSag ? "Sí" : "No")} | Sernapesca: {(docDb.AplicaSernapesca ? "Sí" : "No")}");
                op.CorreoClienteEnviado = false;

                await _context.SaveChangesAsync();
                await SincronizarTodaOperacionAFinanzasAsync(IdOperacion); // Sincroniza a finanzas

                if (Request.Headers["X-Requested-With"] == "XMLHttpRequest")
                    return new JsonResult(new { success = true });

                TempData["SuccessMsg"] = "Progreso documental guardado correctamente.";
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error no controlado en {Clase}", nameof(IndexModel));
                if (Request.Headers["X-Requested-With"] == "XMLHttpRequest")
                    return new JsonResult(new { success = false, message = ex.Message });
                TempData["ErrorMsg"] = "Error al guardar: " + ex.Message;
            }
            return RedirectToPage();
        }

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
            // 16-nov: un extracosto (EXT-n) guarda también la elección en el extracosto.
            await ExtracostosResponsabilidad.CopiarAlExtracostoAsync(_context, idOperacion, concepto, pagadoPor, responsable);
            await _context.SaveChangesAsync();

            // Al cambiar el responsable, re-sincronizamos para que el Ingreso
            // aparezca o desaparezca de Finanzas según corresponda.
            await SincronizarTodaOperacionAFinanzasAsync(idOperacion);

            return new JsonResult(new { success = true });
        }
        public async Task<IActionResult> OnPostEnviarFinanzasAsync(int id)
        {
            var operacion = await _context.Operaciones.FindAsync(id);
            if (operacion != null)
            {
                // Bloqueo de caso incompleto: si algún concepto (Ingreso o Egreso) no
                // tiene definido Responsable, no se permite cerrar el expediente hacia
                // Finanzas. Se excluyen filas NO FACTURABLE (ya resueltas por Atilson).
                var conceptosSinResponsable = await _context.TransaccionesFinancieras
                    .Where(t => t.IdOperacion == id && string.IsNullOrEmpty(t.Responsable))
                    .Select(t => t.Concepto)
                    .Distinct()
                    .ToListAsync();

                if (conceptosSinResponsable.Any())
                {
                    TempData["ErrorMsg"] = "No se puede cerrar el expediente: faltan definir Pagado Por/Responsable en: " + string.Join(", ", conceptosSinResponsable);
                    return RedirectToPage();
                }

                operacion.LockFinanzas = true;
                string notaEnvio = $"[{DateTime.Now:dd/MM/yyyy HH:mm} OPERACIONES] Documentación y extracostos cerrados y enviados a Finanzas.\n";
                operacion.Comentarios = notaEnvio + (operacion.Comentarios ?? "");
                operacion.FechaModificacion = DateTime.Now;
                operacion.UsuarioModificador = User.Identity?.Name ?? "Operaciones";
                RegistrarHito(operacion, "DOCUMENTAL", "Documentación cerrada y enviada a Finanzas. Módulo documental bloqueado.");

                await _context.SaveChangesAsync();
                await SincronizarTodaOperacionAFinanzasAsync(id);

                TempData["SuccessMsg"] = $"La operación {operacion.NumeroBooking} se ha enviado a Finanzas y su pestaña documental ha sido bloqueada.";
            }
            return RedirectToPage();
        }

        // Traspaso Ops -> Finanzas (oct-2026). Los usa el tablero y el Detalle (fetch).
        public async Task<IActionResult> OnPostFinalizarTareaAsync(int id)
        {
            var r = await new TraspasoFinanzasService(_context).FinalizarAsync(id, User.Identity?.Name);
            return new JsonResult(new { success = r.Ok, message = r.Mensaje });
        }

        public async Task<IActionResult> OnPostReabrirTareaAsync(int id, string? motivo, string? comentario, IFormFile? respaldo)
        {
            var servicio = new TraspasoFinanzasService(_context);
            string? ruta = null, nombre = null, rutaFisica = null;
            if (respaldo != null && respaldo.Length > 0)
            {
                // Primero se valida todo; el archivo se guarda solo si la reapertura procede.
                string? error = TraspasoFinanzasService.ValidarRespaldo(respaldo.FileName, respaldo.Length)
                                ?? await servicio.PuedeReabrirAsync(id, motivo, comentario);
                if (error != null) return new JsonResult(new { success = false, message = error });

                nombre = Path.GetFileName(respaldo.FileName);
                string ext = Path.GetExtension(nombre).ToLowerInvariant();
                string baseSegura = new string(Path.GetFileNameWithoutExtension(nombre)
                    .Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_').ToArray());
                if (baseSegura.Length > 60) baseSegura = baseSegura.Substring(0, 60);
                string archivo = $"{id}_{DateTime.Now:yyyyMMddHHmmss}_{Guid.NewGuid().ToString("N").Substring(0, 6)}_{baseSegura}{ext}";
                string carpeta = Path.Combine(_env.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"), "uploads", "respaldos-reapertura");
                Directory.CreateDirectory(carpeta);
                rutaFisica = Path.Combine(carpeta, archivo);
                await using (var fs = new FileStream(rutaFisica, FileMode.CreateNew))
                    await respaldo.CopyToAsync(fs);
                ruta = $"/uploads/respaldos-reapertura/{archivo}";
            }

            TraspasoFinanzasService.Resultado r;
            try
            {
                r = await servicio.ReabrirAsync(id, motivo, comentario, User.Identity?.Name, ruta, nombre);
            }
            catch (DbUpdateException ex) when (ruta != null)
            {
                _logger.LogError(ex, "No se pudo reabrir la operación {Id} con respaldo", id);
                r = new TraspasoFinanzasService.Resultado { Ok = false, Mensaje = "No se pudo guardar la reapertura con el respaldo. ¿Se corrió el script Sql/2026-10_reapertura_extracostos.sql?" };
            }
            if (!r.Ok && rutaFisica != null)
            {
                try { System.IO.File.Delete(rutaFisica); } catch { /* sin efecto */ }
            }
            return new JsonResult(new { success = r.Ok, message = r.Mensaje });
        }

        public async Task<IActionResult> OnPostGuardarCertificadoAsync(
    int IdOperacion, int? IdUnidadTecnica, string CertKey, bool EnviarFinanzas, bool SinNumero,
    IFormFile? UploadCertA1, IFormFile? UploadCertA2, IFormFile? UploadCertA3, IFormFile? UploadCertA4)
        {
            var op = await _context.Operaciones
                .Include(o => o.OperacionesDocumentales)
                .FirstOrDefaultAsync(o => o.Id == IdOperacion);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada" });

            // BUSCAMOS POR UNIDAD TÉCNICA
            var docDb = op.OperacionesDocumentales.FirstOrDefault(x => x.IdUnidadTecnica == IdUnidadTecnica);
            if (docDb == null)
            {
                // Se crea el registro si aún no existe — esto pasa cuando el tipo de
                // servicio se cambió DESPUÉS de crear la operación (de uno sin Documental
                // a uno que sí lo requiere). Antes esto fallaba en silencio con "Sin
                // registro documental" y cualquier dato (Agencia incluida) parecía no
                // guardarse nunca, sin importar cuántas veces se reintentara.
                docDb = new OperacionesDocumentale
                {
                    IdUnidadTecnica = IdUnidadTecnica,
                    FechaCreacion = DateTime.Now,
                    UsuarioCreador = User.Identity?.Name ?? "Sistema",
                    Activo = true
                };
                op.OperacionesDocumentales.Add(docDb);
            }

            string? F(string key) { var v = Request.Form[key].FirstOrDefault(); return string.IsNullOrWhiteSpace(v) ? null : v.Trim(); }
            bool FBoolPreserve(string key, bool valorActual) { if (Request.Form.TryGetValue(key, out var vals)) return vals.Any(v => v == "true" || v == "on"); return valorActual; }
            int? FInt(string key) { var val = Request.Form[key].FirstOrDefault(); return int.TryParse(val, out var r) ? r : null; }
            int? ParseDinero(string key) => AtilsonCargoSpa.Helpers.MontoHelper.ParseEntero(Request.Form[key].FirstOrDefault()); // nov-2026: "25000,00" ya no queda en 2.500.000

            // Certificados con reemisiones: determina en qué slot (1=Principal,
            // 2..4=Reemisión 1..3) debe guardarse esta información, según cuáles ya
            // estén bloqueados (enviados a Finanzas). Ya no depende de un campo
            // oculto del formulario — lo calcula el servidor.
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
                return new JsonResult(new { success = false, message = "Ya se alcanzó el máximo de 3 reemisiones para este certificado. Contacte al equipo técnico si necesita una excepción." });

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

            if (EnviarFinanzas && !SinNumero && string.IsNullOrWhiteSpace(F(campoNumPrincipal)) && !string.IsNullOrWhiteSpace(campoNumPrincipal))
                return new JsonResult(new { success = false, message = "Falta N° de documento. Marca 'Enviar sin número' si corresponde." });

            if (Request.Form.ContainsKey("docUpdates.AplicaSag"))
                docDb.AplicaSag = FBoolPreserve("docUpdates.AplicaSag", docDb.AplicaSag);

            if (Request.Form.ContainsKey("docUpdates.AplicaSernapesca"))
                docDb.AplicaSernapesca = FBoolPreserve("docUpdates.AplicaSernapesca", docDb.AplicaSernapesca);

            bool isReqDocumental = new[] { 1, 3, 4, 7, 8, 10, 11, 14 }.Contains(op.IdTipoServicio ?? 0);
            docDb.CertificadoOrigen = !docDb.OrigenAutovisativo && (isReqDocumental || docDb.AplicaSag || docDb.AplicaSernapesca);

            // Para el registro de auditoría de modalidad SAG (se completa en el case "fit").
            string? sagModalidadAnteriorGuardado = null;
            string? sagModalidadNuevaGuardado = null;

            switch (CertKey)
            {
                case "ori":
                    if (Request.Form.ContainsKey("docUpdates.NumOri1")) docDb.RemisionOrigen1 = F("docUpdates.NumOri1"); if (Request.Form.ContainsKey("docUpdates.NumOri2")) docDb.RemisionOrigen2 = F("docUpdates.NumOri2"); if (Request.Form.ContainsKey("docUpdates.NumOri3")) docDb.NumOri3 = F("docUpdates.NumOri3"); if (Request.Form.ContainsKey("docUpdates.NumOri4")) docDb.NumOri4 = F("docUpdates.NumOri4");
                    if (Request.Form.ContainsKey("docUpdates.ValOri1")) docDb.ValOri1 = ParseDinero("docUpdates.ValOri1"); if (Request.Form.ContainsKey("docUpdates.ValOri2")) docDb.ValOri2 = ParseDinero("docUpdates.ValOri2"); if (Request.Form.ContainsKey("docUpdates.ValOri3")) docDb.ValOri3 = ParseDinero("docUpdates.ValOri3"); if (Request.Form.ContainsKey("docUpdates.ValOri4")) docDb.ValOri4 = ParseDinero("docUpdates.ValOri4");
                    docDb.ObsOrigen = F("docUpdates.ObsOrigen"); docDb.AcuerdoOrigen = F("docUpdates.AcuerdoOrigen"); docDb.CertificadoOrigen = !docDb.OrigenAutovisativo;
                    break;
                case "fit":
                    if (Request.Form.ContainsKey("docUpdates.NumFit1")) docDb.CertFitosanitario = F("docUpdates.NumFit1"); if (Request.Form.ContainsKey("docUpdates.NumFit2")) docDb.NumFit2 = F("docUpdates.NumFit2"); if (Request.Form.ContainsKey("docUpdates.NumFit3")) docDb.NumFit3 = F("docUpdates.NumFit3"); if (Request.Form.ContainsKey("docUpdates.NumFit4")) docDb.NumFit4 = F("docUpdates.NumFit4");
                    if (Request.Form.ContainsKey("docUpdates.ValFit1")) docDb.ValFit1 = ParseDinero("docUpdates.ValFit1"); if (Request.Form.ContainsKey("docUpdates.ValFit2")) docDb.ValFit2 = ParseDinero("docUpdates.ValFit2"); if (Request.Form.ContainsKey("docUpdates.ValFit3")) docDb.ValFit3 = ParseDinero("docUpdates.ValFit3"); if (Request.Form.ContainsKey("docUpdates.ValFit4")) docDb.ValFit4 = ParseDinero("docUpdates.ValFit4");
                    docDb.AplicaSag = true;
                    docDb.CertificadoOrigen = !docDb.OrigenAutovisativo; // REGLA: Si es SAG, gatilla Origen

                    sagModalidadAnteriorGuardado = docDb.SagModalidad;
                    sagModalidadNuevaGuardado = Request.Form.ContainsKey("docUpdates.SagModalidad") ? F("docUpdates.SagModalidad") : sagModalidadAnteriorGuardado;
                    if (Request.Form.ContainsKey("docUpdates.SagModalidad")) docDb.SagModalidad = sagModalidadNuevaGuardado; // "Planta" o "Puerto"
                    break;
                case "san":
                    if (Request.Form.ContainsKey("docUpdates.NumSan1")) docDb.CertSanitario = F("docUpdates.NumSan1"); if (Request.Form.ContainsKey("docUpdates.NumSan2")) docDb.NumSan2 = F("docUpdates.NumSan2"); if (Request.Form.ContainsKey("docUpdates.NumSan3")) docDb.NumSan3 = F("docUpdates.NumSan3"); if (Request.Form.ContainsKey("docUpdates.NumSan4")) docDb.NumSan4 = F("docUpdates.NumSan4");
                    if (Request.Form.ContainsKey("docUpdates.ValSan1")) docDb.ValSan1 = ParseDinero("docUpdates.ValSan1"); if (Request.Form.ContainsKey("docUpdates.ValSan2")) docDb.ValSan2 = ParseDinero("docUpdates.ValSan2"); if (Request.Form.ContainsKey("docUpdates.ValSan3")) docDb.ValSan3 = ParseDinero("docUpdates.ValSan3"); if (Request.Form.ContainsKey("docUpdates.ValSan4")) docDb.ValSan4 = ParseDinero("docUpdates.ValSan4");
                    docDb.AplicaSernapesca = true;
                    docDb.CertificadoOrigen = !docDb.OrigenAutovisativo; // REGLA: Si es Sernapesca, gatilla Origen
                    break;
                case "cap":
                    if (Request.Form.ContainsKey("docUpdates.NumCap1")) docDb.NumCap1 = F("docUpdates.NumCap1"); if (Request.Form.ContainsKey("docUpdates.NumCap2")) docDb.NumCap2 = F("docUpdates.NumCap2"); if (Request.Form.ContainsKey("docUpdates.NumCap3")) docDb.NumCap3 = F("docUpdates.NumCap3"); if (Request.Form.ContainsKey("docUpdates.NumCap4")) docDb.NumCap4 = F("docUpdates.NumCap4");
                    if (Request.Form.ContainsKey("docUpdates.ValCap1")) docDb.ValCap1 = ParseDinero("docUpdates.ValCap1"); if (Request.Form.ContainsKey("docUpdates.ValCap2")) docDb.ValCap2 = ParseDinero("docUpdates.ValCap2"); if (Request.Form.ContainsKey("docUpdates.ValCap3")) docDb.ValCap3 = ParseDinero("docUpdates.ValCap3"); if (Request.Form.ContainsKey("docUpdates.ValCap4")) docDb.ValCap4 = ParseDinero("docUpdates.ValCap4");
                    docDb.ObsCaptura = F("docUpdates.ObsCaptura"); docDb.AplicaSernapesca = true;
                    docDb.CertificadoOrigen = !docDb.OrigenAutovisativo; // REGLA: Si es Sernapesca, gatilla Origen
                    break;
                case "aduana":
                    docDb.AplicaSag = FBoolPreserve("docUpdates.AplicaSag", docDb.AplicaSag);
                    docDb.AplicaSernapesca = FBoolPreserve("docUpdates.AplicaSernapesca", docDb.AplicaSernapesca);
                    if (Request.Form.ContainsKey("docUpdates.IdAgenciaAduana"))
                    {
                        var agenciaSolicitada = FInt("docUpdates.IdAgenciaAduana");
                        if (agenciaSolicitada.HasValue && agenciaSolicitada.Value > 0)
                        {
                            string? nombreAgenciaSeleccionada = await _context.AgenciasAduanas.AsNoTracking()
                                .Where(x => x.Id == agenciaSolicitada.Value).Select(x => x.NombreAgencia).FirstOrDefaultAsync();
                            if (string.IsNullOrWhiteSpace(nombreAgenciaSeleccionada))
                                return new JsonResult(new { success = false, message = "La Agencia de Aduanas seleccionada no existe en el maestro." });
                            docDb.IdAgenciaAduana = agenciaSolicitada;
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
                    docDb.ValorAclaracion = ParseDinero("docUpdates.ValorAclaracion"); docDb.ValorCancelacion = ParseDinero("docUpdates.ValorCancelacion"); docDb.ValorRoleo = ParseDinero("docUpdates.ValorRoleo");
                    docDb.EstadoDocumental = F("docUpdates.EstadoDocumental");
                    docDb.MatrizPresentada = FBoolPreserve("docUpdates.MatrizPresentada", docDb.MatrizPresentada == true);
                    docDb.ExtensionDocumental = FBoolPreserve("docUpdates.ExtensionDocumental", docDb.ExtensionDocumental == true);
                    docDb.GuiaVisado = FBoolPreserve("docUpdates.GuiaVisado", docDb.GuiaVisado == true);
                    docDb.Roleo = FBoolPreserve("docUpdates.Roleo", docDb.Roleo == true);
                    docDb.GeneracionIvv = FBoolPreserve("docUpdates.GeneracionIvv", docDb.GeneracionIvv == true);
                    break;
                case "coa": docDb.NumCoa1 = F("docUpdates.NumCoa1"); break;
                case "dt": docDb.NumDt1 = F("docUpdates.NumDt1"); break;
                case "cod": docDb.NumCod1 = F("docUpdates.NumCod1"); break;
                case "cla": docDb.NumCla1 = F("docUpdates.NumCla1"); break;
                case "nep": docDb.NumNep1 = F("docUpdates.NumNep1"); break;
                default: return new JsonResult(new { success = false, message = "Certificado no reconocido" });
            }

            // ... (Continúa el flujo igual, con ProcesarEsActivasSlots, upload de Evidencias, etc.) ...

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

            // El slot de destino ahora lo calcula el servidor (targetSlot) en vez de
            // confiar en el campo oculto "SlotEsActiva" que mandaba el formulario —
            // así un slot ya bloqueado nunca puede recibir un archivo por error.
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
                var errorCert = await AtilsonCargoSpa.Helpers.ArchivosDocumentales.ValidarAsync(archivo, 15, "El respaldo principal");
                if (errorCert != null) return new JsonResult(new { success = false, message = errorCert });
            }

            await SaveFile(archivo, setEvidencia);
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

            string? logEntrante = Request.Form[$"docUpdates.Log{CapitalizarCert(CertKey)}"].FirstOrDefault();
            if (logEntrante != null)
            {
                // No perder respuestas o envíos registrados después de abrir la pantalla.
                if (CertKey == "ori") logEntrante = AtilsonCargoSpa.Helpers.OrigenTrazabilidad.ConservarRevisiones(docDb.LogOrigen, logEntrante) ?? logEntrante;
                if (CertKey == "san") logEntrante = AtilsonCargoSpa.Helpers.OrigenTrazabilidad.ConservarRevisiones(docDb.LogSanitario, logEntrante) ?? logEntrante;
                if (CertKey == "cap") logEntrante = AtilsonCargoSpa.Helpers.OrigenTrazabilidad.ConservarRevisiones(docDb.LogCaptura, logEntrante) ?? logEntrante;
                AsignarLogCert(docDb, CertKey, logEntrante);
            }
            if (archivo?.Length > 0 && CertKey == "ori")
            {
                var traza = AtilsonCargoSpa.Helpers.OrigenTrazabilidad.Leer(docDb.LogOrigen);
                if (traza.EnviadoEntidad)
                    docDb.LogOrigen = AtilsonCargoSpa.Helpers.OrigenTrazabilidad.Entrada(AtilsonCargoSpa.Helpers.OrigenTrazabilidad.MarcaFinal,
                        "Se adjuntó el certificado de origen final.", "#16a34a", "#f0fdf4") + docDb.LogOrigen;
                else if (!traza.SinActividad)
                {
                    docDb.LogOrigen = AtilsonCargoSpa.Helpers.OrigenTrazabilidad.Entrada(AtilsonCargoSpa.Helpers.OrigenTrazabilidad.MarcaNuevaVersion,
                        "Respaldo reemplazado: requiere una nueva revisión del cliente.", "#d97706", "#fffbeb") + docDb.LogOrigen;
                    var revisionesOrigen = await _context.RevisionesCertificadosCliente
                        .Where(r => r.IdOperacion == IdOperacion && r.IdUnidadTecnica == IdUnidadTecnica &&
                            r.Tipo == "ori" && r.Estado == "PENDIENTE").ToListAsync();
                    foreach (var revision in revisionesOrigen) revision.Estado = "REEMPLAZADA";
                }
            }

            if (CertKey == "fit" && !string.IsNullOrEmpty(sagModalidadNuevaGuardado) && sagModalidadNuevaGuardado != sagModalidadAnteriorGuardado)
            {
                RegistrarLogSagModalidad(docDb, sagModalidadNuevaGuardado!, User.Identity?.Name ?? "Sistema");
            }

            if (esCertConReemisiones)
            {
                MarcarSinNumeroSlot(docDb, CertKey, targetSlot, SinNumero);
                if (EnviarFinanzas)
                {
                    BloquearCert(docDb, CertKey); // mantiene el badge "ENVIADO A FINANZAS" y el flujo de Solicitar Desbloqueo, que siguen operando a nivel de certificado completo
                    BloquearSlot(docDb, CertKey, targetSlot); // bloquea específicamente este slot
                }
            }
            else
            {
                MarcarSinNumero(docDb, CertKey, SinNumero);
                if (EnviarFinanzas) BloquearCert(docDb, CertKey);
            }

            op.FechaModificacion = DateTime.Now;
            op.UsuarioModificador = User.Identity?.Name ?? "Sistema";
            RegistrarHito(op, "DOCUMENTAL", $"Certificado [{CertKey.ToUpper()}] guardado" + (EnviarFinanzas ? " y enviado a Finanzas." : " como borrador.") + (SinNumero ? " Enviado SIN número." : ""));

            await _context.SaveChangesAsync();
            await SincronizarTodaOperacionAFinanzasAsync(IdOperacion);

            return new JsonResult(new { success = true, bloqueado = EnviarFinanzas, sinNumero = SinNumero });
        }

        public async Task<IActionResult> OnPostSolicitarDesbloqueoAsync(int idOperacion, int? idUnidadTecnica, string certKey, string comentario)
        {
            if (string.IsNullOrWhiteSpace(comentario))
                return new JsonResult(new { success = false, message = "El comentario es obligatorio." });

            bool yaExiste = await _context.SolicitudesDesbloqueos
                .AnyAsync(s => s.IdOperacion == idOperacion && s.IdUnidadTecnica == idUnidadTecnica && s.CertKey == certKey && s.Estado == "PENDIENTE");
            if (yaExiste)
                return new JsonResult(new { success = false, message = "Ya existe una solicitud pendiente para este concepto." });

            var op = await _context.Operaciones.FindAsync(idOperacion);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });

            string usuario = User.Identity?.Name ?? "Operaciones";

            _context.SolicitudesDesbloqueos.Add(new SolicitudDesbloqueo
            {
                IdOperacion = idOperacion,
                IdUnidadTecnica = idUnidadTecnica,
                CertKey = certKey,
                Comentario = comentario.Trim(),
                UsuarioSolicitante = usuario,
                FechaSolicitud = DateTime.Now,
                Estado = "PENDIENTE"
            });

            RegistrarHito(op, "DOCUMENTAL", $"Solicitud de desbloqueo enviada a Finanzas para [{certKey.ToUpper()}]: {comentario.Trim()}");

            await _context.SaveChangesAsync();
            return new JsonResult(new { success = true });
        }
        private static readonly Dictionary<string, string> SufijoCampoCert = new() { { "ori", "Ori" }, { "fit", "Fit" }, { "san", "San" }, { "cap", "Cap" } };
        private void ProcesarEsActivasSlots(OperacionesDocumentale doc, string certKey)
        {
            if (!SufijoCampoCert.TryGetValue(certKey, out var suf)) return;
            var set = (doc.CertsBloqueados ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            for (int slot = 1; slot <= 4; slot++) { bool EsActiva = Request.Form[$"docUpdates.EsActiva{suf}{slot}"].Any(v => v == "true" || v == "on"); if (EsActiva) set.Add($"{certKey}{slot}"); }
            doc.CertsBloqueados = string.Join(",", set);
        }
        private string CapitalizarCert(string k) => k switch { "ori" => "Origen", "fit" => "Fitosanitario", "san" => "Sanitario", "cap" => "Captura", "coa" => "Coa", "dt" => "Dt", "cod" => "Codaut", "cla" => "Clave", "nep" => "Neppex", _ => "" };

        public async Task<IActionResult> OnPostUpdateMatrizAsync(int IdOperacion, bool MatrizPresentada, IFormFile? EvidenciaMatriz, IFormFile? EvidenciaEnvioNaviera, string? NumeroBL, IFormFile? ArchivoBL)
        {
            var op = await _context.Operaciones.Include(o => o.OperacionesDocumentales).FirstOrDefaultAsync(o => o.Id == IdOperacion);
            if (op != null)
            {
                var docDb = op.OperacionesDocumentales.OrderBy(x => x.Id).FirstOrDefault();
                if (docDb == null) { docDb = new OperacionesDocumentale { FechaCreacion = DateTime.Now, UsuarioCreador = User.Identity?.Name ?? "Sistema", Activo = true }; op.OperacionesDocumentales.Add(docDb); }
                docDb.MatrizPresentada = MatrizPresentada;
                if (!string.IsNullOrWhiteSpace(NumeroBL)) docDb.NumeroBL = NumeroBL.Trim();
                if (Request.Form.ContainsKey("docUpdates.LogMatriz")) docDb.LogMatriz = DocumentalHelpers.SanitizarLogHtml(Request.Form["docUpdates.LogMatriz"].FirstOrDefault());

                // Checkboxes: si el marcador llegó, se toma el estado actual de la lista
                // (incluye el caso de "todos desmarcados", que un checkbox solo no reporta).
                // Mismo catálogo y reglas que Detalle (EmisionBlHelper).
                if (Request.Form.ContainsKey("TipoEmisionBlMarker"))
                {
                    var emisionBl = AtilsonCargoSpa.Helpers.EmisionBlHelper.LeerFormulario(Request.Form);
                    var errEmisionBl = AtilsonCargoSpa.Helpers.EmisionBlHelper.Validar(emisionBl, tipoObligatorio: true);
                    if (errEmisionBl != null)
                    {
                        if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = false, message = errEmisionBl });
                        TempData["ErrorMsg"] = errEmisionBl;
                        return RedirectToPage();
                    }
                    AtilsonCargoSpa.Helpers.EmisionBlHelper.Aplicar(op, emisionBl);
                }

                string uploadsFolder = Path.Combine(_env.WebRootPath, "uploads", "evidencias");
                if (!Directory.Exists(uploadsFolder)) Directory.CreateDirectory(uploadsFolder);
                if (EvidenciaMatriz != null && EvidenciaMatriz.Length > 0) { string uNameMatriz = $"{op.Id}_Matriz_{DateTime.Now.Ticks}_{Path.GetFileName(EvidenciaMatriz.FileName).Replace(" ", "_")}"; using (var stream = new FileStream(Path.Combine(uploadsFolder, uNameMatriz), FileMode.Create)) await EvidenciaMatriz.CopyToAsync(stream); docDb.EvidenciaMatriz = $"/uploads/evidencias/{uNameMatriz}"; }
                if (EvidenciaEnvioNaviera != null && EvidenciaEnvioNaviera.Length > 0) { string uNameEnvio = $"{op.Id}_EnvioNaviera_{DateTime.Now.Ticks}_{Path.GetFileName(EvidenciaEnvioNaviera.FileName).Replace(" ", "_")}"; using (var stream = new FileStream(Path.Combine(uploadsFolder, uNameEnvio), FileMode.Create)) await EvidenciaEnvioNaviera.CopyToAsync(stream); }
                if (ArchivoBL != null && ArchivoBL.Length > 0) { string uNameBL = $"{op.Id}_BL_{DateTime.Now.Ticks}_{Path.GetFileName(ArchivoBL.FileName).Replace(" ", "_")}"; using (var stream = new FileStream(Path.Combine(uploadsFolder, uNameBL), FileMode.Create)) await ArchivoBL.CopyToAsync(stream); docDb.RutaBL = $"/uploads/evidencias/{uNameBL}"; }

                op.FechaModificacion = DateTime.Now; op.UsuarioModificador = User.Identity?.Name ?? "Sistema";
                RegistrarHito(op, "DOCUMENTAL", $"Matriz actualizada — Presentada: {(MatrizPresentada ? "✓ Confirmada" : "Pendiente")} | B/L: {NumeroBL ?? "-"}");
                op.CorreoClienteEnviado = false;

                await _context.SaveChangesAsync();
                await SincronizarTodaOperacionAFinanzasAsync(IdOperacion);

                if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = true });
                TempData["SuccessMsg"] = "Documentación de Matriz y B/L actualizada correctamente.";
            }
            return RedirectToPage();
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
        public async Task<IActionResult> OnPostUpdateLarAsync(int IdOperacion, int? IdUnidadTecnica, string? EstadoLar, DateTime? LateArrival, DateTime? ElarDate, bool ContenedorIngresado, DateTime? LlegadaPuertoReal, IFormFile? EvidenciaLar)
        {
            var op = await _context.Operaciones.Include(o => o.ExtracostosOperacions).Include(o => o.OperacionesTerrestres).Include(o => o.Unidadestecnicas).FirstOrDefaultAsync(o => o.Id == IdOperacion);
            if (op != null)
            {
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
                await SincronizarTodaOperacionAFinanzasAsync(IdOperacion);

                if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = true });
                TempData["SuccessMsg"] = "Gestión de Late Arrival registrada. Si fue autorizado, se notificó a Finanzas.";
            }
            return RedirectToPage();
        }

        // Registro único por booking (no por contenedor, decisión confirmada) de
        // Roleo o Cancelación/No Show a nivel Marítimo. Genera automáticamente un
        // extracosto etiquetado como Marítimo, con monto en 0 para que Finanzas lo
        // valorice — mismo patrón que ya se usa para LAR.
        public async Task<IActionResult> OnPostRegistrarRoleoCancelacionAsync(
    int idOperacion, int? idUnidadTecnica, string tipo, string? penalidadOverride, string? comentario,
    int cantidadContenedoresAfectados,
    string? nuevaNave, DateTime? nuevoEtd, DateTime? nuevoEta, DateTime? nuevoStacking, DateTime? nuevoCierreDocumental,
    bool datosNuevosPendientes)
        {
            if (!RecargoNavieraHelper.TipoRegistroValido(tipo))
                return new JsonResult(new { success = false, message = "Tipo no reconocido." });

            var op = await _context.Operaciones
                .Include(o => o.ExtracostosOperacions)
                .Include(o => o.IdNavieraNavigation)
                .FirstOrDefaultAsync(o => o.Id == idOperacion);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });

            string usuario = User.Identity?.Name ?? "Operaciones";
            var (sugerida, dias) = CalcularPenalidadSugerida(op.IdNavieraNavigation, op.EtdPol, op.TipoTarifaMaritima);

            // Si la ejecutiva no fuerza un valor, se respeta la sugerencia automática
            // del sistema; si la fuerza (SI/NO), queda como decisión manual registrada.
            string penalidadFinal = !string.IsNullOrWhiteSpace(penalidadOverride) && penalidadOverride != "AUTOMATICO"
                ? penalidadOverride
                : (sugerida ? "SI" : "NO");

            // nov-2026: monto desde la tarifa de Comercial (Roleo / Cancelación / No-Show).
            bool dentroDelPlazo = dias.HasValue && dias.Value <= (op.IdNavieraNavigation?.DiasPenalidadRoleo ?? 7);
            var tarifaPenalidad = await RecargoNavieraHelper.SugerirPenalidadAsync(_context, op.IdNaviera, RecargoNavieraHelper.GrupoPenalidad(tipo, dentroDelPlazo));
            string monedaPenalidad = tarifaPenalidad?.Moneda ?? "USD";
            // Cancelación y No Show no modifican nave/ETD ni esperan itinerario.
            if (tipo != "ROLEO")
            {
                datosNuevosPendientes = false;
                nuevaNave = null; nuevoEtd = null; nuevoEta = null;
                nuevoStacking = null; nuevoCierreDocumental = null;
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
                MontoPenalidadUnitarioUsd = tarifaPenalidad?.Monto ?? op.IdNavieraNavigation?.MontoPenalidadRoleoUsd,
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

            // Si ya se conoce el nuevo itinerario, se actualiza la operación de una
            // vez (mismos campos que usa el resto del sistema: Nave/EtdPol/EtaPod/
            // FechaStacking/CutOffMatriz) — así el resto de pestañas (alertas,
            // Gest. LAR, etc.) quedan sincronizadas sin trabajo adicional.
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

            RegistrarHito(op, "MARITIMO", $"{nombreTipo} registrado — {textoPenalidad}{textoDias}" + (datosNuevosPendientes ? " | Nuevo itinerario PENDIENTE de confirmar." : $" | Nueva nave: {nuevaNave ?? "-"}"));

            await _context.SaveChangesAsync();
            await SincronizarTodaOperacionAFinanzasAsync(idOperacion);
            if (!datosNuevosPendientes)
                await AtilsonCargoSpa.Services.FechasNave.DesdeBookingAsync(_context, op, fotoNaveRoleo, User.Identity?.Name ?? "Sistema", $"roleo {op.NumeroBooking}");

            return new JsonResult(new
            {
                success = true,
                idRegistro = registro.Id,
                penalidadSugerida = sugerida,
                penalidadConfirmada = penalidadFinal,
                dias,
                fecha = registro.FechaCreacion.ToString("dd/MM/yyyy HH:mm")
            });
        }

        // Permite completar después el itinerario cuando se guardó "pendiente".
        public async Task<IActionResult> OnPostConfirmarItinerarioRoleoAsync(
            int idRegistro, string? nuevaNave, DateTime? nuevoEtd, DateTime? nuevoEta, DateTime? nuevoStacking, DateTime? nuevoCierreDocumental)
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
            if (op != null) await SincronizarTodaOperacionAFinanzasAsync(op.Id);
            if (op != null && fotoNaveRoleo != null)
                await AtilsonCargoSpa.Services.FechasNave.DesdeBookingAsync(_context, op, fotoNaveRoleo, User.Identity?.Name ?? "Sistema", $"roleo {op.NumeroBooking}");

            return new JsonResult(new { success = true });
        }

        // Permite confirmar la penalidad más adelante (cuando la ejecutiva la
        // marcó "Por determinar" al momento del registro). Actualiza también el
        // extracosto ya creado, sin duplicarlo.
        public async Task<IActionResult> OnPostActualizarPenalidadRoleoAsync(int idRegistro, string penalidad)
        {
            var registro = await _context.RoleosCancelaciones
                .Include(r => r.IdOperacionNavigation).ThenInclude(op => op.ExtracostosOperacions)
                .FirstOrDefaultAsync(r => r.Id == idRegistro);
            if (registro == null) return new JsonResult(new { success = false, message = "Registro no encontrado." });

            registro.PenalidadConfirmada = penalidad;
            var op = registro.IdOperacionNavigation;
            // Sin monto guardado: la tarifa de Comercial (nov-2026).
            if (penalidad == "SI" && !registro.MontoPenalidadUnitarioUsd.HasValue && op != null)
            {
                var navPen = await _context.Navieras.AsNoTracking().FirstOrDefaultAsync(n => n.Id == op.IdNaviera);
                bool dentro = registro.DiasAnticipacion.HasValue && registro.DiasAnticipacion.Value <= (navPen?.DiasPenalidadRoleo ?? 7);
                var tarifaPen = await RecargoNavieraHelper.SugerirPenalidadAsync(_context, op.IdNaviera, RecargoNavieraHelper.GrupoPenalidad(registro.Tipo, dentro));
                registro.MontoPenalidadUnitarioUsd = tarifaPen?.Monto ?? navPen?.MontoPenalidadRoleoUsd;
            }

            if (op != null)
            {
                string nombreTipo = RecargoNavieraHelper.NombreExtracostoPenalidad(registro.Tipo);
                string textoPenalidad = penalidad switch { "SI" => "CON penalidad.", "NO" => "SIN penalidad.", _ => "Penalidad por determinar." };
                decimal montoTotal = 0;
                if (penalidad == "SI" && registro.MontoPenalidadUnitarioUsd.HasValue)
                    montoTotal = registro.MontoPenalidadUnitarioUsd.Value * registro.CantidadContenedoresAfectados;

                // Ubica el extracosto que se creó junto con este registro (mismo tipo, misma fecha aprox.)
                var extracosto = op.ExtracostosOperacions
                    .Where(e => e.TipoCosto == nombreTipo)
                    .FirstOrDefault(e => Math.Abs((e.FechaCreacion - registro.FechaCreacion).TotalMinutes) < 5);

                if (extracosto != null)
                {
                    extracosto.Monto = montoTotal;
                    extracosto.Motivo = $"{textoPenalidad} — {registro.CantidadContenedoresAfectados} contenedor(es) afectado(s).{(string.IsNullOrWhiteSpace(registro.Comentario) ? "" : $" {registro.Comentario}")}";
                }

                RegistrarHito(op, "MARITIMO", $"{nombreTipo}: penalidad actualizada — {textoPenalidad}");
                await SincronizarTodaOperacionAFinanzasAsync(op.Id);
            }

            await _context.SaveChangesAsync();
            return new JsonResult(new { success = true, penalidad = registro.PenalidadConfirmada });
        }

        public async Task<IActionResult> OnPostToggleIngresoAsync(int id, bool ingresado, int? idUnidadTecnica)
        {
            if (idUnidadTecnica.HasValue)
            {
                var unidad = await _context.Unidadestecnicas.FindAsync(idUnidadTecnica.Value);
                if (unidad == null || unidad.IdOperacion != id) return new JsonResult(new { success = false });
                unidad.ContenedorIngresado = ingresado;
                unidad.FechaModificacion = DateTime.Now;
                unidad.UsuarioModificador = User.Identity?.Name ?? "Sistema";
                await _context.SaveChangesAsync();
                return new JsonResult(new { success = true });
            }

            var operacion = await _context.Operaciones.FindAsync(id);
            if (operacion != null) { operacion.ContenedorIngresado = ingresado; operacion.FechaModificacion = DateTime.Now; await _context.SaveChangesAsync(); return new JsonResult(new { success = true }); }
            return new JsonResult(new { success = false });
        }

        public async Task<IActionResult> OnPostUpdateWorkflowAsync(int id, int? idUnidadTecnica, string estado, DateTime? fechaAsociada)
        {
            var operacion = await _context.Operaciones
                .Include(o => o.ExtracostosOperacions)
                .Include(o => o.OperacionesTerrestres)
                .Include(o => o.Unidadestecnicas)
                .FirstOrDefaultAsync(o => o.Id == id);
            if (operacion == null) return new JsonResult(new { success = false });

            string contenedorLabel;
            if (idUnidadTecnica.HasValue)
            {
                var unidad = operacion.Unidadestecnicas.FirstOrDefault(u => u.Id == idUnidadTecnica.Value);
                if (unidad == null) return new JsonResult(new { success = false, message = "Contenedor no encontrado." });
                unidad.Estado = estado;
                unidad.FechaModificacion = DateTime.Now;
                unidad.UsuarioModificador = User.Identity?.Name ?? "Sistema";
                contenedorLabel = unidad.NroContenedor ?? $"U{unidad.Id}";
            }
            else
            {
                operacion.EstadoWorkflow = estado;
                contenedorLabel = operacion.NumeroContenedor ?? "1° Contenedor";
            }

            // Los estados con fecha/hora (Arribado a Planta, Salida de Planta, En Puerto,
            // Entregado a Stacking) escriben en la MISMA fila de OperacionesTerrestre que
            // usa "Finalizar Servicio" para calcular sobreestadía — así ese cálculo queda
            // pre-cargado con lo que Operaciones ya registró aquí, por contenedor.
            if (fechaAsociada.HasValue)
            {
                var terr = operacion.OperacionesTerrestres.FirstOrDefault(x => x.IdUnidadTecnica == idUnidadTecnica);
                if (terr == null)
                {
                    terr = new OperacionesTerrestre { IdOperacion = operacion.Id, IdUnidadTecnica = idUnidadTecnica, FechaCreacion = DateTime.Now, UsuarioCreador = User.Identity?.Name ?? "Sistema", Activo = true };
                    operacion.OperacionesTerrestres.Add(terr);
                }
                if (estado.Contains("Arribado a Planta")) terr.LlegadaPlanta = fechaAsociada;
                else if (estado.Contains("Salida de Planta")) terr.SalidaPlanta = fechaAsociada;
                else if (estado.Contains("En Puerto")) terr.LlegadaPuerto = fechaAsociada.Value;
                else if (estado.Contains("Entregado a Stacking")) terr.SalidaPuerto = fechaAsociada;
            }

            if (estado.ToUpper().Contains("CANCELADO"))
            {
                bool existeCosto = operacion.ExtracostosOperacions.Any(e => e.TipoCosto.Contains("Cancelación") && e.Motivo.Contains(contenedorLabel));
                if (!existeCosto)
                {
                    operacion.ExtracostosOperacions.Add(new ExtracostosOperacion { TipoCosto = "Cancelación / Roleo Reserva", Motivo = $"[{contenedorLabel}] Operación cancelada desde el panel operativo. Revisar posibles multas o cobro de falso flete.", Monto = 0, Moneda = "USD", Evidencia = "Alerta generada por el sistema", FechaCreacion = DateTime.Now, UsuarioCreador = User.Identity?.Name ?? "Sistema" });
                }
            }

            // Hitos del ciclo de cierre en destino (Arribado → Retirado → Vacío
            // Devuelto): cada uno guarda su fecha REAL (la que ingresó el
            // operador en el prompt del dropdown, no necesariamente "ahora
            // mismo") junto con quién y cuándo quedó registrado. No se
            // sobreescribe si ya estaba guardado, para no perder el dato real
            // si alguien repite el clic. El fallback a DateTime.Now es solo una
            // red de seguridad — el dropdown ya obliga a ingresar la fecha.
            string usuarioHito = User.Identity?.Name ?? "Sistema";
            if (estado == "Arribado")
            {
                if (idUnidadTecnica.HasValue)
                {
                    var unidadArribo = operacion.Unidadestecnicas.FirstOrDefault(u => u.Id == idUnidadTecnica.Value);
                    if (unidadArribo != null && !unidadArribo.FechaArriboDestino.HasValue)
                    {
                        unidadArribo.FechaArriboDestino = fechaAsociada ?? DateTime.Now;
                        unidadArribo.UsuarioArriboDestino = usuarioHito;
                    }
                }
                else if (!operacion.FechaArriboDestino.HasValue)
                {
                    operacion.FechaArriboDestino = fechaAsociada ?? DateTime.Now;
                    operacion.UsuarioArriboDestino = usuarioHito;
                }
            }
            else if (estado == "Contenedor Retirado")
            {
                if (idUnidadTecnica.HasValue)
                {
                    var unidadRetiro = operacion.Unidadestecnicas.FirstOrDefault(u => u.Id == idUnidadTecnica.Value);
                    if (unidadRetiro != null && !unidadRetiro.FechaRetiroDestino.HasValue)
                    {
                        unidadRetiro.FechaRetiroDestino = fechaAsociada ?? DateTime.Now;
                        unidadRetiro.UsuarioRetiroDestino = usuarioHito;
                    }
                }
                else if (!operacion.FechaRetiroDestino.HasValue)
                {
                    operacion.FechaRetiroDestino = fechaAsociada ?? DateTime.Now;
                    operacion.UsuarioRetiroDestino = usuarioHito;
                }
            }
            else if (estado == "Vacío Devuelto")
            {
                if (idUnidadTecnica.HasValue)
                {
                    var unidadDevol = operacion.Unidadestecnicas.FirstOrDefault(u => u.Id == idUnidadTecnica.Value);
                    if (unidadDevol != null && !unidadDevol.FechaDevolucionVacio.HasValue)
                    {
                        unidadDevol.FechaDevolucionVacio = fechaAsociada ?? DateTime.Now;
                        unidadDevol.UsuarioDevolucionVacio = usuarioHito;
                    }
                }
                else if (!operacion.FechaDevolucionVacio.HasValue)
                {
                    operacion.FechaDevolucionVacio = fechaAsociada ?? DateTime.Now;
                    operacion.UsuarioDevolucionVacio = usuarioHito;
                }
            }

            RegistrarHito(operacion, "GENERAL", $"Estado ({contenedorLabel}) cambiado a: {estado}" + (fechaAsociada.HasValue ? $" — Fecha evento: {fechaAsociada.Value:dd/MM/yyyy HH:mm}" : "") + (estado == "Vacío Devuelto" ? " — Ciclo logístico cerrado." : ""));
            operacion.FechaModificacion = DateTime.Now; operacion.CorreoClienteEnviado = false;

            await _context.SaveChangesAsync();
            await SincronizarTodaOperacionAFinanzasAsync(id);

            return new JsonResult(new { success = true });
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
                return RedirectToPage();
            }
            var opCosto = await _context.Operaciones.FindAsync(id);
            if (opCosto != null) RegistrarHito(opCosto, "GENERAL", r.TextoHito);
            await _context.SaveChangesAsync();
            await SincronizarTodaOperacionAFinanzasAsync(id);

            if (isAjax) return new JsonResult(new { success = true, message = r.Mensaje });
            TempData["SuccessMsg"] = r.Mensaje;
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostUpdateResponsableCostoAsync(int idCosto, string responsable)
        {
            var costo = await _context.ExtracostosOperacions.FindAsync(idCosto);
            if (costo != null) { costo.Responsable = responsable; await _context.SaveChangesAsync(); return new JsonResult(new { success = true }); }
            return new JsonResult(new { success = false });
        }

        public async Task<IActionResult> OnPostUpdateGateAsync(int IdOperacion, string? GestionaGate, string? PagoGate, string? TipoGate)
        {
            var op = await _context.Operaciones.FindAsync(IdOperacion);
            if (op != null)
            {
                // Candado: una vez guardado, la pestaña queda bloqueada hasta que
                // Finanzas resuelva una Solicitud de Desbloqueo — mismo patrón que
                // los certificados documentales. Server-side también rechaza el
                // guardado si ya está bloqueada (el <fieldset disabled> del cliente
                // ya lo impide, esto es la segunda capa).
                if (op.GateBloqueado)
                {
                    if (Request.Headers["X-Requested-With"] == "XMLHttpRequest")
                        return new JsonResult(new { success = false, message = "Gate bloqueado: solicita el desbloqueo a Finanzas." });
                    TempData["ErrorMsg"] = "Gate bloqueado: solicita el desbloqueo a Finanzas.";
                    return RedirectToPage();
                }

                op.GestionaGate = GestionaGate; op.PagoGate = PagoGate; op.TipoGate = TipoGate; op.CorreoClienteEnviado = false;
                op.GateBloqueado = true;
                RegistrarHito(op, "GENERAL", $"Gate guardado y bloqueado — Tipo: {TipoGate ?? "-"} | Gestiona: {GestionaGate ?? "-"} | Pago: {PagoGate ?? "-"}");
                await _context.SaveChangesAsync();
                await SincronizarTodaOperacionAFinanzasAsync(IdOperacion);
                await SincronizarResponsabilidadGateAsync(IdOperacion, GestionaGate, PagoGate);

                if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = true });
                TempData["SuccessMsg"] = "Configuración de Gate guardada y bloqueada con éxito.";
            }
            else if (Request.Headers["X-Requested-With"] == "XMLHttpRequest") return new JsonResult(new { success = false, message = "Operación no encontrada" });
            return RedirectToPage();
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

            // Un único IdProveedor en la fila: se prioriza el que venga informado
            // desde la sección Retiro (suele definirse más tarde, ya con el depósito
            // real confirmado); si no viene, se usa el de Ingreso.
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
            return RedirectToPage();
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
            catch (Exception ex) { _logger.LogError(ex, "Error no controlado en {Clase}", nameof(IndexModel)); return new JsonResult(new { success = false, message = ex.Message }); }
        }

        // 18-nov: previsualización del correo «Aviso de servicio finalizado» con los mismos datos
        // del formulario (sin guardar nada).
        public async Task<IActionResult> OnPostPrevisualizarAvisoFinalizadoAsync(int id, int? idUnidadTecnica, DateTime? LlegadaPlanta, DateTime? SalidaPlanta, DateTime? LlegadaPuerto, DateTime? SalidaPuerto, string? correoCliente)
        {
            var op = await _context.Operaciones.AsNoTracking().Include(o => o.OperacionesTerrestres).Include(o => o.Unidadestecnicas).Include(o => o.IdClienteNavigation)
                .Include(o => o.IdPuertoOrigenNavigation).Include(o => o.IdNavieraNavigation).FirstOrDefaultAsync(o => o.Id == id);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });
            var nombresAdjuntos = Request.Form.Files.Where(f => f.Name == "AdjuntosAviso" && f.Length > 0).Select(f => Path.GetFileName(f.FileName)).ToList();
            var (asunto, html) = AvisoServicioFinalizado.Construir(op, idUnidadTecnica, LlegadaPlanta, SalidaPlanta, LlegadaPuerto, SalidaPuerto, nombresAdjuntos);
            return new JsonResult(new { success = true, asunto, html, para = correoCliente ?? op.IdClienteNavigation?.Correo ?? "" });
        }

        public async Task<IActionResult> OnPostFinalizarServicioAsync(int id, int? idUnidadTecnica, DateTime? LlegadaPlanta, DateTime? SalidaPlanta, DateTime? LlegadaPuerto, DateTime? SalidaPuerto, string? ResponsableLar, bool SorteoEscaner, IFormFile? EvidenciaEscaner, string? correoCliente)
        {
            var op = await _context.Operaciones.Include(o => o.OperacionesTerrestres).Include(o => o.ExtracostosOperacions).Include(o => o.Unidadestecnicas).Include(o => o.IdClienteNavigation).FirstOrDefaultAsync(o => o.Id == id);
            if (op == null) return NotFound();

            // Contenedor sobre el que se finaliza el servicio: null = principal (Operacione),
            // con valor = esa Unidadestecnica. Tiempos planta/puerto siempre por contenedor;
            // extracostos de sobreestadía y LAR se agrupan a nivel booking (decisión confirmada).
            Unidadestecnica? unidad = idUnidadTecnica.HasValue
                ? op.Unidadestecnicas.FirstOrDefault(u => u.Id == idUnidadTecnica.Value)
                : null;
            string contenedorLabel = idUnidadTecnica.HasValue
                ? (unidad?.NroContenedor ?? $"U{idUnidadTecnica}")
                : (op.NumeroContenedor ?? "1° Contenedor");

            // Antes esto siempre buscaba/creaba la fila del contenedor PRINCIPAL
            // (IdUnidadTecnica == null) sin importar para qué contenedor se estaba
            // finalizando el servicio — por eso los tiempos de un contenedor
            // adicional nunca quedaban donde el cálculo de sobreestadía los espera.
            var terr = op.OperacionesTerrestres.FirstOrDefault(x => x.IdUnidadTecnica == idUnidadTecnica);
            if (terr == null)
            {
                terr = new OperacionesTerrestre { IdOperacion = op.Id, IdUnidadTecnica = idUnidadTecnica, FechaCreacion = DateTime.Now, UsuarioCreador = User.Identity?.Name ?? "Sistema", Activo = true };
                op.OperacionesTerrestres.Add(terr);
            }
            if (LlegadaPlanta.HasValue) terr.LlegadaPlanta = LlegadaPlanta;
            if (SalidaPlanta.HasValue) terr.SalidaPlanta = SalidaPlanta;
            if (LlegadaPuerto.HasValue) terr.LlegadaPuerto = LlegadaPuerto;
            if (SalidaPuerto.HasValue) terr.SalidaPuerto = SalidaPuerto;
            terr.SorteoEscaner = SorteoEscaner;

            // Cultura invariante: con el servidor en es-CL "7.5" se leía como 75 horas.
            static bool LeerHoras(string? t, out double h) => double.TryParse((t ?? "").Trim().Replace(',', '.'),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out h);
            double horasLibresPlanta = 7; if (LeerHoras(Request.Form["HorasLibresPlanta"], out double hp)) horasLibresPlanta = hp;
            double horasLibresPuerto = 3; if (LeerHoras(Request.Form["HorasLibresPuerto"], out double hpu)) horasLibresPuerto = hpu;

            // 18-nov: una sola sobreestadía por contenedor y tipo. Si el servicio se finaliza otra
            // vez, se actualiza la que ya existe (antes se duplicaba la línea en Finanzas). Si
            // Operaciones ya la reportó con su valor, no se agrega otra en $0.
            void AsegurarSobreestadia(string tipoCosto, string mensaje)
            {
                var existentes = op.ExtracostosOperacions.Where(e => e.TipoCosto == tipoCosto).ToList();
                bool unSoloContenedor = op.Unidadestecnicas.Count == 0;
                // Con un solo contenedor cualquier sobreestadía del mismo tipo es la de ese contenedor
                // (aunque el N° de contenedor haya cambiado entre un cierre y otro).
                var mismaUnidad = existentes.FirstOrDefault(e => (e.Motivo ?? "").StartsWith($"[{contenedorLabel}]"))
                                  ?? (unSoloContenedor ? existentes.OrderByDescending(e => e.Monto).FirstOrDefault() : null);
                if (mismaUnidad != null) { if (mismaUnidad.Monto == 0) mismaUnidad.Motivo = mensaje; return; }
                op.ExtracostosOperacions.Add(new ExtracostosOperacion { TipoCosto = tipoCosto, Motivo = mensaje, Monto = 0, Moneda = "USD", Evidencia = "Generado por sistema interno", FechaCreacion = DateTime.Now, UsuarioCreador = User.Identity?.Name ?? "Sistema" });
            }
            if (LlegadaPlanta.HasValue && SalidaPlanta.HasValue) { var diff = SalidaPlanta.Value - LlegadaPlanta.Value; if (diff.TotalHours > horasLibresPlanta) { string m = $"[{contenedorLabel}] Camión en planta desde {LlegadaPlanta.Value:HH:mm} hasta {SalidaPlanta.Value:HH:mm}. Total espera: {diff.TotalHours:0.1} hrs. (Límite {horasLibresPlanta}h)"; AsegurarSobreestadia("Sobreestadía Planta", m); } }
            // 18-nov: los tiempos en puerto ya no son obligatorios.
            if (LlegadaPuerto.HasValue && SalidaPuerto.HasValue) { var diffPuerto = SalidaPuerto.Value - LlegadaPuerto.Value; if (diffPuerto.TotalHours > horasLibresPuerto) { string m = $"[{contenedorLabel}] Camión en puerto desde {LlegadaPuerto.Value:HH:mm} hasta {SalidaPuerto.Value:HH:mm}. Total espera: {diffPuerto.TotalHours:0.1} hrs. (Límite {horasLibresPuerto}h)"; AsegurarSobreestadia("Sobreestadía Puerto", m); } }

            DateTime? cutOff = idUnidadTecnica.HasValue
                ? (unidad?.ElarDate ?? unidad?.LateArrival ?? op.CutOffMatriz)
                : (op.ElarDate ?? op.LateArrival ?? op.CutOffMatriz);
            bool huboLar = cutOff.HasValue && LlegadaPuerto.HasValue && LlegadaPuerto.Value > cutOff.Value;
            if (huboLar)
            {
                if (unidad != null) unidad.EstadoLar = "INGRESADO CON LAR"; else op.EstadoLar = "INGRESADO CON LAR";
                string m = $"[{contenedorLabel}] Ingreso a puerto {LlegadaPuerto:dd/MM HH:mm}, superando el Cut-Off. Criterio: {ResponsableLar}";
                // Un cobro de Late Arrival por contenedor (nov-2026), con la tarifa Dry/Reefer del contenedor.
                await RecargoNavieraHelper.AsegurarLateArrivalAsync(_context, op, idUnidadTecnica,
                    $"Ingreso a puerto {LlegadaPuerto:dd/MM HH:mm}, superando el Cut-Off. Criterio: {ResponsableLar}",
                    "Generado automáticamente por hora de acceso", User.Identity?.Name ?? "Sistema");
            }
            if (unidad != null) unidad.ContenedorIngresado = true; else op.ContenedorIngresado = true;

            if (SorteoEscaner) { string pathEvidencia = "Pendiente de subir"; if (EvidenciaEscaner != null && EvidenciaEscaner.Length > 0) { string uploadsFolder = Path.Combine(_env.WebRootPath, "uploads", "evidencias"); if (!Directory.Exists(uploadsFolder)) Directory.CreateDirectory(uploadsFolder); string uName = $"{id}_Escaner_{DateTime.Now.Ticks}_{Path.GetFileName(EvidenciaEscaner.FileName).Replace(" ", "_")}"; using (var stream = new FileStream(Path.Combine(uploadsFolder, uName), FileMode.Create)) { await EvidenciaEscaner.CopyToAsync(stream); } pathEvidencia = $"/uploads/evidencias/{uName}"; } op.ExtracostosOperacions.Add(new ExtracostosOperacion { TipoCosto = "Escáner de Aduana", Motivo = $"[{contenedorLabel}] Unidad seleccionada aleatoriamente para aforo.", Monto = 0, Moneda = "USD", Evidencia = pathEvidencia, FechaCreacion = DateTime.Now, UsuarioCreador = User.Identity?.Name ?? "Sistema" }); }
            RegistrarHito(op, "GENERAL", $"Servicio finalizado ({contenedorLabel}) — Llegada Puerto: {(LlegadaPuerto.HasValue ? LlegadaPuerto.Value.ToString("dd/MM HH:mm") : "no informada")} | LAR: {(huboLar ? "Sí" : "No")} | Escáner: {(SorteoEscaner ? "Sí" : "No")}");
            op.EstadoWorkflow = "Entregado a Stacking"; op.FechaModificacion = DateTime.Now; op.CorreoClienteEnviado = false;

            await _context.SaveChangesAsync();
            await SincronizarTodaOperacionAFinanzasAsync(id);

            // 18-nov: el aviso al cliente ahora sí se envía (antes el correo se pedía pero no salía),
            // con uno o varios archivos adjuntos. Un error de correo no deshace el cierre.
            string avisoCorreo = "";
            string? destinoAviso = correoCliente?.Trim();
            if (!string.IsNullOrWhiteSpace(destinoAviso))
            {
                try
                {
                    var adjuntosAviso = new List<(string NombreArchivo, byte[] Contenido, string TipoMime)>();
                    foreach (var f in Request.Form.Files.Where(f => f.Name == "AdjuntosAviso" && f.Length > 0).Take(10))
                    {
                        if (f.Length > 10 * 1024 * 1024) continue;
                        using var ms = new MemoryStream();
                        await f.CopyToAsync(ms);
                        adjuntosAviso.Add((Path.GetFileName(f.FileName), ms.ToArray(), string.IsNullOrWhiteSpace(f.ContentType) ? "application/octet-stream" : f.ContentType));
                    }
                    var opAviso = await _context.Operaciones.AsNoTracking().Include(o => o.OperacionesTerrestres).Include(o => o.Unidadestecnicas).Include(o => o.IdClienteNavigation)
                        .Include(o => o.IdPuertoOrigenNavigation).Include(o => o.IdNavieraNavigation).FirstAsync(o => o.Id == id);
                    var (asuntoAviso, htmlAviso) = AvisoServicioFinalizado.Construir(opAviso, idUnidadTecnica, LlegadaPlanta, SalidaPlanta, LlegadaPuerto, SalidaPuerto, adjuntosAviso.Select(a => a.NombreArchivo).ToList());
                    await _emailService.EnviarCorreoAsync(destinoAviso, asuntoAviso, htmlAviso, CorreoUsuarioActual(), adjuntosAviso);
                    RegistrarHito(op, "GENERAL", $"Aviso de servicio finalizado ({contenedorLabel}) enviado a {destinoAviso}" + (adjuntosAviso.Count > 0 ? $" con {adjuntosAviso.Count} adjunto(s)" : ""));
                    await _context.SaveChangesAsync();
                    avisoCorreo = $" Aviso enviado a <strong>{System.Net.WebUtility.HtmlEncode(destinoAviso)}</strong>.";
                }
                catch (Exception exAviso)
                {
                    _logger.LogError(exAviso, "No se pudo enviar el aviso de servicio finalizado de la operación {Id}", id);
                    TempData["ErrorMsg"] = "El servicio quedó finalizado, pero el aviso al cliente no se pudo enviar: " + System.Net.WebUtility.HtmlEncode(exAviso.Message);
                }
            }

            TempData["SuccessMsg"] = $"Se ha procesado el cierre físico del Booking <strong>{op.NumeroBooking}</strong> — Contenedor <strong>{contenedorLabel}</strong>.{avisoCorreo}";
            return RedirectToPage("./Index");
        }

        public TimeSpan GetTravelTime(string? planta, string? puerto)
        {
            planta = (planta ?? "").ToUpper(); puerto = (puerto ?? "").ToUpper();
            if ((planta.Contains("BUIN") || planta.Contains("PAINE")) && puerto.Contains("VALPARAISO")) return TimeSpan.FromHours(3);
            if ((planta.Contains("MELIPILLA") || planta.Contains("CALERA")) && puerto.Contains("VALPARAISO")) return new TimeSpan(2, 45, 0);
            if (planta.Contains("SAN FELIPE") && puerto.Contains("VALPARAISO")) return new TimeSpan(2, 30, 0);
            if (planta.Contains("SAN FELIPE") && puerto.Contains("SAN ANTONIO")) return new TimeSpan(3, 45, 0);
            if ((planta.Contains("BUIN") || planta.Contains("PAINE")) && puerto.Contains("SAN ANTONIO")) return new TimeSpan(2, 25, 0);
            if (planta.Contains("ROMERAL") && puerto.Contains("SAN ANTONIO")) return new TimeSpan(4, 15, 0);
            if (planta.Contains("ROMERAL") && puerto.Contains("VALPARAISO")) return TimeSpan.FromHours(4);
            return TimeSpan.FromHours(2);
        }

        // ===== Cierre por retiro de contenedor en destino =====
        // Cerrado = TODOS los contenedores del booking (principal + unidades técnicas)
        // tienen su FechaRetiroDestino registrada. Con un solo contenedor sin retirar,
        // el booking sigue activo.
        public bool OperacionCerradaPorRetiro(Operacione op)
        {
            if (op.Unidadestecnicas != null && op.Unidadestecnicas.Any())
                return op.FechaDevolucionVacio.HasValue && op.Unidadestecnicas.All(u => u.FechaDevolucionVacio.HasValue);
            return op.FechaDevolucionVacio.HasValue;
        }

        public bool PendienteGestionRetiro(Operacione op)
        {
            if (OperacionCerradaPorRetiro(op)) return false;
            bool mainPendiente = op.EstadoWorkflow == "Arribado";
            bool unidadPendiente = op.Unidadestecnicas != null && op.Unidadestecnicas.Any(u => u.Estado == "Arribado");
            return mainPendiente || unidadPendiente;
        }

        // Estado intermedio nuevo: el contenedor ya fue retirado del terminal
        // pero aún no se confirma la devolución del vacío al depósito.
        public bool PendienteDevolucionVacio(Operacione op)
        {
            if (OperacionCerradaPorRetiro(op)) return false;
            bool mainPendiente = op.EstadoWorkflow == "Contenedor Retirado";
            bool unidadPendiente = op.Unidadestecnicas != null && op.Unidadestecnicas.Any(u => u.Estado == "Contenedor Retirado");
            return mainPendiente || unidadPendiente;
        }

        public void GenerarAlertasProactivas(Operacione op, OperacionesTerrestre? t, OperacionesDocumentale? d, bool reqMar, bool reqDoc, bool reqMatriz, bool reqTerrestre, out string alertMatriz, out string alertStacking, out string alertTransporte, out string alertDhl, out string alertTransbordo, out string alertArribo, out string alertDevolucion)
        {
            alertMatriz = "";
            alertStacking = "";
            alertTransporte = "";
            alertDhl = "";
            alertTransbordo = "";
            alertArribo = "";
            alertDevolucion = "";

            DateTime now = DateTime.Now;

            string EtiquetaUnidad(OperacionesTerrestre terr)
            {
                if (!terr.IdUnidadTecnica.HasValue)
                    return AtilsonCargoSpa.Helpers.ContenedorEtiquetaHelper.EtiquetaCompleta(op.NumeroContenedor, 1);

                var unidades = (op.Unidadestecnicas ?? new List<Unidadestecnica>()).OrderBy(x => x.Id).ToList();
                int idx = unidades.FindIndex(x => x.Id == terr.IdUnidadTecnica.Value);
                if (idx < 0) return $"Contenedor U{terr.IdUnidadTecnica.Value}";
                return AtilsonCargoSpa.Helpers.ContenedorEtiquetaHelper.EtiquetaCompleta(unidades[idx].NroContenedor, idx + 2);
            }

            var terrestres = (op.OperacionesTerrestres ?? new List<OperacionesTerrestre>())
                .Where(x => x.Activo != false)
                .OrderBy(x => x.IdUnidadTecnica.HasValue ? 1 : 0)
                .ThenBy(x => x.IdUnidadTecnica)
                .ToList();
            if (!terrestres.Any() && t != null) terrestres.Add(t);

            // MATRIZ / CORTE DOCUMENTAL: una única fuente (backend).
            if (reqMatriz && (d == null || d.MatrizPresentada != true) && op.CutOffMatriz.HasValue)
            {
                TimeSpan diff = op.CutOffMatriz.Value - now;
                if (diff.TotalHours <= 24 && diff.TotalHours > 12)
                    alertMatriz = $"<div class='p-2 mb-1 rounded bg-light border-start border-3 border-info text-dark shadow-sm' style='font-size:11px;'><strong class='d-block text-info'><i class='bi bi-info-circle me-1'></i> MATRIZ DOCUMENTAL</strong> Vence en {Math.Ceiling(diff.TotalHours)} hrs ({op.CutOffMatriz.Value:dd/MM HH:mm}).</div>";
                else if (diff.TotalHours <= 12 && diff.TotalHours > 3)
                    alertMatriz = $"<div class='p-2 mb-1 rounded bg-light border-start border-3 border-warning text-dark shadow-sm' style='font-size:11px;'><strong class='d-block' style='color:#d97706;'><i class='bi bi-exclamation-triangle me-1'></i> MATRIZ DOCUMENTAL</strong> Vence en {Math.Ceiling(diff.TotalHours)} hrs ({op.CutOffMatriz.Value:dd/MM HH:mm}). Urge confirmación.</div>";
                else if (diff.TotalHours <= 3 && diff.TotalHours > 0)
                    alertMatriz = $"<div class='p-2 mb-1 rounded bg-light border-start border-3 border-danger text-dark shadow-sm' style='font-size:11px;'><strong class='d-block text-danger'><i class='bi bi-x-octagon me-1'></i> MATRIZ CRÍTICA</strong> Vence en {Math.Max(1, Math.Ceiling(diff.TotalHours))} hrs ({op.CutOffMatriz.Value:dd/MM HH:mm}).</div>";
                else if (diff.TotalHours <= 0)
                    alertMatriz = $"<div class='p-2 mb-1 rounded bg-danger bg-opacity-10 border-start border-3 border-danger text-danger shadow-sm' style='font-size:11px;'><strong class='d-block'><i class='bi bi-x-octagon-fill me-1'></i> MATRIZ VENCIDA</strong> Corte vencido el {op.CutOffMatriz.Value:dd/MM HH:mm}. Gestión urgente.</div>";
            }

            // CITACIÓN / CAMIÓN EN PLANTA: se evalúa por contenedor. De esta forma,
            // modificar la citación de una unidad secundaria también recalcula el tablero.
            if (reqTerrestre)
            {
                var avisos = new List<(double Prioridad, string Html)>();
                foreach (var terr in terrestres)
                {
                    string etiqueta = System.Net.WebUtility.HtmlEncode(EtiquetaUnidad(terr));

                    // 20-nov: si el contenedor ya avanzó (salió de planta, llegó a puerto o está marcado ING),
                    // la citación está cumplida aunque no se haya registrado la llegada a planta.
                    bool ingresadoCit = terr.IdUnidadTecnica.HasValue
                        ? op.Unidadestecnicas?.FirstOrDefault(u => u.Id == terr.IdUnidadTecnica.Value)?.ContenedorIngresado == true
                        : op.ContenedorIngresado == true;
                    bool citacionCumplida = terr.LlegadaPlanta.HasValue || terr.SalidaPlanta.HasValue || terr.LlegadaPuerto.HasValue || ingresadoCit;
                    if (terr.FechaCarga.HasValue && !citacionCumplida)
                    {
                        TimeSpan diffCarga = terr.FechaCarga.Value - now;
                        if (diffCarga.TotalHours <= 24)
                        {
                            string html;
                            if (diffCarga.TotalHours > 6)
                                html = $"<div class='alerta-informativa p-2 mb-1 rounded bg-light border-start border-3 border-info text-dark shadow-sm' style='font-size:11px;'><strong class='d-block text-info'><i class='bi bi-clock me-1'></i> CITACIÓN EN PLANTA · {etiqueta}</strong> Presentación: {terr.FechaCarga.Value:dd/MM HH:mm}. Faltan {Math.Ceiling(diffCarga.TotalHours)} hrs.</div>";
                            else if (diffCarga.TotalHours > 0)
                                html = $"<div class='p-2 mb-1 rounded bg-light border-start border-3 border-warning text-dark shadow-sm' style='font-size:11px;'><strong class='d-block' style='color:#d97706;'><i class='bi bi-truck me-1'></i> CITACIÓN PRÓXIMA · {etiqueta}</strong> Presentación: {terr.FechaCarga.Value:dd/MM HH:mm}. Faltan {Math.Max(1, Math.Ceiling(diffCarga.TotalHours))} hrs.</div>";
                            else
                                html = $"<div class='p-2 mb-1 rounded bg-danger bg-opacity-10 border-start border-3 border-danger text-danger shadow-sm' style='font-size:11px;'><strong class='d-block'><i class='bi bi-exclamation-octagon-fill me-1'></i> CITACIÓN VENCIDA · {etiqueta}</strong> Debía presentarse el {terr.FechaCarga.Value:dd/MM HH:mm} y aún no se registra llegada a planta.</div>";

                            avisos.Add((diffCarga.TotalHours, html));
                        }
                    }
                    else if (terr.LlegadaPlanta.HasValue && !terr.SalidaPlanta.HasValue)
                    {
                        TimeSpan enPlanta = now - terr.LlegadaPlanta.Value;
                        if (enPlanta.TotalMinutes >= 30)
                        {
                            string html = $"<div class='alerta-informativa p-2 mb-1 rounded bg-light border-start border-3 border-warning text-dark shadow-sm' style='font-size:11px;'><strong class='d-block' style='color:#d97706;'><i class='bi bi-truck-flatbed me-1'></i> CAMIÓN EN PLANTA · {etiqueta}</strong> Llegó a las {terr.LlegadaPlanta.Value:HH:mm}; aún no se registra salida. Tiempo: {Math.Floor(enPlanta.TotalHours)}h {enPlanta.Minutes}m.</div>";
                            avisos.Add((-enPlanta.TotalHours, html));
                        }
                    }
                }
                alertTransporte = string.Concat(avisos.OrderBy(x => x.Prioridad).Take(3).Select(x => x.Html));
            }

            // SALIDA LÍMITE HACIA PUERTO: solo en servicios con tramo terrestre.
            // Cada contenedor usa su planta vigente; no se conserva ningún cálculo anterior.
            // nov-2026: solo exportaciones (en importación el camión va del puerto a planta) y
            // con el plazo de CADA contenedor: ELAR > LAR > Cut-Off, igual que el cierre en
            // "Aviso Servicio Finalizado". Se omiten los contenedores ya ingresados a puerto.
            bool esExportacionAlerta = new[] { 1, 2, 3, 4, 5, 6, 7 }.Contains(op.IdTipoServicio ?? 0);
            if (reqMar && reqTerrestre && esExportacionAlerta)
            {
                DateTime? DeadlineContenedor(OperacionesTerrestre terrD)
                {
                    var unidadD = terrD.IdUnidadTecnica.HasValue
                        ? op.Unidadestecnicas?.FirstOrDefault(u => u.Id == terrD.IdUnidadTecnica.Value)
                        : null;
                    return unidadD != null
                        ? (unidadD.ElarDate ?? unidadD.LateArrival ?? op.ElarDate ?? op.LateArrival ?? op.CutOffMatriz)
                        : (op.ElarDate ?? op.LateArrival ?? op.CutOffMatriz);
                }
                bool YaIngresado(OperacionesTerrestre terrI)
                {
                    if (!terrI.IdUnidadTecnica.HasValue) return op.ContenedorIngresado == true;
                    return op.Unidadestecnicas?.FirstOrDefault(u => u.Id == terrI.IdUnidadTecnica.Value)?.ContenedorIngresado == true;
                }
                {
                    var avisosSalida = new List<(double Prioridad, string Html)>();
                    foreach (var terr in terrestres.Where(x => !x.SalidaPlanta.HasValue && !x.LlegadaPuerto.HasValue && !YaIngresado(x)))
                    {
                        DateTime? deadline = DeadlineContenedor(terr);
                        if (!deadline.HasValue) continue;
                        TimeSpan travelTime = GetTravelTime(terr.PlantaCarga, op.IdPuertoOrigenNavigation?.NombrePuerto);
                        DateTime maxDeparture = deadline.Value.Subtract(travelTime);
                        TimeSpan restante = maxDeparture - now;
                        if (restante.TotalHours <= 3)
                        {
                            string etiqueta = System.Net.WebUtility.HtmlEncode(EtiquetaUnidad(terr));
                            string html = restante.TotalHours <= 0
                                ? $"<div class='p-2 mb-1 rounded bg-danger bg-opacity-10 border-start border-3 border-danger text-danger shadow-sm alert-stacking' style='font-size:11px;'><strong class='d-block'><i class='bi bi-truck me-1'></i> ATRASO A PUERTO · {etiqueta}</strong> Salida límite recalculada: {maxDeparture:dd/MM HH:mm}. Riesgo de pérdida de nave.</div>"
                                : $"<div class='p-2 mb-1 rounded bg-light border-start border-3 border-warning text-dark shadow-sm alert-stacking' style='font-size:11px;'><strong class='d-block' style='color:#d97706;'><i class='bi bi-cone-striped me-1'></i> SALIDA A PUERTO · {etiqueta}</strong> Salida límite: {maxDeparture:dd/MM HH:mm} ({Math.Max(1, Math.Ceiling(restante.TotalHours))} hrs).</div>";
                            avisosSalida.Add((restante.TotalHours, html));
                        }
                    }
                    alertStacking = string.Concat(avisosSalida.OrderBy(x => x.Prioridad).Take(3).Select(x => x.Html));
                }
            }

            // ASIGNACIÓN DE TRANSPORTE: solo se muestra si no existe una alerta de
            // citación/planta más específica. Se consideran todas las unidades.
            if (string.IsNullOrEmpty(alertTransporte) && reqTerrestre && op.FechaStacking.HasValue)
            {
                var pendientes = terrestres.Where(x => string.IsNullOrWhiteSpace(x.EmpresaTransporte) && !x.AsignacionEnviada).ToList();
                if (pendientes.Any() || !terrestres.Any())
                {
                    TimeSpan diffTrans = op.FechaStacking.Value - now;
                    int cantidad = pendientes.Any() ? pendientes.Count : 1;
                    string alcance = cantidad > 1 ? $"{cantidad} contenedores sin transporte." : "Falta asignar transporte.";
                    bool solicitudesEnviadas = pendientes.Any() && pendientes.All(x => x.SolicitudEnviada);

                    if (solicitudesEnviadas)
                        alertTransporte = $"<div class='alerta-informativa p-2 mb-1 rounded bg-light border-start border-3 border-primary text-dark shadow-sm' style='font-size:11px;'><strong class='d-block text-primary'><i class='bi bi-envelope-check me-1'></i> LOGÍSTICA EN PROCESO</strong> {alcance} Solicitud enviada; esperando asignación.</div>";
                    else if (diffTrans.TotalDays <= 5 && diffTrans.TotalDays > 3)
                        alertTransporte = $"<div class='alerta-informativa p-2 mb-1 rounded bg-light border-start border-3 border-info text-dark shadow-sm' style='font-size:11px;'><strong class='d-block text-info'><i class='bi bi-truck me-1'></i> LOGÍSTICA</strong> {alcance} Faltan {Math.Ceiling(diffTrans.TotalDays)} días para Stacking.</div>";
                    else if (diffTrans.TotalDays <= 3 && diffTrans.TotalDays > 2)
                        alertTransporte = $"<div class='p-2 mb-1 rounded bg-light border-start border-3 border-warning text-dark shadow-sm' style='font-size:11px;'><strong class='d-block' style='color:#d97706;'><i class='bi bi-truck me-1'></i> ALERTA LOGÍSTICA</strong> {alcance} Faltan {Math.Ceiling(diffTrans.TotalDays)} días para Stacking.</div>";
                    else if (diffTrans.TotalDays <= 2 && diffTrans.TotalDays > 1)
                        alertTransporte = $"<div class='p-2 mb-1 rounded bg-light border-start border-3 border-danger text-dark shadow-sm' style='font-size:11px;'><strong class='d-block text-danger'><i class='bi bi-truck me-1'></i> LOGÍSTICA CRÍTICA</strong> {alcance} Menos de 48 hrs para Stacking.</div>";
                    else if (diffTrans.TotalDays <= 1 && diffTrans.TotalDays >= 0)
                        alertTransporte = $"<div class='p-2 mb-1 rounded bg-danger bg-opacity-10 border-start border-3 border-danger text-danger shadow-sm' style='font-size:11px;'><strong class='d-block'><i class='bi bi-truck me-1'></i> PELIGRO LOGÍSTICO</strong> {alcance} Stacking abre en menos de 24 hrs.</div>";
                    else if (diffTrans.TotalDays < 0)
                        alertTransporte = $"<div class='p-2 mb-1 rounded bg-danger bg-opacity-10 border-start border-3 border-danger text-danger shadow-sm' style='font-size:11px;'><strong class='d-block'><i class='bi bi-exclamation-octagon-fill me-1'></i> LOGÍSTICA VENCIDA</strong> {alcance} Stacking ya está abierto.</div>";
                }
            }

            // Documentación post-zarpe separada de Matriz para que no aparezca como
            // una segunda "Matriz" dentro del mismo panel de alertas.
            var docs = op.OperacionesDocumentales ?? new List<OperacionesDocumentale>();
            // 18-nov: la alerta se apaga cuando el Full Set ya salió: correo Full Set / DHL enviado al
            // cliente, o courier con N° de tracking (antes exigía DhlEnviadoCliente en TODAS las filas
            // documentales y ese dato no se marcaba nunca, así que la alerta no desaparecía).
            static bool FullSetEnviado(OperacionesDocumentale x) =>
                x.DhlEnviadoCliente == true
                || !string.IsNullOrWhiteSpace(x.TrackingCourier)
                || !string.IsNullOrWhiteSpace(x.TrackingDhl)
                || (x.LogFullSet ?? "").Contains("ENVIADO", StringComparison.OrdinalIgnoreCase)
                || (x.LogDhl ?? "").Contains("ENVIADO", StringComparison.OrdinalIgnoreCase);
            bool dhlPendiente = docs.Any() ? !docs.Any(FullSetEnviado) : (d == null || !FullSetEnviado(d));
            // Solo si Atilson gestiona la parte documental (el Full Set/courier es de esa pestaña).
            if (reqDoc && op.EtdPol.HasValue && dhlPendiente)
            {
                TimeSpan diffPostZarpe = now - op.EtdPol.Value;
                bool aplicaSernapesca = docs.Any(x => x.AplicaSernapesca == true) || d?.AplicaSernapesca == true;
                if (aplicaSernapesca && diffPostZarpe.TotalDays >= 3)
                    alertDhl = $"<div class='p-2 mb-1 rounded bg-light border-start border-3 border-warning text-dark shadow-sm' style='font-size:11px;'><strong class='d-block' style='color:#d97706;'><i class='bi bi-send-exclamation me-1'></i> DOCUMENTOS POST-ZARPE</strong> Han pasado {diffPostZarpe.Days} días desde el zarpe. Urge gestión con AGA / envío correspondiente.</div>";
                else if (!aplicaSernapesca && diffPostZarpe.TotalDays >= 5)
                    alertDhl = $"<div class='p-2 mb-1 rounded bg-light border-start border-3 border-warning text-dark shadow-sm' style='font-size:11px;'><strong class='d-block' style='color:#d97706;'><i class='bi bi-send-exclamation me-1'></i> DOCUMENTOS POST-ZARPE</strong> Han pasado {diffPostZarpe.Days} días desde el zarpe. Enviar Full Set al cliente.</div>";
            }

            if (reqMar && !string.IsNullOrWhiteSpace(op.Transbordo))
            {
                var trans = op.GestionTransbordo;
                string estadoTr = AtilsonCargoSpa.Helpers.TransbordoHelpers.EstadoTransbordo(trans);
                var limiteTr = AtilsonCargoSpa.Helpers.TransbordoHelpers.FechaLimite(trans);
                if (estadoTr == "CRITICO" && limiteTr.HasValue)
                {
                    int diasRest = Math.Max(0, (int)Math.Ceiling((limiteTr.Value - now).TotalDays));
                    string transbordoSeguro = System.Net.WebUtility.HtmlEncode(op.Transbordo);
                    alertTransbordo = $"<div class='p-2 mb-1 rounded bg-light border-start border-3 border-warning text-dark shadow-sm' style='font-size:11px;'><strong class='d-block' style='color:#d97706;'><i class='bi bi-arrow-left-right me-1'></i> TRANSBORDO</strong> Quedan {diasRest} día(s) para gestionar la nueva nave en {transbordoSeguro}.</div>";
                }
                else if (estadoTr == "VENCIDO")
                {
                    string transbordoSeguro = System.Net.WebUtility.HtmlEncode(op.Transbordo);
                    alertTransbordo = $"<div class='p-2 mb-1 rounded bg-danger bg-opacity-10 border-start border-3 border-danger text-danger shadow-sm' style='font-size:11px;'><strong class='d-block'><i class='bi bi-exclamation-octagon-fill me-1'></i> TRANSBORDO VENCIDO</strong> Plazo en {transbordoSeguro} superado sin nueva nave confirmada.</div>";
                }
            }

            if (PendienteGestionRetiro(op))
                alertArribo = $"<div class='p-2 mb-1 rounded bg-light border-start border-3 border-success text-dark shadow-sm' style='font-size:11px;'><strong class='d-block text-success'><i class='bi bi-box-seam me-1'></i> RETIRO PENDIENTE</strong> El contenedor arribó a destino. Gestionar retiro con el cliente y marcar \"Contenedor Retirado\".</div>";

            if (PendienteDevolucionVacio(op))
                alertDevolucion = $"<div class='p-2 mb-1 rounded bg-light border-start border-3 border-info text-dark shadow-sm' style='font-size:11px;'><strong class='d-block text-info'><i class='bi bi-arrow-return-left me-1'></i> PENDIENTE DEVOLUCIÓN</strong> El contenedor fue retirado. Falta confirmar la devolución del vacío al depósito.</div>";
        }
        public async Task<IActionResult> OnGetBuscarEmpresaAsync(string term)
        {
            if (string.IsNullOrWhiteSpace(term) || term.Length < 2) return new JsonResult(new List<object>());
            term = term.ToLower();
            var resultados = await _context.Proveedores.Where(p => p.Activo == 1 && (p.NombreProveedor.ToLower().Contains(term) || p.Rut.ToLower().Contains(term))).Take(10).Select(p => new { empresa = p.NombreProveedor, rut = p.Rut, correo = p.CorreoOperativo }).ToListAsync();
            return new JsonResult(resultados);
        }

        public async Task<IActionResult> OnGetBuscarConductorAsync(string term)
        {
            if (string.IsNullOrWhiteSpace(term) || term.Length < 2) return new JsonResult(new List<object>());
            term = term.ToLower();
            var resultados = await _context.Conductores.Where(c => c.Activo == true && (c.Nombre.ToLower().Contains(term) || c.Patente.ToLower().Contains(term) || c.Rut.ToLower().Contains(term))).Take(10).Select(c => new { conductor = c.Nombre, rut = c.Rut, telefono = c.Telefono, patente = c.Patente }).ToListAsync();
            return new JsonResult(resultados);
        }

        public async Task<IActionResult> OnPostEnviarCorreoTransporteAsync(int id, string correoDestino, string copiaCc, string asunto, string cuerpoHtml, string tipoCorreo)
        {
            try
            {
                var op = await _context.Operaciones.Include(o => o.OperacionesDocumentales).FirstOrDefaultAsync(o => o.Id == id);
                if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada" });

                // 18-nov: el título del recuadro depende del correo (solicitud / asignación…).
                string htmlFinal = AtilsonCargoSpa.Services.CorreoComun.Envolver(tipoCorreo, cuerpoHtml ?? "");

                if (string.IsNullOrWhiteSpace(correoDestino))
                    return new JsonResult(new { success = false, message = "Falta el correo del destinatario." });

                await _emailService.EnviarCorreoAsync(correoDestino, asunto, htmlFinal, copiaCc);
                // 18-nov: con el Full Set / DHL enviado al cliente se apaga la alerta «Documentos post-zarpe».
                if (tipoCorreo == "fullsetCliente" || tipoCorreo == "dhlCliente")
                {
                    var docCourier = op.OperacionesDocumentales.FirstOrDefault(x => x.IdUnidadTecnica == null) ?? op.OperacionesDocumentales.FirstOrDefault();
                    if (docCourier != null) docCourier.DhlEnviadoCliente = true;
                }
                RegistrarHito(op, "TRANSPORTE", $"Correo de transporte ({tipoCorreo}) enviado a: {correoDestino}" +
                    (string.IsNullOrWhiteSpace(copiaCc) ? "" : $" · CC: {copiaCc}"));
                await _context.SaveChangesAsync();
                return new JsonResult(new { success = true });
            }
            catch (Exception ex) { _logger.LogError(ex, "Error no controlado en {Clase}", nameof(IndexModel)); return new JsonResult(new { success = false, message = ex.Message }); }
        }


        public async Task<IActionResult> OnPostActualizarModalidadCertAsync(int idOperacion, string certKey, string modalidad)
        {
            if (modalidad != "GRUPAL" && modalidad != "INDIVIDUAL")
                return new JsonResult(new { success = false, message = "Modalidad inválida." });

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

            string? actual = certKey switch
            {
                "ori" => op.ModalidadCertOrigen,
                "fit" => op.ModalidadCertFito,
                "san" => op.ModalidadCertSanitario,
                "cap" => op.ModalidadCertCaptura,
                _ => null
            };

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

        // =====================================================================================
        // Ciclo de la nave (13-nov-2026): Zarpe Real y Arribo Efectivo bajo ETD/ETA en la columna
        // Fechas, aviso de llegada y chequeos de demoras. La lógica vive en Services/CicloNaveServicio.cs.
        // =====================================================================================
        private Task<Operacione?> OperacionCicloNaveAsync(int id) =>
            _context.Operaciones
                .Include(o => o.IdClienteNavigation)
                .Include(o => o.IdNavieraNavigation)
                .Include(o => o.IdPuertoOrigenNavigation)
                .Include(o => o.IdPuertoDestinoNavigation)
                .Include(o => o.Unidadestecnicas)
                .FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted);

        private string? CorreoUsuarioActual() =>
            User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

        public async Task<IActionResult> OnPostCicloNaveFechaAsync(int id, string tipo, string? fecha, bool notificar = true)
        {
            bool esZarpe = string.Equals(tipo, "zarpe", StringComparison.OrdinalIgnoreCase);
            if (!esZarpe && !string.Equals(tipo, "arribo", StringComparison.OrdinalIgnoreCase))
                return new JsonResult(new { success = false, message = "Tipo de fecha no reconocido." });

            var op = await OperacionCicloNaveAsync(id);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });
            if (op.EsHistorica) return new JsonResult(new { success = false, message = "Las operaciones históricas son de solo lectura." });
            if (!CicloNave.TieneMaritimo(op)) return new JsonResult(new { success = false, message = "El Zarpe Real y el Arribo Efectivo solo aplican a operaciones con servicio marítimo." });

            DateTime? valor = null;
            if (!string.IsNullOrWhiteSpace(fecha))
            {
                if (!DateTime.TryParse(fecha, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var f))
                    return new JsonResult(new { success = false, message = "La fecha no es válida." });
                valor = new DateTime(f.Year, f.Month, f.Day, f.Hour, f.Minute, 0);
                if (valor > DateTime.Now.AddHours(2))
                    return new JsonResult(new { success = false, message = esZarpe ? "El Zarpe Real no puede ser una fecha futura." : "El Arribo Efectivo no puede ser una fecha futura." });
                if (!esZarpe && op.EtdReal.HasValue && valor < op.EtdReal.Value)
                    return new JsonResult(new { success = false, message = $"El Arribo Efectivo no puede ser anterior al Zarpe Real ({op.EtdReal:dd/MM/yyyy HH:mm})." });
                if (esZarpe && op.EtaReal.HasValue && valor > op.EtaReal.Value)
                    return new JsonResult(new { success = false, message = $"El Zarpe Real no puede ser posterior al Arribo Efectivo ({op.EtaReal:dd/MM/yyyy HH:mm})." });
            }

            string usuario = User.Identity?.Name ?? "Sistema";
            string nombre = esZarpe ? "Zarpe Real" : "Arribo Efectivo";

            // 13-nov: la fecha real es de la NAVE. Si el booking va en una salida del maestro de
            // Itinerarios, se registra en la salida y se copia a sus demás bookings (con sus correos),
            // igual que desde Itinerarios. Borrar desde aquí solo corrige este booking.
            var (salida, motivoSinSalida) = valor != null
                ? await CicloNave.SalidaParaFechaRealAsync(_context, op, esZarpe)
                : ((ItinerarioNave?)null, "");
            if (salida != null)
            {
                var otra = esZarpe ? salida.ArriboEfectivo : salida.ZarpeEfectivo;
                if (esZarpe && otra != null && valor > otra)
                    return new JsonResult(new { success = false, message = $"El Zarpe Real no puede ser posterior al arribo efectivo de la salida ({otra:dd/MM/yyyy HH:mm})." });
                if (!esZarpe && otra != null && valor < otra)
                    return new JsonResult(new { success = false, message = $"El Arribo Efectivo no puede ser anterior al zarpe efectivo de la salida ({otra:dd/MM/yyyy HH:mm})." });
                var res = await CicloNave.RegistrarEnSalidaAsync(_context, _emailService, salida, valor, esZarpe, notificar, usuario,
                    CorreoUsuarioActual(), $"Mainboard, booking {op.NumeroBooking}", op.Id);
                await _context.SaveChangesAsync();
                bool enviadoEste = notificar && !res.SinEnviar.Any(x => x.StartsWith(op.NumeroBooking + " ("));
                string msg = res.Resumen(nombre, salida.NaveViaje, op.Id, notificar);
                return new JsonResult(new { success = true, message = msg, correoEnviado = notificar && enviadoEste, avisoCorreo = notificar && res.SinEnviar.Count > 0 });
            }

            bool cambio = esZarpe
                ? CicloNave.AplicarZarpe(op, valor, usuario, "Mainboard")
                : CicloNave.AplicarArribo(op, valor, usuario, "Mainboard");
            if (!cambio) return new JsonResult(new { success = true, message = "Sin cambios." });

            string? errorCorreo = null;
            bool correoEnviado = false;
            if (valor != null && notificar)
            {
                errorCorreo = await CicloNave.NotificarAsync(_emailService, op, esZarpe, usuario, CorreoUsuarioActual());
                correoEnviado = errorCorreo == null;
            }
            await _context.SaveChangesAsync();

            string mensaje = valor == null ? $"{nombre} borrado."
                : correoEnviado ? $"{nombre} registrado y confirmación enviada a {op.IdClienteNavigation?.Correo}."
                : notificar ? $"{nombre} registrado. No se envió el correo: {errorCorreo}."
                : $"{nombre} registrado (sin correo al cliente).";
            if (valor != null && motivoSinSalida.Length > 0) mensaje += $" Quedó solo en este booking: {motivoSinSalida}.";
            return new JsonResult(new { success = true, message = mensaje, correoEnviado, avisoCorreo = valor != null && notificar && !correoEnviado });
        }

        public async Task<IActionResult> OnPostPrevisualizarAvisoLlegadaAsync(int id, string? mensaje)
        {
            var op = await OperacionCicloNaveAsync(id);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });
            if (mensaje?.Length > 1500) return new JsonResult(new { success = false, message = "El mensaje es demasiado largo." });
            var (asunto, html) = CicloNave.CorreoAvisoLlegada(op, mensaje);
            var smtp = _emailService.DiagnosticarConfiguracion();
            return new JsonResult(new
            {
                success = true,
                correo = op.IdClienteNavigation?.Correo ?? "",
                asunto,
                html,
                mensajeDefault = CicloNave.IntroAvisoLlegada,
                enviado = op.AvisoLlegadaEnviado?.ToString("dd/MM/yyyy HH:mm"),
                smtpConfigurado = smtp.Valido,
                smtpMensaje = smtp.Mensaje
            });
        }

        public async Task<IActionResult> OnPostEnviarAvisoLlegadaAsync(int id, string correoDestino, string? mensaje)
        {
            var op = await OperacionCicloNaveAsync(id);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });
            if (op.EsHistorica) return new JsonResult(new { success = false, message = "Las operaciones históricas son de solo lectura." });
            if (string.IsNullOrWhiteSpace(correoDestino) || correoDestino.Length > 300 || correoDestino.Contains('\n') || correoDestino.Contains('\r'))
                return new JsonResult(new { success = false, message = "Indica el correo del cliente." });
            if (mensaje?.Length > 1500) return new JsonResult(new { success = false, message = "El mensaje es demasiado largo." });

            var (asunto, html) = CicloNave.CorreoAvisoLlegada(op, mensaje);
            try
            {
                await _emailService.EnviarCorreoAsync(correoDestino.Trim(), asunto, html, CorreoUsuarioActual());
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "No se pudo enviar el aviso de llegada del booking {Booking}", op.NumeroBooking);
                return new JsonResult(new { success = false, message = "No se pudo enviar: " + ex.Message });
            }
            string usuario = User.Identity?.Name ?? "Sistema";
            op.AvisoLlegadaEnviado = DateTime.Now;
            op.UsuarioAvisoLlegada = usuario;
            CicloNave.RegistrarHito(op, usuario, "CORREO", $"Aviso de llegada enviado a: {correoDestino.Trim()}");
            await _context.SaveChangesAsync();
            return new JsonResult(new { success = true, message = $"Aviso de llegada enviado a {correoDestino.Trim()}." });
        }

        public async Task<IActionResult> OnPostRevisionNaveAsync(int id, int dias)
        {
            if (dias != 5 && dias != 3) return new JsonResult(new { success = false, message = "Chequeo no reconocido." });
            var op = await _context.Operaciones.FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted);
            if (op == null) return new JsonResult(new { success = false, message = "Operación no encontrada." });
            string usuario = User.Identity?.Name ?? "Sistema";
            if (dias == 5) op.RevisionNave5 = DateTime.Now; else op.RevisionNave3 = DateTime.Now;
            // El chequeo de 3 días cubre también el de 5 si quedó pendiente.
            if (dias == 3 && op.RevisionNave5 == null) op.RevisionNave5 = DateTime.Now;
            op.UsuarioRevisionNave = usuario;
            CicloNave.RegistrarHito(op, usuario, "MARÍTIMO", $"Nave revisada a {dias} días de la ETA: sin demoras.");
            await _context.SaveChangesAsync();
            return new JsonResult(new { success = true });
        }

        private void RegistrarHito(Operacione op, string modulo, string descripcion)
        {
            string usuario = User.Identity?.Name ?? "Sistema";
            string fecha = DateTime.Now.ToString("dd/MM/yyyy HH:mm");
            string linea = $"{fecha}|{usuario}|{modulo}|{descripcion}\n";
            op.HistorialCorreos = linea + (op.HistorialCorreos ?? "");
        }

        // Deja registro de auditoría cuando cambia la modalidad SAG (Planta/Puerto),
        // ya que esta decisión gatilla automáticamente el cobro (o no) a Atilson,
        // la Agencia de Aduanas y el Cliente en Finanzas.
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


        // La misma función construye la previsualización y el correo que se envía.
        // El operador solo edita asunto y mensaje adicional: los datos logísticos
        // vienen de la BD para que no contradigan el booking oficial.
        private static string E(string? texto) => System.Net.WebUtility.HtmlEncode(texto ?? "");

        private async Task<Operacione?> BuscarBookingParaCorreoAsync(int id) =>
            await _context.Operaciones
                .AsSplitQuery()
                .Include(o => o.IdClienteNavigation)
                .Include(o => o.IdNavieraNavigation)
                .Include(o => o.IdPuertoOrigenNavigation)
                .Include(o => o.IdPuertoDestinoNavigation)
                .Include(o => o.OperacionesTerrestres)
                .Include(o => o.Unidadestecnicas)
                .FirstOrDefaultAsync(o => o.Id == id && !o.IsDeleted && !o.EsHistorica);

        // VersionCorreo=1 puede haberse asignado ANTES del primer envío: no basta HasValue.
        private static bool BookingEnviadoAlgunaVez(Operacione op) =>
            op.CorreoClienteEnviado == true ||
            op.FechaUltimoEnvioCorreo.HasValue ||
            (op.HistorialCorreos?.Contains("Correo reserva V", StringComparison.OrdinalIgnoreCase) == true) ||
            (op.HistorialCorreos?.Contains("Confirmación V", StringComparison.OrdinalIgnoreCase) == true);

        private static int VersionSiguienteCorreo(Operacione op) =>
            BookingEnviadoAlgunaVez(op) ? Math.Max(1, op.VersionCorreo ?? 1) + 1 : 1;

        private const string IntroduccionCorreoReserva = "A continuación encontrará el detalle de la reserva. Puede revisar sus documentos desde el portal de clientes.";

        private static string HuellaCorreoReserva(string html) =>
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(html)));

        private (string Asunto, string Html) PrepararCorreoReserva(
            Operacione op, int nuevaVersion, string? mensajePersonalizado, string? introduccion)
        {
            if (mensajePersonalizado?.Length > 1200 || introduccion?.Length > 1500)
                throw new ArgumentException("El mensaje supera la longitud permitida.");
            string intro = E(string.IsNullOrWhiteSpace(introduccion)
                ? IntroduccionCorreoReserva : introduccion.Trim())
                .Replace("\r\n", "\n").Replace("\n", "<br>");

                // Transporte del contenedor principal (IdUnidadTecnica null); si no existe, el primero.
                var terrestresActivos = (op.OperacionesTerrestres ?? new List<OperacionesTerrestre>())
                    .Where(x => x.Activo != false).OrderBy(x => x.IdUnidadTecnica.HasValue ? 1 : 0).ThenBy(x => x.IdUnidadTecnica).ToList();
                var t = terrestresActivos.FirstOrDefault(x => !x.IdUnidadTecnica.HasValue) ?? terrestresActivos.FirstOrDefault();
                var unidadesCorreo = (op.Unidadestecnicas ?? new List<Unidadestecnica>()).OrderBy(u => u.Id).ToList();
                bool multiContenedor = unidadesCorreo.Count > 0;

                string cliente = E(op.IdClienteNavigation?.RazonSocial ?? "Cliente"); string booking = E((op.NumeroBooking ?? "S/N").ToUpperInvariant()); string naviera = E(op.IdNavieraNavigation?.NombreNaviera ?? "-"); string nave = E(op.Nave ?? "Por confirmar"); string pol = E(op.IdPuertoOrigenNavigation?.NombrePuerto ?? "-"); string pod = E(op.IdPuertoDestinoNavigation?.NombrePuerto ?? "-"); string etd = op.EtdPol?.ToString("dd/MM/yyyy") ?? "Por confirmar"; string eta = op.EtaPod?.ToString("dd/MM/yyyy") ?? "Por confirmar"; string contenedor = E(op.NumeroContenedor ?? "Por asignar"); string sello = E(op.NumeroSello ?? "Por asignar"); string tipoConte = E(AtilsonCargoSpa.Services.CorreoComun.Equipo(op.TipoContenedor, op.IdTipoCarga)); string cutOff = op.CutOffMatriz?.ToString("dd/MM/yyyy HH:mm") ?? "Pendiente"; string stacking = op.FechaStacking?.ToString("dd/MM/yyyy HH:mm") ?? "Pendiente"; string lar = op.LateArrival?.ToString("dd/MM/yyyy HH:mm") ?? "Pendiente"; string elar = op.ElarDate?.ToString("dd/MM/yyyy HH:mm") ?? ""; string planta = E(t?.PlantaCarga ?? "-"); string deposito = E(t?.DepositoRetiro ?? "-"); string conductor = E(t?.NombreConductor ?? "-"); string patente = E(t?.Patente ?? "-"); string fechaCarga = t?.FechaCarga?.ToString("dd/MM/yyyy HH:mm") ?? "-";
                int s = op.IdTipoServicio ?? 0; string nombreServicio = s switch { 1 => "Exportación Integral", 2 => "Exportación Marítimo + Terrestre", 3 => "Exportación Marítimo + Documental", 5 => "Exportación Marítimo", 6 => "Exportación Terrestre", 8 => "Importación Integral", 12 => "Importación Marítimo", _ => "Por confirmar" };

                // El PDF de /Operaciones/ReservaPdf requiere rol interno y NO puede usarse
                // como enlace de descarga para clientes. Enviar el acceso autorizado al portal.
                // En producción el enlace debe usar el dominio público configurado,
                // nunca un localhost o un host interno de la aplicación detrás del proxy.
                string rutaPortal = $"/PortalCliente/Operaciones?abrir={op.Id}";
                string? origenPublico = _configuration["SitioWeb:UrlPublica"];
                string destinoPortal = Uri.TryCreate(origenPublico, UriKind.Absolute, out var basePublica)
                    && basePublica.Scheme == Uri.UriSchemeHttps && !basePublica.IsLoopback
                    ? new Uri(basePublica, rutaPortal).AbsoluteUri
                    : (Url.Page("/PortalCliente/Operaciones", null,
                        new { abrir = op.Id }, HttpContext.Request.Scheme) ?? rutaPortal);
                string portalUrl = E(destinoPortal);
                string versionTxt = nuevaVersion > 1 ? $" (V{nuevaVersion} — ACTUALIZACIÓN)" : "";
                string asunto = $"[ATILSON CARGO] Confirmación de Reserva — BK: {(op.NumeroBooking ?? "S/N").ToUpperInvariant()}{versionTxt}";
                string mensajeExtra = string.IsNullOrWhiteSpace(mensajePersonalizado) ? "" :
                    "<div style='background:#f6f3fc;border-left:4px solid #6d2d9e;padding:12px 16px;margin:16px 0;color:#31244f;font-size:14px;line-height:1.6;white-space:pre-line;'>" +
                    E(mensajePersonalizado.Trim()) + "</div>";
                string rowAlt = "background:#f8fafc;"; string td1 = "padding:10px 14px; border-bottom:0.5px solid #e2e8f0; font-size:13px; color:#64748b; width:200px;"; string td2 = "padding:10px 14px; border-bottom:0.5px solid #e2e8f0; font-size:13px; font-weight:700; color:#0f172a;"; string tdCrit = "padding:10px 14px; border-bottom:0.5px solid #e2e8f0; font-size:13px; font-weight:700; color:#dc2626;"; string secHead = "font-size:11px; font-weight:800; text-transform:uppercase; letter-spacing:0.8px; color:#6d2d9e; margin:24px 0 8px; padding-bottom:6px; border-bottom:2px solid #f3e8ff;";
                string condicionPago = E(AtilsonCargoSpa.Helpers.AcuerdoCollectHelper.TextoCondicionPago(op.CondicionPago));
                string filaCondicion = string.IsNullOrEmpty(condicionPago) ? "" :
                    $"<tr><td style='{td1}'>Condición de flete</td><td style='{td2}'>{condicionPago}</td></tr>";

                // Varios contenedores (nov-2026): antes el correo mostraba solo el primero.
                // Con un contenedor el formato no cambia.
                string filasContenedorUnico = $"<tr><td style='{td1}'>Tipo de contenedor</td><td style='{td2}'>{tipoConte}</td></tr><tr style='{rowAlt}'><td style='{td1}'>N° Contenedor</td><td style='{td2}'>{contenedor}</td></tr><tr><td style='{td1}'>N° Sello</td><td style='{td2}'>{sello}</td></tr>";
                string bloqueContenedores = "";
                string bloqueTerrestre = $"<h2 style='{secHead}'>Logística terrestre</h2><table style='width:100%; border-collapse:collapse; border:0.5px solid #e2e8f0; border-radius:6px;'><tr><td style='{td1}'>Planta de carga</td><td style='{td2}'>{planta}</td></tr><tr style='{rowAlt}'><td style='{td1}'>Depósito retiro vacío</td><td style='{td2}'>{deposito}</td></tr><tr><td style='{td1}'>Fecha presentación planta</td><td style='{td2}'>{fechaCarga}</td></tr><tr style='{rowAlt}'><td style='{td1}'>Conductor asignado</td><td style='{td2}'>{conductor}</td></tr><tr><td style='{td1}'>Patente tracto</td><td style='{td2}'>{patente}</td></tr></table>";
                if (multiContenedor)
                {
                    string th = "padding:8px 10px; border-bottom:1px solid #e2e8f0; font-size:11px; color:#64748b; text-align:left; text-transform:uppercase; letter-spacing:0.4px;";
                    string tdc = "padding:8px 10px; border-bottom:0.5px solid #e2e8f0; font-size:12.5px; color:#0f172a; font-weight:700;";
                    var filas = new System.Text.StringBuilder();
                    var filasTer = new System.Text.StringBuilder();
                    void AgregarContenedor(int pos, string? tipo, string? numero, string? selloC, OperacionesTerrestre? ter)
                    {
                        string bg = pos % 2 == 0 ? rowAlt : "";
                        filas.Append($"<tr style='{bg}'><td style='{tdc}'>{pos}</td><td style='{tdc}'>{E(string.IsNullOrWhiteSpace(tipo) ? "-" : tipo)}</td><td style='{tdc}'>{E(string.IsNullOrWhiteSpace(numero) ? "Por asignar" : numero)}</td><td style='{tdc}'>{E(string.IsNullOrWhiteSpace(selloC) ? "Por asignar" : selloC)}</td></tr>");
                        filasTer.Append($"<tr style='{bg}'><td style='{tdc}'>{pos}</td><td style='{tdc}'>{E(ter?.PlantaCarga ?? "-")}</td><td style='{tdc}'>{ter?.FechaCarga?.ToString("dd/MM/yyyy HH:mm") ?? "-"}</td><td style='{tdc}'>{E(ter?.NombreConductor ?? "-")}</td><td style='{tdc}'>{E(ter?.Patente ?? "-")}</td></tr>");
                    }
                    AgregarContenedor(1, AtilsonCargoSpa.Services.CorreoComun.Equipo(op.TipoContenedor, op.IdTipoCarga), op.NumeroContenedor, op.NumeroSello, t);
                    int posicion = 2;
                    foreach (var u in unidadesCorreo)
                    {
                        var terU = terrestresActivos.FirstOrDefault(x => x.IdUnidadTecnica == u.Id);
                        AgregarContenedor(posicion++, AtilsonCargoSpa.Services.CorreoComun.Equipo(u.TipoContenedor ?? op.TipoContenedor, u.IdTipoCarga ?? op.IdTipoCarga), u.NroContenedor, u.NumeroSello ?? u.SelloNaviera, terU);
                    }
                    int totalContenedores = unidadesCorreo.Count + 1;
                    filasContenedorUnico = "";
                    bloqueContenedores = $"<h2 style='{secHead}'>Contenedores ({totalContenedores})</h2><table style='width:100%; border-collapse:collapse; border:0.5px solid #e2e8f0; border-radius:6px;'><tr><th style='{th}'>#</th><th style='{th}'>Tipo</th><th style='{th}'>N° Contenedor</th><th style='{th}'>N° Sello</th></tr>{filas}</table>";
                    bloqueTerrestre = $"<h2 style='{secHead}'>Logística terrestre</h2><table style='width:100%; border-collapse:collapse; border:0.5px solid #e2e8f0; border-radius:6px;'><tr><td style='{td1}'>Depósito retiro vacío</td><td style='{td2}'>{deposito}</td></tr></table><table style='width:100%; border-collapse:collapse; border:0.5px solid #e2e8f0; border-radius:6px; margin-top:8px;'><tr><th style='{th}'>#</th><th style='{th}'>Planta</th><th style='{th}'>Presentación</th><th style='{th}'>Conductor</th><th style='{th}'>Patente</th></tr>{filasTer}</table>";
                }
                string alertaBanner = nuevaVersion > 1 ? $@"<div style='background:#fef3c7; border-left:4px solid #d97706; padding:10px 16px; margin-bottom:20px; border-radius:4px; font-size:13px; color:#92400e;'><strong>Actualización V{nuevaVersion}:</strong> Este documento reemplaza la confirmación anterior del Booking {booking}.</div>" : "";

                string html = $@"<div style='font-family:Arial,sans-serif; max-width:640px; margin:0 auto;'><div style='background:linear-gradient(135deg,#0f172a 0%,#6d2d9e 100%); padding:28px 32px; border-radius:8px 8px 0 0;'><p style='color:#cbd5e1; font-size:10px; text-transform:uppercase; letter-spacing:1px; margin:0 0 4px;'>Atilson Cargo SpA — Confirmación Logística</p><h1 style='color:#fff; font-size:22px; margin:0; letter-spacing:-0.3px;'>Reserva Confirmada</h1><p style='color:#a78bfa; font-size:13px; margin:6px 0 0;'>Booking: <strong style='color:#fff;'>{booking}</strong>  ·  {nombreServicio}</p></div><div style='background:#fff; padding:28px 32px; border:0.5px solid #e2e8f0; border-top:none; border-radius:0 0 8px 8px;'>{alertaBanner}<p style='font-size:15px; color:#0f172a;'>Estimado/a <strong>{cliente}</strong>,</p><p style='font-size:14px; color:#475569; line-height:1.6; margin-bottom:0;'>{intro}</p>{mensajeExtra}<h2 style='{secHead}'>Itinerario marítimo</h2><table style='width:100%; border-collapse:collapse; border:0.5px solid #e2e8f0; border-radius:6px;'><tr><td style='{td1}'>Naviera</td><td style='{td2}'>{naviera}</td></tr><tr style='{rowAlt}'><td style='{td1}'>Nave / Viaje</td><td style='{td2}'>{nave}</td></tr><tr><td style='{td1}'>Puerto Origen (POL)</td><td style='{td2}'>{pol}</td></tr><tr style='{rowAlt}'><td style='{td1}'>Puerto Destino (POD)</td><td style='{td2}'>{pod}</td></tr><tr><td style='{td1}'>ETD — Zarpe estimado</td><td style='{td2}'>{etd}</td></tr><tr style='{rowAlt}'><td style='{td1}'>ETA — Arribo estimado</td><td style='{td2}'>{eta}</td></tr>{filaCondicion}{filasContenedorUnico}</table>{bloqueContenedores}<h2 style='{secHead}'>Fechas clave</h2><table style='width:100%; border-collapse:collapse; border:0.5px solid #e2e8f0; border-radius:6px;'><tr><td style='{td1}'>Stacking IN (apertura)</td><td style='{td2}'>{stacking}</td></tr><tr style='{rowAlt}'><td style='{td1}'>Stacking OUT (cierre)</td><td style='{tdCrit}'>{lar}</td></tr><tr><td style='{td1}'>Corte documental</td><td style='{tdCrit}'>{cutOff}</td></tr>{(elar == "" ? "" : $"<tr style='{rowAlt}'><td style='{td1}'>Late arrival extendido (ELAR)</td><td style='{td2}'>{elar}</td></tr>")}</table><p style='font-size:12px; color:#475569; margin:10px 0 0;'>Se adjunta el PDF de la confirmación de reserva.</p>{bloqueTerrestre}<div style='text-align:center; margin:32px 0 8px;'><a href='{portalUrl}' target='_blank' style='background:#0f172a; color:#fff; padding:14px 32px; text-decoration:none; border-radius:6px; font-weight:800; font-size:14px; display:inline-block; letter-spacing:0.3px;'>Ver reserva en el Portal Cliente</a></div><p style='font-size:11px; color:#94a3b8; text-align:center; margin:6px 0 0;'>Por seguridad, deberá iniciar sesión con su cuenta de cliente para ver la operación y los archivos publicados.</p><hr style='border:0; border-top:0.5px solid #e2e8f0; margin:28px 0;'><p style='font-size:11px; color:#94a3b8; text-align:center; margin:0;'><strong>Atilson Cargo SpA</strong> · Operaciones Logísticas<br>Ante cualquier consulta responda este correo electrónico.</p></div></div>";
            return (asunto, html);
        }

        // Prueba SMTP para Administradores. No envía un booking real, no incrementa
        // versiones ni toca datos operativos, y usa exclusivamente el correo del
        // usuario interno autenticado. No permite actuar como relay a terceros.
        public async Task<IActionResult> OnPostProbarCorreoSmtpAsync()
        {
            if (!PermisosEquipo.EsAdmin(User)) return Forbid();
            string? correo = User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(correo))
                return BadRequest(new { success = false, message = "Tu cuenta no tiene un correo válido." });
            var diagnostico = _emailService.DiagnosticarConfiguracion();
            if (!diagnostico.Valido)
                return BadRequest(new { success = false, message = diagnostico.Mensaje });

            var memoria = HttpContext.RequestServices
                .GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>();
            string clave = "smtp-prueba-atilson:" + correo.ToLowerInvariant();
            if (memoria.TryGetValue(clave, out _))
                return StatusCode(429, new { success = false, message = "Ya solicitaste una prueba. Verifica tu buzón antes de repetirla." });
            memoria.Set(clave, true, TimeSpan.FromMinutes(1));
            try
            {
                string cuerpo = "<div style='font:15px Arial,sans-serif;max-width:580px;margin:auto;padding:24px;'>" +
                    "<h2 style='color:#443094;'>ATILSON · Diagnóstico de correo</h2>" +
                    "<p>Esta es una prueba solicitada desde una sesión administrativa del ERP.</p>" +
                    "<p>Si recibes este mensaje, el servidor de correo aceptó el envío y tu buzón pudo recibirlo.</p>" +
                    "<p>No corresponde a ningún Booking ni modifica el estado de una operación.</p></div>";
                await _emailService.EnviarCorreoAsync(correo,
                    "[ATILSON CARGO] Prueba SMTP · " + DateTime.Now.ToString("dd/MM/yyyy HH:mm"), cuerpo);
                _logger.LogInformation("Prueba SMTP aceptada por servidor para usuario administrativo {Correo}", correo);
                return new JsonResult(new
                {
                    success = true,
                    message = "El servidor SMTP aceptó el mensaje de prueba. Confirma que llegó a tu correo y revisa también Spam."
                });
            }
            catch (Exception ex)
            {
                memoria.Remove(clave);
                _logger.LogError(ex, "Error al realizar prueba SMTP del ERP para {Correo}", correo);
                return StatusCode(502, new
                {
                    success = false,
                    message = "El servidor SMTP rechazó o no completó el envío. Revisa las credenciales, puerto, TLS y los registros del servidor."
                });
            }
        }

        public async Task<IActionResult> OnPostPrevisualizarCorreoReservaAsync(int id, string? mensajePersonalizado, string? introduccion)
        {
            if (id <= 0 || mensajePersonalizado?.Length > 1200 || introduccion?.Length > 1500)
                return BadRequest(new { success = false, message = "Datos de previsualización inválidos." });
            var op = await BuscarBookingParaCorreoAsync(id);
            if (op == null) return NotFound(new { success = false, message = "Booking no encontrado." });
            var version = VersionSiguienteCorreo(op);
            var contenido = PrepararCorreoReserva(op, version, mensajePersonalizado, introduccion);
            Response.Headers["Cache-Control"] = "private, no-store";
            var diagnosticoSmtp = _emailService.DiagnosticarConfiguracion();
            return new JsonResult(new
            {
                success = true,
                version,
                enviadoAlgunaVez = BookingEnviadoAlgunaVez(op),
                correo = op.IdClienteNavigation?.Correo ?? "",
                asunto = contenido.Asunto,
                html = contenido.Html,
                adjunto = AtilsonCargoSpa.Services.ReservaPdfService.NombreArchivo(op),
                introduccionDefault = IntroduccionCorreoReserva,
                huella = HuellaCorreoReserva(contenido.Html),
                smtpConfigurado = diagnosticoSmtp.Valido,
                smtpMensaje = diagnosticoSmtp.Mensaje
            });
        }

        public async Task<IActionResult> OnPostEnviarCorreoReservaAsync(
            int id, string correoDestino, int nuevaVersion, string? asunto, string? mensajePersonalizado,
            string? introduccion, string? huellaVistaPrevia)
        {
            bool aceptadoPorSmtp = false;
            try
            {
                if (id <= 0 || string.IsNullOrWhiteSpace(correoDestino)
                    || asunto?.Length > 200 || mensajePersonalizado?.Length > 1200
                    || introduccion?.Length > 1500 || string.IsNullOrWhiteSpace(huellaVistaPrevia))
                    return BadRequest(new { success = false, message = "Revisa destinatario, asunto y mensaje." });
                // No aceptar saltos de línea en asunto ni emails malformados.
                if (asunto != null && (asunto.Contains('\r') || asunto.Contains('\n')))
                    return BadRequest(new { success = false, message = "El asunto contiene caracteres no permitidos." });

                var op = await BuscarBookingParaCorreoAsync(id);
                if (op == null)
                    return NotFound(new { success = false, message = "Booking no encontrado." });
                int versionCorrecta = VersionSiguienteCorreo(op);
                if (nuevaVersion != versionCorrecta)
                    return new JsonResult(new
                    {
                        success = false,
                        message = $"Esta operación cambió de versión. Cierra la previsualización y ábrela de nuevo (V{versionCorrecta})."
                    });
                var contenido = PrepararCorreoReserva(op, versionCorrecta, mensajePersonalizado, introduccion);
                if (!System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                    System.Text.Encoding.ASCII.GetBytes(HuellaCorreoReserva(contenido.Html)),
                    System.Text.Encoding.ASCII.GetBytes(huellaVistaPrevia.Trim().ToUpperInvariant())))
                    return new JsonResult(new
                    {
                        success = false,
                        message = "El booking o el texto del correo cambió después de previsualizarlo. Actualiza la vista previa antes de enviar."
                    });
                string asuntoFinal = string.IsNullOrWhiteSpace(asunto) ? contenido.Asunto : asunto.Trim();
                // 18-nov: el correo lleva adjunto el PDF de la confirmación de reserva (antes no se enviaba).
                var pdfReserva = AtilsonCargoSpa.Services.ReservaPdfService.Generar(op);
                await _emailService.EnviarCorreoAsync(correoDestino.Trim(), asuntoFinal, contenido.Html,
                    new List<(string NombreArchivo, byte[] Contenido, string TipoMime)> { (AtilsonCargoSpa.Services.ReservaPdfService.NombreArchivo(op), pdfReserva, "application/pdf") });
                aceptadoPorSmtp = true;

                // Nunca marcar E antes de que SMTP haya aceptado el correo.
                var ahora = DateTime.Now;
                op.CorreoClienteEnviado = true;
                op.VersionCorreo = versionCorrecta;
                op.FechaUltimoEnvioCorreo = ahora;
                string nota = $"[{ahora:dd/MM/yyyy HH:mm} OPERACIONES] Confirmación V{versionCorrecta} enviada a {correoDestino.Trim()}.\n";
                op.Comentarios = nota + (op.Comentarios ?? "");
                RegistrarHito(op, "GENERAL", $"Correo reserva V{versionCorrecta} enviado a: {correoDestino.Trim()}");
                await _context.SaveChangesAsync();
                return new JsonResult(new { success = true, version = versionCorrecta });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Fallo de correo booking {IdOperacion}, estado SMTP aceptado={Aceptado}", id, aceptadoPorSmtp);
                if (aceptadoPorSmtp)
                    return new JsonResult(new
                    {
                        success = false, enviado = true,
                        message = "El servidor SMTP aceptó el correo, pero no se pudo registrar el estado de envío en SQL. NO lo reenvíes todavía: revisa el historial y el destinatario para evitar un duplicado."
                    });
                string motivo = ex is InvalidOperationException && !string.IsNullOrWhiteSpace(ex.Message)
                    ? " Motivo: " + ex.Message
                    : " Verifica remitente, destinatario y conexión.";
                return new JsonResult(new
                {
                    success = false,
                    message = "No se pudo entregar el mensaje al servidor SMTP." + motivo + " El booking permanece pendiente de envío."
                });
            }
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
                    var errorBl = await AtilsonCargoSpa.Helpers.ArchivosDocumentales.ValidarAsync(ArchivoBL, 15, "El borrador BL");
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
                string urlRevision = Url.Page("/PortalCliente/AprobarBL", null,
                    new { id = op.Id }, HttpContext.Request.Scheme)
                    ?? $"/PortalCliente/AprobarBL/{op.Id}";
                string html = $@"<div style='font-family: Arial, sans-serif; color: #333; max-width: 600px; margin: 0 auto; border: 1px solid #e2e8f0; border-radius: 8px;'><div style='background: linear-gradient(135deg, #0f172a 0%, #6d2d9e 100%); padding: 25px; text-align: center; border-radius: 8px 8px 0 0;'><h2 style='color: #fff; margin: 0;'>Revisión de Borrador de B/L</h2><p style='color:#cbd5e1; margin-top:5px;'>Booking: <strong>{System.Net.WebUtility.HtmlEncode(op.NumeroBooking)}</strong></p></div><div style='padding: 30px; background-color: #ffffff;'><p>Estimado cliente, junto con saludar,</p><p>El borrador BL está disponible para revisión en el Portal Cliente. Ingresa con tu cuenta para ver el documento, aprobarlo o solicitar modificaciones.</p><div style='text-align: center; margin-top: 40px; margin-bottom: 20px;'><a href='{System.Net.WebUtility.HtmlEncode(urlRevision)}' style='background-color: #0f172a; color: white; padding: 14px 28px; text-decoration: none; border-radius: 6px; font-weight: bold; display: inline-block;'>REVISAR BORRADOR EN EL PORTAL</a></div><hr style='border: 0; border-top: 1px solid #e2e8f0; margin: 30px 0;'><p style='font-size: 11px; color: #94a3b8; text-align: center; margin: 0;'>Atilson Cargo SpA.</p></div></div>";

                await _emailService.EnviarCorreoAsync(correoDestino, $"[ATILSON CARGO] Borrador BL para Revisión - BK {op.NumeroBooking?.ToUpperInvariant()}", html);
                RegistrarHito(op, "DOCUMENTAL", $"Borrador de BL enviado al cliente para revisión a: {correoDestino}");
                _context.DocumentosAdicionalesOperacion.Add(AtilsonCargoSpa.Helpers.EventosDocumentales.Crear(op.Id, doc.IdUnidadTecnica,
                    AtilsonCargoSpa.Helpers.EventosDocumentales.MatrizEnvioCliente, $"Borrador de B/L enviado a {correoDestino}", User.Identity?.Name, doc.RutaBL));
                await _context.SaveChangesAsync(); return new JsonResult(new { success = true });
            }
            catch (Exception ex) { _logger.LogError(ex, "Error no controlado en {Clase}", nameof(IndexModel)); return new JsonResult(new { success = false, message = ex.Message }); }
        }

        public async Task<IActionResult> OnGetRespuestaSanitarioAgenciaAsync(int id)
        {
            try
            {
                var op = await _context.Operaciones.Include(o => o.OperacionesDocumentales).FirstOrDefaultAsync(o => o.Id == id);
                if (op == null) return Content("Operación no encontrada.");
                var doc = op.OperacionesDocumentales.FirstOrDefault();
                string logEntry = $"<div style='border-left:2px solid #0ea5e9; padding:6px; margin-bottom:6px; background:#f0f9ff; border-top:1px solid #bae6fd; border-right:1px solid #bae6fd; border-bottom:1px solid #bae6fd;'><div style='display:flex; justify-content:space-between; align-items:center; margin-bottom:4px;'><span style='font-weight:800; color:#0284c7; text-transform:uppercase; font-size:10px;'>📋 AGA-SERN CONFIRMÓ RECEPCIÓN</span><span style='color:#64748b; font-size:9px;'>{DateTime.Now:dd/MM/yyyy HH:mm}</span></div><div style='color:#475569; font-size:10px; margin-bottom:3px;'>Por: <strong>Agencia Sernapesca</strong></div><div style='color:#1e293b; font-size:11px; line-height:1.2;'>La agencia confirmó la recepción del Certificado Sanitario para su trámite. El cierre del <strong>Certificado Final</strong> lo realiza Operaciones al adjuntar el documento definitivo.</div></div>\n";
                if (doc != null) doc.LogSanitario = logEntry + (doc.LogSanitario ?? "");
                RegistrarHito(op, "DOCUMENTAL", "Agencia Sernapesca confirmó recepción del Certificado Sanitario."); op.FechaModificacion = DateTime.Now; await _context.SaveChangesAsync();
                string htmlResponse = $@"<!DOCTYPE html><html lang='es'><head><meta charset='UTF-8'><title>Recepción Confirmada — Atilson Cargo</title><style>body{{font-family:'Segoe UI',sans-serif;background:#f1f5f9;display:flex;justify-content:center;align-items:center;height:100vh;margin:0;}}.card{{background:#fff;padding:40px;border-radius:12px;box-shadow:0 10px 25px rgba(0,0,0,.1);text-align:center;max-width:450px;border-top:6px solid #0ea5e9;}}h1{{color:#0ea5e9;margin-top:0;}}p{{color:#475569;line-height:1.6;font-size:15px;}}</style></head><body><div class='card'><h1>📋 Recepción Confirmada</h1><p>Hemos registrado la recepción del Certificado Sanitario en el sistema de Atilson Cargo SpA.</p><p style='font-size:13px;color:#94a3b8;margin-top:30px;'>Ya puede cerrar esta pestaña.</p></div></body></html>";
                return Content(htmlResponse, "text/html");
            }
            catch (Exception ex) { _logger.LogError(ex, "Error no controlado en {Clase}", nameof(IndexModel)); return Content($"Error al procesar: {ex.Message}"); }
        }

        public async Task<IActionResult> OnGetRespuestaAgenciaAsync(int id, string estado, string tipoDoc)
        {
            try
            {
                var op = await _context.Operaciones.Include(o => o.OperacionesDocumentales).FirstOrDefaultAsync(o => o.Id == id);
                if (op == null) return Content("Operación no encontrada.");
                var doc = op.OperacionesDocumentales.FirstOrDefault();
                string textoEstado = estado == "visado" ? "Visado" : (tipoDoc == "guia" ? "En Proceso de Visación" : "Recepcionado / En Proceso");
                string color = estado == "visado" ? "#16a34a" : "#0ea5e9"; string colorBg = estado == "visado" ? "#f0fdf4" : "#f0f9ff"; string colorBorder = estado == "visado" ? "#bbf7d0" : "#bae6fd"; string emoji = estado == "visado" ? "✅" : "📋";
                string nombreCompleto = tipoDoc switch { "guia" => "Guía de Despacho", "instructivo" => "Instructivo de Embarque", "booking" => "Booking Atilson", "capturaAga" => "Certificado de Captura", "libreven" => "Certificado de Libre Venta", _ => "Documento AGA" };

                string logEntry = $"<div style='border-left:2px solid {color}; padding:6px; margin-bottom:6px; background:{colorBg}; border-top:1px solid {colorBorder}; border-right:1px solid {colorBorder}; border-bottom:1px solid {colorBorder};'><div style='display:flex; justify-content:space-between; align-items:center; margin-bottom:4px;'><span style='font-weight:800; color:{color}; text-transform:uppercase; font-size:10px;'>{emoji} {textoEstado.ToUpper()}</span><span style='color:#64748b; font-size:9px;'>{DateTime.Now:dd/MM/yyyy HH:mm}</span></div><div style='color:#475569; font-size:10px; margin-bottom:3px;'>Por: <strong>Agencia de Aduanas</strong></div><div style='color:#1e293b; font-size:11px; line-height:1.2;'>La agencia ha confirmado: <strong style='color:{color};'>{textoEstado}</strong></div></div>\n";
                if (doc != null)
                {
                    if (tipoDoc == "guia") doc.LogGuia = logEntry + (doc.LogGuia ?? "");
                    else if (tipoDoc == "instructivo") doc.LogInstructivo = logEntry + (doc.LogInstructivo ?? "");
                    else if (tipoDoc == "booking") doc.LogBookingAtilson = logEntry + (doc.LogBookingAtilson ?? "");
                    else if (tipoDoc == "capturaAga") doc.LogCapturaAga = logEntry + (doc.LogCapturaAga ?? "");
                    else if (tipoDoc == "libreven") doc.LogLibreVenta = logEntry + (doc.LogLibreVenta ?? "");
                }

                RegistrarHito(op, "DOCUMENTAL", $"Agencia confirmó estado de {nombreCompleto}: {textoEstado}");
                op.FechaModificacion = DateTime.Now; await _context.SaveChangesAsync();

                // TEMPORIZADOR INTELIGENTE
                if (estado == "proceso" && tipoDoc == "guia" && _configuration.GetValue<bool>("Correos:RecordatorioVisacionAutomatico"))
                {
                    var req = HttpContext.Request; string baseUrl = $"{req.Scheme}://{req.Host}"; int idOperacion = op.Id; string bookingStr = op.NumeroBooking ?? "S/N";
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await Task.Delay(TimeSpan.FromMinutes(30)); // 30 Minutos Reales
                            using (var scope = _scopeFactory.CreateScope())
                            {
                                var db = scope.ServiceProvider.GetRequiredService<AtilsonContext>(); var emailSvc = scope.ServiceProvider.GetRequiredService<EmailService>();
                                var opActual = await db.Operaciones.Include(o => o.OperacionesDocumentales).FirstOrDefaultAsync(o => o.Id == idOperacion);
                                if (opActual != null)
                                {
                                    var docActual = opActual.OperacionesDocumentales.FirstOrDefault(); string logActual = docActual?.LogGuia?.ToUpper() ?? "";
                                    if (!logActual.Contains("GUÍA VISADA") && !logActual.Contains("GUIA VISADA") && !logActual.Contains("✅"))
                                    {
                                        string linkVisado = $"{baseUrl}/Operaciones/Index?handler=RespuestaGuiaAgencia&id={idOperacion}&estado=visado";
                                        string? correoDestino = docActual?.IdAgenciaAduana.HasValue == true
                                            ? await db.AgenciasAduanas.AsNoTracking()
                                                .Where(a => a.Id == docActual.IdAgenciaAduana.Value)
                                                .Select(a => a.CorreoContacto)
                                                .FirstOrDefaultAsync()
                                            : null;
                                        if (string.IsNullOrWhiteSpace(correoDestino))
                                        {
                                            if (docActual != null)
                                            {
                                                string logSinCorreo = $"<div style='border-left:2px solid #64748b; padding:6px; margin-bottom:6px; background:#f8fafc;'><div style='font-weight:800; color:#475569; font-size:10px;'>RECORDATORIO NO ENVIADO</div><div style='font-size:10px; color:#64748b;'>La agencia asignada no tiene correo configurado.</div></div>\n";
                                                docActual.LogGuia = logSinCorreo + (docActual.LogGuia ?? "");
                                                await db.SaveChangesAsync();
                                            }
                                            return;
                                        }
                                        string htmlRecordatorio = $@"<div style='font-family:Arial,sans-serif;max-width:580px;margin:0 auto;'><div style='background:linear-gradient(135deg,#b91c1c 0%,#7f1d1d 100%);padding:24px 28px;border-radius:8px 8px 0 0;text-align:center;'><h2 style='color:#fff;margin:0;font-size:18px;'>⏰ Recordatorio: Visación Pendiente</h2><p style='color:#fecaca;margin:6px 0 0;font-size:13px;'>Booking: <strong style='color:#fff;'>{bookingStr}</strong></p></div><div style='background:#fff;padding:28px;border:1px solid #e2e8f0;border-top:none;border-radius:0 0 8px 8px;'><p style='font-size:14px;color:#475569;line-height:1.6;'>Estimado equipo de Agencia,</p><p style='font-size:14px;color:#475569;line-height:1.6;'>El sistema detecta que han pasado <strong>más de 30 minutos</strong> desde que se marcó el inicio del proceso de visación para el Booking <strong style='color:#0f172a;'>{bookingStr}</strong>, y aún no se ha confirmado su término.</p><div style='background:#f8fafc;border:1px solid #e2e8f0;border-radius:8px;padding:20px;margin:24px 0;text-align:center;'><p style='font-size:13px;font-weight:700;color:#0f172a;text-transform:uppercase;margin:0 0 14px;'>Si la guía ya fue visada, por favor confírmelo aquí:</p><a href='{linkVisado}' style='background:#16a34a;color:#fff;padding:14px 22px;text-decoration:none;border-radius:6px;font-weight:800;font-size:13px;display:inline-block;'>✅ CONFIRMAR GUÍA VISADA</a></div></div></div>";
                                        await emailSvc.EnviarCorreoAsync(correoDestino, $"[ALERTA AUTOMÁTICA] Visación Pendiente — BK: {bookingStr?.ToUpperInvariant()}", htmlRecordatorio);
                                        string logAuto = $"<div style='border-left:2px solid #f59e0b; padding:6px; margin-bottom:6px; background:#fffbeb; border-top:1px solid #fde68a; border-right:1px solid #fde68a; border-bottom:1px solid #fde68a;'><div style='display:flex; justify-content:space-between; align-items:center; margin-bottom:4px;'><span style='font-weight:800; color:#d97706; text-transform:uppercase; font-size:10px;'>⏰ RECORDATORIO ENVIADO</span><span style='color:#64748b; font-size:9px;'>{DateTime.Now:dd/MM/yyyy HH:mm}</span></div><div style='color:#475569; font-size:10px; margin-bottom:3px;'>Por: <strong>Sistema Automático</strong></div><div style='color:#1e293b; font-size:11px; line-height:1.2;'>Alerta por demora enviada a {correoDestino}</div></div>\n";
                                        if (docActual != null) { docActual.LogGuia = logAuto + docActual.LogGuia; }
                                        await db.SaveChangesAsync();
                                    }
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Error no controlado en temporizador de {Clase}", nameof(IndexModel));
                            using (var scope = _scopeFactory.CreateScope())
                            {
                                var db = scope.ServiceProvider.GetRequiredService<AtilsonContext>(); var opError = await db.Operaciones.Include(o => o.OperacionesDocumentales).FirstOrDefaultAsync(o => o.Id == idOperacion);
                                if (opError != null) { var docError = opError.OperacionesDocumentales.FirstOrDefault(); if (docError != null) { string logError = $"<div style='border-left:2px solid #dc2626; padding:6px; margin-bottom:6px; background:#fef2f2;'><div style='font-weight:800; color:#dc2626; font-size:10px;'>❌ ERROR EN TEMPORIZADOR</div><div style='font-size:10px; color:#1e293b;'>{ex.Message}</div></div>\n"; docError.LogGuia = logError + docError.LogGuia; await db.SaveChangesAsync(); } }
                            }
                        }
                    });
                }
                string htmlResponse = $@"<!DOCTYPE html><html lang='es'><head><meta charset='UTF-8'><meta name='viewport' content='width=device-width, initial-scale=1.0'><title>{textoEstado} — Atilson Cargo</title><style>body{{font-family:'Segoe UI',sans-serif;background:#f1f5f9;display:flex;justify-content:center;align-items:center;height:100vh;margin:0;}}.card{{background:#fff;padding:40px;border-radius:12px;box-shadow:0 10px 25px rgba(0,0,0,.1);text-align:center;max-width:450px;border-top:6px solid {color};}}h1{{color:{color};margin-top:0;}}p{{color:#475569;line-height:1.6;font-size:15px;}}</style></head><body><div class='card'><h1>{emoji} {textoEstado}</h1><p>Hemos registrado la confirmación en el sistema de Atilson Cargo SpA.<br>Nuestros operadores han sido notificados automáticamente.</p><p style='font-size:13px;color:#94a3b8;margin-top:30px;'>Ya puede cerrar esta pestaña.</p></div></body></html>";
                return Content(htmlResponse, "text/html");
            }
            catch (Exception ex) { _logger.LogError(ex, "Error no controlado en {Clase}", nameof(IndexModel)); return Content($"Error al procesar: {ex.Message}"); }
        }

        public async Task<IActionResult> OnGetGuardarCambiosBLAsync(int id, string comentariosCliente)
        {
            try
            {
                var op = await _context.Operaciones.Include(o => o.OperacionesDocumentales).FirstOrDefaultAsync(o => o.Id == id);
                if (op != null)
                {
                    var doc = op.OperacionesDocumentales.FirstOrDefault();
                    if (doc != null) doc.EstadoDocumental = "CAMBIOS B/L";
                    RegistrarHito(op, "DOCUMENTAL", $"El cliente ha RECHAZADO el Borrador de B/L y solicita los siguientes cambios: \"{comentariosCliente}\"");
                    _context.DocumentosAdicionalesOperacion.Add(AtilsonCargoSpa.Helpers.EventosDocumentales.Crear(op.Id, null,
                        AtilsonCargoSpa.Helpers.EventosDocumentales.MatrizCambios, $"El cliente pidió cambios: {comentariosCliente}", "Cliente"));
                    op.FechaModificacion = DateTime.Now; await _context.SaveChangesAsync();
                    string htmlResponse = $@"<!DOCTYPE html><html lang='es'><head><meta charset='UTF-8'><meta name='viewport' content='width=device-width, initial-scale=1.0'><title>Cambios Registrados - Atilson Cargo</title><style>body {{ font-family: 'Segoe UI', Tahoma, Geneva, Verdana, sans-serif; background-color: #f1f5f9; display: flex; justify-content: center; align-items: center; height: 100vh; margin: 0; padding: 20px; }} .card {{ background: white; padding: 40px; border-radius: 12px; box-shadow: 0 10px 25px rgba(0,0,0,0.1); text-align: center; max-width: 450px; border-top: 6px solid #eab308; }} h1 {{ color: #eab308; margin-top: 0; }} p {{ color: #475569; line-height: 1.6; font-size: 15px; }}</style></head><body><div class='card'><h1>¡Correcciones Registradas!</h1><p>Hemos guardado sus comentarios exitosamente. Nuestro equipo de operaciones ha sido notificado y gestionará la corrección con la naviera a la brevedad.</p><p style='font-size: 13px; color: #94a3b8; margin-top: 30px;'>Ya puede cerrar esta pestaña.</p></div></body></html>";
                    return Content(htmlResponse, "text/html");
                }
                return Content("Operación no encontrada.");
            }
            catch { return Content("Error al procesar su solicitud."); }
        }

        public async Task<JsonResult> OnGetCalcularDistanciaLogisticaAsync(string origen, string destino)
        {
            if (string.IsNullOrWhiteSpace(origen) || string.IsNullOrWhiteSpace(destino))
                return new JsonResult(new { success = false, mensaje = "Orígenes inválidos" });

            try
            {
                using var client = new HttpClient();
                // Nominatim exige un User-Agent, de lo contrario bloquea la petición
                client.DefaultRequestHeaders.Add("User-Agent", "AtilsonCargoERP/1.0");

                // 1. Obtener Coordenadas Ciudad Origen
                var coordOrigen = await ObtenerCoordenadasCiudadAsync(client, origen);
                if (coordOrigen == null) return new JsonResult(new { success = false, mensaje = $"No se ubicó {origen}" });

                // 2. Obtener Coordenadas Ciudad Destino
                var coordDestino = await ObtenerCoordenadasCiudadAsync(client, destino);
                if (coordDestino == null) return new JsonResult(new { success = false, mensaje = $"No se ubicó {destino}" });

                // 3. Calcular Distancia Terrestre Real con OSRM
                string osrmUrl = $"http://router.project-osrm.org/route/v1/driving/{coordOrigen.Value.lon},{coordOrigen.Value.lat};{coordDestino.Value.lon},{coordDestino.Value.lat}?overview=false";
                var responseOsrm = await client.GetAsync(osrmUrl);

                if (responseOsrm.IsSuccessStatusCode)
                {
                    var jsonString = await responseOsrm.Content.ReadAsStringAsync();
                    using var doc = JsonDocument.Parse(jsonString);
                    var routes = doc.RootElement.GetProperty("routes");

                    if (routes.GetArrayLength() > 0)
                    {
                        // La API entrega en metros, lo pasamos a Kilómetros (1 decimal)
                        var distanceMeters = routes[0].GetProperty("distance").GetDouble();
                        double distanceKm = Math.Round(distanceMeters / 1000.0, 1);

                        return new JsonResult(new { success = true, distanciaKm = distanceKm });
                    }
                }
                return new JsonResult(new { success = false, mensaje = "No se pudo trazar la ruta." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error no controlado en {Clase}", nameof(IndexModel));
                return new JsonResult(new { success = false, mensaje = ex.Message });
            }
        }

        // Método auxiliar de geolocalización
        private async Task<(string lat, string lon)?> ObtenerCoordenadasCiudadAsync(HttpClient client, string ciudad)
        {
            // Agregamos ", Chile" para asegurar que ubica la comuna correctamente
            string search = Uri.EscapeDataString(ciudad + ", Chile");
            string url = $"https://nominatim.openstreetmap.org/search?q={search}&format=json&limit=1";

            var response = await client.GetAsync(url);
            if (response.IsSuccessStatusCode)
            {
                var jsonString = await response.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(jsonString);
                if (doc.RootElement.GetArrayLength() > 0)
                {
                    var first = doc.RootElement[0];
                    return (first.GetProperty("lat").GetString()!, first.GetProperty("lon").GetString()!);
                }
            }
            return null;
        }

        // "Seguir Camión" (Transporte, Asignación Preliminar/Final): traza en el mapa el
        // recorrido planificado Depósito de retiro -> Planta(s) de carga -> Puerto de entrega.
        // No es tracking GPS en vivo (no hay esa fuente de datos) — es la ruta esperada según
        // las ubicaciones ya configuradas, igual que ya hace OnGetCalcularDistanciaLogisticaAsync
        // para el requerimiento interplanta, pero con varias paradas y devolviendo la geometría
        // completa para dibujarla.
        public async Task<JsonResult> OnGetCalcularRutaTransporteAsync(string? deposito, string? planta, string? planta2, string? planta3, string? puerto, string? terminal)
        {
            if (string.IsNullOrWhiteSpace(planta) || string.IsNullOrWhiteSpace(puerto))
                return new JsonResult(new { success = false, mensaje = "Faltan la Planta de carga y/o el Puerto para trazar la ruta." });

            // Ubicación de cada parada (oct-2026): ver Services/UbicacionesRutaService.cs — usa el
            // enlace de Google Maps de la planta, el terminal portuario y solo resultados en Chile.
            if (HttpContext.RequestServices.GetService(typeof(AtilsonCargoSpa.Services.UbicacionesRutaService)) is not AtilsonCargoSpa.Services.UbicacionesRutaService ubic)
                return new JsonResult(new { success = false, mensaje = "Servicio de ubicaciones no disponible." });

            try
            {
                // Una parada que no se puede ubicar no oculta las demás: se informa cuál falta y cómo corregirla.
                var paradas = new List<AtilsonCargoSpa.Services.ParadaRuta>();
                var avisos = new List<string>();
                async Task Agregar(Task<(AtilsonCargoSpa.Services.ParadaRuta? Parada, string? Error)> tarea)
                {
                    var (parada, error) = await tarea;
                    if (parada != null) paradas.Add(parada); else avisos.Add(error ?? "No se pudo ubicar una de las paradas.");
                }

                if (!string.IsNullOrWhiteSpace(deposito) && deposito.Trim() != "-") await Agregar(ubic.UbicarDepositoAsync(deposito.Trim()));
                await Agregar(ubic.UbicarPlantaAsync(planta.Trim()));
                if (!string.IsNullOrWhiteSpace(planta2)) await Agregar(ubic.UbicarPlantaAsync(planta2.Trim()));
                if (!string.IsNullOrWhiteSpace(planta3)) await Agregar(ubic.UbicarPlantaAsync(planta3.Trim()));
                await Agregar(ubic.UbicarPuertoAsync(puerto.Trim(), terminal));
                if (paradas.Count < 2) return new JsonResult(new { success = false, mensaje = string.Join(" ", avisos) });

                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
                client.DefaultRequestHeaders.Add("User-Agent", "AtilsonCargoERP/1.0");
                string coordsStr = string.Join(";", paradas.Select(p => $"{p.Lon.ToString(System.Globalization.CultureInfo.InvariantCulture)},{p.Lat.ToString(System.Globalization.CultureInfo.InvariantCulture)}"));
                string osrmUrl = $"https://router.project-osrm.org/route/v1/driving/{coordsStr}?overview=full&geometries=geojson";

                double? distanciaKm = null, duracionMin = null;
                var polilinea = new List<double[]>();
                // 18-nov: tiempos por tramo (de dónde a dónde y cuántos km), para que el seguimiento
                // diga claro «Ruta estimada: Planta a Puerto».
                var tramosKm = new List<(double Km, double Min)>();
                try
                {
                    var respOsrm = await client.GetAsync(osrmUrl);
                    if (respOsrm.IsSuccessStatusCode)
                    {
                        using var doc = JsonDocument.Parse(await respOsrm.Content.ReadAsStringAsync());
                        var routes = doc.RootElement.GetProperty("routes");
                        if (routes.GetArrayLength() > 0)
                        {
                            var rutaEl = routes[0];
                            distanciaKm = Math.Round(rutaEl.GetProperty("distance").GetDouble() / 1000.0, 1);
                            duracionMin = Math.Round(rutaEl.GetProperty("duration").GetDouble() / 60.0, 0);
                            if (rutaEl.TryGetProperty("legs", out var legs))
                                foreach (var leg in legs.EnumerateArray())
                                    tramosKm.Add((leg.GetProperty("distance").GetDouble() / 1000.0, leg.GetProperty("duration").GetDouble() / 60.0));
                            // GeoJSON viene como [lon, lat]; Leaflet usa [lat, lon].
                            foreach (var c in rutaEl.GetProperty("geometry").GetProperty("coordinates").EnumerateArray())
                                polilinea.Add(new double[] { c[1].GetDouble(), c[0].GetDouble() });
                        }
                    }
                }
                catch (Exception exRuta) when (exRuta is HttpRequestException or TaskCanceledException or JsonException)
                {
                    _logger.LogInformation("OSRM no respondió para la ruta de transporte: {Error}", exRuta.Message);
                }

                // Sin trazado por carretera igual se muestran las paradas bien ubicadas (unidas en línea recta).
                if (polilinea.Count == 0) polilinea = paradas.Select(p => new[] { p.Lat, p.Lon }).ToList();

                var tramos = new List<object>();
                if (tramosKm.Count == paradas.Count - 1)
                    for (int i = 0; i < tramosKm.Count; i++)
                        tramos.Add(new
                        {
                            desdeTipo = paradas[i].Tipo, desde = paradas[i].Nombre,
                            hastaTipo = paradas[i + 1].Tipo, hasta = paradas[i + 1].Nombre,
                            distanciaKm = Math.Round(tramosKm[i].Km, 1), duracionMin = Math.Round(tramosKm[i].Min, 0)
                        });
                // Tramo prioritario: desde la (primera) planta hasta el puerto.
                object? plantaPuerto = null;
                int iPlanta = paradas.FindIndex(p => p.Tipo == "planta");
                int iPuerto = paradas.FindLastIndex(p => p.Tipo == "puerto");
                if (tramosKm.Count == paradas.Count - 1 && iPlanta >= 0 && iPuerto > iPlanta)
                    plantaPuerto = new
                    {
                        desde = paradas[iPlanta].Nombre, hasta = paradas[iPuerto].Nombre,
                        distanciaKm = Math.Round(tramosKm.Skip(iPlanta).Take(iPuerto - iPlanta).Sum(t => t.Km), 1),
                        duracionMin = Math.Round(tramosKm.Skip(iPlanta).Take(iPuerto - iPlanta).Sum(t => t.Min), 0)
                    };

                return new JsonResult(new
                {
                    success = true,
                    distanciaKm,
                    duracionMin,
                    tramos,
                    plantaPuerto,
                    trazadoPorCarretera = distanciaKm != null,
                    avisos,
                    puntos = paradas.Select(p => new
                    {
                        tipo = p.Tipo,
                        etiqueta = p.Nombre,
                        lat = p.Lat.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        lon = p.Lon.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        precision = p.Precision,
                        aproximada = p.Aproximada
                    }),
                    ruta = polilinea
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error no controlado en {Clase}", nameof(IndexModel));
                return new JsonResult(new { success = false, mensaje = ex.Message });
            }
        }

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

        public async Task<IActionResult> OnGetRespuestaCertificadoClienteAsync(string id, string tipo, string respuesta)
        {
            try
            {
                int realId = int.Parse(id.Replace("sub-", "").Replace("v3-", ""));
                var op = await _context.Operaciones.Include(o => o.OperacionesDocumentales).FirstOrDefaultAsync(o => o.Id == realId);
                if (op == null) return Content("Operación no encontrada.");

                string nombreCert = tipo == "san" ? "Sanitario" : "de Captura";
                var doc = op.OperacionesDocumentales.FirstOrDefault();

                if (respuesta == "recibido")
                {
                    if (doc != null)
                    {
                        string logEntry = $"<div style='border-left:2px solid #0ea5e9; padding:6px; margin-bottom:6px; background:#f0f9ff; border-top:1px solid #bae6fd; border-right:1px solid #bae6fd; border-bottom:1px solid #bae6fd;'><div class='d-flex justify-content-between align-items-center mb-1'><span style='font-weight:800; color:#0284c7; text-transform:uppercase; font-size:10px;'>RESPUESTA CLIENTE</span><span style='color:#64748b; font-size:9px;'>{DateTime.Now:dd/MM/yyyy HH:mm}</span></div><div style='color:#475569; font-size:10px; margin-bottom:3px;'>Por: <strong>Cliente</strong></div><div style='color:#1e293b; font-size:11px; line-height:1.2;'>El cliente confirmó la <strong style='color:#0284c7;'>RECEPCIÓN</strong> del Certificado {nombreCert}.</div></div>\n";
                        if (tipo == "san") doc.LogSanitario = logEntry + (doc.LogSanitario ?? ""); else if (tipo == "cap") doc.LogCaptura = logEntry + (doc.LogCaptura ?? "");
                    }
                    op.FechaModificacion = DateTime.Now; await _context.SaveChangesAsync();
                    return Content($@"<!DOCTYPE html><html lang='es'><head><meta charset='UTF-8'><title>Recepción Confirmada</title><style>body{{font-family:'Segoe UI',sans-serif;background:#f1f5f9;display:flex;justify-content:center;align-items:center;height:100vh;margin:0;}}.card{{background:#fff;padding:40px;border-radius:12px;box-shadow:0 10px 25px rgba(0,0,0,.1);text-align:center;max-width:450px;border-top:6px solid #0ea5e9;}}h1{{color:#0ea5e9;margin-top:0;}}p{{color:#475569;line-height:1.6;font-size:15px;}}</style></head><body><div class='card'><h1>¡Recepción Confirmada!</h1><p>Hemos registrado la recepción del Certificado {nombreCert}.</p><p style='font-size:13px;color:#94a3b8;margin-top:30px;'>Ya puede cerrar esta pestaña.</p></div></body></html>", "text/html");
                }

                bool aprobado = respuesta == "aprobar";
                if (aprobado)
                {
                    if (doc != null)
                    {
                        string tagResultado = tipo == "san" ? "VISTO BUENO" : "APROBADO";
                        string logEntry = $"<div style='border-left:2px solid #10b981; padding:6px; margin-bottom:6px; background:#f0fdf4; border-top:1px solid #bbf7d0; border-right:1px solid #bbf7d0; border-bottom:1px solid #bbf7d0;'><div class='d-flex justify-content-between align-items-center mb-1'><span style='font-weight:800; color:#16a34a; text-transform:uppercase; font-size:10px;'>RESPUESTA CLIENTE</span><span style='color:#64748b; font-size:9px;'>{DateTime.Now:dd/MM/yyyy HH:mm}</span></div><div style='color:#475569; font-size:10px; margin-bottom:3px;'>Por: <strong>Cliente</strong></div><div style='color:#1e293b; font-size:11px; line-height:1.2;'>El cliente ha dado <strong style='color:#16a34a;'>{tagResultado}</strong> al Certificado {nombreCert}.</div></div>\n";
                        if (tipo == "san") doc.LogSanitario = logEntry + (doc.LogSanitario ?? ""); else if (tipo == "cap") doc.LogCaptura = logEntry + (doc.LogCaptura ?? "");
                    }
                    op.FechaModificacion = DateTime.Now; await _context.SaveChangesAsync();
                    return Content($@"<!DOCTYPE html><html lang='es'><head><meta charset='UTF-8'><meta name='viewport' content='width=device-width, initial-scale=1.0'><title>Certificado Aprobado</title><style>body {{ font-family: 'Segoe UI', Tahoma, Geneva, Verdana, sans-serif; background-color: #f1f5f9; display: flex; justify-content: center; align-items: center; height: 100vh; margin: 0; }} .card {{ background: white; padding: 40px; border-radius: 12px; box-shadow: 0 10px 25px rgba(0,0,0,0.1); text-align: center; max-width: 450px; border-top: 6px solid #16a34a; }} h1 {{ color: #16a34a; margin-top: 0; }} p {{ color: #475569; line-height: 1.6; font-size: 16px; }}</style></head><body><div class='card'><h1>¡Certificado Aprobado!</h1><p>Hemos registrado su aprobación del Certificado {nombreCert} en nuestro sistema.</p><p style='font-size: 13px; color: #94a3b8; margin-top: 30px;'>Ya puede cerrar esta pestaña.</p></div></body></html>", "text/html");
                }
                else
                {
                    var req = HttpContext.Request; string baseUrl = $"{req.Scheme}://{req.Host}"; string formAction = $"{baseUrl}/Operaciones/Index";
                    return Content($@"<!DOCTYPE html><html lang='es'><head><meta charset='UTF-8'><meta name='viewport' content='width=device-width, initial-scale=1.0'><title>Solicitar Cambios</title><style>body {{ font-family: 'Segoe UI', Tahoma, Geneva, Verdana, sans-serif; background-color: #f1f5f9; display: flex; justify-content: center; align-items: center; height: 100vh; margin: 0; padding: 20px; box-sizing: border-box; }} .card {{ background: white; padding: 40px; border-radius: 12px; box-shadow: 0 10px 25px rgba(0,0,0,0.1); text-align: center; max-width: 500px; width: 100%; border-top: 6px solid #dc2626; box-sizing: border-box; }} h1 {{ color: #dc2626; margin-top: 0; font-size: 22px; }} p {{ color: #475569; line-height: 1.5; font-size: 14px; margin-bottom: 25px; }} textarea {{ width: 100%; padding: 15px; border: 1px solid #cbd5e1; border-radius: 8px; font-family: inherit; font-size: 14px; margin-bottom: 20px; box-sizing: border-box; resize: vertical; min-height: 140px; outline: none; transition: border-color 0.2s; }} textarea:focus {{ border-color: #dc2626; box-shadow: 0 0 0 3px rgba(220,38,38,0.1); }} button {{ background-color: #dc2626; color: white; border: none; padding: 14px 24px; border-radius: 8px; font-weight: bold; font-size: 15px; cursor: pointer; transition: background 0.2s; width: 100%; }} button:hover {{ filter: brightness(0.9); }}</style></head><body><div class='card'><h1>Correcciones Certificado {nombreCert}</h1><p>Por favor, indique detalladamente las correcciones que necesita realizar en el documento:</p><form method='GET' action='{formAction}'><input type='hidden' name='handler' value='GuardarCambiosCertificadoCliente' /><input type='hidden' name='id' value='{id}' /><input type='hidden' name='tipo' value='{tipo}' /><textarea name='comentariosCliente' placeholder='Ej: Favor corregir el peso bruto y actualizar la dirección...' required></textarea><button type='submit'>Enviar Correcciones a Operaciones</button></form></div></body></html>", "text/html");
                }
            }
            catch { return Content("Error al procesar solicitud."); }
        }


        public async Task<IActionResult> OnPostMarcarRoleoAtendidoAsync(int idRegistro)
        {
            var registro = await _context.RoleosCancelaciones.FindAsync(idRegistro);
            if (registro == null) return new JsonResult(new { success = false, message = "Registro no encontrado." });
            registro.Atendido = true;
            await _context.SaveChangesAsync();
            return new JsonResult(new { success = true });
        }

        // 1. NUEVO HANDLER PARA ELIMINAR/ARCHIVAR SOLICITUDES DEL PORTAL
        public async Task<IActionResult> OnPostArchivarCotizacionAsync(int idCotizacion)
        {
            var cotizacion = await _context.Cotizaciones.FindAsync(idCotizacion);
            if (cotizacion != null)
            {
                cotizacion.Activo = false;
                cotizacion.Estado = "ARCHIVADO";
                await _context.SaveChangesAsync();
                return new JsonResult(new { success = true });
            }
            return new JsonResult(new { success = false, message = "Cotización no encontrada." });
        }
        public async Task<IActionResult> OnGetGuardarCambiosCertificadoClienteAsync(string id, string tipo, string comentariosCliente)
        {
            try
            {
                int realId = int.Parse(id.Replace("sub-", "").Replace("v3-", ""));
                var op = await _context.Operaciones.Include(o => o.OperacionesDocumentales).FirstOrDefaultAsync(o => o.Id == realId);
                if (op != null)
                {
                    string nombreCert = tipo == "san" ? "Sanitario" : "de Captura"; var doc = op.OperacionesDocumentales.FirstOrDefault();
                    if (doc != null)
                    {
                        string logEntry = $"<div style='border-left:2px solid #dc2626; padding:6px; margin-bottom:6px; background:#fef2f2; border-top:1px solid #fecaca; border-right:1px solid #fecaca; border-bottom:1px solid #fecaca;'><div class='d-flex justify-content-between align-items-center mb-1'><span style='font-weight:800; color:#dc2626; text-transform:uppercase; font-size:10px;'>RESPUESTA CLIENTE (RECHAZO)</span><span style='color:#64748b; font-size:9px;'>{DateTime.Now:dd/MM/yyyy HH:mm}</span></div><div style='color:#475569; font-size:10px; margin-bottom:3px;'>Por: <strong>Cliente</strong></div><div style='color:#1e293b; font-size:11px; line-height:1.2;'>El cliente ha <strong style='color:#dc2626;'>RECHAZADO</strong> el Certificado {nombreCert} y solicita los siguientes cambios:<br><em>\"{comentariosCliente}\"</em></div></div>\n";
                        if (tipo == "san") doc.LogSanitario = logEntry + (doc.LogSanitario ?? ""); else if (tipo == "cap") doc.LogCaptura = logEntry + (doc.LogCaptura ?? "");
                    }
                    op.FechaModificacion = DateTime.Now; await _context.SaveChangesAsync();
                    return Content($@"<!DOCTYPE html><html lang='es'><head><meta charset='UTF-8'><meta name='viewport' content='width=device-width, initial-scale=1.0'><title>Cambios Registrados</title><style>body {{ font-family: 'Segoe UI', Tahoma, Geneva, Verdana, sans-serif; background-color: #f1f5f9; display: flex; justify-content: center; align-items: center; height: 100vh; margin: 0; padding: 20px; }} .card {{ background: white; padding: 40px; border-radius: 12px; box-shadow: 0 10px 25px rgba(0,0,0,0.1); text-align: center; max-width: 450px; border-top: 6px solid #eab308; }} h1 {{ color: #eab308; margin-top: 0; }} p {{ color: #475569; line-height: 1.6; font-size: 15px; }}</style></head><body><div class='card'><h1>¡Correcciones Registradas!</h1><p>Hemos guardado sus comentarios exitosamente. Nuestro equipo ha sido notificado y gestionará la corrección a la brevedad.</p><p style='font-size: 13px; color: #94a3b8; margin-top: 30px;'>Ya puede cerrar esta pestaña.</p></div></body></html>", "text/html");
                }
                return Content("Operación no encontrada.");
            }
            catch { return Content("Error al procesar su solicitud."); }
        }

        public async Task<IActionResult> OnGetRespuestaGuiaAgenciaAsync(int id, string estado)
        {
            try
            {
                var op = await _context.Operaciones.Include(o => o.OperacionesDocumentales).FirstOrDefaultAsync(o => o.Id == id);
                if (op == null) return Content("Operación no encontrada.");
                var doc = op.OperacionesDocumentales.FirstOrDefault();
                string textoEstado = estado == "visado" ? "Guía Visada" : "En Proceso de Visación";
                string color = estado == "visado" ? "#16a34a" : "#0ea5e9"; string colorBg = estado == "visado" ? "#f0fdf4" : "#f0f9ff"; string colorBorder = estado == "visado" ? "#bbf7d0" : "#bae6fd"; string emoji = estado == "visado" ? "✅" : "📋";
                string logEntry = $"<div style='border-left:2px solid {color}; padding:6px; margin-bottom:6px; background:{colorBg}; border-top:1px solid {colorBorder}; border-right:1px solid {colorBorder}; border-bottom:1px solid {colorBorder};'><div style='display:flex; justify-content:space-between; align-items:center; margin-bottom:4px;'><span style='font-weight:800; color:{color}; text-transform:uppercase; font-size:10px;'>{emoji} {textoEstado.ToUpper()}</span><span style='color:#64748b; font-size:9px;'>{DateTime.Now:dd/MM/yyyy HH:mm}</span></div><div style='color:#475569; font-size:10px; margin-bottom:3px;'>Por: <strong>Agencia de Aduanas</strong></div><div style='color:#1e293b; font-size:11px; line-height:1.2;'>La agencia ha confirmado: <strong style='color:{color};'>{textoEstado}</strong></div></div>\n";
                if (doc != null) doc.LogGuia = logEntry + (doc.LogGuia ?? "");
                RegistrarHito(op, "DOCUMENTAL", $"Agencia confirmó estado de Guía de Despacho: {textoEstado}"); op.FechaModificacion = DateTime.Now; await _context.SaveChangesAsync();

                if (estado == "proceso" && _configuration.GetValue<bool>("Correos:RecordatorioVisacionAutomatico"))
                {
                    var req = HttpContext.Request; string baseUrl = $"{req.Scheme}://{req.Host}"; int idOperacion = op.Id; string bookingStr = op.NumeroBooking ?? "S/N";
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await Task.Delay(TimeSpan.FromMinutes(30)); // Producción: recordatorio a los 30 minutos
                            using (var scope = _scopeFactory.CreateScope())
                            {
                                var db = scope.ServiceProvider.GetRequiredService<AtilsonContext>(); var emailSvc = scope.ServiceProvider.GetRequiredService<EmailService>();
                                var opActual = await db.Operaciones.Include(o => o.OperacionesDocumentales).FirstOrDefaultAsync(o => o.Id == idOperacion);
                                if (opActual != null)
                                {
                                    var docActual = opActual.OperacionesDocumentales.FirstOrDefault(); string logActual = docActual?.LogGuia?.ToUpper() ?? "";
                                    if (!logActual.Contains("GUÍA VISADA") && !logActual.Contains("GUIA VISADA") && !logActual.Contains("✅"))
                                    {
                                        string linkVisado = $"{baseUrl}/Operaciones/Index?handler=RespuestaGuiaAgencia&id={idOperacion}&estado=visado";
                                        string? correoDestino = docActual?.IdAgenciaAduana.HasValue == true
                                            ? await db.AgenciasAduanas.AsNoTracking()
                                                .Where(a => a.Id == docActual.IdAgenciaAduana.Value)
                                                .Select(a => a.CorreoContacto)
                                                .FirstOrDefaultAsync()
                                            : null;
                                        if (string.IsNullOrWhiteSpace(correoDestino))
                                        {
                                            if (docActual != null)
                                            {
                                                string logSinCorreo = $"<div style='border-left:2px solid #64748b; padding:6px; margin-bottom:6px; background:#f8fafc;'><div style='font-weight:800; color:#475569; font-size:10px;'>RECORDATORIO NO ENVIADO</div><div style='font-size:10px; color:#64748b;'>La agencia asignada no tiene correo configurado.</div></div>\n";
                                                docActual.LogGuia = logSinCorreo + (docActual.LogGuia ?? "");
                                                await db.SaveChangesAsync();
                                            }
                                            return;
                                        }
                                        string htmlRecordatorio = $@"<div style='font-family:Arial,sans-serif;max-width:580px;margin:0 auto;'><div style='background:linear-gradient(135deg,#b91c1c 0%,#7f1d1d 100%);padding:24px 28px;border-radius:8px 8px 0 0;text-align:center;'><h2 style='color:#fff;margin:0;font-size:18px;'>⏰ Recordatorio: Visación Pendiente</h2><p style='color:#fecaca;margin:6px 0 0;font-size:13px;'>Booking: <strong style='color:#fff;'>{bookingStr}</strong></p></div><div style='background:#fff;padding:28px;border:1px solid #e2e8f0;border-top:none;border-radius:0 0 8px 8px;'><p style='font-size:14px;color:#475569;line-height:1.6;'>Estimado equipo de Agencia,</p><p style='font-size:14px;color:#475569;line-height:1.6;'>El sistema detecta que han pasado <strong>más de 30 minutos</strong> desde que se marcó el inicio del proceso de visación para el Booking <strong style='color:#0f172a;'>{bookingStr}</strong>, y aún no se ha confirmado su término.</p><div style='background:#f8fafc;border:1px solid #e2e8f0;border-radius:8px;padding:20px;margin:24px 0;text-align:center;'><p style='font-size:13px;font-weight:700;color:#0f172a;text-transform:uppercase;margin:0 0 14px;'>Si la guía ya fue visada, por favor confírmelo aquí:</p><a href='{linkVisado}' style='background:#16a34a;color:#fff;padding:14px 22px;text-decoration:none;border-radius:6px;font-weight:800;font-size:13px;display:inline-block;'>✅ CONFIRMAR GUÍA VISADA</a></div></div></div>";
                                        await emailSvc.EnviarCorreoAsync(correoDestino, $"[ALERTA AUTOMÁTICA] Visación Pendiente — BK: {bookingStr?.ToUpperInvariant()}", htmlRecordatorio);
                                        string logAuto = $"<div style='border-left:2px solid #f59e0b; padding:6px; margin-bottom:6px; background:#fffbeb; border-top:1px solid #fde68a; border-right:1px solid #fde68a; border-bottom:1px solid #fde68a;'><div style='display:flex; justify-content:space-between; align-items:center; margin-bottom:4px;'><span style='font-weight:800; color:#d97706; text-transform:uppercase; font-size:10px;'>⏰ RECORDATORIO ENVIADO</span><span style='color:#64748b; font-size:9px;'>{DateTime.Now:dd/MM/yyyy HH:mm}</span></div><div style='color:#475569; font-size:10px; margin-bottom:3px;'>Por: <strong>Sistema Automático</strong></div><div style='color:#1e293b; font-size:11px; line-height:1.2;'>Alerta por demora enviada a {correoDestino}</div></div>\n";
                                        if (docActual != null) { docActual.LogGuia = logAuto + docActual.LogGuia; }
                                        await db.SaveChangesAsync();
                                    }
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Error no controlado en temporizador de {Clase}", nameof(IndexModel));
                            using (var scope = _scopeFactory.CreateScope())
                            {
                                var db = scope.ServiceProvider.GetRequiredService<AtilsonContext>(); var opError = await db.Operaciones.Include(o => o.OperacionesDocumentales).FirstOrDefaultAsync(o => o.Id == idOperacion);
                                if (opError != null) { var docError = opError.OperacionesDocumentales.FirstOrDefault(); if (docError != null) { string logError = $"<div style='border-left:2px solid #dc2626; padding:6px; margin-bottom:6px; background:#fef2f2;'><div style='font-weight:800; color:#dc2626; font-size:10px;'>❌ ERROR EN TEMPORIZADOR</div><div style='font-size:10px; color:#1e293b;'>{ex.Message}</div></div>\n"; docError.LogGuia = logError + docError.LogGuia; await db.SaveChangesAsync(); } }
                            }
                        }
                    });
                }
                string htmlResponse = $@"<!DOCTYPE html><html lang='es'><head><meta charset='UTF-8'><meta name='viewport' content='width=device-width, initial-scale=1.0'><title>{textoEstado} — Atilson Cargo</title><style>body{{font-family:'Segoe UI',sans-serif;background:#f1f5f9;display:flex;justify-content:center;align-items:center;height:100vh;margin:0;}}.card{{background:#fff;padding:40px;border-radius:12px;box-shadow:0 10px 25px rgba(0,0,0,.1);text-align:center;max-width:450px;border-top:6px solid {color};}}h1{{color:{color};margin-top:0;}}p{{color:#475569;line-height:1.6;font-size:15px;}}</style></head><body><div class='card'><h1>{emoji} {textoEstado}</h1><p>Hemos registrado la confirmación en el sistema de Atilson Cargo SpA.<br>Nuestros operadores han sido notificados automáticamente.</p><p style='font-size:13px;color:#94a3b8;margin-top:30px;'>Ya puede cerrar esta pestaña.</p></div></body></html>";
                return Content(htmlResponse, "text/html");
            }
            catch (Exception ex) { _logger.LogError(ex, "Error no controlado en {Clase}", nameof(IndexModel)); return Content($"Error al procesar: {ex.Message}"); }
        }

        // =========================================================================================
        // AUTO-INYECCIÓN DE TRÁMITES A FINANZAS ("EFECTO ESPEJO EXACTO")
        // Delega al servicio compartido para que Create e Index usen exactamente el mismo motor.
        // =========================================================================================

        // El "Pagado por"/"Responsable" de las filas de Gate en Finanzas no se
        // selecciona a mano: se deriva directo de GestionaGate + PagoGate, que ya
        // son la fuente de verdad de quién gestiona y quién paga el Gate.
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
        private async Task SincronizarTodaOperacionAFinanzasAsync(int idOperacion)
        {
            await _finanzasSync.SincronizarAsync(idOperacion, User.Identity?.Name ?? "Sistema");
        }
        private bool CertEstaBloqueado(OperacionesDocumentale doc, string certKey)
            => (doc.CertsBloqueados ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Contains(certKey);

        private void BloquearCert(OperacionesDocumentale doc, string certKey)
        {
            var set = (doc.CertsBloqueados ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            set.Add(certKey);
            doc.CertsBloqueados = string.Join(",", set);
        }

        private void MarcarSinNumero(OperacionesDocumentale doc, string certKey, bool EsActiva)
        {
            var set = (doc.CertsSinNumero ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            if (EsActiva) set.Add(certKey); else set.Remove(certKey);
            doc.CertsSinNumero = string.Join(",", set);
        }

        private void BloquearSlot(OperacionesDocumentale doc, string certKey, int slot)
        {
            var set = (doc.CertsBloqueados ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            set.Add($"{certKey}{slot}");
            doc.CertsBloqueados = string.Join(",", set);
        }

        private void MarcarSinNumeroSlot(OperacionesDocumentale doc, string certKey, int slot, bool EsActiva)
        {
            string clave = $"{certKey}{slot}";
            var set = (doc.CertsSinNumero ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            if (EsActiva) set.Add(clave); else set.Remove(clave);
            doc.CertsSinNumero = string.Join(",", set);
        }

        // =========================================================================================
        // MOTOR DE SINCRONIZACIÓN ALMACENAMIENTO -> FINANZAS
        // Trasladado tal cual desde Pages/Operaciones/AlmacenamientoModel.cs (página eliminada).
        // =========================================================================================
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

                // Match por depósito + tamaño + tipo de carga + Full/Vacío, mismo patrón
                // que ya usa Gate. Si no hay match exacto (falta Estado, o el depósito
                // no tiene desglose cargado como Soto/Vigovan), cae al valor único de
                // TarifaBase/TarifaConexionReefer que ya existía — nunca se queda sin
                // cobrar nada.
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
        private void AsignarLogCert(OperacionesDocumentale doc, string certKey, string? log)
        {
            switch (certKey)
            {
                case "ori": doc.LogOrigen = log; break;
                case "fit": doc.LogFitosanitario = log; break;
                case "san": doc.LogSanitario = log; break;
                case "cap": doc.LogCaptura = log; break;
                case "coa": doc.LogCoa = log; break;
                case "dt": doc.LogDt = log; break;
                case "cod": doc.LogCodaut = log; break;
                case "cla": doc.LogClave = log; break;
                case "nep": doc.LogNeppex = log; break;
            }
        }
    }
}