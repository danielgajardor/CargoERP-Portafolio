using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AtilsonCargoSpa.Models;
using iTextSharp.text;
using iTextSharp.text.pdf;

namespace AtilsonCargoSpa.Services
{
    /// <summary>
    /// 18-nov-2026: PDF de la confirmación de reserva generado en el servidor, para adjuntarlo al
    /// correo «Enviar booking» (antes el correo salía sin el PDF). Mismos datos que
    /// /Operaciones/ReservaPdf, sin repetir la carga en el equipo («20' DRY STD» y no «20' DRY STD DRY»)
    /// y con los hitos bien rotulados: Stacking IN (apertura), Stacking OUT (cierre) y Corte documental.
    /// </summary>
    public static class ReservaPdfService
    {
        static readonly BaseColor Morado = new(109, 45, 158);
        static readonly BaseColor Oscuro = new(15, 23, 42);
        static readonly BaseColor Gris = new(100, 116, 139);
        static readonly BaseColor Borde = new(226, 232, 240);
        static readonly BaseColor FondoSuave = new(248, 250, 252);
        static readonly BaseColor Rojo = new(220, 38, 38);

        static Font F(float tam, int estilo = Font.NORMAL, BaseColor? color = null) =>
            FontFactory.GetFont(FontFactory.HELVETICA, BaseFont.CP1252, BaseFont.NOT_EMBEDDED, tam, estilo, color ?? Oscuro);

        static string Fh(DateTime? f, string siVacio = "—") => f?.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) ?? siVacio;
        static string Fd(DateTime? f, string siVacio = "POR CONFIRMAR") => f?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? siVacio;
        static string V(string? s, string siVacio = "POR CONFIRMAR") => string.IsNullOrWhiteSpace(s) ? siVacio : s.Trim().ToUpperInvariant();

        public static string NombreArchivo(Operacione op) =>
            "Reserva_BK_" + string.Concat((op.NumeroBooking ?? "SN").Trim().ToUpperInvariant().Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_')) + ".pdf";

        public static byte[] Generar(Operacione op)
        {
            using var ms = new MemoryStream();
            var doc = new Document(PageSize.A4, 36, 36, 34, 34);
            var writer = PdfWriter.GetInstance(doc, ms);
            doc.AddTitle("Confirmación de reserva BK " + V(op.NumeroBooking, "S/N"));
            doc.AddAuthor("Atilson Cargo SpA");
            doc.Open();

            // ── Encabezado
            var head = new PdfPTable(2) { WidthPercentage = 100 };
            head.SetWidths(new float[] { 65, 35 });
            var c1 = new PdfPCell { BackgroundColor = Oscuro, Border = Rectangle.NO_BORDER, Padding = 16 };
            c1.AddElement(new Paragraph("ATILSON CARGO SPA — CONFIRMACIÓN LOGÍSTICA", F(7.5f, Font.BOLD, new BaseColor(203, 213, 225))));
            c1.AddElement(new Paragraph("Confirmación de reserva", F(18, Font.BOLD, BaseColor.WHITE)) { SpacingBefore = 2 });
            var c2 = new PdfPCell { BackgroundColor = Morado, Border = Rectangle.NO_BORDER, Padding = 16, VerticalAlignment = Element.ALIGN_MIDDLE };
            c2.AddElement(new Paragraph("BOOKING", F(7.5f, Font.BOLD, new BaseColor(233, 213, 255))) { Alignment = Element.ALIGN_RIGHT });
            c2.AddElement(new Paragraph("BK " + V(op.NumeroBooking, "S/N"), F(15, Font.BOLD, BaseColor.WHITE)) { Alignment = Element.ALIGN_RIGHT });
            c2.AddElement(new Paragraph("Emitido el " + DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture), F(7.5f, Font.NORMAL, new BaseColor(233, 213, 255))) { Alignment = Element.ALIGN_RIGHT });
            head.AddCell(c1); head.AddCell(c2);
            doc.Add(head);

            // ── Cliente
            string condicion = op.CondicionPago switch { 1 => "PREPAID", 2 => "FULL PREPAID", 3 => "COLLECT", 4 => "FULL COLLECT", 5 => "ELSEWHERE", _ => "POR CONFIRMAR" };
            string cliente = !string.IsNullOrWhiteSpace(op.IdClienteNavigation?.NombreCliente) ? op.IdClienteNavigation!.NombreCliente! : (op.IdClienteNavigation?.RazonSocial ?? "");
            Seccion(doc, "Cliente / exportador");
            Datos(doc, new[]
            {
                ("Cliente", V(cliente, "NO REGISTRADO")),
                ("RUT", V(op.IdClienteNavigation?.Rut, "NO REGISTRADO")),
                ("Término de flete", condicion),
            });

            // ── Itinerario
            Seccion(doc, "Itinerario marítimo");
            Datos(doc, new[]
            {
                ("Puerto origen (POL)", V(op.IdPuertoOrigenNavigation?.NombrePuerto)),
                ("Puerto destino (POD)", V(op.IdPuertoDestinoNavigation?.NombrePuerto)),
                ("Naviera", V(op.IdNavieraNavigation?.NombreNaviera)),
                ("Nave / viaje", V(op.Nave)),
                ("Zarpe estimado (ETD)", Fd(op.EtdPol)),
                ("Arribo estimado (ETA)", Fd(op.EtaPod)),
                ("Transbordo", string.IsNullOrWhiteSpace(op.Transbordo) ? "DIRECTO" : op.Transbordo.Trim().ToUpperInvariant()),
            });

            // ── Hitos
            Seccion(doc, "Fechas clave");
            var hitos = new PdfPTable(op.ElarDate.HasValue ? 4 : 3) { WidthPercentage = 100 };
            void Hito(string titulo, string valor, bool critico)
            {
                var c = new PdfPCell { BorderColor = Borde, BorderWidth = 0.6f, Padding = 9, BackgroundColor = critico ? new BaseColor(254, 242, 242) : FondoSuave };
                c.AddElement(new Paragraph(titulo.ToUpperInvariant(), F(7, Font.BOLD, critico ? Rojo : Gris)) { Alignment = Element.ALIGN_CENTER });
                c.AddElement(new Paragraph(valor, F(10.5f, Font.BOLD, critico ? Rojo : Oscuro)) { Alignment = Element.ALIGN_CENTER, SpacingBefore = 2 });
                hitos.AddCell(c);
            }
            Hito("Stacking IN (apertura)", Fh(op.FechaStacking), false);
            Hito("Stacking OUT (cierre)", Fh(op.LateArrival), true);
            Hito("Corte documental", Fh(op.CutOffMatriz), true);
            if (op.ElarDate.HasValue) Hito("Late arrival extendido (ELAR)", Fh(op.ElarDate), false);
            doc.Add(hitos);

            // ── Unidades
            var tr = (op.OperacionesTerrestres ?? new List<OperacionesTerrestre>()).Where(x => x.Activo != false)
                .OrderBy(x => x.IdUnidadTecnica.HasValue ? 1 : 0).FirstOrDefault();
            Seccion(doc, "Detalle de unidades y equipo");
            Datos(doc, new[]
            {
                ("Tipo de movimiento", "CY / CY"),
                ("Depósito retiro vacíos", V(tr?.DepositoRetiro)),
            });
            var tabla = new PdfPTable(5) { WidthPercentage = 100, SpacingBefore = 6, HeaderRows = 1 };
            tabla.SetWidths(new float[] { 6, 22, 22, 20, 30 });
            foreach (var h in new[] { "#", "Equipo", "N° contenedor", "Condición", "Producto" })
                tabla.AddCell(new PdfPCell(new Phrase(h.ToUpperInvariant(), F(7, Font.BOLD, BaseColor.WHITE))) { BackgroundColor = Oscuro, Padding = 6, BorderColor = Oscuro });
            int pos = 1;
            void Fila(string? tipo, int? idTipoCarga, string? numero, string? condReefer, decimal? temperatura, string? commodity)
            {
                bool reefer = idTipoCarga == 2;
                string cond = reefer
                    ? V(condReefer, "FRESH") + (temperatura.HasValue ? " / " + temperatura.Value.ToString("0.##", CultureInfo.GetCultureInfo("es-CL")) + " °C" : "")
                    : "CARGA SECA";
                var bg = pos % 2 == 0 ? FondoSuave : BaseColor.WHITE;
                foreach (var v in new[] { pos.ToString("00"), CorreoComun.Equipo(tipo, idTipoCarga), V(numero, "POR ASIGNAR"), cond, V(commodity, "NO ESPECIFICADO") })
                    tabla.AddCell(new PdfPCell(new Phrase(v, F(8.5f, Font.BOLD))) { BackgroundColor = bg, Padding = 6, BorderColor = Borde, BorderWidth = 0.5f });
                pos++;
            }
            Fila(op.TipoContenedor, op.IdTipoCarga, op.NumeroContenedor, op.CondicionReefer, op.Temperatura.HasValue ? (decimal?)Convert.ToDecimal(op.Temperatura.Value) : null, op.Commodity);
            foreach (var u in (op.Unidadestecnicas ?? new List<Unidadestecnica>()).OrderBy(u => u.Id))
                Fila(u.TipoContenedor ?? op.TipoContenedor, u.IdTipoCarga ?? op.IdTipoCarga, u.NroContenedor, u.CondicionReefer, u.Temperatura, u.Commodity ?? op.Commodity);
            doc.Add(tabla);

            // ── Reefer
            bool esReefer = op.IdTipoCarga == 2 || (op.Unidadestecnicas ?? new List<Unidadestecnica>()).Any(u => u.IdTipoCarga == 2);
            if (esReefer)
            {
                Seccion(doc, "Condiciones reefer");
                Datos(doc, new[]
                {
                    ("Humedad", op.Humedad.HasValue ? op.Humedad.Value.ToString("0.##", CultureInfo.GetCultureInfo("es-CL")) + " %" : "N/A"),
                    ("Ventilación", op.Ventilacion.HasValue ? op.Ventilacion.Value.ToString("0.##", CultureInfo.GetCultureInfo("es-CL")) + " CBM" : "CERRADA"),
                    ("Atmósfera", op.Atmosfera == "AC" ? "CONTROLADA (AC) · " + V(op.MarcaAc, "POR DEFINIR") : "CONVENCIONAL"),
                });
            }

            var pie = new Paragraph("Documento generado por la plataforma de operaciones de Atilson Cargo SpA. Fechas sujetas a las normas de la naviera. Ante cualquier consulta responda el correo de la reserva.", F(7.5f, Font.NORMAL, Gris))
            { SpacingBefore = 18, Alignment = Element.ALIGN_CENTER };
            doc.Add(pie);
            doc.Close(); // cierra también el writer
            return ms.ToArray();
        }

        static void Seccion(Document doc, string titulo)
        {
            var p = new Paragraph(titulo.ToUpperInvariant(), F(8.5f, Font.BOLD, Morado)) { SpacingBefore = 14, SpacingAfter = 5 };
            doc.Add(p);
        }

        static void Datos(Document doc, IEnumerable<(string Etiqueta, string Valor)> filas)
        {
            var lista = filas.ToList();
            var t = new PdfPTable(4) { WidthPercentage = 100 };
            t.SetWidths(new float[] { 20, 30, 20, 30 });
            for (int i = 0; i < lista.Count; i++)
            {
                var bg = (i / 2) % 2 == 1 ? FondoSuave : BaseColor.WHITE;
                t.AddCell(new PdfPCell(new Phrase(lista[i].Etiqueta, F(8, Font.NORMAL, Gris))) { BackgroundColor = bg, Padding = 6, BorderColor = Borde, BorderWidth = 0.5f });
                t.AddCell(new PdfPCell(new Phrase(lista[i].Valor, F(8.5f, Font.BOLD))) { BackgroundColor = bg, Padding = 6, BorderColor = Borde, BorderWidth = 0.5f });
            }
            if (lista.Count % 2 == 1)
            {
                t.AddCell(new PdfPCell(new Phrase("")) { BorderColor = Borde, BorderWidth = 0.5f });
                t.AddCell(new PdfPCell(new Phrase("")) { BorderColor = Borde, BorderWidth = 0.5f });
            }
            doc.Add(t);
        }
    }
}
