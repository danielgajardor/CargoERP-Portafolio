using System;
using System.Collections.Generic;
using System.Linq;
using AtilsonCargoSpa.Models;
using AtilsonCargoSpa.Services;

namespace AtilsonCargoSpa.Helpers
{
    /// <summary>
    /// 20-nov-2026: un solo criterio para el avance de una operación, para que los hitos (reloj →
    /// check verde) y los porcentajes digan lo mismo en el Detalle y en el portal del cliente.
    /// Un hito queda «hecho» por un registro real (zarpe efectivo, llegada a planta, matriz enviada,
    /// estado del workflow…), no porque su fecha estimada ya pasó; si la fecha pasó sin registro,
    /// queda «por confirmar» (reloj de arena). El avance del viaje parte con el zarpe confirmado
    /// y llega a 100 % solo con el arribo confirmado.
    /// </summary>
    public static class AvanceOperacionHelper
    {
        private static bool EnOMasAlla(Operacione op, string estado)
        {
            int actual = CicloNave.PosicionEstado(op.EstadoWorkflow), meta = CicloNave.PosicionEstado(estado);
            return actual >= 0 && meta >= 0 && actual >= meta;
        }

        public static OperacionesTerrestre? TerrestrePrincipal(Operacione op) =>
            op.OperacionesTerrestres?.FirstOrDefault(x => x.IdUnidadTecnica == null) ?? op.OperacionesTerrestres?.FirstOrDefault();

        public static bool EnPlanta(Operacione op) { var t = TerrestrePrincipal(op); return t?.LlegadaPlanta != null || t?.SalidaPlanta != null || EnOMasAlla(op, "ARRIBADO A PLANTA"); }
        public static bool SalioDePlanta(Operacione op) { var t = TerrestrePrincipal(op); return t?.SalidaPlanta != null || EnOMasAlla(op, "SALIDA DE PLANTA"); }
        public static bool EnPuerto(Operacione op) { var t = TerrestrePrincipal(op); return t?.LlegadaPuerto != null || op.ContenedorIngresado || EnOMasAlla(op, "EN PUERTO"); }
        public static bool Zarpo(Operacione op) => op.EtdReal != null || EnOMasAlla(op, "ZARPE");
        public static bool Arribo(Operacione op) => op.EtaReal != null || EnOMasAlla(op, "ARRIBADO");
        public static bool MatrizEnviada(Operacione op)
        {
            var d = OperacionesPanelEstado.Principal(op);
            return d != null && (d.MatrizPresentada || !string.IsNullOrWhiteSpace(d.EvidenciaMatriz) || !string.IsNullOrWhiteSpace(d.NumeroBL));
        }

        /// <summary>Avance del viaje (0–100): 0 hasta el zarpe confirmado, 100 solo con el arribo confirmado.</summary>
        public static int Viaje(Operacione op, bool cerrada, DateTime ahora)
        {
            if (cerrada || Arribo(op)) return 100;
            if (!Zarpo(op)) return 0;
            DateTime? ini = op.EtdReal ?? op.EtdPol;
            DateTime? fin = op.EtaPod;
            if (ini == null || fin == null || fin <= ini) return 50;
            double p = (ahora - ini.Value).TotalHours / (fin.Value - ini.Value).TotalHours * 100;
            return (int)Math.Clamp(Math.Round(p), 1, 99);
        }

        public enum EstadoHito { Hecho, PorConfirmar, Proximo, Futuro, SinFecha }
        public sealed record Hito(string Etiqueta, DateTime? Fecha, string Icono, EstadoHito Estado, string Ayuda);

        /// <summary>Línea de tiempo del Detalle con el estado real de cada hito.</summary>
        public static List<Hito> Hitos(Operacione op, bool reqTerrestre, bool reqMaritimo, bool esImpo, DateTime ahora)
        {
            var t = TerrestrePrincipal(op);
            var crudos = new List<(string Etiqueta, DateTime? Fecha, string Icono, bool? Evidencia, string AyudaHecho, string AyudaFalta)>();
            // Evidencia: true = hecho; false = requiere registro; null = hito de calendario (se cumple con la fecha).
            if (reqTerrestre && !esImpo)
                crudos.Add(("Presentación planta", t?.FechaCarga, "bi-truck", EnPlanta(op), "Llegada a planta registrada", "Falta registrar la llegada a planta"));
            if (reqMaritimo)
            {
                crudos.Add(("Stacking IN", op.FechaStacking, "bi-door-open", null, "Stacking abierto", ""));
                crudos.Add(("Cut-off matriz", op.CutOffMatriz, "bi-file-earmark-text", MatrizEnviada(op), "Matriz enviada", "Falta enviar la matriz / B/L"));
                if (op.LateArrival.HasValue)
                    crudos.Add(("Stacking OUT / LAR", op.LateArrival, "bi-door-closed", EnPuerto(op), "Contenedor ingresado al puerto", "Falta registrar el ingreso al puerto"));
                if (op.ElarDate.HasValue)
                    crudos.Add(("ELAR", op.ElarDate, "bi-clock-fill", null, "Plazo ELAR cumplido", ""));
                crudos.Add(("Zarpe (ETD)", op.EtdReal ?? op.EtdPol, "bi-water", Zarpo(op), "Zarpe confirmado", "Falta confirmar el zarpe (Zarpe Real)"));
                crudos.Add(("Arribo (ETA)", op.EtaReal ?? op.EtaPod, "bi-geo-alt", Arribo(op), "Arribo confirmado", "Falta confirmar el arribo (Arribo Efectivo)"));
            }
            if (reqTerrestre && esImpo)
                crudos.Add(("Entrega planta", t?.FechaCarga, "bi-truck", EnPlanta(op), "Entrega en planta registrada", "Falta registrar la llegada a planta"));

            // Monótono: si un hito posterior con registro está hecho, los anteriores también.
            int ultimoHecho = crudos.FindLastIndex(h => h.Evidencia == true);
            var hitos = new List<Hito>();
            bool proximoAsignado = false;
            for (int i = 0; i < crudos.Count; i++)
            {
                var h = crudos[i];
                bool hecho = h.Evidencia == true || i < ultimoHecho || (h.Evidencia == null && h.Fecha.HasValue && h.Fecha.Value <= ahora);
                EstadoHito estado;
                string ayuda;
                if (hecho) { estado = EstadoHito.Hecho; ayuda = h.Evidencia == true ? h.AyudaHecho : (h.Evidencia == null ? h.AyudaHecho : "Cumplido (hay hitos posteriores confirmados)"); }
                else if (!h.Fecha.HasValue) { estado = EstadoHito.SinFecha; ayuda = "Sin fecha registrada"; }
                else if (h.Fecha.Value <= ahora) { estado = EstadoHito.PorConfirmar; ayuda = h.AyudaFalta; }
                else if (!proximoAsignado) { estado = EstadoHito.Proximo; ayuda = "Próximo hito"; proximoAsignado = true; }
                else { estado = EstadoHito.Futuro; ayuda = "Programado"; }
                hitos.Add(new Hito(h.Etiqueta, h.Fecha, h.Icono, estado, ayuda));
            }
            return hitos;
        }

        /// <summary>
        /// Avance documental (0–100) con los mismos estados de la lista de certificados y de la vista
        /// Documental: aprobado/listo = 1, enviado o por aprobar = ½, falta o rechazado = 0. Solo cuentan
        /// los que aplican (Origen en exportación, Fito con SAG, Sanitario y Captura con Sernapesca).
        /// </summary>
        public static (int Pct, bool Completo) Documental(Operacione op, bool esImpo)
        {
            var certs = PanelServicioHelper.CertificadosDe(op)
                .Where(c => c.Clave is "dus" or "fit" or "san" or "cap" || (c.Clave == "ori" && !esImpo))
                .Where(c => c.Estado.Clase != "neutral")
                .ToList();
            if (certs.Count == 0) return (0, false);
            double suma = certs.Sum(c => c.Estado.Clase switch { "ok" => 1.0, "warning" => 0.5, _ => 0.0 });
            int pct = (int)Math.Round(suma * 100 / certs.Count);
            bool completo = certs.All(c => c.Estado.Clase == "ok");
            return (completo ? 100 : Math.Min(pct, 99), completo);
        }
    }
}
