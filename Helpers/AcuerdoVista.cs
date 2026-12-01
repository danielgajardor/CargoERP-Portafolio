using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AtilsonCargoSpa.Pages.Finanzas;
using Tx = AtilsonCargoSpa.Pages.Comercial.AcuerdosOperativosModel.TxDTO;
using Booking = AtilsonCargoSpa.Pages.Comercial.AcuerdosOperativosModel.BookingPricingDTO;

namespace AtilsonCargoSpa.Helpers
{
    /// <summary>
    /// Armado de las líneas de «Acuerdos por booking» (proveedor / cliente): grupos por servicio,
    /// orden, filas por contenedor, IVA y bloqueo de cobros ya facturados o pagados.
    /// </summary>
    public static class AcuerdoVista
    {
        public static readonly string[] OrdenGrupos = { "Marítimo", "Transporte", "Documental", "Gate-Out/In", "Almacenamiento", "Otros" };

        /// <summary>
        /// Nombre de servicio con el que se muestra un cobro (mismo criterio que Control
        /// Financiero para Depósito). «Terrestre» y «Gate» se juntan con Transporte y Gate.
        /// </summary>
        public static string GrupoVisible(string? grupoCobro)
        {
            string g = (grupoCobro ?? "").Trim();
            if (g.Length == 0) return "Otros";
            if (g.Contains("Depósito", StringComparison.OrdinalIgnoreCase) || g.Contains("Deposito", StringComparison.OrdinalIgnoreCase)
                || g.Equals("Gate", StringComparison.OrdinalIgnoreCase)) return "Gate-Out/In";
            if (g.Equals("Terrestre", StringComparison.OrdinalIgnoreCase)) return "Transporte";
            return OrdenGrupos.FirstOrDefault(o => o.Equals(g, StringComparison.OrdinalIgnoreCase)) ?? g;
        }

        public static string Icono(string grupo) => grupo switch
        {
            "Marítimo" => "bi-water",
            "Transporte" => "bi-truck",
            "Documental" => "bi-file-earmark-check",
            "Gate-Out/In" => "bi-box-arrow-right",
            "Almacenamiento" => "bi-boxes",
            _ => "bi-three-dots"
        };

        /// <summary>
        /// IVA de un cobro con la misma regla que Control Financiero (Ingresos y Egresos), para
        /// que las dos vistas nunca muestren cosas distintas.
        /// </summary>
        public static bool ExentoIva(string tipoMovimiento, string grupo, string? concepto, bool? ivaExento)
        {
            if (grupo == "Marítimo") return ControlFinancieroModel.EsMaritimoExento(concepto, ivaExento);
            if (ivaExento.HasValue) return ivaExento.Value;
            if (tipoMovimiento == "INGRESO")
            {
                string c = (concepto ?? "").ToUpperInvariant();
                return c.Contains("SEGURIDAD") || c.Contains("ISPS") || c.Contains("COURIER") || ConceptosAgencia.EsHonorariosAgente(concepto);
            }
            return grupo.ToUpperInvariant().Contains("GATE");
        }

        /// <summary>Por qué un cobro no se puede cambiar desde Acuerdos (null = editable).</summary>
        public static string? MotivoBloqueo(string tipoMovimiento, string? estadoFila, string? numeroDocumento, bool operacionBloqueada)
        {
            if (operacionBloqueada) return "La operación está liquidada y bloqueada en Finanzas.";
            if (estadoFila is "PAGADO" or "CONCILIADO") return "Ya está pagado en Finanzas.";
            if (estadoFila == "FACTURADO") return "Ya está facturado en Finanzas.";
            if (tipoMovimiento == "INGRESO" && !string.IsNullOrWhiteSpace(numeroDocumento))
                return $"Ya está facturado al cliente (N° {numeroDocumento.Trim()}).";
            return null;
        }

        // Mismos conceptos "por contenedor" que en Control Financiero: se juntan en una sola fila
        // editable SOLO si los montos actuales son idénticos; si alguno ya se ajustó distinto,
        // quedan sueltos para no pisar ese ajuste.
        private static readonly string[] PrefijosAgrupables =
        {
            "Servicio de Embarque",
            "Honorarios Agente de Aduana",
            "Honorarios Agencia de Aduanas",
            "Legalización / Emisión DUS",
            "Gate OUT Contenedor",
            "Gate IN Contenedor",
            "Seguridad de la Carga ISPS"
        };

        public static string ConceptoBase(string? concepto)
            => string.IsNullOrWhiteSpace(concepto) ? "" : Regex.Replace(concepto, @"\s*\(U\d+\)", "").Trim();

        private static bool EsAgrupable(string? concepto)
        {
            string b = ConceptoBase(concepto);
            return PrefijosAgrupables.Any(p => b.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        }

        public static bool ConvertidoDesdeUsd(Tx t) => t.Moneda == "CLP" && t.MontoOriginalUsd is > 0;

        // Si el cobro vino en USD y Finanzas lo pasó a CLP, se edita en USD (lo que cobra la
        // naviera); al guardar se vuelve a convertir.
        public static string MonedaEditable(Tx t) => ConvertidoDesdeUsd(t) ? "USD" : (string.IsNullOrWhiteSpace(t.Moneda) ? "CLP" : t.Moneda.Trim().ToUpperInvariant());

        public static decimal ValorEditable(Tx t) => ConvertidoDesdeUsd(t) ? t.MontoOriginalUsd!.Value : t.MontoNeto;

        /// <summary>Número para atributos value / data-*: punto decimal, sin separador de miles.</summary>
        public static string Numero(decimal v) => v.ToString("0.####", CultureInfo.InvariantCulture);

        private static readonly CultureInfo Chile = CultureInfo.GetCultureInfo("es-CL");

        public static string Monto(string? moneda, decimal valor)
        {
            string m = string.IsNullOrWhiteSpace(moneda) ? "CLP" : moneda.Trim().ToUpperInvariant();
            if (m == "CLP") return "$ " + valor.ToString("N0", Chile);
            return m + " " + valor.ToString("#,##0.##", Chile);
        }

        public static bool PorAsignar(Tx t) => t.MontoNeto == 0m && !t.TarifaManual;

        public static bool EsFleteConHandling(Tx t) => t.TipoMovimiento == "INGRESO" && t.GrupoCobro == "Marítimo"
            && (t.Concepto ?? "").StartsWith("Flete Marítimo", StringComparison.OrdinalIgnoreCase);

        public sealed class Linea
        {
            public List<Tx> Cobros { get; init; } = new();
            public Tx Cobro => Cobros[0];
            public bool Agrupada => Cobros.Count > 1;
            public string Titulo { get; init; } = "";
            public string? Contenedor { get; init; }
            public string? Bloqueo { get; init; }
        }

        public sealed class Grupo
        {
            public string Nombre { get; init; } = "";
            public List<Linea> Lineas { get; init; } = new();
            /// <summary>Total neto del grupo por moneda (la venta del flete suma el handling).</summary>
            public Dictionary<string, decimal> Totales { get; init; } = new();
        }

        public static Dictionary<string, decimal> Totales(IEnumerable<Tx> cobros) => cobros
            .GroupBy(t => string.IsNullOrWhiteSpace(t.Moneda) ? "CLP" : t.Moneda.Trim().ToUpperInvariant())
            .OrderBy(g => g.Key == "CLP" ? 1 : 0)
            .ToDictionary(g => g.Key, g => g.Sum(t => t.MontoNeto + (EsFleteConHandling(t) ? t.ProfitHandling : 0m)));

        public static string TextoTotales(Dictionary<string, decimal> totales)
            => totales.Count == 0 ? "—" : string.Join("  ·  ", totales.Select(t => Monto(t.Key, t.Value)));

        public static List<Grupo> Armar(Booking b, string tipoMovimiento)
        {
            return b.Transacciones
                .Where(t => t.TipoMovimiento == tipoMovimiento)
                .GroupBy(t => t.GrupoCobro)
                .OrderBy(g => { int i = Array.IndexOf(OrdenGrupos, g.Key); return i < 0 ? OrdenGrupos.Length : i; })
                .ThenBy(g => g.Key)
                .Select(g => new Grupo
                {
                    Nombre = g.Key,
                    Lineas = Lineas(b, g.Key, Ordenar(b, g.Key, g)),
                    Totales = Totales(g)
                })
                .ToList();
        }

        private static List<Tx> Ordenar(Booking b, string grupo, IEnumerable<Tx> cobros)
        {
            if (grupo == "Marítimo")
                return cobros.OrderBy(t => ControlFinancieroModel.OrdenMaritimo(t.Concepto))
                    .ThenBy(t => Posicion(b, t.Concepto)).ThenBy(t => t.Id).ToList();
            if (grupo == "Documental")
                return cobros.OrderBy(t => OrdenDocumental(t.Concepto)).ThenBy(t => Posicion(b, t.Concepto)).ThenBy(t => t.Id).ToList();
            return cobros.OrderBy(t => ControlFinancieroModel.OrdenConcepto(grupo, t.Concepto))
                .ThenBy(t => Posicion(b, t.Concepto)).ThenBy(t => t.Id).ToList();
        }

        private static readonly (string Texto, int Orden)[] OrdenDoc =
        {
            ("SERVICIO DE EMBARQUE", 1), ("HONORARIOS AGENCIA", 1), ("HONORARIOS AGENTE", 2), ("LEGAL", 2), ("EMISIÓN", 2),
            ("ACLARACIÓN", 3), ("ROLEO", 4), ("CANCELACIÓN", 5), ("ORIGEN", 6), ("FITOSANITARIO", 7), ("SANITARIO", 7),
            ("CAPTURA", 8), ("ISPS", 9), ("SEGURIDAD", 9), ("GATE", 10), ("COURRIER NACIONAL", 11), ("COURIER NACIONAL", 11),
            ("COURRIER INTERNACIONAL", 12), ("COURIER INTERNACIONAL", 12), ("CORRECCIÓN", 13)
        };

        private static int OrdenDocumental(string? concepto)
        {
            string c = (concepto ?? "").ToUpperInvariant();
            if (c.Contains("REEMISIÓN") || c.Contains(" R1") || c.Contains(" R2") || c.Contains(" R3"))
            {
                if (c.Contains("ORIGEN")) return 14;
                if (c.Contains("FITO") || c.Contains("SANI")) return 15;
                if (c.Contains("CAPTU")) return 16;
            }
            foreach (var (texto, orden) in OrdenDoc)
                if (c.Contains(texto)) return orden;
            return 99;
        }

        private static int Posicion(Booking b, string? concepto)
        {
            var m = Regex.Match(concepto ?? "", @"\(U(\d+)\)");
            if (!m.Success) return 1;
            int idx = b.Unidades.FindIndex(u => u.Id.ToString() == m.Groups[1].Value);
            return idx < 0 ? 999 : idx + 2;
        }

        // Contenedor de un cobro por contenedor: "(Uxx)" en el concepto, o el flete / Late Arrival
        // del contenedor principal cuando el booking tiene más de uno.
        private static string? Contenedor(Booking b, string? concepto)
        {
            string c = concepto ?? "";
            var m = Regex.Match(c, @"\(U(\d+)\)");
            if (m.Success)
            {
                int idx = b.Unidades.FindIndex(u => u.Id.ToString() == m.Groups[1].Value);
                return idx < 0 ? $"Contenedor U{m.Groups[1].Value}" : ContenedorEtiquetaHelper.EtiquetaCompleta(b.Unidades[idx].Nro, idx + 2);
            }
            if (b.Unidades.Any() && Regex.IsMatch(c, @"^((Extra )?Late Arrival.*\(EXT-\d+\)|Flete Marítimo)"))
                return ContenedorEtiquetaHelper.EtiquetaCompleta(b.NumeroContenedor, 1);
            return null;
        }

        private static List<Linea> Lineas(Booking b, string grupo, List<Tx> cobros)
        {
            string? Bloqueo(Tx t) => MotivoBloqueo(t.TipoMovimiento, t.EstadoFila, t.NumeroDocumento, b.OperacionBloqueada);

            // Clave de agrupación: mismo concepto base; se agrupan si además coinciden monto,
            // moneda, referencia USD, estado "por asignar" y bloqueo.
            var grupos = cobros.Where(t => EsAgrupable(t.Concepto))
                .GroupBy(t => ConceptoBase(t.Concepto))
                .Where(g => g.Count() > 1 && g.Select(t => (t.MontoNeto, t.Moneda, t.MontoOriginalUsd, PorAsignar(t), Bloqueo(t) != null, ExentoIva(t.TipoMovimiento, grupo, t.Concepto, t.IvaExento))).Distinct().Count() == 1)
                .ToDictionary(g => g.Key, g => g.ToList());

            // Conceptos que tienen fila propia por contenedor "(Uxx)": la fila sin sufijo es la
            // del primer contenedor y se etiqueta igual que las demás.
            var porContenedor = cobros.Where(t => Regex.IsMatch(t.Concepto ?? "", @"\(U\d+\)"))
                .Select(t => ConceptoBase(t.Concepto)).ToHashSet(StringComparer.OrdinalIgnoreCase);

            var lineas = new List<Linea>();
            var usados = new HashSet<string>();
            foreach (var t in cobros)
            {
                string clave = ConceptoBase(t.Concepto);
                if (grupos.TryGetValue(clave, out var juntos))
                {
                    if (usados.Add(clave))
                        lineas.Add(new Linea { Cobros = juntos, Titulo = clave, Bloqueo = Bloqueo(juntos[0]) });
                    continue;
                }
                string? contenedor = Contenedor(b, t.Concepto)
                    ?? (b.Unidades.Any() && porContenedor.Contains(clave)
                        ? ContenedorEtiquetaHelper.EtiquetaCompleta(b.NumeroContenedor, 1) : null);
                lineas.Add(new Linea
                {
                    Cobros = new List<Tx> { t },
                    Titulo = contenedor != null ? ConceptoBase(t.Concepto) : (t.Concepto ?? ""),
                    Contenedor = contenedor,
                    Bloqueo = Bloqueo(t)
                });
            }
            return lineas;
        }
    }
}
