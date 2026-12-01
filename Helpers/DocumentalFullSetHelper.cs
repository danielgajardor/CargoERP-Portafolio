using System;
using System.Collections.Generic;
using System.Linq;
using AtilsonCargoSpa.Models;

namespace AtilsonCargoSpa.Helpers
{
    /// <summary>
    /// Inventario de respaldos reales (originales y adicionales) que constituyen
    /// el Full Set digital. No altera el PDF Full Set recibido ni los estados financieros.
    /// </summary>
    public static class DocumentalFullSetHelper
    {
        public sealed record Archivo(string Categoria, string Documento, string? Numero,
            string Ruta, string? Contenedor, int Slot, bool Adicional, bool Automatico = false);

        /// <summary>El Booking ATILSON no se sube: su PDF lo genera el sistema al pedirlo.</summary>
        public static string RutaBookingAutomatico(int idOperacion) =>
            $"/Operaciones/Detalle/{idOperacion}?handler=BookingAtilsonPdf";

        public static List<Archivo> Construir(Operacione op, IEnumerable<DocumentoAdicionalOperacion>? adicionales)
        {
            var items = new List<Archivo>();
            foreach (var d in (op.OperacionesDocumentales ?? new List<OperacionesDocumentale>()).OrderBy(x => x.IdUnidadTecnica))
            {
                string? unidad = d.IdUnidadTecnica.HasValue
                    ? op.Unidadestecnicas?.FirstOrDefault(x => x.Id == d.IdUnidadTecnica.Value)?.NroContenedor
                       ?? "U" + d.IdUnidadTecnica
                    : null;
                void Poner(string categoria, string titulo, string? numero, string? ruta, int slot=1)
                {
                    if (string.IsNullOrWhiteSpace(ruta)) return;
                    items.Add(new Archivo(categoria, titulo, numero, ruta, unidad, slot, false));
                }
                Poner("Embarque", "Booking ATILSON", d.BookingAtilson, d.RutaBookingAtilson);
                Poner("Embarque", "Factura comercial", d.FacturaExportacion, d.RutaFactura);
                bool packingEnInstructivo = PackingInstructivo.Incluido(d);
                if (!packingEnInstructivo) Poner("Embarque", "Packing list", null, d.RutaPacking);
                Poner("Embarque", "Guía despacho", d.NumGuiaDespacho ?? d.GuiaDespacho, d.RutaGuia);
                Poner("Embarque", packingEnInstructivo ? "Instructivo + Packing list" : "Instructivo", d.InstructivoCliente, d.RutaInstructivo);
                Poner("Embarque", "Matriz", d.NumeroBL, d.EvidenciaMatriz);
                Poner("Embarque", "Bill of Lading", d.NumeroBL, d.RutaBL);
                Poner("Origen", "Origen / TLC", d.RemisionOrigen1, d.EvidenciaOrigen1,1);
                Poner("Origen", "Origen / TLC", d.RemisionOrigen2, d.EvidenciaOrigen2,2);
                Poner("Origen", "Origen / TLC", d.NumOri3, d.EvidenciaOrigen3,3);
                Poner("Origen", "Origen / TLC", d.NumOri4, d.EvidenciaOrigen4,4);
                Poner("SAG", "Fitosanitario", d.CertFitosanitario, d.EvidenciaFito1,1);
                Poner("SAG", "Fitosanitario", d.NumFit2, d.EvidenciaFito2,2);
                Poner("SAG", "Fitosanitario", d.NumFit3, d.EvidenciaFito3,3);
                Poner("SAG", "Fitosanitario", d.NumFit4, d.EvidenciaFito4,4);
                Poner("Sernapesca", "Sanitario", d.CertSanitario, d.EvidenciaSanitario1,1);
                Poner("Sernapesca", "Sanitario", d.NumSan2, d.EvidenciaSanitario2,2);
                Poner("Sernapesca", "Sanitario", d.NumSan3, d.EvidenciaSanitario3,3);
                Poner("Sernapesca", "Sanitario", d.NumSan4, d.EvidenciaSanitario4,4);
                Poner("Sernapesca", "Captura", d.NumCap1, d.EvidenciaCap1,1);
                Poner("Sernapesca", "Captura", d.NumCap2, d.EvidenciaCap2,2);
                Poner("Sernapesca", "Captura", d.NumCap3, d.EvidenciaCap3,3);
                Poner("Sernapesca", "Captura", d.NumCap4, d.EvidenciaCap4,4);
                Poner("Sernapesca", "COA", d.NumCoa1, d.EvidenciaCoa1);
                Poner("Sernapesca", "DT", d.NumDt1, d.EvidenciaDt1);
                Poner("Sernapesca", "CODAUT", d.NumCod1, d.EvidenciaCod1);
                Poner("Sernapesca", "CLAVE", d.NumCla1, d.EvidenciaCla1);
                Poner("Sernapesca", "NEPPEX", d.NumNep1, d.EvidenciaNep1);
                Poner("Documentación extra", "Captura AGA", d.NumCapturaAga, d.RutaCapturaAga);
                Poner("Documentación extra", "Libre venta", null, d.RutaLibreVenta);
                Poner("Documentación extra", "Certificado extra", d.CertExtra, d.RutaCertExtra);
                Poner("Documentación extra", "DHL / Courier", d.TrackingDhl, d.RutaDhl);
                Poner("Documentación extra", "Full Set (archivo único)", d.NumFullSet, d.RutaFullSet);
            }
            if (!string.IsNullOrWhiteSpace(op.NumeroBooking) &&
                !(op.OperacionesDocumentales ?? new List<OperacionesDocumentale>()).Any(d => !string.IsNullOrWhiteSpace(d.RutaBookingAtilson)))
                items.Add(new Archivo("Embarque", "Booking ATILSON", op.NumeroBooking, RutaBookingAutomatico(op.Id), null, 1, false, true));
            var catalogo = new Dictionary<string, (string Grupo, string Nombre)>(StringComparer.OrdinalIgnoreCase)
            {
                ["ori"]=("Origen","Origen / TLC"), ["fit"]=("SAG","Fitosanitario"),
                ["san"]=("Sernapesca","Sanitario"), ["cap"]=("Sernapesca","Captura"),
                ["coa"]=("Sernapesca","COA"), ["dt"]=("Sernapesca","DT"),
                ["cod"]=("Sernapesca","CODAUT"), ["cla"]=("Sernapesca","CLAVE"), ["nep"]=("Sernapesca","NEPPEX"),
                ["factura"]=("Embarque","Factura"), ["packing"]=("Embarque","Packing list"),
                ["guia"]=("Embarque","Guía despacho"), ["instructivo"]=("Embarque","Instructivo"),
                ["bl"]=("Embarque","B/L"), ["booking"]=("Embarque","Booking ATILSON"),
                ["capturaaga"]=("Documentación extra","Captura agencia"), ["extra"]=("Documentación extra","Certificado extra"),
                ["libreven"]=("Documentación extra","Libre venta"), ["fullset"]=("Documentación extra","Full Set (archivo único)"),
                ["dhl"]=("Documentación extra","DHL / Courier"),
                ["dus-legalizado"]=("Aduana","DUS · legalizado")
            };
            foreach (var x in adicionales ?? Array.Empty<DocumentoAdicionalOperacion>())
            {
                // Los registros de actividad (envíos, trazabilidad, respaldo de matriz) y el primer
                // DUS no forman parte del Full Set.
                if (EventosDocumentales.EsInterno(x.ClaveDocumento)) continue;
                var info = catalogo.TryGetValue(x.ClaveDocumento, out var i) ? i : ("Documentación extra", x.ClaveDocumento);
                string? unidad = x.IdUnidadTecnica.HasValue
                    ? op.Unidadestecnicas?.FirstOrDefault(c => c.Id == x.IdUnidadTecnica.Value)?.NroContenedor
                       ?? "U" + x.IdUnidadTecnica
                    : null;
                if (!string.IsNullOrWhiteSpace(x.RutaArchivo))
                    items.Add(new Archivo(info.Item1, info.Item2, x.Numero,
                        x.RutaArchivo, unidad, x.SlotDocumento, true));
            }
            return items.OrderBy(x => x.Categoria).ThenBy(x => x.Documento)
                .ThenBy(x => x.Contenedor).ThenBy(x => x.Slot).ThenBy(x => x.Adicional).ToList();
        }
    }
}
