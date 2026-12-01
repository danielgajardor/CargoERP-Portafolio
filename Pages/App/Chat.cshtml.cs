using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AtilsonCargoSpa.Helpers;
using AtilsonCargoSpa.Models;
using AtilsonCargoSpa.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AtilsonCargoSpa.Pages.App
{
    // Chat del equipo (nov-2026): privados de a dos y el grupo "Equipo Atilson".
    // La pantalla se arma una vez y después todo va por fetch a estos handlers:
    // la conversación abierta se actualiza cada pocos segundos (wwwroot/js/chat-interno.js)
    // y el menú de cualquier página cuenta los no leídos (wwwroot/js/chat-aviso.js).
    public class ChatModel : PageModel
    {
        private readonly ChatInternoService _chat;
        private readonly ChatExtrasService _extras;
        private readonly AtilsonContext _db;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<ChatModel> _logger;
        public ChatModel(ChatInternoService chat, ChatExtrasService extras, AtilsonContext db,
            IWebHostEnvironment env, ILogger<ChatModel> logger)
        {
            _chat = chat; _extras = extras; _db = db; _env = env; _logger = logger;
        }
        public bool PuedeCambiarFotoGrupo => PermisosEquipo.EsAdmin(User);

        public bool Disponible { get; private set; } = true;
        public Usuario? Yo { get; private set; }
        public List<ChatResumen> Conversaciones { get; private set; } = new();
        public List<ChatPersona> Equipo { get; private set; } = new();
        public int? Abrir { get; private set; }

        /// <param name="c">Conversación a abrir.</param>
        /// <param name="con">Id de una persona: abre (o crea) la conversación privada con ella. Lo usa el Directorio.</param>
        public async Task<IActionResult> OnGetAsync(int? c, int? con)
        {
            if (!await _chat.DisponibleAsync()) { Disponible = false; return Page(); }
            Yo = await _chat.UsuarioActualAsync(User);
            if (Yo == null) return Page();

            if (con.HasValue)
            {
                Abrir = await _chat.AbrirPrivadaAsync(Yo.Id, con.Value);
            }
            else if (c.HasValue && await _chat.AccesoAsync(c.Value, Yo.Id) != null)
            {
                Abrir = c.Value;
            }
            Conversaciones = await _chat.ConversacionesAsync(Yo.Id, Abrir);
            Abrir ??= Conversaciones.FirstOrDefault()?.Id;
            Equipo = (await _chat.EquipoAsync()).Where(p => p.Id != Yo.Id).ToList();
            return Page();
        }

        public async Task<IActionResult> OnGetConversacionesAsync(int? incluir)
        {
            var yo = await _chat.UsuarioActualAsync(User);
            if (yo == null) return Unauthorized();
            return new JsonResult(await _chat.ConversacionesAsync(yo.Id, incluir));
        }

        public async Task<IActionResult> OnGetMensajesAsync(int id, int despues = 0, int antes = 0)
        {
            var yo = await _chat.UsuarioActualAsync(User);
            if (yo == null) return Unauthorized();
            var conv = await _chat.AccesoAsync(id, yo.Id);
            if (conv == null) return NotFound();
            var mensajes = await _chat.MensajesAsync(id, yo.Id, despues, antes);
            int leidoPorOtro = conv.Tipo == ChatConversacion.TipoPrivada ? await _chat.LeidoPorOtroAsync(id, yo.Id) : 0;
            var completos = await _extras.EnriquecerAsync(mensajes, yo.Id);
            return new JsonResult(new { mensajes = completos, leidoPorOtro, hayMas = despues == 0 && mensajes.Count >= 60 });
        }

        public async Task<IActionResult> OnPostEnviarAsync(int id, string? texto, int? respuestaId)
        {
            var yo = await _chat.UsuarioActualAsync(User);
            if (yo == null) return Unauthorized();
            if (await _chat.AccesoAsync(id, yo.Id) == null) return NotFound();
            if (!await _extras.RespuestaValidaAsync(id, respuestaId))
                return BadRequest(new { error = "El mensaje original ya no existe en esta conversación." });
            var (mensaje, error) = await _chat.EnviarAsync(id, yo, texto, respuestaId);
            if (error != null || mensaje == null) return BadRequest(new { error = error ?? "No se pudo enviar el mensaje." });
            var completo = await _extras.EnriquecerAsync(new[] { mensaje }, yo.Id);
            return new JsonResult(completo.First());
        }

        public async Task<IActionResult> OnPostAdjuntarAsync(int id, IFormFile? archivo, string? texto, int? respuestaId)
        {
            var yo = await _chat.UsuarioActualAsync(User);
            if (yo == null) return Unauthorized();
            if (await _chat.AccesoAsync(id, yo.Id) == null) return NotFound();
            var (mensajeId, error) = await _extras.EnviarArchivoAsync(id, yo, archivo, texto, respuestaId);
            if (error != null || mensajeId == null) return BadRequest(new { error = error ?? "No se pudo guardar el adjunto." });
            var mensajes = await _chat.MensajesAsync(id, yo.Id, despues: mensajeId.Value - 1);
            var mensaje = mensajes.FirstOrDefault(m => m.Id == mensajeId.Value);
            if (mensaje == null) return new JsonResult(new { id = mensajeId });
            var completo = await _extras.EnriquecerAsync(new[] { mensaje }, yo.Id);
            return new JsonResult(completo.First());
        }

        public async Task<IActionResult> OnGetAdjuntoAsync(int id, bool descargar = false)
        {
            var yo = await _chat.UsuarioActualAsync(User);
            if (yo == null) return Unauthorized();
            var archivo = await _extras.ArchivoAsync(id);
            if (archivo == null) return NotFound();
            var mensaje = await _db.ChatMensajes.AsNoTracking().FirstOrDefaultAsync(m => m.Id == archivo.IdMensaje);
            if (mensaje == null || await _chat.AccesoAsync(mensaje.IdConversacion, yo.Id) == null) return NotFound();
            string ruta = _extras.RutaArchivo(archivo);
            if (!System.IO.File.Exists(ruta)) return NotFound();
            byte[] bytes = await System.IO.File.ReadAllBytesAsync(ruta);
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            Response.Headers["Cache-Control"] = "private, no-store";
            return descargar ? File(bytes, archivo.Mime, archivo.NombreOriginal) : File(bytes, archivo.Mime);
        }

        public async Task<IActionResult> OnGetBuscarAsync(int id, string? q)
        {
            var yo = await _chat.UsuarioActualAsync(User);
            if (yo == null) return Unauthorized();
            if (await _chat.AccesoAsync(id, yo.Id) == null) return NotFound();
            return new JsonResult(await _extras.BuscarAsync(id, q ?? ""));
        }

        public async Task<IActionResult> OnPostReaccionAsync(int id, int mensajeId, string emoji)
        {
            var yo = await _chat.UsuarioActualAsync(User);
            if (yo == null) return Unauthorized();
            if (await _chat.AccesoAsync(id, yo.Id) == null) return NotFound();
            if (!await _extras.AlternarReaccionAsync(id, mensajeId, yo.Id, emoji))
                return BadRequest(new { error = "No se pudo aplicar la reacción." });
            var estados = await _extras.ReaccionesAsync(new[] { mensajeId }, yo.Id);
            return new JsonResult(new { ok = true, reacciones = estados.GetValueOrDefault(mensajeId, new()) });
        }

        public async Task<IActionResult> OnGetReaccionesAsync(int id, string? ids)
        {
            var yo = await _chat.UsuarioActualAsync(User);
            if (yo == null) return Unauthorized();
            if (await _chat.AccesoAsync(id, yo.Id) == null) return NotFound();
            var solicitados = (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(t => int.TryParse(t, out var n) ? n : 0).Where(n => n > 0).Distinct().Take(200).ToList();
            var validos = await _db.ChatMensajes.AsNoTracking()
                .Where(m => m.IdConversacion == id && solicitados.Contains(m.Id))
                .Select(m => m.Id).ToListAsync();
            var reacciones = await _extras.ReaccionesAsync(validos, yo.Id);
            return new JsonResult(reacciones);
        }

        public async Task<IActionResult> OnPostLeidoAsync(int id, int hasta)
        {
            var yo = await _chat.UsuarioActualAsync(User);
            if (yo == null) return Unauthorized();
            if (await _chat.AccesoAsync(id, yo.Id) == null) return NotFound();
            await _chat.MarcarLeidoAsync(id, yo.Id, hasta);
            return new JsonResult(new { ok = true });
        }

        public async Task<IActionResult> OnPostAbrirAsync(int idUsuario)
        {
            var yo = await _chat.UsuarioActualAsync(User);
            if (yo == null) return Unauthorized();
            int? id = await _chat.AbrirPrivadaAsync(yo.Id, idUsuario);
            if (id == null) return BadRequest(new { error = "No se puede abrir una conversación con esa persona." });
            return new JsonResult(new { id });
        }

        // ---------------------------------------------------------------- foto del grupo general
        // Foto visible únicamente al equipo interno. El administrador puede actualizarla
        // sin afectar los mensajes ni las fotos personales de los usuarios.
        private string CarpetaFotosGrupo =>
            Path.Combine(_env.WebRootPath ?? Path.Combine(_env.ContentRootPath, "wwwroot"), "uploads", "chat");

        private static string? MimeFoto(string extension, byte[] bytes)
        {
            if (extension == ".png" && bytes.Length >= 8 &&
                bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 &&
                bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A)
                return "image/png";
            if ((extension == ".jpg" || extension == ".jpeg") && bytes.Length >= 3 &&
                bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
                return "image/jpeg";
            if (extension == ".webp" && bytes.Length >= 12 &&
                bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F' &&
                bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P')
                return "image/webp";
            if (extension == ".gif" && bytes.Length >= 6 &&
                bytes[0] == 'G' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == '8' &&
                (bytes[4] == '7' || bytes[4] == '9') && bytes[5] == 'a')
                return "image/gif";
            return null;
        }

        public async Task<IActionResult> OnGetFotoGrupoAsync(int id)
        {
            if (await _chat.UsuarioActualAsync(User) == null) return Unauthorized();
            var grupo = await _db.ChatConversaciones.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == id && c.Tipo == ChatConversacion.TipoGeneral);
            if (grupo == null || string.IsNullOrWhiteSpace(grupo.FotoGrupoArchivo)) return NotFound();

            string nombre = Path.GetFileName(grupo.FotoGrupoArchivo);
            if (!string.Equals(nombre, grupo.FotoGrupoArchivo, StringComparison.Ordinal)) return NotFound();
            string extension = Path.GetExtension(nombre).ToLowerInvariant();
            string? mime = extension switch
            {
                ".jpg" or ".jpeg" => "image/jpeg",
                ".png" => "image/png",
                ".webp" => "image/webp",
                ".gif" => "image/gif",
                _ => null
            };
            if (mime == null) return NotFound();
            string ruta = Path.Combine(CarpetaFotosGrupo, nombre);
            if (!System.IO.File.Exists(ruta)) return NotFound();

            Response.Headers["X-Content-Type-Options"] = "nosniff";
            Response.Headers["Cache-Control"] = "private, max-age=3600";
            return File(await System.IO.File.ReadAllBytesAsync(ruta), mime);
        }

        public async Task<IActionResult> OnPostFotoGrupoAsync(IFormFile? foto)
        {
            if (await _chat.UsuarioActualAsync(User) == null) return Unauthorized();
            if (!PuedeCambiarFotoGrupo) return Forbid();
            if (foto == null || foto.Length == 0)
                return BadRequest(new { error = "Selecciona una imagen." });
            if (foto.Length > 2L * 1024 * 1024)
                return BadRequest(new { error = "La foto debe pesar como máximo 2 MB." });

            string extension = Path.GetExtension(foto.FileName).ToLowerInvariant();
            if (extension is not (".jpg" or ".jpeg" or ".png" or ".webp" or ".gif"))
                return BadRequest(new { error = "Formato no permitido: usa JPG, PNG, WEBP o GIF." });

            byte[] bytes;
            using (var memoria = new MemoryStream())
            {
                await foto.CopyToAsync(memoria);
                bytes = memoria.ToArray();
            }
            if (MimeFoto(extension, bytes) == null)
                return BadRequest(new { error = "El contenido de la imagen no coincide con su formato." });

            var grupo = await _chat.GeneralAsync();
            string nuevoNombre = "grupo-" + Guid.NewGuid().ToString("N") + extension;
            string rutaNueva = Path.Combine(CarpetaFotosGrupo, nuevoNombre);
            Directory.CreateDirectory(CarpetaFotosGrupo);
            string? fotoAnterior = grupo.FotoGrupoArchivo;

            try
            {
                await System.IO.File.WriteAllBytesAsync(rutaNueva, bytes);
                grupo.FotoGrupoArchivo = nuevoNombre;
                await _db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Chat: falló el cambio de foto del grupo general");
                try { if (System.IO.File.Exists(rutaNueva)) System.IO.File.Delete(rutaNueva); }
                catch (Exception limpiezaEx) { _logger.LogWarning(limpiezaEx, "Chat: no se pudo limpiar foto tras error de guardado"); }
                return StatusCode(500, new { error = "No pudimos guardar la foto. Intenta nuevamente." });
            }

            // Borrar la imagen anterior solo tras persistir la nueva; el cambio es atómico
            // para la base de datos, sin modificar conversaciones ni mensajes.
            if (!string.IsNullOrWhiteSpace(fotoAnterior) && fotoAnterior.StartsWith("grupo-", StringComparison.Ordinal))
            {
                try { System.IO.File.Delete(Path.Combine(CarpetaFotosGrupo, Path.GetFileName(fotoAnterior))); }
                catch (Exception ex) { _logger.LogWarning(ex, "Chat: no se pudo limpiar foto anterior del grupo"); }
            }

            return new JsonResult(new
            {
                ok = true,
                fotoUrl = $"/App/Chat?handler=FotoGrupo&id={grupo.Id}&v={Uri.EscapeDataString(nuevoNombre)}"
            });
        }

        public async Task<IActionResult> OnPostRestablecerFotoGrupoAsync()
        {
            if (await _chat.UsuarioActualAsync(User) == null) return Unauthorized();
            if (!PuedeCambiarFotoGrupo) return Forbid();
            var grupo = await _chat.GeneralAsync();
            string? anterior = grupo.FotoGrupoArchivo;
            grupo.FotoGrupoArchivo = null;
            await _db.SaveChangesAsync();

            if (!string.IsNullOrWhiteSpace(anterior) && anterior.StartsWith("grupo-", StringComparison.Ordinal))
            {
                try { System.IO.File.Delete(Path.Combine(CarpetaFotosGrupo, Path.GetFileName(anterior))); }
                catch (Exception ex) { _logger.LogWarning(ex, "Chat: no se pudo eliminar foto restaurada"); }
            }
            return new JsonResult(new { ok = true, fotoUrl = (string?)null });
        }

        /// <summary>Para el menú de cualquier página: cuántos sin leer y el último mensaje nuevo (para el aviso).</summary>
        public async Task<IActionResult> OnGetEstadoAsync(int despues = 0)
        {
            var yo = await _chat.UsuarioActualAsync(User);
            if (yo == null) return new JsonResult(new { total = 0 });
            var (total, nuevo) = await _chat.NoLeidosAsync(yo.Id, despues);
            return new JsonResult(new
            {
                total,
                nuevo = nuevo == null ? null : new
                {
                    nuevo.Id,
                    nuevo.IdConversacion,
                    nuevo.Autor,
                    texto = string.IsNullOrWhiteSpace(nuevo.Texto) ? "📎 Archivo adjunto" : nuevo.Texto.Length > 140 ? nuevo.Texto[..140] + "…" : nuevo.Texto,
                }
            });
        }
    }
}
