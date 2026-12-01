using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using AtilsonCargoSpa.Models;

namespace AtilsonCargoSpa.Services
{
    /// <summary>
    /// 18-nov-2026 (reunión con Cristián): textos comunes de los correos de Operaciones.
    /// <list type="bullet">
    /// <item>Saludo según la hora de Chile (buenos días / buenas tardes / buenas noches).</item>
    /// <item>Booking, patentes, contenedor, sello y demás datos siempre en MAYÚSCULA.</item>
    /// <item>«BK» en vez de «BKG» en asuntos y encabezados.</item>
    /// </list>
    /// </summary>
    public static class CorreoComun
    {
        static TimeZoneInfo? _zonaChile;
        static TimeZoneInfo ZonaChile
        {
            get
            {
                if (_zonaChile != null) return _zonaChile;
                foreach (var id in new[] { "America/Santiago", "Pacific SA Standard Time" })
                {
                    try { _zonaChile = TimeZoneInfo.FindSystemTimeZoneById(id); return _zonaChile; } catch { }
                }
                _zonaChile = TimeZoneInfo.Local;
                return _zonaChile;
            }
        }

        public static DateTime AhoraChile() => TimeZoneInfo.ConvertTime(DateTime.UtcNow, ZonaChile);

        /// <summary>«buenos días» (5 a 11:59), «buenas tardes» (12 a 19:59) o «buenas noches».</summary>
        public static string Saludo(DateTime? hora = null)
        {
            int h = (hora ?? AhoraChile()).Hour;
            return h >= 5 && h < 12 ? "buenos días" : (h >= 12 && h < 20 ? "buenas tardes" : "buenas noches");
        }

        public static string M(string? texto, string siVacio = "NO INFORMADO") =>
            string.IsNullOrWhiteSpace(texto) || texto.Trim() == "-" ? siVacio : texto.Trim().ToUpperInvariant();

        public static string Booking(string? numero) => string.IsNullOrWhiteSpace(numero) ? "S/N" : numero.Trim().ToUpperInvariant();

        public static string Fecha(DateTime? f, string siVacio = "POR CONFIRMAR") =>
            f.HasValue ? f.Value.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) + " HRS." : siVacio;

        public static string H(string? s) => WebUtility.HtmlEncode(s ?? "");

        /// <summary>Tipo de carga: DRY / REEFER (con temperatura) y la mercadería.</summary>
        public static string TipoCarga(int? idTipoCarga, double? temperatura, string? commodity)
        {
            var partes = new List<string> { idTipoCarga == 2 ? "REEFER" : "DRY" };
            if (idTipoCarga == 2 && temperatura.HasValue)
                partes.Add(temperatura.Value.ToString("0.##", CultureInfo.GetCultureInfo("es-CL")) + " °C");
            if (!string.IsNullOrWhiteSpace(commodity)) partes.Add(commodity.Trim().ToUpperInvariant());
            return string.Join(" · ", partes);
        }

        /// <summary>Tipo de contenedor sin repetir la carga ("20' DRY STD" y no "20' DRY STD DRY").</summary>
        public static string Equipo(string? tipoContenedor, int? idTipoCarga)
        {
            string t = (tipoContenedor ?? "").Trim().ToUpperInvariant();
            if (t == "") return idTipoCarga == 2 ? "REEFER" : "NO INFORMADO";
            bool yaDiceReefer = t.Contains("RF") || t.Contains("REEFER") || t.Contains("RH");
            return idTipoCarga == 2 && !yaDiceReefer ? t + " REEFER" : t;
        }

        /// <summary>Recuadro morado del correo, con el título que corresponde a cada tipo.</summary>
        public static string TituloRecuadro(string? tipoCorreo) => (tipoCorreo ?? "") switch
        {
            "solicitud" => "Solicitud de servicio de transporte",
            "preliminar" => "Asignación de transporte",
            "completa" => "Asignación de transporte final",
            "fullsetCliente" or "dhlCliente" or "evidenciaNaviera" => "Envío de documentos",
            "almacenIngreso" => "Aviso de ingreso a patio",
            "almacenRetiro" => "Aviso de retiro de patio",
            "guiaAgencia" or "instructivoAgencia" or "bookingAgencia" or "capturaAgencia" or "librevenAgencia" => "Envío de documentos",
            _ => "Atilson Cargo · Operaciones"
        };

        public static string Envolver(string? tipoCorreo, string cuerpoHtml) => $@"
            <div style='font-family: Arial, sans-serif; color: #333; max-width: 600px; margin: 0 auto; border: 1px solid #e2e8f0; border-radius: 8px; overflow: hidden; box-shadow: 0 4px 6px rgba(0,0,0,0.05);'>
                <div style='background: linear-gradient(135deg, #0f172a 0%, #6d2d9e 100%); padding: 25px; text-align: center;'>
                    <h2 style='color: #fff; margin: 0; letter-spacing: 1px;'>{H(TituloRecuadro(tipoCorreo))}</h2>
                </div>
                <div style='padding: 30px; background-color: #ffffff;'>
                    <p style='font-size: 14px; line-height: 1.6; color: #475569;'>{cuerpoHtml.Replace("\n", "<br>")}</p>
                    <hr style='border: 0; border-top: 1px solid #e2e8f0; margin: 30px 0;'>
                    <p style='font-size: 11px; color: #94a3b8; text-align: center; margin: 0;'>Atilson Cargo SpA.</p>
                </div>
            </div>";
    }

    /// <summary>
    /// 18-nov-2026: borradores de los correos de transporte (solicitud al transportista y
    /// asignación preliminar / final al cliente), armados con los datos guardados.
    /// </summary>
    public static class CorreoTransporte
    {
        public const string MarcaTarifa = "[INGRESAR TARIFA PACTADA]";

        public class Borrador
        {
            public bool Ok { get; set; } = true;
            public string? Error { get; set; }
            public string Titulo { get; set; } = "";
            public string Para { get; set; } = "";
            public string Cc { get; set; } = "";
            public string Asunto { get; set; } = "";
            public string Cuerpo { get; set; } = "";
            public string? AdjuntoBooking { get; set; }
            /// <summary>Asignación final: respaldos de contenedor, tara y sello guardados.</summary>
            public List<(string Nombre, string Ruta)> Respaldos { get; set; } = new();
        }

        /// <summary>
        /// 18-nov: respaldos (foto/documento) de contenedor, tara y sello del contenedor, con el
        /// nombre con que van adjuntos en la asignación final («Contenedor_MSCU1234567.jpg»…).
        /// </summary>
        public static List<(string Nombre, string Ruta)> RespaldosFinal(Operacione op, int? idUnidad)
        {
            var u = idUnidad.HasValue ? (op.Unidadestecnicas ?? new List<Unidadestecnica>()).FirstOrDefault(x => x.Id == idUnidad) : null;
            if (idUnidad.HasValue && u == null) return new();
            string numero = CorreoComun.M(idUnidad.HasValue ? u!.NroContenedor : op.NumeroContenedor, "SN");
            string seguro = string.Concat(numero.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_'));
            var lista = new List<(string Nombre, string Ruta)>();
            void Agregar(string prefijo, string? ruta)
            {
                if (string.IsNullOrWhiteSpace(ruta)) return;
                string ext = System.IO.Path.GetExtension(ruta.Trim());
                lista.Add(($"{prefijo}_{seguro}{ext}", ruta.Trim()));
            }
            Agregar("Contenedor", idUnidad.HasValue ? u!.FotoContenedor : op.FotoContenedor);
            Agregar("Tara", idUnidad.HasValue ? u!.FotoTara : op.FotoTara);
            Agregar("Sello", idUnidad.HasValue ? u!.FotoSello : op.FotoSello);
            return lista;
        }

        static Borrador Falla(string m) => new() { Ok = false, Error = m };

        /// <summary>Tarifa pactada con el transportista: el costo del flete terrestre del contenedor.</summary>
        public static string TarifaPactada(Operacione op, int? idUnidad)
        {
            var tx = (op.TransaccionesFinancieras ?? new List<TransaccionesFinanciera>())
                .Where(t => t.TipoMovimiento == "EGRESO" && (t.Concepto ?? "").StartsWith("Flete Terrestre", StringComparison.OrdinalIgnoreCase))
                .Where(t => idUnidad.HasValue ? (t.Concepto ?? "").Contains($"(U{idUnidad})") : !(t.Concepto ?? "").Contains("(U"))
                .OrderByDescending(t => t.Id)
                .FirstOrDefault(t => t.MontoNeto > 0);
            if (tx == null) return MarcaTarifa;
            string moneda = string.IsNullOrWhiteSpace(tx.Moneda) ? "CLP" : tx.Moneda.Trim().ToUpperInvariant();
            string monto = moneda == "CLP"
                ? "$ " + tx.MontoNeto.ToString("N0", CultureInfo.GetCultureInfo("es-CL")) + " CLP"
                : moneda + " " + tx.MontoNeto.MontoFmt("N2", CultureInfo.GetCultureInfo("es-CL"));
            return tx.IvaExento == true ? monto : monto + " + IVA";
        }

        /// <param name="urlPlanta">Enlace de Google Maps de una planta por su nombre (maestro de Plantas).</param>
        /// <param name="correoCliente">Correo(s) del cliente escritos en el panel de transporte; vacío = el del maestro de Clientes.</param>
        public static Borrador Construir(Operacione op, int? idUnidad, string tipo, Func<string?, string?> urlPlanta, DateTime? ahora = null, string? correoCliente = null)
        {
            var t = (op.OperacionesTerrestres ?? new List<OperacionesTerrestre>()).FirstOrDefault(x => x.IdUnidadTecnica == idUnidad)
                    ?? (idUnidad.HasValue ? null : (op.OperacionesTerrestres ?? new List<OperacionesTerrestre>()).FirstOrDefault());
            var u = idUnidad.HasValue ? (op.Unidadestecnicas ?? new List<Unidadestecnica>()).FirstOrDefault(x => x.Id == idUnidad) : null;
            string saludo = CorreoComun.Saludo(ahora);
            string bk = CorreoComun.Booking(op.NumeroBooking);
            string equipo = CorreoComun.Equipo(u?.TipoContenedor ?? op.TipoContenedor, u?.IdTipoCarga ?? op.IdTipoCarga);
            string carga = CorreoComun.TipoCarga(u?.IdTipoCarga ?? op.IdTipoCarga, u?.Temperatura.HasValue == true ? (double?)u.Temperatura : op.Temperatura, u?.Commodity ?? op.Commodity);
            string empresa = CorreoComun.M(t?.EmpresaTransporte, "[EMPRESA]");
            string planta = CorreoComun.M(t?.PlantaCarga);
            string maps = urlPlanta(t?.PlantaCarga) ?? "SIN ENLACE (registrar en Maestros › Plantas)";
            string deposito = CorreoComun.M(t?.DepositoRetiro);
            string puerto = CorreoComun.M(t?.PuertoEntrega) + (string.IsNullOrWhiteSpace(t?.TerminalTerrestreStr) || t!.TerminalTerrestreStr.Trim() == "-" ? "" : " - " + t.TerminalTerrestreStr.Trim().ToUpperInvariant());
            string fecha = CorreoComun.Fecha(t?.FechaCarga);
            string cliente = CorreoComun.M(op.IdClienteNavigation?.RazonSocial);
            string nave = CorreoComun.M(op.Nave, "POR CONFIRMAR");
            string naviera = CorreoComun.M(op.IdNavieraNavigation?.NombreNaviera, "POR CONFIRMAR");
            string estado = CorreoComun.M(op.EstadoWorkflow, "EN PROCESO");
            string stacking = op.FechaStacking.HasValue || op.LateArrival.HasValue
                ? $"{(op.FechaStacking?.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture) ?? "—")} → {(op.LateArrival?.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture) ?? "—")}"
                : "POR CONFIRMAR";

            var inter = new StringBuilder();
            if (t?.AplicaInterplanta == true)
            {
                if (!string.IsNullOrWhiteSpace(t.PlantaCarga2))
                    inter.Append($"\nSEGUNDA PLANTA: {CorreoComun.M(t.PlantaCarga2)}\nUBICACIÓN SEGUNDA PLANTA (GOOGLE MAPS): {(string.IsNullOrWhiteSpace(t.LinkMaps2) ? urlPlanta(t.PlantaCarga2) ?? "PENDIENTE" : t.LinkMaps2.Trim())}");
                if (!string.IsNullOrWhiteSpace(t.PlantaCarga3))
                    inter.Append($"\nTERCERA PLANTA: {CorreoComun.M(t.PlantaCarga3)}\nUBICACIÓN TERCERA PLANTA (GOOGLE MAPS): {(string.IsNullOrWhiteSpace(t.LinkMaps3) ? urlPlanta(t.PlantaCarga3) ?? "PENDIENTE" : t.LinkMaps3.Trim())}");
            }

            string conductor = CorreoComun.M(t?.NombreConductor, "[CONDUCTOR]");
            string rut = CorreoComun.M(t?.RutConductor, "[RUT]");
            string fono = CorreoComun.M(t?.TelefonoConductor, "[TELÉFONO]");
            string tracto = CorreoComun.M(t?.Patente, "[PATENTE TRACTO]");
            string rampla = CorreoComun.M(t?.PatenteRampla, "[PATENTE RAMPLA]");
            correoCliente = string.IsNullOrWhiteSpace(correoCliente) ? (op.IdClienteNavigation?.Correo?.Trim() ?? "") : correoCliente.Trim();

            if (tipo == "solicitud")
            {
                string para = t?.CorreoTransporte?.Trim() ?? "";
                if (para == "") return Falla("Guarda el correo operativo de la empresa de transporte antes de enviar.");
                string tarifa = TarifaPactada(op, idUnidad);
                bool conBooking = !string.IsNullOrWhiteSpace(t?.RutaBookingTransporte);
                string cuerpo =
$@"Estimado equipo de {empresa}, {saludo}:

Favor confirmar servicio de transporte para la siguiente carga:

BOOKING: BK {bk}
CLIENTE: {cliente}
TIPO DE UNIDAD: {equipo}
TIPO DE CARGA: {carga}
NAVE / NAVIERA: {nave} / {naviera}
DEPÓSITO RETIRO VACÍO: {deposito}
FECHA DE PRESENTACIÓN EN PLANTA: {fecha}
PLANTA: {planta}
UBICACIÓN PLANTA (GOOGLE MAPS): {maps}{inter}
PUERTO / TERMINAL: {puerto}
STACKING (APERTURA → CIERRE): {stacking}
TARIFA PACTADA: {tarifa}
{(conBooking ? "\nSe adjunta el booking.\n" : "")}
Quedamos atentos a su confirmación y a los datos del conductor (nombre, RUT, teléfono, patente del tracto y de la rampla).

Saludos cordiales,
Operaciones Atilson Cargo";
                return new Borrador
                {
                    Titulo = "Enviando solicitud al transportista",
                    Para = para,
                    Asunto = $"SOLICITUD DE SERVICIO TRANSPORTE {empresa} // BK: {bk}",
                    Cuerpo = cuerpo,
                    AdjuntoBooking = conBooking ? t!.RutaBookingTransporte : null
                };
            }

            if (correoCliente == "")
                return Falla("El cliente no tiene correo registrado. Agrégalo en el maestro de Clientes antes de enviar.");

            string datosConductor =
$@"EMPRESA DE TRANSPORTE: {empresa}
CONDUCTOR: {conductor}
RUT: {rut}
TELÉFONO: {fono}
PATENTE TRACTO: {tracto}
PATENTE RAMPLA: {rampla}";
            string datosServicio =
$@"FECHA DE PRESENTACIÓN EN PLANTA: {fecha}
PLANTA: {planta}
DEPÓSITO RETIRO VACÍO: {deposito}
PUERTO / TERMINAL: {puerto}";

            if (tipo == "preliminar")
            {
                return new Borrador
                {
                    Titulo = "Enviando asignación de transporte al cliente",
                    Para = correoCliente,
                    Asunto = $"ASIGNACIÓN DE TRANSPORTE // BK: {bk}",
                    Cuerpo =
$@"Estimado cliente, {saludo}:

Le informamos la asignación de transporte para su embarque:

BOOKING: BK {bk}
ESTADO DE LA OPERACIÓN: {estado}
TIPO DE UNIDAD: {equipo}
TIPO DE CARGA: {carga}

{datosConductor}

{datosServicio}

El N° de contenedor, sello y tara se enviarán en la asignación final.

Saludos cordiales,
Operaciones Atilson Cargo"
                };
            }

            if (tipo == "completa")
            {
                string? numero = idUnidad.HasValue ? u?.NroContenedor : op.NumeroContenedor;
                string? sello = idUnidad.HasValue ? u?.NumeroSello : op.NumeroSello;
                if (string.IsNullOrWhiteSpace(numero) || string.IsNullOrWhiteSpace(sello))
                    return Falla("Guarda primero el N° de contenedor y el sello antes de generar la asignación final.");
                decimal? tara = idUnidad.HasValue ? u?.Tara : op.Tara;
                string taraTxt = tara.HasValue && tara.Value > 0
                    ? tara.Value.MontoFmt("N2", CultureInfo.GetCultureInfo("es-CL")) + " KG"
                    : "NO INFORMADA";
                var respaldos = RespaldosFinal(op, idUnidad);
                return new Borrador
                {
                    Respaldos = respaldos,
                    Titulo = "Enviando asignación de transporte final al cliente",
                    Para = correoCliente,
                    Asunto = $"ASIGNACIÓN DE TRANSPORTE FINAL // BK: {bk} // CONTENEDOR: {numero.Trim().ToUpperInvariant()}",
                    Cuerpo =
$@"Estimado cliente, {saludo}:

Le enviamos la asignación final de transporte para su embarque:

BOOKING: BK {bk}
ESTADO DE LA OPERACIÓN: {estado}
TIPO DE UNIDAD: {equipo}
TIPO DE CARGA: {carga}
N° CONTENEDOR: {numero.Trim().ToUpperInvariant()}
TARA: {taraTxt}
N° SELLO: {sello.Trim().ToUpperInvariant()}

{datosConductor}

{datosServicio}
{(respaldos.Count > 0 ? "\nSe adjuntan los respaldos de " + string.Join(", ", respaldos.Select(r => r.Nombre.Split('_')[0].ToLowerInvariant())) + ".\n" : "")}
Saludos cordiales,
Operaciones Atilson Cargo"
                };
            }

            return Falla("Tipo de correo no reconocido.");
        }
    }

    /// <summary>
    /// 18-nov-2026: correo «Aviso de servicio finalizado» al cliente (ahora sí se envía), con su
    /// previsualización. Los tiempos que no se informaron no aparecen.
    /// </summary>
    public static class AvisoServicioFinalizado
    {
        public static (string Asunto, string Html) Construir(Operacione op, int? idUnidad, DateTime? llegadaPlanta, DateTime? salidaPlanta,
            DateTime? llegadaPuerto, DateTime? salidaPuerto, IReadOnlyCollection<string> adjuntos, DateTime? ahora = null)
        {
            var u = idUnidad.HasValue ? (op.Unidadestecnicas ?? new List<Unidadestecnica>()).FirstOrDefault(x => x.Id == idUnidad) : null;
            var t = (op.OperacionesTerrestres ?? new List<OperacionesTerrestre>()).FirstOrDefault(x => x.IdUnidadTecnica == idUnidad);
            string bk = CorreoComun.Booking(op.NumeroBooking);
            string contenedor = CorreoComun.M(idUnidad.HasValue ? u?.NroContenedor : op.NumeroContenedor, "POR INFORMAR");
            string sello = CorreoComun.M(idUnidad.HasValue ? u?.NumeroSello : op.NumeroSello, "POR INFORMAR");
            string equipo = CorreoComun.Equipo(u?.TipoContenedor ?? op.TipoContenedor, u?.IdTipoCarga ?? op.IdTipoCarga);
            string td1 = "padding:9px 14px;border-bottom:1px solid #e2e8f0;font-size:13px;color:#64748b;width:210px;";
            string td2 = "padding:9px 14px;border-bottom:1px solid #e2e8f0;font-size:13px;font-weight:700;color:#0f172a;";
            var filas = new StringBuilder();
            void Fila(string etiqueta, string? valor) { if (!string.IsNullOrWhiteSpace(valor)) filas.Append($"<tr><td style='{td1}'>{CorreoComun.H(etiqueta)}</td><td style='{td2}'>{CorreoComun.H(valor)}</td></tr>"); }
            Fila("Booking", "BK " + bk);
            Fila("Contenedor", contenedor);
            Fila("Tipo de unidad", equipo);
            Fila("Sello", sello);
            Fila("Planta", CorreoComun.M(t?.PlantaCarga, ""));
            Fila("Llegada a planta", llegadaPlanta.HasValue ? CorreoComun.Fecha(llegadaPlanta) : null);
            Fila("Salida de planta", salidaPlanta.HasValue ? CorreoComun.Fecha(salidaPlanta) : null);
            Fila("Puerto / terminal", CorreoComun.M(t?.PuertoEntrega, "") + (string.IsNullOrWhiteSpace(t?.TerminalTerrestreStr) ? "" : " - " + t!.TerminalTerrestreStr!.Trim().ToUpperInvariant()));
            Fila("Ingreso a puerto", llegadaPuerto.HasValue ? CorreoComun.Fecha(llegadaPuerto) : null);
            Fila("Salida de puerto", salidaPuerto.HasValue ? CorreoComun.Fecha(salidaPuerto) : null);

            string listaAdjuntos = adjuntos.Count == 0 ? "" :
                "<p style='font-size:13px;color:#475569;margin:18px 0 6px;'><strong>Adjuntos:</strong></p><ul style='font-size:13px;color:#475569;margin:0;padding-left:18px;'>" +
                string.Concat(adjuntos.Select(a => $"<li>{CorreoComun.H(a)}</li>")) + "</ul>";
            string html = $@"<div style='font-family:Arial,sans-serif;max-width:620px;margin:0 auto;border:1px solid #e2e8f0;border-radius:8px;overflow:hidden;'>
  <div style='background:linear-gradient(135deg,#0f172a 0%,#6d2d9e 100%);padding:24px 28px;'>
    <p style='color:#cbd5e1;font-size:10px;text-transform:uppercase;letter-spacing:1px;margin:0 0 4px;'>Atilson Cargo SpA — Operaciones</p>
    <h2 style='color:#fff;margin:0;font-size:20px;'>Servicio finalizado</h2>
    <p style='color:#c4b5fd;margin:6px 0 0;font-size:13px;'>BK <strong style='color:#fff;'>{CorreoComun.H(bk)}</strong> · Contenedor {CorreoComun.H(contenedor)}</p>
  </div>
  <div style='padding:26px 28px;background:#fff;'>
    <p style='font-size:14px;color:#0f172a;margin:0 0 10px;'>Estimado cliente, {CorreoComun.Saludo(ahora)}:</p>
    <p style='font-size:14px;color:#475569;line-height:1.6;margin:0 0 16px;'>Le informamos que el servicio de transporte de su contenedor finalizó y la unidad fue entregada en puerto.</p>
    <table style='width:100%;border-collapse:collapse;border:1px solid #e2e8f0;border-radius:6px;'>{filas}</table>
    {listaAdjuntos}
    <p style='font-size:12px;color:#94a3b8;margin:22px 0 0;'>Ante cualquier consulta responda este correo.</p>
    <hr style='border:0;border-top:1px solid #e2e8f0;margin:22px 0;'>
    <p style='font-size:11px;color:#94a3b8;text-align:center;margin:0;'>Atilson Cargo SpA · Operaciones Logísticas</p>
  </div>
</div>";
            return ($"[ATILSON CARGO] Servicio finalizado // BK: {bk} // CONTENEDOR: {contenedor}", html);
        }
    }
}
