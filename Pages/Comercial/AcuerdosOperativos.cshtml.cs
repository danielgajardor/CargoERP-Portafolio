using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using AtilsonCargoSpa.Helpers;
using AtilsonCargoSpa.Models;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace AtilsonCargoSpa.Pages.Comercial
{
    public class AcuerdosOperativosModel : PageModel
    {
        private readonly AtilsonContext _context;

        private readonly AtilsonCargoSpa.Services.IndicadoresEconomicosService _indicadores;

        public AcuerdosOperativosModel(AtilsonContext context, AtilsonCargoSpa.Services.IndicadoresEconomicosService indicadores)
        {
            _context = context;
            _indicadores = indicadores;
        }

        public class TxDTO
        {
            public int Id { get; set; }
            public string GrupoCobro { get; set; } = string.Empty;
            public string TipoMovimiento { get; set; } = string.Empty;
            public string Concepto { get; set; } = string.Empty;
            public decimal MontoNeto { get; set; }
            public decimal ProfitHandling { get; set; }
            public string Moneda { get; set; } = string.Empty;
            public string? Justificacion { get; set; }
            public bool TarifaManual { get; set; }

            // true = exento de IVA (Rebate, BL configurada sin IVA). Desde oct-2026 los
            // conceptos Marítimos van + IVA salvo que vengan marcados exentos.
            public bool? IvaExento { get; set; }

            // Tasa (UF o Dólar) usada al convertir a CLP.
            public decimal? TipoCambio { get; set; }

            // Monto original en USD ANTES de convertir a CLP (oct-2026: viene de
            // TransaccionesFinanciera.MontoOriginalUsd, guardado tal cual por
            // FinanzasSyncService — nunca se reconstruye dividiendo MontoNeto/TipoCambio
            // acá, por el mismo motivo que explica el comentario de ese campo en el
            // modelo: el tipo de cambio puede haber cambiado entre el momento en que se
            // guardó y el momento en que se renderiza la página). Antes solo se
            // informaba para Gate-Out/In; ahora cualquier concepto convertido a CLP
            // (incluido Marítimo: Late Arrival, Roleo, Cancelación, etc.) también la trae.
            public decimal? MontoOriginalUsd { get; set; }

            // Para no dejar cambiar desde aquí un cobro ya facturado o pagado en Finanzas.
            public string? EstadoFila { get; set; }
            public string? NumeroDocumento { get; set; }
        }

        public class BookingPricingDTO
        {
            public int IdOperacion { get; set; }
            public string NumeroBooking { get; set; } = string.Empty;
            public string Cliente { get; set; } = string.Empty;
            // Tipo de servicio real del booking (EXP INTEGRAL, IMP MAR + DOC...).
            public int? IdTipoServicio { get; set; }
            public string TipoServicio { get; set; } = string.Empty;
            public bool TieneAlmacenamiento { get; set; }
            public bool OperacionBloqueada { get; set; }
            public string Pol { get; set; } = string.Empty;
            public string Pod { get; set; } = string.Empty;
            public string TipoContenedor { get; set; } = string.Empty;
            public string Naviera { get; set; } = string.Empty;
            public List<TxDTO> Transacciones { get; set; } = new();

            // Datos para mostrar el desglose de Gate por componentes (BL_FEE,
            // CONTROL_SELLO, GATE_OUT, etc.) cuando la naviera factura Gate con
            // tarifa plana desglosada, en vez de un valor único por movimiento.
            public bool AplicaTarifaGatePlana { get; set; }
            public int? IdNaviera { get; set; }
            public string TipoGate { get; set; } = "DRY";

            // PROPIEDADES PARA INTERPLANTA
            public bool TieneInterplanta { get; set; }
            public string RutaInterplanta { get; set; } = string.Empty;

            // PROPIEDADES PARA ALERTA DE TARIFA PENDIENTE
            public bool TieneConceptoPendiente { get; set; }
            public List<string> ConceptosPendientes { get; set; } = new();
            public int Contenedores => 1 + Unidades.Count;

            // MATRIZ DE TARIFA PLANA — solo poblada cuando el cliente es EsClienteEspecial.
            // Clave = concepto documental canónico, Valor = true si ese concepto está
            // cubierto por el paquete (EsServicioGratuito en TarifasCliente) y por lo
            // tanto NO se cobra aparte en este booking.
            public bool EsClienteEspecial { get; set; }
            public Dictionary<string, bool> MatrizTarifaPlana { get; set; } = new();

            // Contenedores del booking (nov-2026), para rotular los cobros por contenedor
            // (Late Arrival, Extra Late Arrival, flete...) con "2° · MSKU1234567".
            public string? NumeroContenedor { get; set; }
            public List<(int Id, string? Nro)> Unidades { get; set; } = new();
        }

        /// <summary>
        /// Conceptos que Control Financiero refleja en CLP aunque se cobren en USD (el USD queda
        /// como referencia, al dólar del día del acuerdo): Emisión BL, Late Arrival, Extra Late y
        /// demás recargos marítimos, Gate e ISPS. Flete, Roleo, Cancelación / No-Show, Rebate y
        /// el resto se quedan en la moneda del acuerdo.
        /// </summary>
        public static bool SeReflejaEnClp(string grupoCobro, string? concepto, bool veniaConvertido)
        {
            string c = (concepto ?? "").ToUpperInvariant();
            if (grupoCobro == "Marítimo")
                return !AtilsonCargoSpa.Pages.Finanzas.ControlFinancieroModel.EsFleteMaritimo(concepto)
                    && !AtilsonCargoSpa.Services.FinanzasSyncService.EsPenalidadNavieraEnUsd(concepto)
                    && !c.StartsWith("REBATE");
            return veniaConvertido || grupoCobro == "Depósito" || grupoCobro == "Gate-Out/In" || c.Contains("ISPS") || c.Contains("GATE OUT") || c.Contains("GATE IN");
        }

        public List<BookingPricingDTO> Bookings { get; set; } = new();

        /// <summary>Detalle de un booking (se carga al desplegar su fila).</summary>
        public class BookingDetalleVista
        {
            public BookingPricingDTO Booking { get; set; } = new();
            public List<TarifaGate> ComponentesGate { get; set; } = new();
        }

        // Mismos conceptos documentales que Comercial puede marcar como
        // EsServicioGratuito al crear una TarifasCliente — ver checkbox "¿Servicio
        // Gratuito?" en Comercial/Index.cshtml. Si se agrega un concepto nuevo ahí,
        // agrégalo aquí también para que aparezca en la matriz.
        private static readonly string[] ConceptosDocumentalesPaquete = {
            "Honorarios Agencia",
            "Legalización / Emisión DUS",
            "Certificado de Origen",
            "Certificado Fitosanitario",
            "Certificado Sanitario",
            "Certificado de Captura",
            "Seguridad de la Carga ISPS"
        };

        // Mismo criterio de match normalizado y bidireccional que usa
        // FinanzasSyncService.EsConceptoGratuitoCliente, para que esta matriz nunca
        // se desincronice de lo que realmente aplica el motor financiero.
        private static bool ConceptoCubiertoPorTarifaPlana(string conceptoCanon, List<string> conceptosGratuitos)
        {
            if (!conceptosGratuitos.Any()) return false;
            string baseConcepto = conceptoCanon.ToUpper();
            return conceptosGratuitos.Any(c => !string.IsNullOrWhiteSpace(c) &&
                (baseConcepto.Contains(c.ToUpper()) || c.ToUpper().Contains(baseConcepto)));
        }

        public async Task OnGetAsync()
        {
            Bookings = await CargarBookingsAsync(null);
        }

        /// <summary>Líneas proveedor / cliente de un booking (nov-2026): la lista inicial solo trae las filas resumen.</summary>
        public async Task<IActionResult> OnGetBookingAsync(int idOperacion)
        {
            var booking = (await CargarBookingsAsync(idOperacion)).FirstOrDefault();
            if (booking == null) return NotFound();
            var componentes = booking.AplicaTarifaGatePlana
                ? await _context.TarifasGate.AsNoTracking()
                    .Where(t => t.EsActiva && t.Componente != null && t.IdNaviera == booking.IdNaviera)
                    .ToListAsync()
                : new List<TarifaGate>();
            return Partial("_AcuerdoBooking", new BookingDetalleVista { Booking = booking, ComponentesGate = componentes });
        }

        private async Task<List<BookingPricingDTO>> CargarBookingsAsync(int? idOperacion)
        {
            var consulta = _context.Operaciones
                .AsNoTracking()
                .Include(o => o.IdClienteNavigation)
                .Include(o => o.IdNavieraNavigation)
                .Include(o => o.IdPuertoOrigenNavigation)
                .Include(o => o.IdPuertoDestinoNavigation)
                .Include(o => o.OperacionesTerrestres)
                .Include(o => o.OperacionesAlmacenamientos)
                .Include(o => o.TransaccionesFinancieras)
                .Include(o => o.Unidadestecnicas)
                .AsSplitQuery() // varias colecciones: una consulta por cada una evita multiplicar filas
                .Where(o => !o.IsDeleted);
            if (idOperacion.HasValue) consulta = consulta.Where(o => o.Id == idOperacion.Value);
            var operaciones = await consulta.OrderByDescending(o => o.Id).ToListAsync();

            // Una sola consulta para todos los clientes con conceptos gratuitos,
            // en vez de una por operación — mismo patrón que usa FinanzasSyncService.
            var tarifasGratuitasPorCliente = await _context.TarifasClientes
                .AsNoTracking()
                .Where(t => t.EsActiva && t.EsServicioGratuito)
                .GroupBy(t => t.IdCliente)
                .ToDictionaryAsync(g => g.Key, g => g.Select(t => t.Concepto!).ToList());

            var bookings = new List<BookingPricingDTO>();
            foreach (var op in operaciones)
            {
                bool esRfDto = (op.TipoContenedor ?? "").ToUpper().Contains("RF") || (op.TipoContenedor ?? "").ToUpper().Contains("REEFER") || op.IdTipoCarga == 2;

                var dto = new BookingPricingDTO
                {
                    IdOperacion = op.Id,
                    NumeroBooking = string.IsNullOrWhiteSpace(op.NumeroBooking) ? $"OP-{op.Id}" : op.NumeroBooking,
                    Cliente = op.IdClienteNavigation?.RazonSocial ?? "SIN MANDANTE",
                    Pol = op.IdPuertoOrigenNavigation?.NombrePuerto ?? "N/A",
                    Pod = op.IdPuertoDestinoNavigation?.NombrePuerto ?? "N/A",
                    TipoContenedor = op.TipoContenedor ?? "N/A",
                    Naviera = op.IdNavieraNavigation?.NombreNaviera ?? "S/N",
                    AplicaTarifaGatePlana = op.IdNavieraNavigation?.AplicaTarifaGatePlana == true,
                    IdNaviera = op.IdNaviera,
                    TipoGate = esRfDto ? "RF" : "DRY",
                    EsClienteEspecial = op.IdClienteNavigation?.EsClienteEspecial == true,
                    NumeroContenedor = op.NumeroContenedor,
                    IdTipoServicio = op.IdTipoServicio,
                    TipoServicio = op.IdTipoServicio is >= 1 and <= 14 ? OperacionesPanelEstado.TipoServicio(op.IdTipoServicio) : "POR DEFINIR",
                    TieneAlmacenamiento = op.OperacionesAlmacenamientos != null && op.OperacionesAlmacenamientos.Any(a => a.IdProveedor != null),
                    OperacionBloqueada = op.LockFinanzas,
                    Unidades = (op.Unidadestecnicas ?? new List<Unidadestecnica>()).OrderBy(u => u.Id).Select(u => (u.Id, u.NroContenedor)).ToList()
                };

                if (dto.EsClienteEspecial)
                {
                    var conceptosGratuitos = tarifasGratuitasPorCliente.TryGetValue(op.IdCliente, out var cg)
                        ? cg : new List<string>();
                    foreach (var concepto in ConceptosDocumentalesPaquete)
                        dto.MatrizTarifaPlana[concepto] = ConceptoCubiertoPorTarifaPlana(concepto, conceptosGratuitos);
                }

                // LÓGICA INTERPLANTA
                var terrDb = op.OperacionesTerrestres?.FirstOrDefault();
                if (terrDb != null && terrDb.AplicaInterplanta == true)
                {
                    dto.TieneInterplanta = true;
                    var plantas = new List<string>();

                    if (!string.IsNullOrWhiteSpace(terrDb.PlantaCarga)) plantas.Add(terrDb.PlantaCarga);
                    if (!string.IsNullOrWhiteSpace(terrDb.PlantaCarga2)) plantas.Add(terrDb.PlantaCarga2);
                    if (!string.IsNullOrWhiteSpace(terrDb.PlantaCarga3)) plantas.Add(terrDb.PlantaCarga3);

                    dto.RutaInterplanta = plantas.Any() ? string.Join(" - ", plantas) : "Ruta Múltiple";
                }

                dto.Transacciones = op.TransaccionesFinancieras.Select(t => new TxDTO
                {
                    Id = t.Id,
                    GrupoCobro = AcuerdoVista.GrupoVisible(t.GrupoCobro),
                    TipoMovimiento = t.TipoMovimiento,
                    Concepto = t.Concepto,
                    MontoNeto = t.MontoNeto,
                    ProfitHandling = t.ProfitHandling,
                    Moneda = t.Moneda,
                    Justificacion = t.JustificacionManual,
                    TarifaManual = t.TarifaManual,
                    TipoCambio = t.TipoCambio,
                    MontoOriginalUsd = t.MontoOriginalUsd,
                    IvaExento = t.IvaExento,
                    EstadoFila = t.EstadoFila,
                    NumeroDocumento = t.NumeroDocumento
                }).ToList();

                // ALERTA DE TARIFA PENDIENTE: misma señal que ya usa Operaciones para
                // bloquear la edición (EstadoFila == "PENDIENTE VALORIZAR") — así el
                // aviso en Comercial y el bloqueo en Operaciones nunca se desincronizan
                // entre sí, porque leen exactamente el mismo campo de la misma fila.
                var pendientes = op.TransaccionesFinancieras
                    .Where(t => t.EstadoFila == "PENDIENTE VALORIZAR")
                    .Select(t => t.Concepto)
                    .Distinct()
                    .ToList();
                dto.TieneConceptoPendiente = pendientes.Any();
                dto.ConceptosPendientes = pendientes;

                bookings.Add(dto);
            }
            return bookings;
        }

        public async Task<IActionResult> OnPostGuardarAcuerdosAsync(int idOperacion, [FromBody] List<TxUpdatePayload> updates)
        {
            if (updates == null || !updates.Any()) return Falla("No hay datos para actualizar.");
            if (updates.Any(u => string.IsNullOrWhiteSpace(u.Justificacion))) return Falla("El motivo del cambio es obligatorio.");

            var transacciones = await _context.TransaccionesFinancieras.Where(t => t.IdOperacion == idOperacion).ToListAsync();
            bool operacionBloqueada = await _context.Operaciones.AnyAsync(o => o.Id == idOperacion && o.LockFinanzas);
            string usuario = User.Identity?.Name ?? "Comercial";
            var omitidos = new List<string>();
            int aplicados = 0;

            foreach (var update in updates)
            {
                var tx = transacciones.FirstOrDefault(t => t.Id == update.IdTx);
                if (tx == null) continue;

                string? bloqueo = AcuerdoVista.MotivoBloqueo(tx.TipoMovimiento, tx.EstadoFila, tx.NumeroDocumento, operacionBloqueada);
                if (bloqueo != null) { omitidos.Add($"{tx.Concepto}: {bloqueo}"); continue; }

                decimal montoAnterior = tx.MontoNeto;
                string monedaAnterior = tx.Moneda;
                decimal handlingAnterior = tx.ProfitHandling;
                bool porAsignar = tx.MontoNeto == 0m && !tx.TarifaManual;

                // Solo cambió el handling del flete: el monto, la moneda y su referencia quedan igual.
                if (update.SoloHandling)
                {
                    if (!update.ProfitHandling.HasValue || update.ProfitHandling.Value == handlingAnterior) continue;
                    if (porAsignar) { omitidos.Add($"{tx.Concepto}: asigna primero el valor del flete."); continue; }
                    tx.ProfitHandling = update.ProfitHandling.Value;
                }
                else
                {
                    bool veniaConvertido = tx.Moneda == "CLP" && tx.MontoOriginalUsd.HasValue && tx.MontoOriginalUsd.Value > 0;

                    tx.MontoNeto = update.NuevoMonto;
                    // El handling solo viaja en la línea de venta del flete: en las demás filas no se toca.
                    if (update.ProfitHandling.HasValue) tx.ProfitHandling = update.ProfitHandling.Value;
                    // El monto ahora lo define Comercial manualmente: se limpia la tasa
                    // de conversión guardada (y el USD original que venía con ella, oct-2026)
                    // para que no se muestre una referencia en USD que ya no corresponde al
                    // valor real — antes esto solo limpiaba TipoCambio y dejaba
                    // MontoOriginalUsd desactualizado, que ControlFinanciero sigue
                    // mostrando sin mirar TipoCambio.
                    tx.TipoCambio = null;
                    tx.MontoOriginalUsd = null;

                    // Moneda del acuerdo (nov-2026). Acuerdos Operativos es la excepción de ESTE
                    // booking: no cambia la tarifa maestra ni el IVA (regla del concepto).
                    //  - Conceptos que Finanzas refleja en CLP (Emisión BL, Late, Extra Late, demás
                    //    recargos marítimos, Gate, ISPS): si se acordó en USD, se pasa a CLP con el
                    //    dólar del día y el USD queda como referencia.
                    //  - El resto (flete, roleo, cancelación / no-show, transporte...): queda en la
                    //    moneda acordada, tal cual.
                    // Una fila en otra moneda (UF u otra) la conserva si no se elige USD o CLP.
                    string? monedaElegida = (update.Moneda ?? "").Trim().ToUpperInvariant() is "USD" or "CLP" ? update.Moneda!.Trim().ToUpperInvariant() : null;
                    string monedaFinal = monedaElegida ?? (veniaConvertido ? "USD" : tx.Moneda);
                    if (SeReflejaEnClp(tx.GrupoCobro, tx.Concepto, veniaConvertido) && monedaFinal is "USD" or "CLP")
                    {
                        if (monedaFinal == "USD")
                        {
                            decimal dolar = await _indicadores.ObtenerValorDolarAsync();
                            tx.MontoOriginalUsd = update.NuevoMonto;
                            tx.TipoCambio = dolar;
                            tx.MontoNeto = System.Math.Round(update.NuevoMonto * dolar);
                        }
                        tx.Moneda = "CLP";
                    }
                    else tx.Moneda = monedaFinal;
                }

                tx.TarifaManual = true;
                tx.JustificacionManual = update.Justificacion.Trim();
                // Saca la fila de "PENDIENTE VALORIZAR" — sin esto la alerta en
                // Operaciones nunca desaparece, porque se calcula exactamente sobre
                // este campo, y con TarifaManual=true el motor de sincronización ya
                // no lo vuelve a actualizar por su cuenta nunca más.
                tx.EstadoFila = "PROVISIÓN";
                tx.FechaModificacion = System.DateTime.Now;
                tx.UsuarioModificador = usuario;

                string nuevo = tx.MontoOriginalUsd.HasValue && tx.TipoCambio.HasValue
                    ? $"{tx.Moneda} {tx.MontoNeto:N0} (USD {AtilsonCargoSpa.FormatoMonto.N2(tx.MontoOriginalUsd.Value)})"
                    : MontoHistorial(tx.Moneda, tx.MontoNeto);
                string anterior = MontoHistorial(monedaAnterior, montoAnterior);
                if (tx.ProfitHandling != handlingAnterior)
                {
                    anterior += $" · handling {MontoHistorial(monedaAnterior, handlingAnterior)}";
                    nuevo += $" · handling {MontoHistorial(tx.Moneda, tx.ProfitHandling)}";
                }

                _context.HistorialCambiosComercial.Add(new HistorialCambiosComercial
                {
                    TipoEntidad = "TransaccionFinanciera",
                    IdRegistro = tx.Id,
                    Campo = $"{tx.Concepto} ({tx.TipoMovimiento})",
                    ValorAnterior = anterior,
                    ValorNuevo = nuevo,
                    Comentario = update.Justificacion.Trim(),
                    Usuario = usuario,
                    FechaCambio = System.DateTime.Now,
                    IdOperacion = idOperacion
                });
                aplicados++;
            }

            if (aplicados == 0)
                return Falla(omitidos.Any() ? "No se guardó ningún cambio. " + string.Join(" ", omitidos) : "No hay cambios para guardar.");

            await _context.SaveChangesAsync();
            return new JsonResult(new { success = true, aplicados, omitidos });
        }

        private static JsonResult Falla(string mensaje) => new(new { success = false, message = mensaje });

        private static string MontoHistorial(string moneda, decimal valor)
            => $"{moneda} {valor.ToString("#,##0.##", System.Globalization.CultureInfo.GetCultureInfo("es-CL"))}";

        /// <summary>Historial de uno o varios cobros (una fila agrupada reúne los de sus contenedores).</summary>
        public async Task<IActionResult> OnGetHistorialAsync(string tipoEntidad, int idRegistro, string? ids)
        {
            var lista = (ids ?? "").Split(',', System.StringSplitOptions.RemoveEmptyEntries)
                .Select(s => int.TryParse(s, out var n) ? n : 0).Where(n => n > 0).Distinct().Take(100).ToList();
            if (idRegistro > 0 && !lista.Contains(idRegistro)) lista.Add(idRegistro);

            var historial = await _context.HistorialCambiosComercial
                .Where(h => h.TipoEntidad == tipoEntidad && lista.Contains(h.IdRegistro))
                .OrderByDescending(h => h.FechaCambio)
                .Select(h => new { h.Usuario, Fecha = h.FechaCambio.ToString("dd/MM/yyyy HH:mm"), h.Campo, h.ValorAnterior, h.ValorNuevo, h.Comentario })
                .ToListAsync();
            return new JsonResult(historial);
        }

        public class TxUpdatePayload
        {
            public int IdTx { get; set; }
            public decimal NuevoMonto { get; set; }
            // Solo en la venta del flete marítimo; null = no se toca.
            public decimal? ProfitHandling { get; set; }
            public bool SoloHandling { get; set; }
            public string Justificacion { get; set; } = string.Empty;
            // Moneda elegida en Acuerdos Operativos ("USD" / "CLP").
            public string? Moneda { get; set; }
        }

        public class NuevoTramoPayload
        {
            public int IdOperacion { get; set; }
            public string Concepto { get; set; } = string.Empty;
            public decimal MontoNeto { get; set; }
            public string Moneda { get; set; } = string.Empty;
        }

        public async Task<IActionResult> OnPostAñadirTramoInterplantaAsync([FromBody] NuevoTramoPayload data)
        {
            if (data == null || data.MontoNeto <= 0) return Falla("Ingresa un monto mayor a cero.");
            if (data.Moneda is not ("CLP" or "USD") || string.IsNullOrWhiteSpace(data.Concepto)) return Falla("Datos inválidos.");
            if (!await _context.Operaciones.AnyAsync(o => o.Id == data.IdOperacion && !o.IsDeleted)) return Falla("No se encontró el booking.");
            if (await _context.Operaciones.AnyAsync(o => o.Id == data.IdOperacion && o.LockFinanzas))
                return Falla("La operación está liquidada y bloqueada en Finanzas.");

            bool existeCosto = await _context.TransaccionesFinancieras.AnyAsync(t => t.IdOperacion == data.IdOperacion && t.Concepto == data.Concepto && t.TipoMovimiento == "EGRESO");
            if (existeCosto && data.Concepto.Contains("TARIFA PLANA"))
                return new JsonResult(new { success = false, message = "Esta tarifa plana ya fue añadida anteriormente." });

            int? idCliente = await _context.Operaciones.Where(o => o.Id == data.IdOperacion).Select(o => o.IdCliente).FirstOrDefaultAsync();

            var nuevaTxEgreso = new TransaccionesFinanciera
            {
                IdOperacion = data.IdOperacion,
                GrupoCobro = "Transporte",
                TipoMovimiento = "EGRESO",
                Concepto = data.Concepto,
                MontoNeto = data.MontoNeto,
                Moneda = data.Moneda,
                EstadoFila = "PROVISIÓN",
                TarifaManual = true,
                FechaCreacion = System.DateTime.Now,
                UsuarioCreador = User.Identity?.Name ?? "Comercial"
            };

            var nuevaTxIngreso = new TransaccionesFinanciera
            {
                IdOperacion = data.IdOperacion,
                GrupoCobro = "Transporte",
                TipoMovimiento = "INGRESO",
                Concepto = data.Concepto,
                MontoNeto = data.MontoNeto,
                Moneda = data.Moneda,
                EstadoFila = "PROVISIÓN",
                TarifaManual = true,
                FechaCreacion = System.DateTime.Now,
                UsuarioCreador = User.Identity?.Name ?? "Comercial",
                IdCliente = idCliente
            };

            _context.TransaccionesFinancieras.Add(nuevaTxEgreso);
            _context.TransaccionesFinancieras.Add(nuevaTxIngreso);
            await _context.SaveChangesAsync();

            string usuarioTramo = User.Identity?.Name ?? "Comercial";
            _context.HistorialCambiosComercial.Add(new HistorialCambiosComercial
            {
                TipoEntidad = "TransaccionFinanciera",
                IdRegistro = nuevaTxEgreso.Id,
                Campo = $"Creación tramo interplanta: {data.Concepto}",
                ValorNuevo = $"{data.Moneda} {data.MontoNeto:N0}",
                Comentario = "Tramo interplanta agregado vía formulario de Acuerdos Operativos.",
                Usuario = usuarioTramo,
                FechaCambio = System.DateTime.Now,
                IdOperacion = data.IdOperacion
            });
            _context.HistorialCambiosComercial.Add(new HistorialCambiosComercial
            {
                TipoEntidad = "TransaccionFinanciera",
                IdRegistro = nuevaTxIngreso.Id,
                Campo = $"Creación tramo interplanta: {data.Concepto}",
                ValorNuevo = $"{data.Moneda} {data.MontoNeto:N0}",
                Comentario = "Tramo interplanta agregado vía formulario de Acuerdos Operativos.",
                Usuario = usuarioTramo,
                FechaCambio = System.DateTime.Now,
                IdOperacion = data.IdOperacion
            });
            await _context.SaveChangesAsync();

            return new JsonResult(new { success = true });
        }
    }
}