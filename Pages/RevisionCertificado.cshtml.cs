using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using AtilsonCargoSpa.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AtilsonCargoSpa.Pages
{
    /// <summary>Revisión pública SOLO mediante token efímero emitido a destinatario de correo.</summary>
    [AllowAnonymous]
    public class RevisionCertificadoModel : PageModel
    {
        private readonly AtilsonContext _db;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<RevisionCertificadoModel> _logger;
        public RevisionCertificadoModel(AtilsonContext db, IWebHostEnvironment env,
            ILogger<RevisionCertificadoModel> logger) { _db = db; _env = env; _logger = logger; }

        public RevisionCertificadoCliente? Revision { get; private set; }
        public string? Booking { get; private set; }
        public string? Mensaje { get; private set; }
        public bool Exito { get; private set; }
        public bool PuedeResponder => Revision?.Estado == "PENDIENTE"
            && Revision.FechaExpiracion >= DateTime.Now;
        public string NombreTipo => NombreTipoDe(Revision?.Tipo);
        private static string NombreTipoDe(string? tipo) => tipo == "san" ? "Sanitario" : tipo == "ori" ? "de Origen" : "de Captura";

        public async Task<IActionResult> OnGetAsync(Guid token)
        {
            await PrepararAsync(token);
            if (Revision == null) return NotFound();
            return Page();
        }

        private async Task PrepararAsync(Guid token)
        {
            Revision = await _db.RevisionesCertificadosCliente.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Token == token);
            if (Revision != null)
                Booking = await _db.Operaciones.AsNoTracking().Where(x => x.Id == Revision.IdOperacion)
                    .Select(x => x.NumeroBooking).FirstOrDefaultAsync();
        }

        public async Task<IActionResult> OnGetArchivoAsync(Guid token)
        {
            var revision = await _db.RevisionesCertificadosCliente.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Token == token);
            if (revision == null || revision.FechaExpiracion < DateTime.Now ||
                revision.Estado is ("REEMPLAZADA" or "ERROR_ENVIO")) return NotFound();
            // Solo archivos guardados en uploads/documentos. No aceptar rutas ni URLs arbitrarias.
            const string prefijo = "/uploads/documentos/";
            if (!revision.RutaArchivo.StartsWith(prefijo, StringComparison.OrdinalIgnoreCase))
                return NotFound();
            string nombre = Path.GetFileName(revision.RutaArchivo);
            if (!string.Equals(revision.RutaArchivo, prefijo + nombre, StringComparison.OrdinalIgnoreCase))
                return NotFound();
            string ruta = Path.Combine(_env.WebRootPath, "uploads", "documentos", nombre);
            if (!System.IO.File.Exists(ruta)) return NotFound();
            string mime = AtilsonCargoSpa.Helpers.ArchivosDocumentales.Mime(nombre);
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            Response.Headers["Cache-Control"] = "private, no-store";
            // Lo que el navegador no puede mostrar se descarga con su nombre.
            return AtilsonCargoSpa.Helpers.ArchivosDocumentales.SeMuestraEnNavegador(nombre)
                ? PhysicalFile(ruta, mime) : PhysicalFile(ruta, mime, nombre);
        }

        public async Task<IActionResult> OnPostResponderAsync(Guid token, string? respuesta, string? comentarios)
        {
            var solicitud = await _db.RevisionesCertificadosCliente
                .FirstOrDefaultAsync(x => x.Token == token);
            if (solicitud == null) return NotFound();
            if (solicitud.Estado != "PENDIENTE" || solicitud.FechaExpiracion < DateTime.Now)
            {
                await PrepararAsync(token);
                Mensaje = "Esta solicitud ya fue respondida, reemplazada o venció.";
                return Page();
            }
            string decision = (respuesta ?? "").Trim().ToLowerInvariant();
            comentarios = (comentarios ?? "").Trim();
            if (decision != "aprobar" && decision != "rechazar")
            {
                await PrepararAsync(token);
                ModelState.AddModelError("", "Selecciona Aprobar o Rechazar.");
                return Page();
            }
            if (decision == "rechazar" && (comentarios.Length < 4 || comentarios.Length > 2000))
            {
                await PrepararAsync(token);
                ModelState.AddModelError("", "Indica el motivo del rechazo (entre 4 y 2.000 caracteres).");
                return Page();
            }

            var op = await _db.Operaciones.Include(o => o.OperacionesDocumentales)
                .FirstOrDefaultAsync(x => x.Id == solicitud.IdOperacion && !x.IsDeleted);
            var doc = op?.OperacionesDocumentales.FirstOrDefault(x => x.IdUnidadTecnica == solicitud.IdUnidadTecnica);
            if (op == null || doc == null) return NotFound();

            bool aprobado = decision == "aprobar";
            DateTime ahora = DateTime.Now;
            solicitud.Estado = aprobado ? "APROBADO" : "RECHAZADO";
            solicitud.Comentarios = aprobado ? null : comentarios;
            solicitud.FechaRespuesta = ahora;
            string entrada = $"<div style='border-left:3px solid {(aprobado ? "#16a34a" : "#dc2626")};padding:8px;margin:6px 0;background:{(aprobado ? "#f0fdf4" : "#fef2f2")}'>RESPUESTA CLIENTE {(aprobado ? "(APROBADO)" : "(RECHAZO)")} · {ahora:dd-MM-yyyy HH:mm}<br>{(aprobado ? "Visto bueno registrado." : "Correcciones: " + WebUtility.HtmlEncode(comentarios))}</div>";
            if (solicitud.Tipo == "san")
            {
                doc.EstadoRevisionSanitario = solicitud.Estado;
                doc.FechaVBSanitario = aprobado ? ahora : null;
                doc.LogSanitario = entrada + (doc.LogSanitario ?? "");
            }
            else if (solicitud.Tipo == "ori")
            {
                // El origen no tiene columnas de estado: su trazabilidad se lee del historial.
                doc.LogOrigen = entrada + (doc.LogOrigen ?? "");
            }
            else
            {
                doc.EstadoRevisionCaptura = solicitud.Estado;
                doc.FechaVBCaptura = aprobado ? ahora : null;
                doc.LogCaptura = entrada + (doc.LogCaptura ?? "");
            }
            doc.FechaModificacion = ahora;
            op.FechaModificacion = ahora;
            // 20-nov: queda también en el historial de la operación (Detalle › Historial).
            string resumen = (aprobado ? "APROBÓ" : "RECHAZÓ") + $" el certificado {NombreTipoDe(solicitud.Tipo)}" +
                (aprobado ? "" : " · " + (comentarios.Length > 160 ? comentarios[..160] + "…" : comentarios).Replace('|', '/').Replace('\n', ' '));
            op.HistorialCorreos = $"{ahora:dd/MM/yyyy HH:mm}|Cliente ({solicitud.CorreoDestino.Split(';')[0].Trim()})|DOCUMENTAL|{resumen}\n" + (op.HistorialCorreos ?? "");
            try
            {
                await _db.SaveChangesAsync();
                await PrepararAsync(token);
                Mensaje = aprobado ? "Aprobación registrada. El equipo ATILSON ya puede ver tu visto bueno."
                    : "Rechazo registrado. El equipo ATILSON podrá revisar tus observaciones.";
                Exito = true;
                return Page();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error registrando revisión de certificado {Token}", token);
                ModelState.AddModelError("", "No se pudo registrar la respuesta. Intenta nuevamente.");
                await PrepararAsync(token);
                return Page();
            }
        }
    }
}