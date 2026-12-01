using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AtilsonCargoSpa.Models;
using ClosedXML.Excel;
using iTextSharp.text;
using iTextSharp.text.pdf;

namespace AtilsonCargoSpa.Services
{
    /// <summary>
    /// 17-nov-2026: exportar Control Financiero (lo filtrado) a Excel y PDF.
    /// Una hoja / sección con el detalle de cada línea (egresos e ingresos) y otra con el resumen
    /// por booking y moneda (egreso, ingreso, diferencia y margen). Montos netos y con IVA, con las
    /// mismas reglas de exención que muestra la pantalla.
    /// </summary>
    public static class FinanzasExportService
    {
        // 18-nov: montos enteros sin «,00» (también en USD); con decimales, dos decimales.
        private static void FormatoMontos(IXLWorksheet hoja, int fila, int colDesde, int colHasta, string? moneda)
        {
            for (int c = colDesde; c <= colHasta; c++)
            {
                var celda = hoja.Cell(fila, c);
                bool entero = moneda == "CLP" || !celda.TryGetValue<decimal>(out var v) || v == decimal.Truncate(v);
                celda.Style.NumberFormat.Format = entero ? "#,##0" : "#,##0.00";
            }
        }

        public class Fila
        {
            public string Booking { get; set; } = "";
            public string Cliente { get; set; } = "";
            public string Naviera { get; set; } = "";
            public string Nave { get; set; } = "";
            public string Tipo { get; set; } = "";       // Egreso / Ingreso
            public string Servicio { get; set; } = "";
            public string Concepto { get; set; } = "";
            public string Proveedor { get; set; } = "";
            public string PagadoPor { get; set; } = "";
            public string Responsable { get; set; } = "";
            public string Moneda { get; set; } = "CLP";
            public decimal Neto { get; set; }
            public decimal Iva { get; set; }
            public decimal Total { get; set; }
            public string Documento { get; set; } = "";
            public string Estado { get; set; } = "";
        }

        public class Resumen
        {
            public string Booking { get; set; } = "";
            public string Cliente { get; set; } = "";
            public string Moneda { get; set; } = "CLP";
            public decimal Egreso { get; set; }
            public decimal Ingreso { get; set; }
            public decimal Diferencia => Ingreso - Egreso;
            public decimal? Margen => Ingreso != 0 ? Math.Round(Diferencia / Ingreso * 100m, 1) : null;
        }

        static string GrupoDe(TransaccionesFinanciera t) =>
            (t.GrupoCobro == "Depósito" || t.GrupoCobro == "Deposito") ? "Gate-Out/In" : (string.IsNullOrWhiteSpace(t.GrupoCobro) ? "Otros" : t.GrupoCobro);

        static string MonedaDe(string? m) => string.IsNullOrWhiteSpace(m) ? "CLP" : m.Trim().ToUpperInvariant();

        static bool EsMaritimo(string grupo) => grupo.ToUpperInvariant().Contains("MARÍTIMO") || grupo.ToUpperInvariant().Contains("MARITIMO");

        // Mismas reglas que Control Financiero (columna «Valor original + IVA»).
        static bool Exento(TransaccionesFinanciera t, string grupo)
        {
            if (EsMaritimo(grupo)) return AtilsonCargoSpa.Pages.Finanzas.ControlFinancieroModel.EsMaritimoExento(t.Concepto, t.IvaExento);
            if (t.TipoMovimiento == "EGRESO") return t.IvaExento ?? grupo.ToUpperInvariant().Contains("GATE");
            if (t.IvaExento.HasValue) return t.IvaExento.Value;
            string c = (t.Concepto ?? "").ToUpperInvariant();
            return c.Contains("SEGURIDAD") || c.Contains("ISPS") || c.Contains("COURIER") || AtilsonCargoSpa.Helpers.ConceptosAgencia.EsHonorariosAgente(t.Concepto);
        }

        public static List<Fila> Filas(IEnumerable<Operacione> ops, Func<string, bool> servicioVisible)
        {
            var filas = new List<Fila>();
            foreach (var op in ops)
            {
                foreach (var t in (op.TransaccionesFinancieras ?? new List<TransaccionesFinanciera>())
                    .Where(t => t.TipoMovimiento == "EGRESO" || t.TipoMovimiento == "INGRESO")
                    .OrderBy(t => t.TipoMovimiento == "EGRESO" ? 0 : 1).ThenBy(t => GrupoDe(t)).ThenBy(t => t.Id))
                {
                    string grupo = GrupoDe(t);
                    if (!servicioVisible(grupo)) continue;
                    string moneda = MonedaDe(t.Moneda);
                    decimal neto = t.TipoMovimiento == "INGRESO" && (t.Concepto ?? "").StartsWith("Flete Marítimo") ? t.MontoNeto + t.ProfitHandling : t.MontoNeto;
                    bool exento = Exento(t, grupo);
                    decimal total = exento ? neto : Math.Round(neto * 1.19m, moneda == "CLP" ? 0 : 2);
                    filas.Add(new Fila
                    {
                        Booking = string.IsNullOrWhiteSpace(op.NumeroBooking) ? "OP-" + op.Id : op.NumeroBooking.Trim().ToUpperInvariant(),
                        Cliente = op.IdClienteNavigation?.RazonSocial ?? "",
                        Naviera = op.IdNavieraNavigation?.NombreNaviera ?? "",
                        Nave = op.Nave ?? "",
                        Tipo = t.TipoMovimiento == "EGRESO" ? "Egreso" : "Ingreso",
                        Servicio = grupo,
                        Concepto = t.Concepto ?? "",
                        Proveedor = t.IdProveedorNavigation?.NombreProveedor ?? t.ContraparteHistorica ?? "",
                        PagadoPor = t.ResponsablePago ?? "",
                        Responsable = t.Responsable ?? "",
                        Moneda = moneda,
                        Neto = neto,
                        Iva = total - neto,
                        Total = total,
                        Documento = t.NumeroDocumento ?? "",
                        Estado = t.EstadoFila ?? ""
                    });
                }
            }
            return filas;
        }

        public static List<Resumen> Resumenes(List<Fila> filas) =>
            filas.GroupBy(f => new { f.Booking, f.Cliente, f.Moneda })
                .Select(g => new Resumen
                {
                    Booking = g.Key.Booking, Cliente = g.Key.Cliente, Moneda = g.Key.Moneda,
                    Egreso = g.Where(f => f.Tipo == "Egreso").Sum(f => f.Neto),
                    Ingreso = g.Where(f => f.Tipo == "Ingreso").Sum(f => f.Neto)
                })
                .OrderBy(r => r.Booking).ThenBy(r => r.Moneda == "CLP" ? 0 : 1).ThenBy(r => r.Moneda)
                .ToList();

        // ======================= Excel =======================
        public static byte[] Excel(List<Fila> filas, string filtros)
        {
            using var wb = new XLWorkbook();
            var morado = XLColor.FromHtml("#33246F");

            var ws = wb.Worksheets.Add("Detalle");
            ws.Cell(1, 1).Value = "Control Financiero · Atilson Cargo";
            ws.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14).Font.SetFontColor(morado);
            ws.Cell(2, 1).Value = filtros + " · Generado el " + DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
            ws.Cell(2, 1).Style.Font.SetItalic().Font.SetFontColor(XLColor.Gray);
            string[] cab = { "Booking", "Cliente", "Naviera", "Nave", "Tipo", "Servicio", "Concepto", "Proveedor / contraparte", "Pagado por", "Responsable", "Moneda", "Neto", "IVA", "Total", "N° documento", "Estado" };
            for (int i = 0; i < cab.Length; i++) ws.Cell(4, i + 1).Value = cab[i];
            var rCab = ws.Range(4, 1, 4, cab.Length);
            rCab.Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(morado);
            int r = 5;
            foreach (var f in filas)
            {
                ws.Cell(r, 1).Value = f.Booking; ws.Cell(r, 2).Value = f.Cliente; ws.Cell(r, 3).Value = f.Naviera; ws.Cell(r, 4).Value = f.Nave;
                ws.Cell(r, 5).Value = f.Tipo; ws.Cell(r, 6).Value = f.Servicio; ws.Cell(r, 7).Value = f.Concepto; ws.Cell(r, 8).Value = f.Proveedor;
                ws.Cell(r, 9).Value = f.PagadoPor; ws.Cell(r, 10).Value = f.Responsable; ws.Cell(r, 11).Value = f.Moneda;
                ws.Cell(r, 12).Value = f.Neto; ws.Cell(r, 13).Value = f.Iva; ws.Cell(r, 14).Value = f.Total;
                ws.Cell(r, 15).Value = f.Documento; ws.Cell(r, 16).Value = f.Estado;
                FormatoMontos(ws, r, 12, 14, f.Moneda);
                if (f.Tipo == "Egreso") ws.Cell(r, 5).Style.Font.SetFontColor(XLColor.FromHtml("#B91C1C"));
                else ws.Cell(r, 5).Style.Font.SetFontColor(XLColor.FromHtml("#15803D"));
                r++;
            }
            if (filas.Count > 0)
            {
                ws.Range(4, 1, r - 1, cab.Length).SetAutoFilter();
                ws.SheetView.FreezeRows(4);
            }
            ws.Columns(1, cab.Length).AdjustToContents(4, Math.Max(4, r - 1));
            foreach (int c in new[] { 2, 7, 8 }) if (ws.Column(c).Width > 45) ws.Column(c).Width = 45;

            var wr = wb.Worksheets.Add("Resumen por booking");
            wr.Cell(1, 1).Value = "Resumen por booking (montos netos, sin IVA)";
            wr.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14).Font.SetFontColor(morado);
            wr.Cell(2, 1).Value = filtros;
            wr.Cell(2, 1).Style.Font.SetItalic().Font.SetFontColor(XLColor.Gray);
            string[] cabR = { "Booking", "Cliente", "Moneda", "Egreso (costo)", "Ingreso (venta)", "Diferencia", "Margen %" };
            for (int i = 0; i < cabR.Length; i++) wr.Cell(4, i + 1).Value = cabR[i];
            wr.Range(4, 1, 4, cabR.Length).Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(morado);
            int rr = 5;
            var resumenes = Resumenes(filas);
            foreach (var x in resumenes)
            {
                wr.Cell(rr, 1).Value = x.Booking; wr.Cell(rr, 2).Value = x.Cliente; wr.Cell(rr, 3).Value = x.Moneda;
                wr.Cell(rr, 4).Value = x.Egreso; wr.Cell(rr, 5).Value = x.Ingreso; wr.Cell(rr, 6).Value = x.Diferencia;
                if (x.Margen.HasValue) wr.Cell(rr, 7).Value = x.Margen.Value / 100m;
                FormatoMontos(wr, rr, 4, 6, x.Moneda);
                wr.Cell(rr, 7).Style.NumberFormat.Format = "0.0%";
                wr.Cell(rr, 6).Style.Font.SetFontColor(x.Diferencia < 0 ? XLColor.FromHtml("#B91C1C") : XLColor.FromHtml("#15803D"));
                rr++;
            }
            // Totales por moneda.
            foreach (var g in resumenes.GroupBy(x => x.Moneda).OrderBy(g => g.Key == "CLP" ? 0 : 1))
            {
                wr.Cell(rr, 1).Value = "TOTAL " + g.Key;
                wr.Cell(rr, 3).Value = g.Key;
                decimal e = g.Sum(x => x.Egreso), i = g.Sum(x => x.Ingreso);
                wr.Cell(rr, 4).Value = e; wr.Cell(rr, 5).Value = i; wr.Cell(rr, 6).Value = i - e;
                if (i != 0) wr.Cell(rr, 7).Value = Math.Round((i - e) / i, 3);
                FormatoMontos(wr, rr, 4, 6, g.Key);
                wr.Cell(rr, 7).Style.NumberFormat.Format = "0.0%";
                wr.Range(rr, 1, rr, cabR.Length).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#F1F5F9"));
                rr++;
            }
            wr.SheetView.FreezeRows(4);
            wr.Columns(1, cabR.Length).AdjustToContents(4, Math.Max(4, rr - 1));
            if (wr.Column(2).Width > 45) wr.Column(2).Width = 45;

            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return ms.ToArray();
        }

        // ======================= PDF =======================
        static readonly BaseColor Morado = new BaseColor(51, 36, 111);
        static readonly BaseColor Gris = new BaseColor(100, 116, 139);
        static readonly BaseColor Linea = new BaseColor(226, 232, 240);
        static readonly BaseColor Suave = new BaseColor(248, 250, 252);
        static readonly BaseColor Rojo = new BaseColor(185, 28, 28);
        static readonly BaseColor Verde = new BaseColor(21, 128, 61);

        static string Monto(decimal v, string moneda) =>
            moneda == "CLP" ? "$ " + v.ToString("N0", CultureInfo.GetCultureInfo("es-CL")) : moneda + " " + v.MontoFmt("N2", CultureInfo.GetCultureInfo("es-CL"));

        public static byte[] Pdf(List<Fila> filas, string filtros)
        {
            using var ms = new MemoryStream();
            var doc = new Document(PageSize.A4.Rotate(), 24, 24, 26, 26);
            var writer = PdfWriter.GetInstance(doc, ms);
            writer.PageEvent = new PiePagina();
            doc.Open();

            var fTit = new Font(Font.FontFamily.HELVETICA, 15, Font.BOLD, Morado);
            var fSub = new Font(Font.FontFamily.HELVETICA, 8, Font.NORMAL, Gris);
            var fCab = new Font(Font.FontFamily.HELVETICA, 6.5f, Font.BOLD, BaseColor.WHITE);
            var fCel = new Font(Font.FontFamily.HELVETICA, 6.8f, Font.NORMAL, BaseColor.BLACK);
            var fSec = new Font(Font.FontFamily.HELVETICA, 10, Font.BOLD, Morado);

            doc.Add(new Paragraph("Control Financiero · Atilson Cargo", fTit));
            doc.Add(new Paragraph(filtros + " · Generado el " + DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture), fSub) { SpacingAfter = 8 });

            PdfPCell Cab(string t, int al = Element.ALIGN_LEFT) => new PdfPCell(new Phrase(t, fCab)) { BackgroundColor = Morado, Padding = 4, HorizontalAlignment = al, BorderColor = Morado };
            PdfPCell Cel(string t, int al = Element.ALIGN_LEFT, BaseColor? color = null, bool negrita = false, BaseColor? fondo = null) =>
                new PdfPCell(new Phrase(t, new Font(Font.FontFamily.HELVETICA, 6.8f, negrita ? Font.BOLD : Font.NORMAL, color ?? BaseColor.BLACK)))
                { Padding = 3.5f, HorizontalAlignment = al, VerticalAlignment = Element.ALIGN_MIDDLE, BorderColor = Linea, BackgroundColor = fondo ?? BaseColor.WHITE };

            // Resumen primero (lo que más se mira), después el detalle.
            var resumenes = Resumenes(filas);
            doc.Add(new Paragraph("Resumen por booking (netos, sin IVA)", fSec) { SpacingAfter = 4 });
            var tr = new PdfPTable(7) { WidthPercentage = 100, HeaderRows = 1 };
            tr.SetWidths(new float[] { 14, 30, 7, 13, 13, 13, 8 });
            foreach (var (t, al) in new[] { ("Booking", 0), ("Cliente", 0), ("Moneda", 1), ("Egreso (costo)", 2), ("Ingreso (venta)", 2), ("Diferencia", 2), ("Margen", 2) })
                tr.AddCell(Cab(t, al == 0 ? Element.ALIGN_LEFT : al == 1 ? Element.ALIGN_CENTER : Element.ALIGN_RIGHT));
            foreach (var x in resumenes)
            {
                tr.AddCell(Cel(x.Booking, negrita: true)); tr.AddCell(Cel(x.Cliente)); tr.AddCell(Cel(x.Moneda, Element.ALIGN_CENTER));
                tr.AddCell(Cel(Monto(x.Egreso, x.Moneda), Element.ALIGN_RIGHT)); tr.AddCell(Cel(Monto(x.Ingreso, x.Moneda), Element.ALIGN_RIGHT));
                tr.AddCell(Cel(Monto(x.Diferencia, x.Moneda), Element.ALIGN_RIGHT, x.Diferencia < 0 ? Rojo : Verde, true));
                tr.AddCell(Cel(x.Margen.HasValue ? x.Margen.Value.ToString("0.0", CultureInfo.GetCultureInfo("es-CL")) + "%" : "—", Element.ALIGN_RIGHT));
            }
            foreach (var g in resumenes.GroupBy(x => x.Moneda).OrderBy(g => g.Key == "CLP" ? 0 : 1))
            {
                decimal e = g.Sum(x => x.Egreso), i = g.Sum(x => x.Ingreso);
                tr.AddCell(Cel("TOTAL " + g.Key, negrita: true, fondo: Suave)); tr.AddCell(Cel(g.Count() + " booking(s)", fondo: Suave)); tr.AddCell(Cel(g.Key, Element.ALIGN_CENTER, fondo: Suave));
                tr.AddCell(Cel(Monto(e, g.Key), Element.ALIGN_RIGHT, negrita: true, fondo: Suave)); tr.AddCell(Cel(Monto(i, g.Key), Element.ALIGN_RIGHT, negrita: true, fondo: Suave));
                tr.AddCell(Cel(Monto(i - e, g.Key), Element.ALIGN_RIGHT, i - e < 0 ? Rojo : Verde, true, Suave));
                tr.AddCell(Cel(i != 0 ? Math.Round((i - e) / i * 100m, 1).ToString("0.0", CultureInfo.GetCultureInfo("es-CL")) + "%" : "—", Element.ALIGN_RIGHT, negrita: true, fondo: Suave));
            }
            if (resumenes.Count == 0) { var c = Cel("Sin movimientos para estos filtros."); c.Colspan = 7; tr.AddCell(c); }
            doc.Add(tr);

            doc.Add(new Paragraph("Detalle por concepto", fSec) { SpacingBefore = 12, SpacingAfter = 4 });
            var td = new PdfPTable(12) { WidthPercentage = 100, HeaderRows = 1 };
            td.SetWidths(new float[] { 9, 14, 5.5f, 8, 17, 12, 7, 7, 4.5f, 9, 9, 7 });
            foreach (var (t, der) in new[] { ("Booking", false), ("Cliente", false), ("Tipo", false), ("Servicio", false), ("Concepto", false), ("Proveedor", false),
                                             ("Pagado por", false), ("Responsable", false), ("Mon.", false), ("Neto", true), ("Total c/IVA", true), ("N° doc.", false) })
                td.AddCell(Cab(t, der ? Element.ALIGN_RIGHT : Element.ALIGN_LEFT));
            foreach (var f in filas)
            {
                td.AddCell(Cel(f.Booking, negrita: true)); td.AddCell(Cel(f.Cliente));
                td.AddCell(Cel(f.Tipo, color: f.Tipo == "Egreso" ? Rojo : Verde, negrita: true));
                td.AddCell(Cel(f.Servicio)); td.AddCell(Cel(f.Concepto)); td.AddCell(Cel(f.Proveedor));
                td.AddCell(Cel(f.PagadoPor)); td.AddCell(Cel(f.Responsable)); td.AddCell(Cel(f.Moneda, Element.ALIGN_CENTER));
                td.AddCell(Cel(Monto(f.Neto, f.Moneda), Element.ALIGN_RIGHT)); td.AddCell(Cel(Monto(f.Total, f.Moneda), Element.ALIGN_RIGHT));
                td.AddCell(Cel(f.Documento));
            }
            if (filas.Count == 0) { var c = Cel("Sin movimientos para estos filtros."); c.Colspan = 12; td.AddCell(c); }
            doc.Add(td);

            doc.Close();
            return ms.ToArray();
        }

        private class PiePagina : PdfPageEventHelper
        {
            private readonly string _modulo;
            public PiePagina(string modulo = "Control Financiero") { _modulo = modulo; }
            public override void OnEndPage(PdfWriter writer, Document document)
            {
                var f = new Font(Font.FontFamily.HELVETICA, 7, Font.NORMAL, Gris);
                ColumnText.ShowTextAligned(writer.DirectContent, Element.ALIGN_RIGHT,
                    new Phrase("Atilson Cargo SpA · " + _modulo + " · página " + writer.PageNumber, f),
                    document.PageSize.Width - document.RightMargin, document.BottomMargin - 14, 0);
            }
        }

        // ======================= Pagos (17-nov) =======================
        public class FilaPago
        {
            public string Booking { get; set; } = "";
            public string Cliente { get; set; } = "";
            public string Naviera { get; set; } = "";
            public string Nave { get; set; } = "";
            public string Movimiento { get; set; } = "";   // Egreso / Ingreso
            public string Servicio { get; set; } = "";
            public string Concepto { get; set; } = "";
            public string Contraparte { get; set; } = "";
            public string Moneda { get; set; } = "CLP";
            public decimal Monto { get; set; }
            public string Documento { get; set; } = "";
            public bool Pagado { get; set; }
            public string Estado { get; set; } = "";
            public string Detalle { get; set; } = "";       // listo para pagar / qué falta / comprobante
        }

        static IEnumerable<(string Movimiento, string Moneda, decimal Pagado, decimal Pendiente, int Lineas)> TotalesPagos(List<FilaPago> filas) =>
            filas.GroupBy(f => new { f.Movimiento, f.Moneda })
                .OrderBy(g => g.Key.Movimiento == "Egreso" ? 0 : 1).ThenBy(g => g.Key.Moneda == "CLP" ? 0 : 1).ThenBy(g => g.Key.Moneda)
                .Select(g => (g.Key.Movimiento, g.Key.Moneda, g.Where(f => f.Pagado).Sum(f => f.Monto), g.Where(f => !f.Pagado).Sum(f => f.Monto), g.Count()));

        public static byte[] ExcelPagos(List<FilaPago> filas, string filtros)
        {
            using var wb = new XLWorkbook();
            var morado = XLColor.FromHtml("#33246F");
            var ws = wb.Worksheets.Add("Pagos");
            ws.Cell(1, 1).Value = "Pagos · Atilson Cargo";
            ws.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14).Font.SetFontColor(morado);
            ws.Cell(2, 1).Value = filtros + " · Generado el " + DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
            ws.Cell(2, 1).Style.Font.SetItalic().Font.SetFontColor(XLColor.Gray);
            string[] cab = { "Booking", "Cliente", "Naviera", "Nave", "Movimiento", "Servicio", "Concepto", "Proveedor / contraparte", "Moneda", "Monto neto", "N° documento", "Estado", "Detalle" };
            for (int i = 0; i < cab.Length; i++) ws.Cell(4, i + 1).Value = cab[i];
            ws.Range(4, 1, 4, cab.Length).Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(morado);
            int r = 5;
            foreach (var f in filas)
            {
                ws.Cell(r, 1).Value = f.Booking; ws.Cell(r, 2).Value = f.Cliente; ws.Cell(r, 3).Value = f.Naviera; ws.Cell(r, 4).Value = f.Nave;
                ws.Cell(r, 5).Value = f.Movimiento; ws.Cell(r, 6).Value = f.Servicio; ws.Cell(r, 7).Value = f.Concepto; ws.Cell(r, 8).Value = f.Contraparte;
                ws.Cell(r, 9).Value = f.Moneda; ws.Cell(r, 10).Value = f.Monto; ws.Cell(r, 11).Value = f.Documento;
                ws.Cell(r, 12).Value = f.Pagado ? "PAGADO" : "PENDIENTE"; ws.Cell(r, 13).Value = f.Detalle;
                FormatoMontos(ws, r, 10, 10, f.Moneda);
                ws.Cell(r, 12).Style.Font.SetBold().Font.SetFontColor(f.Pagado ? XLColor.FromHtml("#15803D") : XLColor.FromHtml("#B45309"));
                r++;
            }
            if (filas.Count > 0) { ws.Range(4, 1, r - 1, cab.Length).SetAutoFilter(); ws.SheetView.FreezeRows(4); }
            ws.Columns(1, cab.Length).AdjustToContents(4, Math.Max(4, r - 1));
            foreach (int c in new[] { 2, 7, 8, 13 }) if (ws.Column(c).Width > 45) ws.Column(c).Width = 45;

            var wr = wb.Worksheets.Add("Totales");
            wr.Cell(1, 1).Value = "Totales por movimiento y moneda (montos netos)";
            wr.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14).Font.SetFontColor(morado);
            wr.Cell(2, 1).Value = filtros;
            wr.Cell(2, 1).Style.Font.SetItalic().Font.SetFontColor(XLColor.Gray);
            string[] cabT = { "Movimiento", "Moneda", "Líneas", "Pagado", "Pendiente", "Total" };
            for (int i = 0; i < cabT.Length; i++) wr.Cell(4, i + 1).Value = cabT[i];
            wr.Range(4, 1, 4, cabT.Length).Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(morado);
            int rr = 5;
            foreach (var t in TotalesPagos(filas))
            {
                wr.Cell(rr, 1).Value = t.Movimiento; wr.Cell(rr, 2).Value = t.Moneda; wr.Cell(rr, 3).Value = t.Lineas;
                wr.Cell(rr, 4).Value = t.Pagado; wr.Cell(rr, 5).Value = t.Pendiente; wr.Cell(rr, 6).Value = t.Pagado + t.Pendiente;
                FormatoMontos(wr, rr, 4, 6, t.Moneda);
                rr++;
            }
            wr.Columns(1, cabT.Length).AdjustToContents(4, Math.Max(4, rr - 1));

            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            return ms.ToArray();
        }

        public static byte[] PdfPagos(List<FilaPago> filas, string filtros)
        {
            using var ms = new MemoryStream();
            var doc = new Document(PageSize.A4.Rotate(), 24, 24, 26, 26);
            var writer = PdfWriter.GetInstance(doc, ms);
            writer.PageEvent = new PiePagina("Pagos");
            doc.Open();
            var fTit = new Font(Font.FontFamily.HELVETICA, 15, Font.BOLD, Morado);
            var fSub = new Font(Font.FontFamily.HELVETICA, 8, Font.NORMAL, Gris);
            var fCab = new Font(Font.FontFamily.HELVETICA, 6.5f, Font.BOLD, BaseColor.WHITE);
            var fSec = new Font(Font.FontFamily.HELVETICA, 10, Font.BOLD, Morado);
            var ambar = new BaseColor(180, 83, 9);
            doc.Add(new Paragraph("Pagos · Atilson Cargo", fTit));
            doc.Add(new Paragraph(filtros + " · Generado el " + DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture), fSub) { SpacingAfter = 8 });

            PdfPCell Cab(string t, int al = Element.ALIGN_LEFT) => new PdfPCell(new Phrase(t, fCab)) { BackgroundColor = Morado, Padding = 4, HorizontalAlignment = al, BorderColor = Morado };
            PdfPCell Cel(string t, int al = Element.ALIGN_LEFT, BaseColor? color = null, bool negrita = false, BaseColor? fondo = null) =>
                new PdfPCell(new Phrase(t, new Font(Font.FontFamily.HELVETICA, 6.8f, negrita ? Font.BOLD : Font.NORMAL, color ?? BaseColor.BLACK)))
                { Padding = 3.5f, HorizontalAlignment = al, VerticalAlignment = Element.ALIGN_MIDDLE, BorderColor = Linea, BackgroundColor = fondo ?? BaseColor.WHITE };

            doc.Add(new Paragraph("Totales (netos)", fSec) { SpacingAfter = 4 });
            var tt = new PdfPTable(6) { WidthPercentage = 70, HorizontalAlignment = Element.ALIGN_LEFT, HeaderRows = 1 };
            tt.SetWidths(new float[] { 14, 10, 8, 18, 18, 18 });
            tt.AddCell(Cab("Movimiento")); tt.AddCell(Cab("Moneda", Element.ALIGN_CENTER)); tt.AddCell(Cab("Líneas", Element.ALIGN_RIGHT));
            tt.AddCell(Cab("Pagado", Element.ALIGN_RIGHT)); tt.AddCell(Cab("Pendiente", Element.ALIGN_RIGHT)); tt.AddCell(Cab("Total", Element.ALIGN_RIGHT));
            var totales = TotalesPagos(filas).ToList();
            foreach (var t in totales)
            {
                tt.AddCell(Cel(t.Movimiento, negrita: true)); tt.AddCell(Cel(t.Moneda, Element.ALIGN_CENTER)); tt.AddCell(Cel(t.Lineas.ToString(), Element.ALIGN_RIGHT));
                tt.AddCell(Cel(Monto(t.Pagado, t.Moneda), Element.ALIGN_RIGHT, Verde)); tt.AddCell(Cel(Monto(t.Pendiente, t.Moneda), Element.ALIGN_RIGHT, ambar));
                tt.AddCell(Cel(Monto(t.Pagado + t.Pendiente, t.Moneda), Element.ALIGN_RIGHT, negrita: true));
            }
            if (totales.Count == 0) { var c = Cel("Sin movimientos para estos filtros."); c.Colspan = 6; tt.AddCell(c); }
            doc.Add(tt);

            doc.Add(new Paragraph("Detalle", fSec) { SpacingBefore = 12, SpacingAfter = 4 });
            var td = new PdfPTable(10) { WidthPercentage = 100, HeaderRows = 1 };
            td.SetWidths(new float[] { 9, 14, 6, 8, 17, 14, 4.5f, 9, 7, 14 });
            foreach (var (t, al) in new[] { ("Booking", 0), ("Cliente", 0), ("Mov.", 0), ("Servicio", 0), ("Concepto", 0), ("Proveedor / contraparte", 0),
                                            ("Mon.", 1), ("Monto neto", 2), ("N° doc.", 0), ("Estado", 0) })
                td.AddCell(Cab(t, al == 0 ? Element.ALIGN_LEFT : al == 1 ? Element.ALIGN_CENTER : Element.ALIGN_RIGHT));
            foreach (var f in filas)
            {
                td.AddCell(Cel(f.Booking, negrita: true)); td.AddCell(Cel(f.Cliente));
                td.AddCell(Cel(f.Movimiento, color: f.Movimiento == "Egreso" ? Rojo : Verde, negrita: true));
                td.AddCell(Cel(f.Servicio)); td.AddCell(Cel(f.Concepto)); td.AddCell(Cel(f.Contraparte));
                td.AddCell(Cel(f.Moneda, Element.ALIGN_CENTER)); td.AddCell(Cel(Monto(f.Monto, f.Moneda), Element.ALIGN_RIGHT));
                td.AddCell(Cel(f.Documento));
                var est = new PdfPCell { Padding = 3.5f, BorderColor = Linea, VerticalAlignment = Element.ALIGN_MIDDLE };
                est.AddElement(new Phrase(f.Pagado ? "PAGADO" : "PENDIENTE", new Font(Font.FontFamily.HELVETICA, 6.8f, Font.BOLD, f.Pagado ? Verde : ambar)));
                if (!string.IsNullOrWhiteSpace(f.Detalle))
                    est.AddElement(new Phrase(f.Detalle, new Font(Font.FontFamily.HELVETICA, 6f, Font.NORMAL, Gris)));
                td.AddCell(est);
            }
            if (filas.Count == 0) { var c = Cel("Sin movimientos para estos filtros."); c.Colspan = 10; td.AddCell(c); }
            doc.Add(td);
            doc.Close();
            return ms.ToArray();
        }
    }
}
