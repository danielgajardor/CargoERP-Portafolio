using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AtilsonCargoSpa.Models;

namespace AtilsonCargoSpa.Helpers
{
    /// <summary>
    /// Trazabilidad de Matriz / B/L (1-dic-2026): une los registros nuevos (fecha, hora y usuario)
    /// con lo que ya estaba anotado en el historial de la operación antes de este cambio.
    /// </summary>
    public static class TrazaMatriz
    {
        public sealed record Registro(DateTime Fecha, string Usuario, string Clave, string Detalle, string? Ruta);

        /// <summary>Del más reciente al más antiguo.</summary>
        public static List<Registro> Construir(Operacione op, IEnumerable<DocumentoAdicionalOperacion>? eventos)
        {
            var nuevos = EventosDocumentales.De(eventos, "mbl-")
                .Select(e => new Registro(e.FechaRegistro, e.UsuarioRegistro, e.ClaveDocumento.ToLowerInvariant(), e.NombreOriginal,
                    string.IsNullOrWhiteSpace(e.RutaArchivo) ? null : e.RutaArchivo))
                .ToList();
            // Lo anterior al primer registro nuevo sale del historial: así no se repite nada.
            DateTime corte = nuevos.Count == 0 ? DateTime.MaxValue : nuevos.Min(x => x.Fecha);
            corte = corte == DateTime.MaxValue ? corte : corte.Date.AddHours(corte.Hour).AddMinutes(corte.Minute);
            foreach (var linea in (op.HistorialCorreos ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var partes = linea.Split('|');
                if (partes.Length < 4) continue;
                if (!DateTime.TryParseExact(partes[0].Trim(), new[] { "dd/MM/yyyy HH:mm", "dd-MM-yyyy HH:mm" },
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out var fecha) || fecha >= corte) continue;
                string texto = string.Join("|", partes.Skip(3)).Trim();
                string? clave = Clasificar(texto);
                if (clave != null) nuevos.Add(new Registro(fecha, partes[1].Trim(), clave, texto, null));
            }
            return nuevos.OrderByDescending(x => x.Fecha).ToList();
        }

        private static string? Clasificar(string t)
        {
            bool Tiene(string s) => t.Contains(s, StringComparison.OrdinalIgnoreCase);
            if (Tiene("RECHAZADO el Borrador") || Tiene("corrección de BL") || Tiene("corrección BL")) return EventosDocumentales.MatrizCambios;
            if (Tiene("aprobó el Borrador")) return EventosDocumentales.MatrizOk;
            if (Tiene("Borrador de BL enviado") || Tiene("Borrador de B/L enviado")) return EventosDocumentales.MatrizEnvioCliente;
            if (Tiene("(evidenciaNaviera)")) return EventosDocumentales.MatrizSolicitud;
            if (Tiene("Matriz actualizada")) return Tiene("✓ Confirmada") ? EventosDocumentales.MatrizSolicitud : EventosDocumentales.MatrizBl;
            if (Regex.IsMatch(t, @"\b(Matriz|B/L|BL)\b", RegexOptions.IgnoreCase)) return EventosDocumentales.MatrizBl;
            return null;
        }

        public static string Etiqueta(string clave) => clave switch
        {
            EventosDocumentales.MatrizSolicitud => "Solicitud a naviera",
            EventosDocumentales.MatrizEnvioCliente => "Envío al cliente",
            EventosDocumentales.MatrizCambios => "Cambios",
            EventosDocumentales.MatrizOk => "OK final",
            EventosDocumentales.MatrizEvidencia => "Evidencia a naviera",
            EventosDocumentales.MatrizRespaldo => "Respaldo matriz",
            _ => "Matriz / B/L"
        };
    }
}
