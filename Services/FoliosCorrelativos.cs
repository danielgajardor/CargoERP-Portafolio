using System.Collections.Generic;
using System.Threading.Tasks;
using AtilsonCargoSpa.Models;
using Microsoft.EntityFrameworkCore;

namespace AtilsonCargoSpa.Services
{
    // =====================================================================================
    // Correlativos automáticos (16-nov-2026): N° de Orden de Compra (OC-xxxx) y N° de Nota de
    // Cobro (NC-xxxx). Antes dos personas que emitían al mismo tiempo podían recibir el mismo
    // número (ambas leían el mismo máximo). Ahora el número se calcula con un candado de SQL
    // Server (sp_getapplock) que dura lo que dura la transacción: la segunda persona espera a
    // que la primera guarde y recibe el número siguiente.
    // =====================================================================================
    public static class FoliosCorrelativos
    {
        public const string RecursoOc = "AtilsonCargo.Folio.OC";
        public const string RecursoNc = "AtilsonCargo.Folio.NC";

        /// <summary>Toma el candado del correlativo. Llamar dentro de una transacción abierta.</summary>
        public static Task BloquearAsync(AtilsonContext db, string recurso) =>
            db.Database.ExecuteSqlRawAsync(
                "DECLARE @r int; " +
                "EXEC @r = sp_getapplock @Resource = {0}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000; " +
                "IF @r < 0 RAISERROR(N'El correlativo está ocupado por otra emisión. Intenta de nuevo.', 16, 1);",
                recurso);

        /// <summary>Mayor número usado con ese prefijo ("OC-", "NC-"), o el piso si no hay ninguno mayor.</summary>
        public static int Maximo(IEnumerable<string?> numeros, string prefijo, int piso)
        {
            int max = piso;
            foreach (var n in numeros)
            {
                if (string.IsNullOrWhiteSpace(n)) continue;
                string t = n.Trim();
                if (!t.StartsWith(prefijo, System.StringComparison.OrdinalIgnoreCase)) continue;
                if (int.TryParse(t.Substring(prefijo.Length), out int v) && v > max) max = v;
            }
            return max;
        }
    }
}
