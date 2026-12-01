using System;
using System.Linq;
using System.Net;
using System.Net.Mail;
using System.Threading.Tasks;
using AtilsonCargoSpa.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AtilsonCargoSpa.Services
{
    /// <summary>
    /// Revisión de sanitario, captura y origen por correo con vínculo de un solo uso y caducidad.
    /// Los enlaces recibidos por el cliente son páginas públicas de confirmación,
    /// nunca peticiones GET que modifiquen la base de datos.
    /// </summary>
    public class RevisionCertificadoCorreoService
    {
        private readonly AtilsonContext _db;
        private readonly EmailService _correo;
        private readonly ILogger<RevisionCertificadoCorreoService> _logger;
        private readonly Microsoft.Extensions.Configuration.IConfiguration _config;
        public RevisionCertificadoCorreoService(AtilsonContext db, EmailService correo,
            ILogger<RevisionCertificadoCorreoService> logger, Microsoft.Extensions.Configuration.IConfiguration config)
        {
            _db = db; _correo = correo; _logger = logger; _config = config;
        }

        /// <summary>
        /// 20-nov: dirección pública del sitio para el enlace del cliente (Sitio:UrlPublica en
        /// appsettings o variable Sitio__UrlPublica). Si no está, se usa la del servidor que envía:
        /// en la oficina (atilson-server.local) ese enlace solo abre dentro de la red.
        /// </summary>
        public string UrlBase(string urlServidor) =>
            (string.IsNullOrWhiteSpace(_config["Sitio:UrlPublica"]) ? urlServidor : _config["Sitio:UrlPublica"]!).TrimEnd('/');

        private static readonly TimeSpan Vigencia = TimeSpan.FromDays(14);

        public static (string? Ruta, int Slot) UltimoRespaldo(OperacionesDocumentale doc, string tipo)
        {
            string?[] archivos = tipo switch
            {
                "san" => new[] { doc.EvidenciaSanitario1, doc.EvidenciaSanitario2, doc.EvidenciaSanitario3, doc.EvidenciaSanitario4 },
                "ori" => new[] { doc.EvidenciaOrigen1, doc.EvidenciaOrigen2, doc.EvidenciaOrigen3, doc.EvidenciaOrigen4 },
                _ => new[] { doc.EvidenciaCap1, doc.EvidenciaCap2, doc.EvidenciaCap3, doc.EvidenciaCap4 }
            };
            for (int i = 3; i >= 0; i--)
                if (!string.IsNullOrWhiteSpace(archivos[i])) return (archivos[i], i + 1);
            return (null, 1);
        }

        public async Task<(bool Ok, string Mensaje)> EnviarAsync(int idOperacion, string tipo,
            string correoDestino, string baseUrl, int? idUnidadTecnica = null)
        {
            if (tipo != "san" && tipo != "cap" && tipo != "ori")
                return (false, "Solo Origen, Sanitario o Captura permiten solicitar aprobación del cliente.");
            // 20-nov: acepta varios destinatarios separados por «;» o «,».
            var destinos = (correoDestino ?? "").Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            if (destinos.Count == 0) return (false, "Ingresa un correo destinatario válido.");
            foreach (var dest in destinos)
            {
                try { var email = new MailAddress(dest); if (!string.Equals(email.Address, dest, StringComparison.OrdinalIgnoreCase)) throw new FormatException(); }
                catch { return (false, $"El correo «{dest}» no es válido."); }
            }
            correoDestino = string.Join("; ", destinos);
            if (correoDestino.Length > 500) return (false, "Demasiados destinatarios.");

            var op = await _db.Operaciones.Include(o => o.OperacionesDocumentales)
                .FirstOrDefaultAsync(o => o.Id == idOperacion && !o.IsDeleted);
            if (op == null) return (false, "Operación no encontrada.");
            var doc = op.OperacionesDocumentales.FirstOrDefault(d => d.IdUnidadTecnica == idUnidadTecnica);
            if (doc == null) return (false, "No existe ficha documental del certificado.");
            if (tipo == "ori" && doc.OrigenAutovisativo) return (false, "El origen es autovisativo: no hay certificado que aprobar.");
            if (tipo != "ori" && !doc.AplicaSernapesca) return (false, "Este certificado requiere modalidad Sernapesca.");

            var (ruta, slot) = UltimoRespaldo(doc, tipo);
            if (string.IsNullOrWhiteSpace(ruta)) return (false, "Guarda primero un PDF o respaldo del certificado.");
            if (!ruta.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase))
                return (false, "La ruta del documento no es válida para compartir.");
            string nombre = tipo == "san" ? "Sanitario" : tipo == "ori" ? "de Origen" : "de Captura";
            DateTime ahora = DateTime.Now;
            var ticket = new RevisionCertificadoCliente
            {
                Token = Guid.NewGuid(), IdOperacion = idOperacion, IdUnidadTecnica = idUnidadTecnica,
                Tipo = tipo, SlotDocumento = slot, CorreoDestino = correoDestino,
                RutaArchivo = ruta, Estado = "PENDIENTE",
                FechaEnvio = ahora, FechaExpiracion = ahora.Add(Vigencia)
            };
            _db.RevisionesCertificadosCliente.Add(ticket);
            await _db.SaveChangesAsync();

            string url = UrlBase(baseUrl) + "/RevisionCertificado?token=" + ticket.Token.ToString("D");
            string booking = WebUtility.HtmlEncode(op.NumeroBooking ?? "");
            string html = $@"<div style='font-family:Arial,sans-serif;max-width:620px;margin:auto;border:1px solid #e2e8f0;border-radius:12px;overflow:hidden'>
                <div style='background:#202941;padding:25px;color:#fff'><h2 style='margin:0;color:#fff'>Revisión de Certificado {nombre}</h2><p style='color:#dbe4f8'>Booking {booking} · {(slot == 1 ? "Principal" : "Reemisión " + (slot - 1))}</p></div>
                <div style='padding:28px'><p>Estimado cliente: le solicitamos revisar el certificado adjunto a esta operación.</p>
                <p>Desde el siguiente enlace podrá <strong>ver el documento</strong>, aprobarlo o solicitar cambios indicando el motivo:</p>
                <p style='margin:28px 0'><a href='{WebUtility.HtmlEncode(url)}' style='display:inline-block;padding:14px 22px;background:#443094;border-radius:8px;color:#fff;font-weight:700;text-decoration:none'>Revisar certificado</a></p>
                <p style='font-size:12px;color:#64748b'>La solicitud vence en 14 días. Por seguridad, el enlace solo permite registrar una respuesta y no requiere acceder al ERP.</p>
                <p style='font-size:12px;color:#64748b;border-top:1px solid #e2e8f0;padding-top:12px;margin-top:18px'>¿No puede abrir el enlace? Responda este correo indicando <strong>APROBADO</strong> o los cambios que requiere y lo registraremos por usted.</p></div></div>";
            try
            {
                await _correo.EnviarCorreoAsync(correoDestino,
                    $"[ATILSON CARGO] Revisión Certificado {nombre} - BK {op.NumeroBooking}", html);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "No se pudo enviar revisión de certificado {IdOperacion} {Tipo}", idOperacion, tipo);
                ticket.Estado = "ERROR_ENVIO";
                await _db.SaveChangesAsync();
                return (false, "No se pudo enviar el correo. Verifica Microsoft Graph y la dirección.");
            }

            // Se anulan solicitudes antiguas recién cuando la nueva fue enviada.
            var anteriores = await _db.RevisionesCertificadosCliente
                .Where(t => t.IdOperacion == idOperacion && t.IdUnidadTecnica == idUnidadTecnica &&
                    t.Tipo == tipo && t.Token != ticket.Token && t.Estado == "PENDIENTE").ToListAsync();
            foreach (var ant in anteriores) ant.Estado = "REEMPLAZADA";

            if (tipo == "san")
            {
                doc.EstadoRevisionSanitario = "PENDIENTE";
                doc.FechaEnvioSanitario = ahora;
                doc.FechaVBSanitario = null;
            }
            else if (tipo == "cap")
            {
                doc.EstadoRevisionCaptura = "PENDIENTE";
                doc.FechaEnvioCaptura = ahora;
                doc.FechaVBCaptura = null;
            }
            string registro = $"<div style='border-left:3px solid #d97706;padding:8px;margin:6px 0;background:#fffbeb'>ENVÍO A CLIENTE · {ahora:dd-MM-yyyy HH:mm}<br>Destinatario: {WebUtility.HtmlEncode(correoDestino)} · Certificado {nombre} {(slot == 1 ? "principal" : "reemisión " + (slot - 1))} · Pendiente de V°B°.</div>";
            if (tipo == "san") doc.LogSanitario = registro + (doc.LogSanitario ?? "");
            else if (tipo == "ori") doc.LogOrigen = registro + (doc.LogOrigen ?? "");
            else doc.LogCaptura = registro + (doc.LogCaptura ?? "");
            doc.FechaModificacion = ahora;
            op.FechaModificacion = ahora;
            await _db.SaveChangesAsync();
            return (true, "Correo enviado. Pendiente de visto bueno del cliente.");
        }
    }
}
