using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using AtilsonCargoSpa.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace AtilsonCargoSpa.Services
{
    /// <summary>
    /// Recuperación por correo: enlace/código protegido con caducidad de 30 minutos.
    /// El token se invalida tras usarlo porque está asociado al hash actual de dbo.Usuarios.
    /// No requiere una nueva tabla SQL ni expone contraseñas en el email.
    /// </summary>
    public sealed class RecuperacionClaveService
    {
        private readonly AtilsonContext _db;
        private readonly EmailService _correo;
        private readonly ITimeLimitedDataProtector _tokens;
        private readonly IConfiguration _config;
        private readonly ILogger<RecuperacionClaveService> _logger;
        private static readonly object RateLock = new();
        private static readonly Dictionary<string, DateTimeOffset> UltimoCorreo = new();
        private static readonly Dictionary<string, Queue<DateTimeOffset>> SolicitudesIp = new();
        private static readonly TimeSpan Vigencia = TimeSpan.FromMinutes(30);

        public RecuperacionClaveService(AtilsonContext db, EmailService correo,
            IDataProtectionProvider proteccion, IConfiguration config, ILogger<RecuperacionClaveService> logger)
        {
            _db = db;
            _correo = correo;
            _tokens = proteccion.CreateProtector("AtilsonCargoSpa.RecuperarClave.v1").ToTimeLimitedDataProtector();
            _config = config;
            _logger = logger;
        }

        private static bool PermitirSolicitud(string email, string ip)
        {
            var ahora = DateTimeOffset.UtcNow;
            lock (RateLock)
            {
                // Elimina entradas antiguas de la memoria del proceso.
                foreach (string k in UltimoCorreo.Where(x => ahora - x.Value > TimeSpan.FromMinutes(15)).Select(x => x.Key).ToList())
                    UltimoCorreo.Remove(k);
                foreach (string k in SolicitudesIp.Keys.ToList())
                {
                    var q = SolicitudesIp[k];
                    while (q.Count > 0 && ahora - q.Peek() > TimeSpan.FromMinutes(15)) q.Dequeue();
                    if (q.Count == 0) SolicitudesIp.Remove(k);
                }
                ip = string.IsNullOrWhiteSpace(ip) ? "desconocida" : ip;
                if (!SolicitudesIp.TryGetValue(ip, out var intentos))
                {
                    intentos = new Queue<DateTimeOffset>();
                    SolicitudesIp[ip] = intentos;
                }
                if (intentos.Count >= 6) return false;
                intentos.Enqueue(ahora);

                if (UltimoCorreo.TryGetValue(email, out var ultimo) && ahora - ultimo < TimeSpan.FromMinutes(2))
                    return false;
                UltimoCorreo[email] = ahora;
                return true;
            }
        }

        public async Task SolicitarAsync(string? email, string? ip)
        {
            string correo = (email ?? "").Trim().ToLowerInvariant();
            if (correo.Length == 0 || correo.Length > 100 || !correo.Contains('@'))
                return;
            if (!PermitirSolicitud(correo, ip ?? "")) return;

            if (string.Equals(_correo.Modo, "Demo", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning("Recuperación de contraseña no enviada: modo demostración.");
                return;
            }
            var (valido, diagnostico) = _correo.DiagnosticarConfiguracion();
            if (!valido)
            {
                _logger.LogWarning("Recuperación de contraseña sin envío: {Diagnostico}", diagnostico);
                return;
            }

            var usuario = await _db.Usuarios.AsNoTracking()
                .FirstOrDefaultAsync(u => u.Correo.ToLower() == correo && u.Activo == 1);
            if (usuario == null || string.IsNullOrWhiteSpace(usuario.Password)) return;

            string token = _tokens.Protect(usuario.Id + "\n" + usuario.Password, Vigencia);
            // Nunca crear enlaces a partir del header Host del request: evita
            // ataques de password-reset-poisoning. Dominio explícito o código manual.
            string? enlace = null;
            string? baseUrl = _config["PasswordReset:PublicBaseUrl"]?.Trim();
            if (Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri)
                && uri.Scheme == Uri.UriSchemeHttps)
                enlace = new Uri(uri, "/RestablecerClave?token=" + Uri.EscapeDataString(token)).AbsoluteUri;

            string accion = enlace == null
                ? "<p>Abre la opción <b>Restablecer contraseña</b> desde el inicio de sesión de ATILSON y pega este código:</p>"
                  + "<p style='overflow-wrap:anywhere;word-break:break-all;padding:12px;background:#f4f5f8;font-family:monospace'>"
                  + WebUtility.HtmlEncode(token) + "</p>"
                : "<p><a style='background:#2b2540;color:white;display:inline-block;padding:12px 20px;text-decoration:none' href='"
                  + WebUtility.HtmlEncode(enlace) + "'>Restablecer mi contraseña</a></p>"
                  + "<p>Si el botón no funciona, copia esta dirección en el navegador: <span style='overflow-wrap:anywhere'>"
                  + WebUtility.HtmlEncode(enlace) + "</span></p>";

            string html = RegistroClientesService.Plantilla("Recuperar acceso",
                "<p>Recibimos una solicitud para restablecer la contraseña de tu cuenta ATILSON.</p>"
                + accion
                + "<p>Este acceso vence en <b>30 minutos</b> y deja de funcionar después de cambiar la contraseña.</p>"
                + "<p>Si no solicitaste el cambio, ignora este correo. Tu contraseña actual sigue siendo válida.</p>");
            try
            {
                await _correo.EnviarCorreoAsync(usuario.Correo, "ATILSON · Restablecer contraseña", html);
                _logger.LogInformation("Correo de recuperación aceptado para el usuario {UsuarioId}.", usuario.Id);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "No fue posible enviar el correo de recuperación. Usuario {UsuarioId}.", usuario.Id);
            }
        }

        /// <summary>
        /// Alternativa si el correo no funciona: un administrador puede entregar
        /// un código de un solo uso al colaborador por un canal privado.
        /// No revela ni modifica la contraseña actual de la cuenta.
        /// </summary>
        public async Task<string?> GenerarCodigoAdminAsync(int idUsuario)
        {
            var usuario = await _db.Usuarios.AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == idUsuario && u.Activo == 1 && u.Rol != "Cliente");
            if (usuario == null || string.IsNullOrEmpty(usuario.Password)) return null;
            _logger.LogWarning("Administrador generó un código de recuperación para usuario {UsuarioId}.", usuario.Id);
            return _tokens.Protect(usuario.Id + "\n" + usuario.Password, Vigencia);
        }

        private async Task<(Usuario? Usuario, string? Hash)> ValidarTokenAsync(string? token)
        {
            if (string.IsNullOrWhiteSpace(token) || token.Length > 4096)
                return (null, null);
            try
            {
                string texto = _tokens.Unprotect(token);
                int sep = texto.IndexOf('\n');
                if (sep < 1 || !int.TryParse(texto.Substring(0, sep), out int id)) return (null, null);
                string hash = texto.Substring(sep + 1);
                var usuario = await _db.Usuarios.AsNoTracking()
                    .FirstOrDefaultAsync(u => u.Id == id && u.Activo == 1);
                if (usuario == null || string.IsNullOrEmpty(usuario.Password)) return (null, null);
                byte[] esperado = Encoding.UTF8.GetBytes(hash);
                byte[] actual = Encoding.UTF8.GetBytes(usuario.Password);
                if (esperado.Length != actual.Length || !CryptographicOperations.FixedTimeEquals(esperado, actual))
                    return (null, null);
                return (usuario, hash);
            }
            catch (CryptographicException)
            {
                return (null, null);
            }
            catch (FormatException)
            {
                return (null, null);
            }
        }

        public async Task<bool> TokenValidoAsync(string? token)
        {
            var (u, _) = await ValidarTokenAsync(token);
            return u != null;
        }

        public async Task<(bool Ok, string Mensaje)> RestablecerAsync(
            string? token, string? nueva, string? confirmar)
        {
            var (usuario, anterior) = await ValidarTokenAsync(token);
            if (usuario == null || anterior == null)
                return (false, "Este enlace o código venció, ya fue utilizado o no es válido. Solicita uno nuevo.");

            nueva ??= "";
            if (nueva.Length < 8 || !nueva.Any(char.IsLetter) || !nueva.Any(char.IsDigit))
                return (false, "La contraseña debe tener al menos 8 caracteres, con letras y números.");
            if (nueva.Length > 128 || Encoding.UTF8.GetByteCount(nueva) > 72)
                return (false, "La contraseña supera el máximo permitido de 72 bytes.");
            if (nueva != confirmar) return (false, "La confirmación no coincide.");

            bool mismaClave = false;
            if (anterior.StartsWith("$2", StringComparison.Ordinal))
            {
                try { mismaClave = BCrypt.Net.BCrypt.Verify(nueva, anterior); }
                catch (Exception ex) { _logger.LogError(ex, "Hash anterior inválido para usuario {Id}.", usuario.Id); }
            }
            else mismaClave = nueva == anterior;
            if (mismaClave) return (false, "La nueva contraseña debe ser diferente de la anterior.");

            string nuevoHash = BCrypt.Net.BCrypt.HashPassword(nueva);
            try
            {
                // Actualización condicional atómica: token de un solo uso incluso
                // ante solicitudes simultáneas (otro cambio invalida este código).
                int filas = await _db.Usuarios.Where(u => u.Id == usuario.Id && u.Password == anterior && u.Activo == 1)
                    .ExecuteUpdateAsync(x => x.SetProperty(u => u.Password, nuevoHash));
                if (filas != 1)
                    return (false, "Este código ya no es válido. Solicita uno nuevo.");
                var comprobacion = await _db.Usuarios.AsNoTracking()
                    .Where(u => u.Id == usuario.Id).Select(u => u.Password).FirstOrDefaultAsync();
                if (string.IsNullOrWhiteSpace(comprobacion) || !BCrypt.Net.BCrypt.Verify(nueva, comprobacion))
                {
                    _logger.LogError("Cambio de contraseña de recuperación no verificable para usuario {Id}.", usuario.Id);
                    return (false, "No se pudo comprobar el cambio en la base de datos. Contacta al administrador.");
                }
                try
                {
                    var perfil = await _db.PerfilesUsuario.FirstOrDefaultAsync(p => p.IdUsuario == usuario.Id);
                    if (perfil != null)
                    {
                        perfil.FechaCambioPassword = DateTime.Now;
                        await _db.SaveChangesAsync();
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "No fue posible actualizar fecha de cambio en perfil {Id}. Contraseña ya verificada.", usuario.Id);
                }
                _logger.LogInformation("Contraseña restablecida y verificada para usuario {Id}.", usuario.Id);

                // Notificación separada: jamás revertir ni negar éxito por SMTP/Graph.
                if (!string.Equals(_correo.Modo, "Demo", StringComparison.OrdinalIgnoreCase)
                    && _correo.DiagnosticarConfiguracion().Valido)
                {
                    try
                    {
                        await _correo.EnviarCorreoAsync(usuario.Correo, "ATILSON · Contraseña restablecida",
                            RegistroClientesService.Plantilla("Contraseña restablecida",
                                "<p>La contraseña de tu cuenta ATILSON fue restablecida.</p>"
                                + "<p>Si no realizaste esta operación, contacta inmediatamente al administrador.</p>"));
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Contraseña restablecida, pero aviso por correo falló. Usuario {Id}.", usuario.Id);
                    }
                }
                return (true, "La nueva contraseña quedó guardada y verificada. Ya puedes iniciar sesión.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al restablecer contraseña de usuario {Id}.", usuario.Id);
                return (false, "No se pudo guardar la contraseña. Contacta al administrador.");
            }
        }
    }
}
