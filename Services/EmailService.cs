using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MimeKit;

namespace AtilsonCargoSpa.Services
{
    // =====================================================================================
    // Envío de correos del sistema (13-nov-2026: MailKit). Todos los correos (confirmaciones de
    // zarpe y arribo, avisos de llegada, reservas, registros…) salen por aquí, desde Smtp:Sender.
    // System.Net.Mail.SmtpClient no sabe autenticarse con AUTH PLAIN (lo que ofrecen muchos
    // hostings, como el de atilson.com) y enviaba sin autenticar ("SMTP AUTH is required");
    // MailKit negocia PLAIN / LOGIN y admite STARTTLS (587) o SSL directo (465).
    // Configuración: Smtp:Host, Smtp:Port, Smtp:Sender, Smtp:Username (opcional) y Smtp:Password
    // (en user-secrets o variable de entorno Smtp__Password, nunca en appsettings.json).
    //
    // 17-nov-2026 · Microsoft Graph. Microsoft 365 rechaza el SMTP autenticado (535 5.7.139) cuando
    // está desactivado para la cuenta o la organización, o cuando rigen los «valores
    // predeterminados de seguridad»; además, desde fines de diciembre de 2026 viene desactivado
    // por defecto. Con Graph el correo sale por HTTPS con OAuth (una app de Entra ID con el
    // permiso Mail.Send), sin SMTP. Se usa sola cuando están CorreoGraph:TenantId,
    // CorreoGraph:ClientId y CorreoGraph:ClientSecret (el secreto en user-secrets o en la variable
    // de entorno CorreoGraph__ClientSecret, nunca en el repositorio). El remitente sigue siendo
    // Smtp:Sender. Smtp:Modo = "Smtp" obliga a usar SMTP, "Graph" obliga a usar Graph y "Demo"
    // guarda .eml. CorreoGraph:LoginUrl y CorreoGraph:GraphUrl solo se cambian en pruebas.
    // =====================================================================================
    public class EmailService
    {
        private readonly IConfiguration _configuration;
        private readonly ILogger<EmailService> _logger;
        private readonly IHttpClientFactory _httpFactory;

        public EmailService(IConfiguration configuration, ILogger<EmailService> logger, IHttpClientFactory httpFactory)
        {
            _configuration = configuration;
            _logger = logger;
            _httpFactory = httpFactory;
        }

        // ---------------- Modo de envío ----------------
        private string? Cfg(string clave) { string? v = _configuration[clave]; return string.IsNullOrWhiteSpace(v) ? null : v.Trim(); }
        private bool GraphConfigurado => Cfg("CorreoGraph:TenantId") != null && Cfg("CorreoGraph:ClientId") != null && Cfg("CorreoGraph:ClientSecret") != null;

        /// <summary>"Demo", "Graph" o "Smtp".</summary>
        public string Modo
        {
            get
            {
                string m = Cfg("Smtp:Modo") ?? "";
                if (m.Equals("Demo", StringComparison.OrdinalIgnoreCase)) return "Demo";
                if (m.Equals("Smtp", StringComparison.OrdinalIgnoreCase)) return "Smtp";
                if (m.Equals("Graph", StringComparison.OrdinalIgnoreCase)) return "Graph";
                return GraphConfigurado ? "Graph" : "Smtp";
            }
        }

        /// <summary>
        /// 20-nov: tamaño aproximado máximo de los adjuntos de un correo. Por Graph, Microsoft 365
        /// acepta ~2,9 MB por envío (MIME en base64); por SMTP se deja un margen bajo los 25 MB habituales.
        /// </summary>
        public long LimiteAdjuntosBytes => Modo == "Graph" ? 2_700_000L : 20_000_000L;

        /// <summary>Cómo salen los correos, para mostrarlo en pantalla (sin datos secretos).</summary>
        public string DescripcionServidor => Modo switch
        {
            "Graph" => "Microsoft Graph (OAuth, sin SMTP)",
            "Demo" => "Modo demostración (archivos .eml)",
            _ => $"{_configuration["Smtp:Host"]}:{_configuration["Smtp:Port"]} (SMTP)"
                 + (EnviaPorOtraCuenta ? " · sale por " + UsuarioSmtp(Cfg("Smtp:Sender")) : "")
        };

        // ---- Envío por otra cuenta (17-nov) ----
        // Mientras Microsoft 365 no permita SMTP ni esté configurado Graph, los correos pueden salir
        // por otra cuenta SMTP (por ejemplo Gmail con contraseña de aplicación). Gmail no deja poner
        // otra dirección en «De», así que el correo sale desde esa cuenta con el nombre
        // «Atilson Cargo (bookingexport@atilson.com)» y las respuestas van a Smtp:Sender (Reply-To).
        // Con Gmail es automático; con otro proveedor se activa con Smtp:EnviarComo = "Cuenta".
        // Opcionales: Smtp:SenderName (nombre visible) y Smtp:ReplyTo (dirección de respuesta).
        private static bool EsGmail(string? host) =>
            !string.IsNullOrWhiteSpace(host) && (host.Trim().EndsWith("gmail.com", StringComparison.OrdinalIgnoreCase)
                                                || host.Trim().EndsWith("googlemail.com", StringComparison.OrdinalIgnoreCase));

        private bool EnviaPorOtraCuenta
        {
            get
            {
                if (Modo != "Smtp") return false;
                string remitente = Cfg("Smtp:Sender") ?? "";
                string cuenta = UsuarioSmtp(remitente);
                bool activo = EsGmail(Cfg("Smtp:Host")) || string.Equals(Cfg("Smtp:EnviarComo"), "Cuenta", StringComparison.OrdinalIgnoreCase);
                return activo && cuenta.Contains('@') && MailboxAddress.TryParse(cuenta, out _)
                    && !string.Equals(cuenta, remitente, StringComparison.OrdinalIgnoreCase);
            }
        }

        /// <summary>Lo que ve quien recibe: dirección «De», nombre visible y dirección de respuesta.</summary>
        public (string Desde, string Nombre, string? ResponderA) RemitenteVisible
        {
            get
            {
                string remitente = Cfg("Smtp:Sender") ?? "";
                string? nombre = Cfg("Smtp:SenderName");
                string? responder = Cfg("Smtp:ReplyTo");
                if (EnviaPorOtraCuenta)
                    return (UsuarioSmtp(remitente), nombre ?? (remitente.Length > 0 ? "Atilson Cargo (" + remitente + ")" : "Atilson Cargo"),
                            responder ?? (remitente.Length > 0 ? remitente : null));
                return (remitente, nombre ?? "Atilson Cargo", responder);
            }
        }

        public Task EnviarCorreoAsync(
            string destinatario,
            string asunto,
            string mensajeHtml,
            List<(string NombreArchivo, byte[] Contenido, string TipoMime)>? adjuntos = null)
            => EnviarCorreoInternoAsync(destinatario, asunto, mensajeHtml, null, adjuntos);

        public Task EnviarCorreoAsync(
            string destinatario,
            string asunto,
            string mensajeHtml,
            string? copiaCc,
            List<(string NombreArchivo, byte[] Contenido, string TipoMime)>? adjuntos = null)
            => EnviarCorreoInternoAsync(destinatario, asunto, mensajeHtml, copiaCc, adjuntos);

        // Comprobación previa sin abrir una conexión SMTP ni mostrar contraseñas.
        // La aceptación real solo se verifica enviando un mensaje a un buzón de prueba.
        // Modo demostración (13-nov): Smtp:Modo = "Demo" → los correos no salen a internet; cada uno
        // se guarda como .eml en la carpeta "correos-demo" del proyecto (se abren con Outlook).
        private bool ModoDemo => string.Equals(_configuration["Smtp:Modo"], "Demo", StringComparison.OrdinalIgnoreCase);

        public (bool Valido, string Mensaje) DiagnosticarConfiguracion()
        {
            if (ModoDemo)
                return (true, "Modo demostración: los correos no se envían; se guardan como .eml en la carpeta correos-demo del proyecto.");
            if (Modo == "Graph")
            {
                var rem = Cfg("Smtp:Sender");
                if (rem == null) return (false, "Falta configurar el correo remitente (Smtp:Sender).");
                if (!MailboxAddress.TryParse(rem, out _)) return (false, "La dirección del remitente (Smtp:Sender) no es válida.");
                string? tenant = Cfg("CorreoGraph:TenantId"), clientId = Cfg("CorreoGraph:ClientId");
                if (tenant == null) return (false, "Falta CorreoGraph:TenantId (Id. de directorio de Microsoft 365).");
                if (!Guid.TryParse(tenant, out _) && !tenant.Contains('.'))
                    return (false, "CorreoGraph:TenantId debe ser el «Id. de directorio (inquilino)», un GUID, o el dominio (por ejemplo atilson.com).");
                if (clientId == null) return (false, "Falta CorreoGraph:ClientId (Id. de aplicación de la app en Entra ID).");
                if (!Guid.TryParse(clientId, out _)) return (false, "CorreoGraph:ClientId debe ser el «Id. de aplicación (cliente)», un GUID.");
                if (Cfg("CorreoGraph:ClientSecret") == null) return (false, "Falta CorreoGraph:ClientSecret en un secreto del servidor.");
                return (true, "Configuración de Microsoft Graph presente (OAuth, sin SMTP). Falta comprobar envío y recepción reales.");
            }
            if (string.IsNullOrWhiteSpace(_configuration["Smtp:Host"]))
                return (false, "Falta configurar el servidor SMTP.");
            if (!int.TryParse(_configuration["Smtp:Port"] ?? "587", out var puerto) || puerto < 1 || puerto > 65535)
                return (false, "Configura un puerto SMTP válido (normalmente 587, o 465 con SSL).");
            var remitente = _configuration["Smtp:Sender"];
            if (string.IsNullOrWhiteSpace(remitente))
                return (false, "Falta configurar el correo remitente.");
            if (!MailboxAddress.TryParse(remitente.Trim(), out _))
                return (false, "La dirección del remitente SMTP no es válida.");
            if (string.IsNullOrWhiteSpace(UsuarioSmtp(remitente)))
                return (false, "Falta el usuario SMTP.");
            if (EsGmail(_configuration["Smtp:Host"]) && string.Equals(UsuarioSmtp(remitente), remitente.Trim(), StringComparison.OrdinalIgnoreCase)
                && !remitente.Trim().EndsWith("@gmail.com", StringComparison.OrdinalIgnoreCase) && !remitente.Trim().EndsWith("@googlemail.com", StringComparison.OrdinalIgnoreCase))
                return (false, "Con Gmail, Smtp:Username debe ser la cuenta Gmail que envía (…@gmail.com), no " + remitente.Trim() + ".");
            if (string.IsNullOrWhiteSpace(_configuration["Smtp:Password"]))
                return (false, "Falta la contraseña SMTP en un secreto del servidor.");
            if (EnviaPorOtraCuenta)
            {
                var vis = RemitenteVisible;
                return (true, "Configuración SMTP presente: sale por " + vis.Desde + " como «" + vis.Nombre + "»"
                    + (vis.ResponderA != null ? " y las respuestas llegan a " + vis.ResponderA : "") + ". Falta comprobar envío y recepción reales.");
            }
            return (true, "Configuración SMTP presente. Falta comprobar envío y recepción reales.");
        }

        // Smtp:Username vacío o ausente = se autentica con el remitente.
        private string UsuarioSmtp(string? remitente)
        {
            string? usuario = _configuration["Smtp:Username"];
            return string.IsNullOrWhiteSpace(usuario) ? (remitente ?? "").Trim() : usuario.Trim();
        }

        private static string Respuesta(Exception ex)
        {
            string t = (ex.Message + " " + ex.InnerException?.Message).Trim();
            return " (Respuesta del servidor: " + (t.Length > 300 ? t.Substring(0, 300) + "…" : t) + ")";
        }

        // Traduce los errores SMTP más comunes a un mensaje que Operaciones pueda entender,
        // con la respuesta real del servidor al final para poder diagnosticar.
        private static string MensajeAmigable(Exception ex)
        {
            if (ex is OperationCanceledException)
                return "El servidor de correo no respondió a tiempo (30 s). Intenta nuevamente en unos minutos.";
            if (ex is ParseException || ex is FormatException)
                return "Hay una dirección de correo mal escrita en destinatario o copia.";
            string detalle = (ex.Message + " " + ex.InnerException?.Message).ToLowerInvariant();
            if (ex is AuthenticationException)
            {
                if (detalle.Contains("5.7.139") || detalle.Contains("smtpclientauthentication is disabled"))
                    return "Microsoft 365 tiene desactivado el SMTP autenticado para esta cuenta o para la organización. Solución recomendada: enviar por Microsoft Graph (ver Equipo › Permisos › Correo del sistema)." + Respuesta(ex);
                if (detalle.Contains("gsmtp") || detalle.Contains("5.7.8") || detalle.Contains("5.7.9") || detalle.Contains("application-specific password"))
                    return "Gmail rechazó la cuenta o la contraseña. Smtp:Username debe ser la cuenta Gmail y Smtp:Password su «contraseña de aplicación» de 16 letras (myaccount.google.com/apppasswords, con la verificación en dos pasos activa); no sirve la contraseña normal." + Respuesta(ex);
                return "El servidor de correo rechazó el usuario o la contraseña SMTP. Revisa la contraseña guardada en user-secrets (Smtp:Password)." + Respuesta(ex);
            }
            if (ex is SslHandshakeException)
                return "El certificado de seguridad del servidor de correo no coincide con el nombre configurado en Smtp:Host. Prueba con el nombre del servidor del hosting." + Respuesta(ex);
            if (ex is SmtpCommandException cmd)
            {
                switch (cmd.ErrorCode)
                {
                    case SmtpErrorCode.RecipientNotAccepted:
                        return $"El servidor de correo rechazó el destinatario {cmd.Mailbox?.Address}. Revisa la dirección." + Respuesta(ex);
                    case SmtpErrorCode.SenderNotAccepted:
                        return $"El servidor de correo no acepta enviar como {cmd.Mailbox?.Address}: el remitente (Smtp:Sender) debe ser la misma cuenta del usuario SMTP o tener permiso para enviar como ella." + Respuesta(ex);
                    default:
                        if (detalle.Contains("5.4.5") || detalle.Contains("sending limit") || detalle.Contains("quota"))
                            return "La cuenta de envío alcanzó su límite diario de correos (en Gmail, unos 500 destinatarios al día). Se puede volver a enviar en 24 horas." + Respuesta(ex);
                        return "El servidor de correo rechazó el envío." + Respuesta(ex);
                }
            }
            if (ex is SmtpProtocolException)
                return "Se cortó la comunicación con el servidor de correo. Revisa host y puerto (587 con STARTTLS o 465 con SSL)." + Respuesta(ex);
            if (ex is SocketException || ex is System.IO.IOException)
                return "No se pudo conectar con el servidor de correo. Revisa la conexión a internet y el host/puerto SMTP." + Respuesta(ex);
            if (ex is NotSupportedException && detalle.Contains("auth"))
                return "El servidor de correo no ofrece un método de autenticación compatible en este puerto." + Respuesta(ex);
            return ex.Message;
        }

        private static void AgregarDirecciones(InternetAddressList lista, string? direcciones)
        {
            if (string.IsNullOrWhiteSpace(direcciones)) return;
            foreach (string raw in direcciones.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string correo = raw.Trim();
                if (correo.Length == 0) continue;
                var addr = MailboxAddress.Parse(correo);
                if (!lista.Mailboxes.Any(x => x.Address.Equals(addr.Address, StringComparison.OrdinalIgnoreCase)))
                    lista.Add(addr);
            }
        }

        private async Task EnviarCorreoInternoAsync(
            string destinatario,
            string asunto,
            string mensajeHtml,
            string? copiaCc,
            List<(string NombreArchivo, byte[] Contenido, string TipoMime)>? adjuntos)
        {
            bool porGraph = Modo == "Graph";
            string smtpHost = "";
            int smtpPort = 587;
            if (!porGraph)
            {
                string? smtpHostConfig = _configuration["Smtp:Host"];
                if (string.IsNullOrWhiteSpace(smtpHostConfig))
                    throw new InvalidOperationException("Falta configurar Smtp:Host en el servidor.");
                smtpHost = smtpHostConfig.Trim();
                smtpPort = int.TryParse(_configuration["Smtp:Port"], out var puertoConfigurado) ? puertoConfigurado : 587;
                if (smtpPort is < 1 or > 65535)
                    throw new InvalidOperationException("El puerto SMTP configurado es inválido.");
            }
            string? correoRemitenteConfig = _configuration["Smtp:Sender"];
            if (string.IsNullOrWhiteSpace(correoRemitenteConfig))
                throw new InvalidOperationException("Falta configurar Smtp:Sender en el servidor.");
            string correoRemitente = correoRemitenteConfig.Trim();
            string? password = _configuration["Smtp:Password"];
            if (!porGraph && string.IsNullOrWhiteSpace(password) && !ModoDemo)
                throw new InvalidOperationException("Falta configurar Smtp:Password en un secreto o variable de entorno.");
            string usuarioSmtp = UsuarioSmtp(correoRemitente);
            if (!porGraph && string.IsNullOrWhiteSpace(usuarioSmtp) && !ModoDemo)
                throw new InvalidOperationException("Falta Smtp:Username o Smtp:Sender.");

            var mensaje = new MimeMessage();
            // 17-nov: con envío por otra cuenta (Gmail) «De» es esa cuenta, con el nombre
            // «Atilson Cargo (bookingexport@…)», y las respuestas van al remitente oficial.
            var visible = RemitenteVisible;
            mensaje.From.Add(new MailboxAddress(visible.Nombre, porGraph || string.IsNullOrWhiteSpace(visible.Desde) ? correoRemitente : visible.Desde));
            if (!string.IsNullOrWhiteSpace(visible.ResponderA) && MailboxAddress.TryParse(visible.ResponderA, out var responderA))
                mensaje.ReplyTo.Add(responderA);
            mensaje.Subject = asunto;
            try
            {
                AgregarDirecciones(mensaje.To, destinatario);
                AgregarDirecciones(mensaje.Cc, copiaCc);
            }
            catch (Exception ex) when (ex is ParseException || ex is FormatException)
            {
                throw new InvalidOperationException(MensajeAmigable(ex), ex);
            }
            if (mensaje.To.Count == 0)
                throw new InvalidOperationException("El correo no tiene destinatarios válidos.");

            var cuerpo = new BodyBuilder { HtmlBody = mensajeHtml };
            if (adjuntos != null)
                foreach (var adj in adjuntos)
                    cuerpo.Attachments.Add(adj.NombreArchivo, adj.Contenido, ContentType.Parse(string.IsNullOrWhiteSpace(adj.TipoMime) ? "application/octet-stream" : adj.TipoMime));
            mensaje.Body = cuerpo.ToMessageBody();

            if (ModoDemo)
            {
                string carpeta = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "correos-demo");
                System.IO.Directory.CreateDirectory(carpeta);
                string nombre = $"{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N").Substring(0, 6)}.eml";
                await mensaje.WriteToAsync(System.IO.Path.Combine(carpeta, nombre));
                _logger.LogInformation("Modo demostración: correo a {Destinatario} '{Asunto}' guardado en correos-demo/{Archivo}", destinatario, asunto, nombre);
                return;
            }

            if (porGraph)
            {
                using var limiteGraph = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                try
                {
                    await EnviarPorGraphAsync(mensaje, correoRemitente, limiteGraph.Token);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error enviando correo por Microsoft Graph a {Destinatario} con asunto '{Asunto}'", destinatario, asunto);
                    throw new InvalidOperationException(MensajeAmigableGraph(ex), ex);
                }
                return;
            }

            // 465 = SSL desde el inicio; cualquier otro puerto (587, 25) exige STARTTLS.
            var seguridad = smtpPort == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
            // Sin consulta de revocación del certificado: muchos servidores (y redes) no exponen
            // CRL/OCSP y el envío fallaba por eso; el certificado igual se valida (nombre y cadena).
            using var cliente = new SmtpClient { Timeout = 30000, CheckCertificateRevocation = false };
            password ??= "";
            // Gmail muestra la contraseña de aplicación como «abcd efgh ijkl mnop»: se usa sin espacios.
            if (EsGmail(smtpHost)) password = password.Replace(" ", "");
            // Evitar que una conexión SMTP caída bloquee la solicitud indefinidamente.
            using var limite = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            try
            {
                await cliente.ConnectAsync(smtpHost, smtpPort, seguridad, limite.Token);
                await cliente.AuthenticateAsync(usuarioSmtp, password, limite.Token);
                await cliente.SendAsync(mensaje, limite.Token);
                await cliente.DisconnectAsync(true, limite.Token);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error enviando correo a {Destinatario} con asunto '{Asunto}'", destinatario, asunto);
                // Mismo tipo de error para todos los llamadores, con mensaje entendible.
                throw new InvalidOperationException(MensajeAmigable(ex), ex);
            }
        }
            // ======================= Microsoft Graph (17-nov-2026) =======================
        private const string GraphScope = "https://graph.microsoft.com/.default";
        // Límite de Graph para un envío en una sola llamada (4 MB por solicitud, con el MIME en base64).
        private const int GraphMaxBase64 = 3_900_000;
        private static readonly ConcurrentDictionary<string, (string Token, DateTime VenceUtc)> TokensGraph = new();

        /// <summary>Error de Microsoft 365 ya traducido a un mensaje para el usuario.</summary>
        private sealed class CorreoGraphException : Exception
        {
            public CorreoGraphException(string mensaje) : base(mensaje) { }
        }

        private string ClaveToken => (Cfg("CorreoGraph:TenantId") ?? "") + "|" + (Cfg("CorreoGraph:ClientId") ?? "");

        private async Task<string> TokenGraphAsync(HttpClient http, CancellationToken ct)
        {
            string tenant = Cfg("CorreoGraph:TenantId") ?? throw new CorreoGraphException("Falta CorreoGraph:TenantId.");
            string clientId = Cfg("CorreoGraph:ClientId") ?? throw new CorreoGraphException("Falta CorreoGraph:ClientId.");
            string secreto = Cfg("CorreoGraph:ClientSecret") ?? throw new CorreoGraphException("Falta CorreoGraph:ClientSecret en un secreto del servidor.");
            if (TokensGraph.TryGetValue(ClaveToken, out var t) && t.VenceUtc > DateTime.UtcNow.AddMinutes(5)) return t.Token;

            string login = (Cfg("CorreoGraph:LoginUrl") ?? "https://login.microsoftonline.com").TrimEnd('/');
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{login}/{Uri.EscapeDataString(tenant)}/oauth2/v2.0/token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["client_id"] = clientId,
                    ["client_secret"] = secreto,
                    ["scope"] = GraphScope,
                    ["grant_type"] = "client_credentials"
                })
            };
            using var resp = await http.SendAsync(req, ct);
            string cuerpo = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode) throw new CorreoGraphException(MensajeToken(cuerpo));
            using var doc = JsonDocument.Parse(cuerpo);
            string token = doc.RootElement.GetProperty("access_token").GetString() ?? "";
            int segundos = doc.RootElement.TryGetProperty("expires_in", out var e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var n) ? n : 3599;
            TokensGraph[ClaveToken] = (token, DateTime.UtcNow.AddSeconds(segundos));
            return token;
        }

        // El mensaje (MimeKit, con adjuntos) se manda tal cual en formato MIME: POST /users/{remitente}/sendMail.
        private async Task EnviarPorGraphAsync(MimeMessage mensaje, string remitente, CancellationToken ct)
        {
            using var ms = new System.IO.MemoryStream();
            await mensaje.WriteToAsync(ms, ct);
            string base64 = Convert.ToBase64String(ms.ToArray());
            if (base64.Length > GraphMaxBase64)
                throw new CorreoGraphException("El correo con sus adjuntos pesa más de 2,9 MB, el máximo que Microsoft 365 acepta en un envío por Graph. Reduce o comprime el adjunto.");

            var http = _httpFactory.CreateClient();
            http.Timeout = TimeSpan.FromSeconds(45);
            string graph = (Cfg("CorreoGraph:GraphUrl") ?? "https://graph.microsoft.com").TrimEnd('/');
            string url = $"{graph}/v1.0/users/{Uri.EscapeDataString(remitente)}/sendMail";
            for (int intento = 1; ; intento++)
            {
                string token = await TokenGraphAsync(http, ct);
                using var req = new HttpRequestMessage(HttpMethod.Post, url);
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                var contenido = new StringContent(base64, System.Text.Encoding.ASCII);
                contenido.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
                req.Content = contenido;
                using var resp = await http.SendAsync(req, ct);
                if (resp.IsSuccessStatusCode) return; // 202 Accepted
                int estado = (int)resp.StatusCode;
                string cuerpo = await resp.Content.ReadAsStringAsync(ct);
                if (estado == 401 && intento == 1) { TokensGraph.TryRemove(ClaveToken, out _); continue; }
                if ((estado == 429 || estado == 503 || estado == 504) && intento < 3)
                {
                    var espera = resp.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(3 * intento);
                    await Task.Delay(espera > TimeSpan.FromSeconds(10) ? TimeSpan.FromSeconds(10) : espera, ct);
                    continue;
                }
                throw new CorreoGraphException(MensajeGraph(estado, cuerpo, remitente));
            }
        }

        private static string Recortar(string? t) { t = (t ?? "").Trim(); return t.Length > 220 ? t.Substring(0, 220) + "…" : t; }

        private static string MensajeToken(string cuerpo)
        {
            string desc = "";
            try { using var d = JsonDocument.Parse(cuerpo); desc = d.RootElement.TryGetProperty("error_description", out var x) ? x.GetString() ?? "" : ""; } catch { desc = cuerpo; }
            string r = " (Respuesta de Microsoft: " + Recortar(desc.Split('\n')[0]) + ")";
            if (desc.Contains("AADSTS7000222")) return "El secreto de la app venció. Crea uno nuevo en Entra ID › Registros de aplicaciones › la app › Certificados y secretos, y actualiza CorreoGraph:ClientSecret." + r;
            if (desc.Contains("AADSTS7000215")) return "El secreto de la app (CorreoGraph:ClientSecret) no es válido. Copia el «Valor» del secreto, no el «Id. del secreto»." + r;
            if (desc.Contains("AADSTS700016")) return "No existe una app con ese CorreoGraph:ClientId en el inquilino indicado en CorreoGraph:TenantId." + r;
            if (desc.Contains("AADSTS90002") || desc.Contains("AADSTS900023") || desc.Contains("AADSTS90013"))
                return "CorreoGraph:TenantId no corresponde a un inquilino de Microsoft 365. Usa el «Id. de directorio (inquilino)» de la app." + r;
            return "Microsoft 365 no autenticó la app de correo." + r;
        }

        private static string MensajeGraph(int estado, string cuerpo, string remitente)
        {
            string code = "", msg = "";
            try
            {
                using var d = JsonDocument.Parse(cuerpo);
                if (d.RootElement.TryGetProperty("error", out var e))
                {
                    code = e.TryGetProperty("code", out var c) ? c.GetString() ?? "" : "";
                    msg = e.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
                }
            }
            catch { msg = cuerpo; }
            string r = " (Respuesta de Microsoft: " + Recortar((code + " " + msg).Trim()) + ")";
            if (estado == 403 || code == "ErrorAccessDenied" || code == "Authorization_RequestDenied")
                return $"Microsoft 365 no deja a la app enviar como {remitente}. Revisa que la app tenga el permiso Mail.Send de tipo «Aplicación» con «Conceder consentimiento de administrador», y que la restricción de buzones (si se configuró) incluya {remitente}." + r;
            if (estado == 404 || code == "ErrorInvalidUser" || code == "ResourceNotFound" || code == "MailboxNotEnabledForRESTAPI" || code == "MailboxNotFound")
                return $"El remitente {remitente} no existe en Microsoft 365 o no tiene buzón de Exchange Online (licencia con correo)." + r;
            if (code == "ErrorInvalidRecipients" || msg.Contains("recipient", StringComparison.OrdinalIgnoreCase))
                return "Microsoft 365 rechazó un destinatario. Revisa las direcciones de correo." + r;
            if (estado == 413 || code == "ErrorMessageSizeExceeded")
                return "El correo con sus adjuntos supera el tamaño que acepta Microsoft 365." + r;
            if (estado == 429)
                return "Microsoft 365 limitó temporalmente los envíos de esta cuenta. Intenta de nuevo en unos minutos." + r;
            if (estado == 401)
                return "Microsoft 365 no aceptó el permiso de la app. Revisa el permiso Mail.Send (Aplicación) y el consentimiento de administrador." + r;
            return $"Microsoft 365 rechazó el envío (HTTP {estado})." + r;
        }

        private static string MensajeAmigableGraph(Exception ex)
        {
            if (ex is CorreoGraphException) return ex.Message;
            if (ex is OperationCanceledException || ex is TaskCanceledException)
                return "Microsoft 365 no respondió a tiempo. Intenta nuevamente en unos minutos.";
            if (ex is HttpRequestException)
                return "No se pudo conectar con Microsoft 365 (login.microsoftonline.com / graph.microsoft.com). Revisa la conexión a internet o el firewall del servidor." + Respuesta(ex);
            if (ex is JsonException)
                return "Microsoft 365 devolvió una respuesta inesperada al autenticar la app." + Respuesta(ex);
            return ex.Message;
        }
    }
}
