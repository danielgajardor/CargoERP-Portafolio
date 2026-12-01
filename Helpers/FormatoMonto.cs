using System;
using System.Globalization;

// Espacio de nombres raíz a propósito: así la extensión se ve en todas las vistas (_ViewImports
// ya trae @using AtilsonCargoSpa) y en todo el código sin agregar usings.
namespace AtilsonCargoSpa
{
    /// <summary>
    /// 18-nov-2026: montos sin ",00" cuando son enteros (USD 50 en vez de USD 50,00), en todo el
    /// sistema. Con decimales reales se siguen mostrando los dos (USD 50,25).
    /// <para><c>valor.MontoFmt("N2")</c> reemplaza a <c>valor.ToString("N2")</c> y acepta el
    /// mismo formato y cultura; cualquier otro formato ("N0", "F2"...) queda igual.</para>
    /// </summary>
    public static class FormatoMonto
    {
        static string Ajustar(bool entero, string? formato) =>
            entero && string.Equals(formato, "N2", StringComparison.Ordinal) ? "N0" : (formato ?? "");

        public static string MontoFmt(this decimal v, string? formato) => v.ToString(Ajustar(v == decimal.Truncate(v), formato));
        public static string MontoFmt(this decimal v, string? formato, IFormatProvider? cultura) => v.ToString(Ajustar(v == decimal.Truncate(v), formato), cultura);
        public static string MontoFmt(this double v, string? formato) => v.ToString(Ajustar(Math.Abs(v - Math.Truncate(v)) < 0.0000001, formato));
        public static string MontoFmt(this double v, string? formato, IFormatProvider? cultura) => v.ToString(Ajustar(Math.Abs(v - Math.Truncate(v)) < 0.0000001, formato), cultura);
        public static string MontoFmt(this float v, string? formato) => ((double)v).MontoFmt(formato);
        public static string MontoFmt(this float v, string? formato, IFormatProvider? cultura) => ((double)v).MontoFmt(formato, cultura);
        public static string MontoFmt(this int v, string? formato) => v.ToString(Ajustar(true, formato));
        public static string MontoFmt(this int v, string? formato, IFormatProvider? cultura) => v.ToString(Ajustar(true, formato), cultura);
        public static string MontoFmt(this long v, string? formato) => v.ToString(Ajustar(true, formato));
        public static string MontoFmt(this long v, string? formato, IFormatProvider? cultura) => v.ToString(Ajustar(true, formato), cultura);

        /// <summary>Equivale a <c>{valor:N2}</c> dentro de un texto interpolado, sin ",00" en enteros.</summary>
        public static string N2(decimal v) => v.MontoFmt("N2", CultureInfo.CurrentCulture);
        public static string N2(decimal? v) => v.HasValue ? N2(v.Value) : "";
        public static string N2(double v) => v.MontoFmt("N2", CultureInfo.CurrentCulture);
        public static string N2(double? v) => v.HasValue ? N2(v.Value) : "";
    }
}
