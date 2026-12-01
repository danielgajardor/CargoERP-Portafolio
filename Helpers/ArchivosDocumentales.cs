using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace AtilsonCargoSpa.Helpers
{
    /// <summary>
    /// Regla única para los respaldos documentales (1-dic-2026): documentos, imágenes, planillas,
    /// presentaciones, correos y comprimidos. No se aceptan programas ni páginas web, porque los
    /// archivos subidos se abren desde el mismo sistema.
    /// La misma lista está en wwwroot/js/operaciones-common.js (window.AtilsonArchivos).
    /// </summary>
    public static class ArchivosDocumentales
    {
        public static readonly IReadOnlyDictionary<string, string> TiposMime =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [".pdf"] = "application/pdf",
                [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".jfif"] = "image/jpeg",
                [".png"] = "image/png", [".webp"] = "image/webp", [".gif"] = "image/gif",
                [".bmp"] = "image/bmp", [".tif"] = "image/tiff", [".tiff"] = "image/tiff",
                [".heic"] = "image/heic", [".heif"] = "image/heif",
                [".doc"] = "application/msword",
                [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                [".odt"] = "application/vnd.oasis.opendocument.text", [".rtf"] = "application/rtf",
                [".xls"] = "application/vnd.ms-excel",
                [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                [".ods"] = "application/vnd.oasis.opendocument.spreadsheet", [".csv"] = "text/csv",
                [".ppt"] = "application/vnd.ms-powerpoint",
                [".pptx"] = "application/vnd.openxmlformats-officedocument.presentationml.presentation",
                [".odp"] = "application/vnd.oasis.opendocument.presentation",
                [".txt"] = "text/plain",
                [".msg"] = "application/vnd.ms-outlook", [".eml"] = "message/rfc822",
                [".zip"] = "application/zip", [".rar"] = "application/vnd.rar", [".7z"] = "application/x-7z-compressed"
            };

        /// <summary>Valor del atributo accept de los campos de archivo.</summary>
        public static readonly string Accept = string.Join(",", TiposMime.Keys);

        public const string Descripcion = "PDF, imagen, Word, Excel, PowerPoint, correo o comprimido";

        public static string Extension(string? nombre) => Path.GetExtension(nombre ?? "").ToLowerInvariant();

        public static bool Permitido(string? nombre) => TiposMime.ContainsKey(Extension(nombre));

        public static string Mime(string? nombre) =>
            TiposMime.TryGetValue(Extension(nombre), out var mime) ? mime : "application/octet-stream";

        /// <summary>El navegador lo muestra en pantalla; el resto se descarga.</summary>
        public static bool SeMuestraEnNavegador(string? nombre) => Extension(nombre) is
            ".pdf" or ".jpg" or ".jpeg" or ".jfif" or ".png" or ".webp" or ".gif" or ".bmp" or ".txt";

        public static bool EsImagen(string? nombre) => Mime(nombre).StartsWith("image/", StringComparison.Ordinal);

        public static string Icono(string? nombre) => Extension(nombre) switch
        {
            ".pdf" => "bi-file-earmark-pdf",
            ".doc" or ".docx" or ".odt" or ".rtf" => "bi-file-earmark-word",
            ".xls" or ".xlsx" or ".ods" or ".csv" => "bi-file-earmark-excel",
            ".ppt" or ".pptx" or ".odp" => "bi-file-earmark-ppt",
            ".zip" or ".rar" or ".7z" => "bi-file-earmark-zip",
            ".msg" or ".eml" => "bi-envelope-paper",
            ".txt" => "bi-file-earmark-text",
            _ => EsImagen(nombre) ? "bi-file-earmark-image" : "bi-file-earmark"
        };

        /// <summary>Devuelve el motivo de rechazo, o null si el archivo se puede guardar.</summary>
        public static async Task<string?> ValidarAsync(IFormFile? archivo, int maximoMb, string nombre = "El archivo")
        {
            if (archivo == null || archivo.Length <= 0) return $"{nombre} está vacío.";
            if (archivo.Length > maximoMb * 1024L * 1024L) return $"{nombre} supera los {maximoMb} MB.";
            string ext = Extension(archivo.FileName);
            if (!TiposMime.ContainsKey(ext)) return $"{nombre} tiene un formato no admitido. Usa {Descripcion}.";

            var c = new byte[12];
            int n = 0;
            using (var lectura = archivo.OpenReadStream())
            {
                int leidos;
                while (n < c.Length && (leidos = await lectura.ReadAsync(c.AsMemory(n))) > 0) n += leidos;
            }
            // Un programa renombrado no es un respaldo.
            if (n >= 2 && c[0] == 'M' && c[1] == 'Z') return $"{nombre} es un programa, no un documento.";
            // En los formatos más usados el contenido debe corresponder a la extensión.
            bool coincide = ext switch
            {
                ".pdf" => n >= 5 && c[0] == '%' && c[1] == 'P' && c[2] == 'D' && c[3] == 'F' && c[4] == '-',
                ".jpg" or ".jpeg" or ".jfif" => n >= 3 && c[0] == 255 && c[1] == 216 && c[2] == 255,
                ".png" => n >= 8 && c[0] == 0x89 && c[1] == 'P' && c[2] == 'N' && c[3] == 'G',
                ".webp" => n >= 12 && c[0] == 'R' && c[1] == 'I' && c[2] == 'F' && c[3] == 'F' &&
                           c[8] == 'W' && c[9] == 'E' && c[10] == 'B' && c[11] == 'P',
                _ => true
            };
            return coincide ? null : $"El contenido de {nombre.ToLowerInvariant()} no corresponde a su extensión {ext}.";
        }

        /// <summary>Nombre de archivo seguro para guardar en disco, conservando el original legible.</summary>
        public static string NombreSeguro(string? original, int maximo = 80)
        {
            string ext = Extension(original);
            string baseNombre = Path.GetFileNameWithoutExtension((original ?? "").Replace('\\', '/').Split('/').Last());
            baseNombre = new string(baseNombre.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_').ToArray()).Trim('_');
            if (baseNombre.Length > maximo) baseNombre = baseNombre[..maximo];
            return (baseNombre.Length == 0 ? "respaldo" : baseNombre) + ext;
        }
    }
}
