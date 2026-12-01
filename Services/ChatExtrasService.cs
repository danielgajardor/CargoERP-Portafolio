using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AtilsonCargoSpa.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AtilsonCargoSpa.Services
{
    /// <summary>Adjuntos privados, respuestas, reacciones y búsqueda del chat del equipo.</summary>
    public class ChatExtrasService
    {
        public const long MaxArchivoBytes = 8L * 1024 * 1024;
        public static readonly string[] EmojisPermitidos = { "👍", "❤️", "😂", "✅", "🎉", "👀" };
        private readonly AtilsonContext _db;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<ChatExtrasService> _logger;

        public ChatExtrasService(AtilsonContext db, IWebHostEnvironment env, ILogger<ChatExtrasService> logger)
        {
            _db = db; _env = env; _logger = logger;
        }

        public record ArchivoVista(int Id, string Nombre, string Mime, long Tamano, string Url, bool EsImagen, bool EsPdf);
        public record ReaccionVista(string Emoji, int Cantidad, bool Mia);
        public record ResultadoBusqueda(int Id, int IdConversacion, string Autor, string Texto, DateTime Fecha);

        public async Task<bool> RespuestaValidaAsync(int idConv, int? idRespuesta)
        {
            return idRespuesta == null || await _db.ChatMensajes.AsNoTracking()
                .AnyAsync(m => m.Id == idRespuesta.Value && m.IdConversacion == idConv);
        }

        public async Task<List<object>> EnriquecerAsync(IEnumerable<ChatMensajeVista> mensajes, int idYo)
        {
            var lista = mensajes.ToList();
            var ids = lista.Select(m => m.Id).Where(id => id > 0).Distinct().ToList();
            if (ids.Count == 0) return lista.Select(m => (object)new { m.Id, m.IdConversacion, m.IdUsuario, m.Autor, m.FotoUrl, m.Iniciales, m.Texto, m.Fecha, m.Mio }).ToList();

            var referencias = await _db.ChatMensajes.AsNoTracking()
                .Where(m => ids.Contains(m.Id))
                .Select(m => new { m.Id, m.IdRespuesta })
                .ToDictionaryAsync(m => m.Id, m => m.IdRespuesta);
            var idsRespuesta = referencias.Values.Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToList();
            var respuestas = idsRespuesta.Count == 0 ? new List<ChatMensaje>()
                : await _db.ChatMensajes.AsNoTracking().Where(m => idsRespuesta.Contains(m.Id)).ToListAsync();
            var idsAutores = respuestas.Select(r => r.IdUsuario).Distinct().ToList();
            var autores = idsAutores.Count == 0 ? new Dictionary<int, string>() : await _db.Usuarios.AsNoTracking()
                .Where(u => idsAutores.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.NombreCompleto);
            var respuestasPorId = respuestas.ToDictionary(m => m.Id);
            var archivos = await _db.ChatArchivos.AsNoTracking()
                .Where(a => ids.Contains(a.IdMensaje)).ToDictionaryAsync(a => a.IdMensaje);
            var reacciones = await ReaccionesAsync(ids, idYo);

            return lista.Select(m =>
            {
                referencias.TryGetValue(m.Id, out int? idRespuesta);
                ChatMensaje? respuesta = idRespuesta.HasValue && respuestasPorId.TryGetValue(idRespuesta.Value, out var resp) ? resp : null;
                autores.TryGetValue(respuesta?.IdUsuario ?? 0, out var nombreAutor);
                archivos.TryGetValue(m.Id, out var archivo);
                var adjunto = archivo == null ? null : new ArchivoVista(archivo.Id, archivo.NombreOriginal, archivo.Mime,
                    archivo.TamanoBytes, "/App/Chat?handler=Adjunto&id=" + archivo.Id,
                    archivo.Mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase), archivo.Mime == "application/pdf");
                reacciones.TryGetValue(m.Id, out var listaReacciones);
                return (object)new
                {
                    m.Id, m.IdConversacion, m.IdUsuario, m.Autor, m.FotoUrl, m.Iniciales, m.Texto, m.Fecha, m.Mio,
                    IdRespuesta = idRespuesta,
                    RespuestaAutor = nombreAutor,
                    RespuestaTexto = respuesta == null ? null : respuesta.Texto.Length > 160 ? respuesta.Texto[..160] + "…" : respuesta.Texto,
                    Adjunto = adjunto,
                    Reacciones = listaReacciones ?? new List<ReaccionVista>()
                };
            }).ToList();
        }

        public async Task<Dictionary<int, List<ReaccionVista>>> ReaccionesAsync(IEnumerable<int> ids, int idYo)
        {
            var lista = ids.Where(x => x > 0).Distinct().Take(250).ToList();
            if (lista.Count == 0) return new();
            var datos = await _db.ChatReacciones.AsNoTracking()
                .Where(r => lista.Contains(r.IdMensaje))
                .Select(r => new { r.IdMensaje, r.IdUsuario, r.Emoji }).ToListAsync();
            return datos.GroupBy(r => r.IdMensaje).ToDictionary(g => g.Key, g => g
                .GroupBy(r => r.Emoji)
                .Select(x => new ReaccionVista(x.Key, x.Count(), x.Any(r => r.IdUsuario == idYo)))
                .OrderByDescending(x => x.Cantidad).ToList());
        }

        public async Task<bool> AlternarReaccionAsync(int idConv, int idMensaje, int idYo, string emoji)
        {
            if (!EmojisPermitidos.Contains(emoji, StringComparer.Ordinal)) return false;
            if (!await _db.ChatMensajes.AnyAsync(m => m.Id == idMensaje && m.IdConversacion == idConv)) return false;
            var existe = await _db.ChatReacciones.FirstOrDefaultAsync(r =>
                r.IdMensaje == idMensaje && r.IdUsuario == idYo && r.Emoji == emoji);
            if (existe == null) _db.ChatReacciones.Add(new ChatReaccion { IdMensaje = idMensaje, IdUsuario = idYo, Emoji = emoji });
            else _db.ChatReacciones.Remove(existe);
            await _db.SaveChangesAsync();
            return true;
        }

        public async Task<List<ResultadoBusqueda>> BuscarAsync(int idConv, string consulta)
        {
            consulta = (consulta ?? "").Trim();
            if (consulta.Length < 2 || consulta.Length > 80) return new();
            var encontrados = await _db.ChatMensajes.AsNoTracking()
                .Where(m => m.IdConversacion == idConv && m.Texto.Contains(consulta))
                .OrderByDescending(m => m.Id).Take(50)
                .Select(m => new { m.Id, m.IdConversacion, m.IdUsuario, m.Texto, m.FechaEnvio }).ToListAsync();
            var ids = encontrados.Select(m => m.IdUsuario).Distinct().ToList();
            var autores = await _db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.NombreCompleto);
            return encontrados.Select(m => new ResultadoBusqueda(m.Id, m.IdConversacion,
                autores.GetValueOrDefault(m.IdUsuario, "Usuario"), m.Texto, m.FechaEnvio)).ToList();
        }

        public async Task<ChatArchivo?> ArchivoAsync(int id) =>
            await _db.ChatArchivos.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);

        public string RutaArchivo(ChatArchivo a) =>
            Path.Combine(_env.WebRootPath, "uploads", "chat", Path.GetFileName(a.NombreInterno));

        /// <summary>Guarda archivo y mensaje; si falla SQL, elimina el archivo escrito.</summary>
        public async Task<(int? MensajeId, string? Error)> EnviarArchivoAsync(int idConv, Usuario yo,
            IFormFile? archivo, string? texto, int? idRespuesta)
        {
            if (archivo == null || archivo.Length <= 0) return (null, "Selecciona una imagen o PDF.");
            if (archivo.Length > MaxArchivoBytes) return (null, "El archivo supera 8 MB.");
            texto = (texto ?? "").Replace("\r\n", "\n").Trim();
            if (texto.Length > ChatMensaje.LargoMaximo) return (null, "El mensaje supera 2.000 caracteres.");
            if (!await RespuestaValidaAsync(idConv, idRespuesta)) return (null, "El mensaje al que respondes no pertenece a esta conversación.");
            string nombre = Path.GetFileName(archivo.FileName.Replace('\\', '/')).Trim();
            if (nombre.Length == 0) nombre = "archivo";
            if (nombre.Length > 240) nombre = nombre[..240];
            string extension = Path.GetExtension(nombre).ToLowerInvariant();
            if (extension is not (".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".pdf"))
                return (null, "Solo puedes adjuntar JPG, PNG, WEBP, GIF o PDF.");

            byte[] bytes;
            using (var memoria = new MemoryStream())
            {
                await archivo.CopyToAsync(memoria);
                bytes = memoria.ToArray();
            }
            string? mime = MimeValido(extension, bytes);
            if (mime == null) return (null, "El contenido del archivo no corresponde al formato indicado.");

            string interno = Guid.NewGuid().ToString("N") + extension;
            string carpeta = Path.Combine(_env.WebRootPath, "uploads", "chat");
            Directory.CreateDirectory(carpeta);
            string ruta = Path.Combine(carpeta, interno);
            await File.WriteAllBytesAsync(ruta, bytes);
            try
            {
                await using var tx = await _db.Database.BeginTransactionAsync();
                var mensaje = new ChatMensaje
                {
                    IdConversacion = idConv,
                    IdUsuario = yo.Id,
                    IdRespuesta = idRespuesta,
                    Texto = texto,
                    FechaEnvio = DateTime.Now
                };
                _db.ChatMensajes.Add(mensaje);
                await _db.SaveChangesAsync();

                _db.ChatArchivos.Add(new ChatArchivo
                {
                    IdMensaje = mensaje.Id, NombreOriginal = nombre, NombreInterno = interno,
                    Mime = mime, TamanoBytes = bytes.LongLength, FechaSubida = DateTime.Now
                });
                var conv = await _db.ChatConversaciones.FirstOrDefaultAsync(c => c.Id == idConv);
                if (conv != null) conv.FechaUltimoMensaje = mensaje.FechaEnvio;
                var mia = await _db.ChatParticipantes.FirstOrDefaultAsync(p => p.IdConversacion == idConv && p.IdUsuario == yo.Id);
                if (mia != null && mia.UltimoLeidoId < mensaje.Id) mia.UltimoLeidoId = mensaje.Id;
                await _db.SaveChangesAsync();
                await tx.CommitAsync();
                return (mensaje.Id, null);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Chat: no se pudo adjuntar archivo a conversación {Id}", idConv);
                try { File.Delete(ruta); } catch { /* limpieza best effort */ }
                return (null, "No se pudo guardar el archivo. Intenta de nuevo.");
            }
        }

        private static string? MimeValido(string ext, byte[] b)
        {
            if (ext == ".pdf" && b.Length > 4 && b[0] == '%' && b[1] == 'P' && b[2] == 'D' && b[3] == 'F') return "application/pdf";
            if ((ext == ".jpg" || ext == ".jpeg") && b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
            if (ext == ".png" && b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return "image/png";
            if (ext == ".gif" && b.Length > 6 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F' && b[3] == '8' && (b[4] == '7' || b[4] == '9')) return "image/gif";
            if (ext == ".webp" && b.Length > 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F'
                && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return "image/webp";
            return null;
        }
    }
}
