using System;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace AtilsonCargoSpa.Helpers
{
    /// <summary>
    /// 30-nov: trazabilidad del certificado de origen (envío al cliente → su respuesta → envío a la
    /// entidad certificadora → certificado final). Igual que el Sanitario, se lee del historial
    /// (LogOrigen: lo más reciente arriba), sin columnas nuevas en la base de datos.
    /// </summary>
    public static class OrigenTrazabilidad
    {
        public const string MarcaEnvioCliente = "ENVÍO A CLIENTE";
        public const string MarcaRespuesta = "RESPUESTA CLIENTE";
        public const string MarcaRechazo = "RESPUESTA CLIENTE (RECHAZO)";
        public const string MarcaEntidad = "ENVIADO A ENTIDAD";
        public const string MarcaNuevaVersion = "NUEVA VERSIÓN CARGADA";
        public const string MarcaFinal = "CERTIFICADO FINAL ADJUNTO";

        public sealed record Estado(bool EnviadoCliente, bool Respondio, bool Rechazado, bool EnviadoEntidad,
            bool Final, string? FechaEnvio, string? FechaRespuesta, string? FechaEntidad, string Comentario)
        {
            public bool Aprobado => Respondio && !Rechazado;
            public bool SinActividad => !EnviadoCliente && !Respondio && !EnviadoEntidad;
        }

        /// <summary>Parte del historial posterior a la última versión nueva (la revisión vigente).</summary>
        public static string CicloVigente(string? log)
        {
            var texto = log ?? "";
            int i = texto.IndexOf(MarcaNuevaVersion, StringComparison.OrdinalIgnoreCase);
            return i < 0 ? texto : texto.Substring(0, i);
        }

        public static Estado Leer(string? log, bool bloqueadoFinanzas = false)
        {
            string ciclo = CicloVigente(log);
            bool Tiene(string marca) => ciclo.IndexOf(marca, StringComparison.OrdinalIgnoreCase) >= 0;
            string? Fecha(string marca)
            {
                int i = ciclo.IndexOf(marca, StringComparison.OrdinalIgnoreCase);
                if (i < 0) return null;
                var m = Regex.Match(ciclo.Substring(i, Math.Min(90, ciclo.Length - i)), @"\d{2}-\d{2}-\d{4} \d{2}:\d{2}");
                return m.Success ? m.Value : null;
            }

            // La respuesta solo cuenta si es posterior (está más arriba) al último envío.
            int envio = ciclo.IndexOf(MarcaEnvioCliente, StringComparison.OrdinalIgnoreCase);
            int respuesta = ciclo.IndexOf(MarcaRespuesta, StringComparison.OrdinalIgnoreCase);
            bool respondio = respuesta >= 0 && (envio < 0 || respuesta < envio);
            bool rechazado = respondio && ciclo.IndexOf(MarcaRechazo, StringComparison.OrdinalIgnoreCase) == respuesta;

            string comentario = "";
            if (rechazado)
            {
                int br = ciclo.IndexOf("<br", respuesta, StringComparison.OrdinalIgnoreCase);
                int fin = ciclo.IndexOf("</div>", respuesta, StringComparison.OrdinalIgnoreCase);
                if (br >= 0 && fin > br)
                {
                    string trozo = Regex.Replace(ciclo.Substring(br, fin - br), "<[^>]+>", " ");
                    comentario = WebUtility.HtmlDecode(trozo).Trim();
                }
            }

            return new Estado(Tiene(MarcaEnvioCliente), respondio, rechazado, Tiene(MarcaEntidad),
                bloqueadoFinanzas || Tiene(MarcaFinal),
                Fecha(MarcaEnvioCliente), respondio ? Fecha(MarcaRespuesta) : null, Fecha(MarcaEntidad), comentario);
        }

        /// <summary>Entrada de historial con el mismo formato que usan Sanitario y Captura.</summary>
        public static string Entrada(string titulo, string detalle, string color, string fondo) =>
            $"<div style='border-left:3px solid {color};padding:8px;margin:6px 0;background:{fondo}'>{titulo} · {DateTime.Now:dd-MM-yyyy HH:mm}<br>{WebUtility.HtmlEncode(detalle)}</div>";

        /// <summary>
        /// Al guardar el historial desde la pantalla no se pierden las respuestas o envíos que el
        /// servidor registró después de abrirla (por ejemplo, el cliente aprobando desde su correo).
        /// </summary>
        public static string? ConservarRevisiones(string? guardado, string? entrante)
        {
            if (string.IsNullOrWhiteSpace(guardado)) return entrante;
            static string Plano(string? html) => Regex.Replace(
                WebUtility.HtmlDecode(Regex.Replace(html ?? "", "<[^>]+>", " ")), @"\s+", "");
            string yaEnviado = Plano(entrante);
            var marcas = new[] { MarcaEnvioCliente, MarcaRespuesta, MarcaEntidad, MarcaNuevaVersion, MarcaFinal };
            var faltan = Regex.Matches(guardado, @"<div style=['""]border-left:\s*3px solid[^>]*>(?:(?!</?div).)*</div>",
                    RegexOptions.Singleline | RegexOptions.IgnoreCase)
                .Select(m => m.Value)
                .Where(v => marcas.Any(x => v.Contains(x, StringComparison.OrdinalIgnoreCase))
                            && !yaEnviado.Contains(Plano(v), StringComparison.Ordinal))
                .ToList();
            return faltan.Count == 0 ? entrante : string.Concat(faltan) + (entrante ?? "");
        }
    }
}
