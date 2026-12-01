using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AtilsonCargoSpa.Models;

namespace AtilsonCargoSpa.Helpers
{
    /// <summary>
    /// Apuntes de Documental vistos desde fuera de la operación (1-dic-2026): el panel de notas
    /// y el icono con la cantidad en el tablero Documental. Solo lectura.
    /// </summary>
    public static class NotasDocumental
    {
        public sealed record Item(int IdNota, int IdOperacion, int? IdUnidadTecnica, string Categoria, string Titulo,
            string Texto, string Color, string Autor, DateTime? Fecha, string FechaTexto, bool Fijada, bool Archivada,
            string? Editor);

        /// <summary>Mismas categorías del mural de apuntes, en el orden en que se listan.</summary>
        public static readonly (string Clave, string Nombre)[] Categorias =
        {
            ("general", "General"), ("dus", "DUS (primero y legalizado)"), ("ori", "Origen"), ("fit", "Fitosanitario"),
            ("san", "Sanitario"), ("cap", "Captura"), ("coa", "COA"), ("dt", "DT"), ("cod", "CODAUT"), ("cla", "CLAVE"),
            ("nep", "NEPPEX"), ("base", "Documentos Base"), ("instructivo", "Instructivo de embarque"),
            ("capturaaga", "Captura AGA"), ("booking", "Booking ATILSON"), ("guia", "Guía de despacho"),
            ("factura", "Factura de exportación"), ("packing", "Packing list"), ("extra", "Certificado extra / HACCP"),
            ("libreven", "Certificado de libre venta"), ("dhl", "DHL / Courier")
        };

        public static string Nombre(string? categoria) =>
            Categorias.FirstOrDefault(c => string.Equals(c.Clave, categoria, StringComparison.OrdinalIgnoreCase)).Nombre ?? "General";

        /// <summary>Columna del tablero Documental cuyo estado corresponde a la nota; null si es general.</summary>
        public static string? ClaveCertificado(string? categoria) => (categoria ?? "").ToLowerInvariant() switch
        {
            "dus" => "dus", "ori" => "ori", "fit" => "fit", "san" => "san", "cap" => "cap",
            "coa" or "dt" or "cod" or "cla" or "nep" => "sub",
            "base" or "instructivo" or "capturaaga" or "booking" or "guia" or "factura" or "packing" or "extra" or "libreven" or "dhl" => "base",
            _ => null
        };

        public static Item Desde(NotaInternaOperacion n)
        {
            DateTime local = DateTime.SpecifyKind(n.CreadaUtc, DateTimeKind.Utc).ToLocalTime();
            return new Item(n.Id, n.IdOperacion, n.IdUnidadTecnica, n.Categoria, n.Titulo ?? "", n.Texto ?? "",
                string.IsNullOrWhiteSpace(n.Color) ? "amarillo" : n.Color, n.Autor ?? "", local,
                local.ToString("dd-MM-yyyy HH:mm"), n.Fijada && !n.Archivada, n.Archivada, n.EditadaUtc.HasValue ? n.Editor : null);
        }

        /// <summary>Apuntes antiguos guardados dentro de la ficha documental.</summary>
        public static IEnumerable<Item> Anteriores(OperacionesDocumentale d) =>
            NotasInternasLegadas.Extraer(d).Select(a =>
            {
                DateTime? fecha = DateTime.TryParseExact(a.Fecha.Trim(),
                        new[] { "dd/MM/yyyy HH:mm", "dd-MM-yyyy HH:mm", "dd/MM/yyyy, HH:mm", "d/M/yyyy HH:mm", "dd/MM HH:mm" },
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out var f) ? f
                    : DateTime.TryParse(a.Fecha, CultureInfo.GetCultureInfo("es-CL"), DateTimeStyles.None, out var g) ? g : null;
                return new Item(0, d.IdOperacion, d.IdUnidadTecnica, a.Categoria, "", a.Texto, "lila", a.Autor, fecha, a.Fecha, false, false, null);
            });

        /// <summary>Fijadas primero y luego de la más reciente a la más antigua.</summary>
        public static IOrderedEnumerable<Item> Ordenar(IEnumerable<Item> notas) =>
            notas.OrderByDescending(n => n.Fijada).ThenByDescending(n => n.Fecha ?? DateTime.MinValue).ThenByDescending(n => n.IdNota);
    }
}
