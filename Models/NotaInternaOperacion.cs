using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AtilsonCargoSpa.Models;

/// <summary>Apunte interno de Operaciones: independiente de bitácoras, certificados y Finanzas.</summary>
[Table("NotasInternasOperacion")]
public sealed class NotaInternaOperacion
{
    [Key] public int Id { get; set; }
    public int IdOperacion { get; set; }
    public int? IdUnidadTecnica { get; set; }
    [MaxLength(25)] public string Categoria { get; set; } = "general";
    [MaxLength(90)] public string Titulo { get; set; } = "";
    [MaxLength(1500)] public string Texto { get; set; } = "";
    [MaxLength(20)] public string Color { get; set; } = "amarillo";
    [MaxLength(150)] public string Autor { get; set; } = "";
    [MaxLength(150)] public string? Editor { get; set; }
    public bool Fijada { get; set; }
    public bool Archivada { get; set; }
    public DateTime CreadaUtc { get; set; } = DateTime.UtcNow;
    public DateTime? EditadaUtc { get; set; }
}


/// <summary>Notas anteriores guardadas en HTML por la versión inicial de Documental.</summary>
public sealed class NotaInternaLegada
{
    public string Categoria { get; set; } = "";
    public string Autor { get; set; } = "";
    public string Fecha { get; set; } = "";
    public string Texto { get; set; } = "";
}

/// <summary>
/// Compatibilidad de lectura: extrae exclusivamente apuntes antiguos, nunca
/// estados, envíos ni otros eventos que continúan en las bitácoras.
/// </summary>
public static class NotasInternasLegadas
{
    private static readonly System.Text.RegularExpressions.Regex Patron =
        new(@"<div\s+class=""doc-note-entry"">\s*<div\s+class=""doc-note-entry__meta"">\s*<strong>(?<autor>.*?)</strong>\s*<time>(?<fecha>.*?)</time>\s*</div>\s*<div\s+class=""doc-note-entry__body"">(?<texto>.*?)</div>\s*</div>",
            System.Text.RegularExpressions.RegexOptions.Compiled |
            System.Text.RegularExpressions.RegexOptions.Singleline |
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public static List<NotaInternaLegada> Extraer(OperacionesDocumentale? doc)
    {
        if (doc == null) return new List<NotaInternaLegada>();
        var fuentes = new (string Clave, string? Log)[]
        {
            ("ori", doc.LogOrigen), ("fit", doc.LogFitosanitario),
            ("san", doc.LogSanitario), ("cap", doc.LogCaptura),
            ("coa", doc.LogCoa), ("dt", doc.LogDt),
            ("cod", doc.LogCodaut), ("cla", doc.LogClave), ("nep", doc.LogNeppex)
        };
        var lista = new List<NotaInternaLegada>();
        foreach (var (clave, log) in fuentes)
        {
            if (string.IsNullOrWhiteSpace(log)) continue;
            foreach (System.Text.RegularExpressions.Match m in Patron.Matches(log))
            {
                string texto = System.Text.RegularExpressions.Regex.Replace(
                    m.Groups["texto"].Value, @"<br\s*/?>", "\n",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                texto = System.Text.RegularExpressions.Regex.Replace(texto, @"<[^>]+>", "");
                lista.Add(new NotaInternaLegada
                {
                    Categoria = clave,
                    Autor = System.Net.WebUtility.HtmlDecode(m.Groups["autor"].Value),
                    Fecha = System.Net.WebUtility.HtmlDecode(m.Groups["fecha"].Value),
                    Texto = System.Net.WebUtility.HtmlDecode(texto).Trim()
                });
            }
        }
        return lista;
    }
}
