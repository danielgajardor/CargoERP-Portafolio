using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using AtilsonCargoSpa.Models;
using Microsoft.EntityFrameworkCore;

namespace AtilsonCargoSpa.Services
{
    // =====================================================================================
    // Facturas repetidas (16-nov-2026). Se revisa antes de guardar un N° de factura en Control
    // Financiero (fila, fila ×N, factura de varios contenedores), en Finanzas › Editar y en
    // «Agregar concepto».
    //
    // Los números se comparan "limpios": sin espacios, puntos, guiones ni ceros a la izquierda
    // (F-000123 = 123, N° 0012.345 = 12345). Una NC no es lo mismo que una factura con el mismo número.
    //
    // EGRESOS (factura del proveedor):
    //   BLOQUEA  el mismo N° ya está en ese booking, mismo concepto y mismo contenedor (cobro doble).
    //   PREGUNTA el mismo N° ya está en otro booking del mismo proveedor, o de uno sin proveedor
    //            asignado (¿factura que cubre ambos bookings o cobro repetido?).
    //   Una factura que cubre varias líneas del mismo booking (varios contenedores, o honorarios +
    //   DUS de la agencia) es normal: no se avisa. Otro proveedor con el mismo N° no cuenta (cada
    //   proveedor numera sus facturas). Si la línea no tiene proveedor, se usa el que corresponde:
    //   la naviera en el flete marítimo y la agencia de aduanas en lo documental.
    // INGRESOS (factura de Atilson al cliente; el folio es único):
    //   BLOQUEA  el folio ya se usó para otro cliente, o en ese booking, mismo concepto y contenedor.
    //   PREGUNTA el folio ya está en otro booking del mismo cliente (factura consolidada).
    //   En el mismo booking, otros conceptos con el mismo folio son la misma factura: no se avisa.
    // =====================================================================================
    public static class FacturasDuplicadas
    {
        public sealed class Revision
        {
            public List<string> Bloqueos { get; } = new();
            public List<string> Avisos { get; } = new();
            public bool Bloquea => Bloqueos.Count > 0;
            public bool Pregunta => !Bloquea && Avisos.Count > 0;
            public string Mensaje => Bloquea
                ? "Ese N° ya está registrado: " + string.Join(" · ", Bloqueos)
                : string.Join(" · ", Avisos);
        }

        /// <summary>N° comparable: mayúsculas, solo letras y números, sin ceros a la izquierda en la parte numérica.</summary>
        public static string Canon(string? numero)
        {
            var sb = new StringBuilder();
            foreach (char c in (numero ?? "").Trim().ToUpperInvariant())
                if (char.IsLetterOrDigit(c) && c != 'º' && c != 'ª') sb.Append(c);
            string t = sb.ToString();
            // "N°123", "NRO 123", "FACT-123", "F 123" → "123": prefijos que solo dicen "número" o
            // "factura". Los que cambian el tipo de documento (NC, ND) se conservan.
            // Solo si después viene únicamente el número ("FE2E-C1" no se toca).
            t = Regex.Replace(t, @"^(FACTURA|FACT|FAC|FE|FA|F|NRO|NUM|NO|N)(?=\d+$)", "");
            // Ceros a la izquierda de cada bloque numérico: F000123 → F123.
            return Regex.Replace(t, @"\d+", m => m.Value.TrimStart('0') is { Length: > 0 } v ? v : "0");
        }

        private static string NucleoNumerico(string canon)
        {
            var m = Regex.Matches(canon, @"\d+");
            return m.Count == 0 ? canon : m.OrderByDescending(x => x.Length).First().Value;
        }

        // "Flete Terrestre (U12) (VAP → BUIN)" → ("FLETE TERRESTRE", 12): el cobro y su contenedor.
        public static (string Base, int? Unidad) Partes(string? concepto)
        {
            string c = concepto ?? "";
            var m = Regex.Match(c, @"\(U(\d+)\)");
            int? u = m.Success ? int.Parse(m.Groups[1].Value) : null;
            string b = Regex.Replace(c, @"\s*\(U\d+\)", "").Trim().ToUpperInvariant();
            // Las rutas o el terminal entre paréntesis pueden cambiar: se compara el nombre del concepto.
            string nombre = Regex.Replace(b, @"\s*\((?!EXT-)[^)]*\)\s*$", "").Trim();
            return (nombre.Length > 0 ? nombre : b, u);
        }

        private static string Contenedor(int? unidad, Dictionary<int, string> nombres) =>
            unidad == null ? "contenedor principal" : (nombres.TryGetValue(unidad.Value, out var n) && !string.IsNullOrWhiteSpace(n) ? n : $"contenedor U{unidad}");

        private static string Concepto(string? c) => Regex.Replace(c ?? "", @"\s*\(U\d+\)|\s*\(EXT-\d+\)", "").Trim();

        /// <summary>
        /// Revisa un N° de factura antes de guardarlo en <paramref name="filas"/> (todas del mismo tipo
        /// de movimiento). Las filas que se están guardando juntas nunca chocan entre sí.
        /// </summary>
        public static async Task<Revision> RevisarAsync(AtilsonContext db, IReadOnlyCollection<TransaccionesFinanciera> filas, string? numero)
        {
            var r = new Revision();
            string canon = Canon(numero);
            if (canon.Length == 0 || filas.Count == 0) return r;
            string tipo = filas.First().TipoMovimiento;
            var idsFilas = filas.Select(f => f.Id).Distinct().ToList();
            string nucleo = NucleoNumerico(canon);

            var candidatas = await db.TransaccionesFinancieras.AsNoTracking()
                .Where(t => t.TipoMovimiento == tipo && t.NumeroDocumento != null && t.NumeroDocumento.Contains(nucleo) && !idsFilas.Contains(t.Id))
                .Select(t => new { t.Id, t.IdOperacion, t.Concepto, t.NumeroDocumento, t.IdProveedor, t.IdCliente, t.EstadoFila, t.GrupoCobro, t.ContraparteHistorica })
                .Take(2000).ToListAsync();
            // Un N° de factura puede guardarse con varios documentos separados por coma o "/".
            var iguales = candidatas.Where(c => (c.NumeroDocumento ?? "").Split(new[] { ',', ';', '/' }, StringSplitOptions.RemoveEmptyEntries)
                .Append(c.NumeroDocumento ?? "").Any(x => Canon(x) == canon)).ToList();
            if (iguales.Count == 0) return r;

            var idsOps = iguales.Select(c => c.IdOperacion).Concat(filas.Select(f => f.IdOperacion)).Distinct().ToList();
            var ops = await db.Operaciones.AsNoTracking().Where(o => idsOps.Contains(o.Id))
                .Select(o => new { o.Id, o.NumeroBooking, o.IdCliente, o.NumeroContenedor, o.IdNaviera }).ToDictionaryAsync(o => o.Id);
            // Agencia de aduanas de cada booking (la ficha principal primero): proveedor de lo documental.
            var agencias = (await db.OperacionesDocumentales.AsNoTracking()
                    .Where(d => idsOps.Contains(d.IdOperacion) && d.IdAgenciaAduana != null)
                    .Select(d => new { d.IdOperacion, d.IdAgenciaAduana, d.IdUnidadTecnica }).ToListAsync())
                .GroupBy(d => d.IdOperacion)
                .ToDictionary(g => g.Key, g => g.OrderBy(d => d.IdUnidadTecnica.HasValue).First().IdAgenciaAduana!.Value);
            var unidades = await db.Unidadestecnicas.AsNoTracking().Where(u => idsOps.Contains(u.IdOperacion))
                .Select(u => new { u.Id, u.NroContenedor }).ToDictionaryAsync(u => u.Id, u => u.NroContenedor ?? "");
            var idsCli = iguales.Select(c => c.IdCliente).Concat(filas.Select(f => f.IdCliente)).Where(x => x != null).Select(x => x!.Value).Distinct().ToList();
            var clientes = await db.Clientes.AsNoTracking().Where(c => idsCli.Contains(c.Id)).Select(c => new { c.Id, c.RazonSocial }).ToDictionaryAsync(c => c.Id, c => c.RazonSocial);
            var idsProv = iguales.Select(c => c.IdProveedor).Concat(filas.Select(f => f.IdProveedor)).Where(x => x != null).Select(x => x!.Value).Distinct().ToList();
            var proveedores = await db.Proveedores.AsNoTracking().Where(p => idsProv.Contains(p.Id)).Select(p => new { p.Id, p.NombreProveedor }).ToDictionaryAsync(p => p.Id, p => p.NombreProveedor);

            string Booking(int idOp) => ops.TryGetValue(idOp, out var o) && !string.IsNullOrWhiteSpace(o.NumeroBooking) ? o.NumeroBooking! : $"#{idOp}";
            string Donde(int idOp, string? concepto)
            {
                var (_, u) = Partes(concepto);
                string cont = u == null && ops.TryGetValue(idOp, out var oc) && !string.IsNullOrWhiteSpace(oc.NumeroContenedor)
                    ? oc.NumeroContenedor! : Contenedor(u, unidades);
                return $"booking {Booking(idOp)} · {Concepto(concepto)} · {cont}";
            }

            // Quién emite la factura de un egreso: el proveedor de la línea o, si no lo tiene, el que
            // corresponde (naviera en el flete marítimo, agencia en lo documental, el nombre escrito).
            string? Emisor(int? idProveedor, string? historica, string? grupo, string? concepto, int idOp)
            {
                if (idProveedor != null) return "P" + idProveedor;
                if (!string.IsNullOrWhiteSpace(historica)) return "T" + historica.Trim().ToUpperInvariant();
                string g = (grupo ?? "").Trim().ToUpperInvariant();
                if ((g == "MARÍTIMO" || g == "MARITIMO") && (concepto ?? "").StartsWith("Flete Marítimo") && ops.TryGetValue(idOp, out var on)) return "N" + on.IdNaviera;
                if (g == "DOCUMENTAL" && agencias.TryGetValue(idOp, out var ag)) return "A" + ag;
                return null;
            }

            foreach (var f in filas)
            {
                var (baseF, unidadF) = Partes(f.Concepto);
                int? clienteF = f.IdCliente ?? (ops.TryGetValue(f.IdOperacion, out var opF) ? (int?)opF.IdCliente : null);
                foreach (var e in iguales)
                {
                    var (baseE, unidadE) = Partes(e.Concepto);
                    bool mismoBooking = e.IdOperacion == f.IdOperacion;
                    bool mismoCobro = mismoBooking && baseE == baseF && unidadE == unidadF;
                    if (tipo == "EGRESO")
                    {
                        string? emisorF = Emisor(f.IdProveedor, f.ContraparteHistorica, f.GrupoCobro, f.Concepto, f.IdOperacion);
                        string? emisorE = Emisor(e.IdProveedor, e.ContraparteHistorica, e.GrupoCobro, e.Concepto, e.IdOperacion);
                        bool otroProveedor = emisorF != null && emisorE != null && emisorF != emisorE;
                        if (mismoCobro && !otroProveedor)
                            Agregar(r.Bloqueos, $"ya está en {Donde(e.IdOperacion, e.Concepto)} (sería pagar dos veces el mismo cobro)");
                        else if (!mismoBooking && !otroProveedor)
                        {
                            string prov = e.IdProveedor != null && proveedores.TryGetValue(e.IdProveedor.Value, out var pn) ? $" ({pn})" : "";
                            Agregar(r.Avisos, $"ya está en {Donde(e.IdOperacion, e.Concepto)}{prov}");
                        }
                    }
                    else
                    {
                        int? clienteE = e.IdCliente ?? (ops.TryGetValue(e.IdOperacion, out var opE) ? (int?)opE.IdCliente : null);
                        if (clienteF != null && clienteE != null && clienteF != clienteE)
                        {
                            string cli = clientes.TryGetValue(clienteE.Value, out var cn) ? cn : "otro cliente";
                            Agregar(r.Bloqueos, $"ese folio ya se usó en una factura a {cli} ({Donde(e.IdOperacion, e.Concepto)})");
                        }
                        else if (mismoCobro)
                            Agregar(r.Bloqueos, $"ya está en {Donde(e.IdOperacion, e.Concepto)} (sería facturar dos veces el mismo cobro)");
                        else if (!mismoBooking)
                            Agregar(r.Avisos, $"ya está en {Donde(e.IdOperacion, e.Concepto)}");
                    }
                }
            }
            return r;
        }

        private static void Agregar(List<string> lista, string texto)
        {
            if (!lista.Contains(texto) && lista.Count < 8) lista.Add(texto);
        }
    }
}
