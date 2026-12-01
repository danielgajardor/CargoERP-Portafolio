using System.Globalization;
using System.Text.RegularExpressions;

namespace AtilsonCargoSpa.Helpers
{
    /// <summary>
    /// 18-nov-2026: tara del contenedor (kg) escrita en Transporte › Asig. Final.
    /// «3.750», «3750», «3.750 kg» → 3750; «3750,5» → 3750.5. Vacío o inválido → null.
    /// La usan los dos guardados del panel de transporte (Detalle e Index).
    /// </summary>
    public static class TaraHelper
    {
        /// <summary>true si el texto está vacío o es una tara válida; false si se escribió algo que no se entiende.</summary>
        public static bool Valida(string? texto) => string.IsNullOrWhiteSpace(texto) || Leer(texto).HasValue;

        public static decimal? Leer(string? texto)
        {
            // Toma el número aunque venga con texto («2.200 KGS», «Tara: 2200»). Siempre en kilos.
            var m = Regex.Match((texto ?? "").Replace(" ", ""), @"\d[\d.,]*");
            string t = m.Success ? m.Value.TrimEnd('.', ',') : "";
            if (t == "") return null;
            if (t.Contains(',')) t = t.Replace(".", "").Replace(',', '.');
            else if (Regex.IsMatch(t, @"^\d{1,3}(\.\d{3})+$")) t = t.Replace(".", "");
            return decimal.TryParse(t, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) && v >= 0 && v < 100000m ? v : null;
        }
    }
}
