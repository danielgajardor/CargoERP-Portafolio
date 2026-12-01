using System.Text.RegularExpressions;
using System.Threading.Tasks;
using AtilsonCargoSpa.Models;
using Microsoft.EntityFrameworkCore;

namespace AtilsonCargoSpa.Helpers
{
    // =====================================================================================
    // «Pagado por» y «Responsable» de los extracostos (16-nov-2026).
    // Se eligen en Operaciones y solo indican quién paga y quién responde: se ven en las columnas
    // de Control Financiero y, con Atilson, la fila sale en rojo «ASUME ATILSON (T/A)». El cobro
    // al cliente es igual al costo y Finanzas lo puede cambiar en Ingresos.
    // El extracosto guarda la elección (ResponsableGestion = Pagado por, Responsable) y la
    // sincronización la copia a sus líneas de ingreso y egreso.
    // =====================================================================================
    public static class ExtracostosResponsabilidad
    {
        public static readonly string[] Valores = { "Cliente", "Atilson", "Proveedor", "Agencia" };

        /// <summary>Marca del cobro cambiado por Finanzas en Ingresos (JustificacionManual, con TarifaManual = true).</summary>
        public const string PrefijoAjusteCobro = "AJUSTE FINANZAS";

        /// <summary>Recargo o extracosto de Operaciones: el concepto termina en "(EXT-n)".</summary>
        public static bool EsRecargoExtracosto(TransaccionesFinanciera t) =>
            Regex.IsMatch(t.Concepto ?? "", @"\(EXT-\d+\)");

        /// <summary>Cobro al cliente cambiado a mano en Ingresos (la sincronización lo respeta).</summary>
        public static bool EsAjusteCobro(TransaccionesFinanciera t) =>
            t.TarifaManual && (t.JustificacionManual ?? "").StartsWith(PrefijoAjusteCobro, System.StringComparison.Ordinal);

        /// <summary>"ATILSON", "atilson" → "Atilson". Null si el valor no es uno de los permitidos.</summary>
        public static string? Normalizar(string? valor)
        {
            string v = (valor ?? "").Trim();
            foreach (var p in Valores)
                if (string.Equals(p, v, System.StringComparison.OrdinalIgnoreCase)) return p;
            return null;
        }

        /// <summary>Si el concepto es de un extracosto ("… (EXT-12)"), guarda la elección en el extracosto.</summary>
        public static async Task CopiarAlExtracostoAsync(AtilsonContext db, int idOperacion, string? concepto, string? pagadoPor, string? responsable)
        {
            var m = Regex.Match(concepto ?? "", @"\(EXT-(\d+)\)");
            if (!m.Success || !int.TryParse(m.Groups[1].Value, out int idExt)) return;
            var ext = await db.ExtracostosOperacions.FirstOrDefaultAsync(e => e.Id == idExt && e.IdOperacion == idOperacion);
            if (ext == null) return;
            string? pagado = Normalizar(pagadoPor);
            string? resp = Normalizar(responsable);
            if (pagado != null) ext.ResponsableGestion = pagado;
            if (resp != null) ext.Responsable = resp;
        }
    }
}
