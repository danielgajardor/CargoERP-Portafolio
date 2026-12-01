using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AtilsonCargoSpa.Models;
using AtilsonCargoSpa.Services;

namespace AtilsonCargoSpa.Helpers
{
    /// <summary>
    /// Centro de la operación (30-nov): qué falta, qué vence y a dónde ir. Se calcula solo con lo
    /// que ya está guardado; no modifica datos ni reemplaza las alertas del Main Board.
    /// </summary>
    public static class AsistenteDetalle
    {
        public enum Nivel { Urgente = 0, Atencion = 1, Pendiente = 2 }

        /// <summary>
        /// Pestana: id de la pestaña del Detalle. Ancla: selector del campo o bloque a destacar,
        /// o «doc:seccion» para abrir una sección de la ficha documental.
        /// </summary>
        public sealed record Aviso(string Clave, Nivel Nivel, string Titulo, string Detalle, string Pestana, string Ancla = "", string Icono = "bi-dot");

        public sealed record Plazo(string Etiqueta, DateTime Fecha, string Icono, string Estado, string Pestana);

        public sealed record Resumen(List<Aviso> Avisos, List<Plazo> Plazos);

        private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-CL");
        private static bool Vacio(string? v) => string.IsNullOrWhiteSpace(v) || v.Trim() == "-";
        private static string Fecha(DateTime f) => f.TimeOfDay == TimeSpan.Zero ? f.ToString("dd MMM", Es) : f.ToString("dd MMM, HH:mm", Es);
        private static string Lista(List<string> faltan) =>
            faltan.Count <= 1 ? string.Concat(faltan) : string.Join(", ", faltan.Take(faltan.Count - 1)) + " y " + faltan[^1];

        public static Resumen Evaluar(Operacione op, bool reqMaritimo, bool reqTerrestre, bool reqDocumental, bool cerrada,
            IEnumerable<string> tarifasPendientes, IEnumerable<DocumentoAdicionalOperacion> documentos, DateTime ahora)
        {
            var avisos = new List<Aviso>();
            var plazos = new List<Plazo>();
            if (cerrada) return new Resumen(avisos, plazos);

            bool esImpo = new[] { 8, 9, 10, 11, 12, 13, 14 }.Contains(op.IdTipoServicio ?? 0);
            bool zarpo = AvanceOperacionHelper.Zarpo(op);
            bool arribo = AvanceOperacionHelper.Arribo(op);
            bool enPuerto = AvanceOperacionHelper.EnPuerto(op);

            Plazos(op, reqMaritimo, reqTerrestre, esImpo, ahora, plazos);

            if (TraspasoFinanzas.EstaFinalizada(op))
            {
                if (reqMaritimo && !arribo && op.EtaPod.HasValue && op.EtaPod.Value.Date < ahora.Date)
                    avisos.Add(new("arribo", Nivel.Atencion, "Falta confirmar el arribo",
                        $"La ETA era el {Fecha(op.EtaPod.Value)}. Con la tarea finalizada se registra en el Main Board o en Itinerarios.",
                        "#det-maritimo", "", "bi-geo-alt"));
                return new Resumen(avisos, plazos);
            }

            // ---------------------------------------------------------------- generales
            var roleos = op.RoleosCancelaciones?.ToList() ?? new List<RoleoCancelacion>();
            if (roleos.Any(r => r.SolicitadoPorCliente && !r.Atendido))
                avisos.Add(new("roleo-cliente", Nivel.Urgente, "El cliente pidió un roleo o cancelación",
                    "Hay una solicitud del cliente sin atender.", "#det-maritimo", "[data-hub-sec=roleo]", "bi-person-exclamation"));
            if (roleos.Any(r => r.DatosNuevosPendientes))
                avisos.Add(new("roleo-itinerario", Nivel.Urgente, "Roleo sin nuevo itinerario",
                    "Confirma la nueva nave y sus fechas.", "#det-maritimo", "[data-hub-sec=roleo]", "bi-arrow-repeat"));
            if (roleos.Any(r => r.PenalidadConfirmada == "POR_DETERMINAR"))
                avisos.Add(new("roleo-penalidad", Nivel.Atencion, "Penalidad del roleo por definir",
                    "Indica si corresponde cobrar penalidad.", "#det-maritimo", "[data-hub-sec=roleo]", "bi-cash-coin"));

            var tarifas = tarifasPendientes?.ToList() ?? new List<string>();
            if (tarifas.Count > 0)
                avisos.Add(new("tarifa", Nivel.Atencion, "Tarifa pendiente de Comercial",
                    $"Falta el valor de {Lista(tarifas)}. Puedes seguir trabajando mientras tanto.",
                    reqMaritimo ? "#det-maritimo" : "#det-gate", reqMaritimo ? "[data-hub-sec=condiciones]" : "", "bi-tag"));

            if (op.SolicitudesDesbloqueos?.Any(s => s.Estado == "PENDIENTE") == true)
                avisos.Add(new("desbloqueo", Nivel.Pendiente, "Desbloqueo solicitado a Finanzas",
                    "Está esperando respuesta.", reqDocumental ? "#det-documental" : "#det-gate", "", "bi-unlock"));

            if (reqMaritimo) Maritimo(op, esImpo, zarpo, arribo, enPuerto, ahora, avisos);
            if (reqTerrestre && !zarpo) Transporte(op, enPuerto, ahora, avisos);
            if (reqDocumental) Documental(op, reqTerrestre, esImpo, zarpo, documentos ?? Enumerable.Empty<DocumentoAdicionalOperacion>(), ahora, avisos);
            if (reqMaritimo || reqTerrestre) Gate(op, avisos);

            var principal = OperacionesPanelEstado.Principal(op);
            if (principal?.AplicaCourier == true && Vacio(principal.TrackingCourier))
                avisos.Add(new("courier", Nivel.Pendiente, "Courier sin tracking",
                    "Registra el número de seguimiento cuando lo tengas.", "#det-courier", "[name='docUpdates.TrackingCourier']", "bi-send"));

            return new Resumen(avisos.OrderBy(a => a.Nivel).ToList(), plazos);
        }

        private static void Plazos(Operacione op, bool reqMaritimo, bool reqTerrestre, bool esImpo, DateTime ahora, List<Plazo> plazos)
        {
            foreach (var h in AvanceOperacionHelper.Hitos(op, reqTerrestre, reqMaritimo, esImpo, ahora))
            {
                if (!h.Fecha.HasValue || h.Estado is AvanceOperacionHelper.EstadoHito.Hecho or AvanceOperacionHelper.EstadoHito.SinFecha) continue;
                double horas = (h.Fecha.Value - ahora).TotalHours;
                string estado = horas < 0 ? "past" : horas <= 24 ? "crit" : horas <= 72 ? "warn" : "ok";
                string pestana = h.Etiqueta.Contains("planta", StringComparison.OrdinalIgnoreCase) ? "#det-transporte"
                    : h.Etiqueta.Contains("matriz", StringComparison.OrdinalIgnoreCase) ? "#det-matriz-bl"
                    : h.Etiqueta.Contains("LAR", StringComparison.Ordinal) ? "#det-lar" : "#det-maritimo";
                plazos.Add(new Plazo(h.Etiqueta, h.Fecha.Value, h.Icono, estado, pestana));
            }
            plazos.Sort((a, b) => a.Fecha.CompareTo(b.Fecha));
        }

        private static void Maritimo(Operacione op, bool esImpo, bool zarpo, bool arribo, bool enPuerto, DateTime ahora, List<Aviso> avisos)
        {
            var faltan = new List<string>();
            string ancla = "";
            void Falta(bool falta, string nombre, string campo)
            {
                if (!falta) return;
                faltan.Add(nombre);
                if (ancla == "") ancla = campo;
            }
            Falta(Vacio(op.Nave), "nave", "[name=IdNaviera]");
            Falta(!op.IdPuertoOrigen.HasValue, "puerto de origen", "[name=IdPuertoOrigen]");
            Falta(!op.IdPuertoDestino.HasValue, "puerto de destino", "[name=IdPuertoDestino]");
            Falta(!op.EtdPol.HasValue, "ETD", "[name=EtdPol]");
            Falta(!op.EtaPod.HasValue, "ETA", "[name=EtaPod]");
            Falta(!op.FechaStacking.HasValue && !esImpo, "stacking", "[name=FechaStacking]");
            Falta(!op.CutOffMatriz.HasValue && !esImpo, "cut-off matriz", "[name=CutOffMatriz]");
            if (faltan.Count > 0 && !zarpo)
                avisos.Add(new("itinerario", Nivel.Pendiente, "Itinerario incompleto", $"Falta completar: {Lista(faltan)}.", "#det-maritimo", ancla, "bi-calendar-plus"));

            var d = OperacionesPanelEstado.Principal(op);
            var matriz = OperacionesPanelEstado.EstadoMatriz(d);
            if (matriz.Texto.StartsWith("Rechazado", StringComparison.OrdinalIgnoreCase))
                avisos.Add(new("bl-cambios", Nivel.Urgente, "B/L con observaciones", "Revisa los cambios solicitados y envía la versión corregida.",
                    "#det-matriz-bl", "", "bi-file-earmark-x"));
            else if (!esImpo && !zarpo && op.CutOffMatriz.HasValue && !AvanceOperacionHelper.MatrizEnviada(op))
            {
                var resto = op.CutOffMatriz.Value - ahora;
                if (resto.TotalHours < 0)
                    avisos.Add(new("cutoff", Nivel.Urgente, "Cut-off de matriz vencido", $"Venció el {Fecha(op.CutOffMatriz.Value)} y no hay matriz registrada.",
                        "#det-matriz-bl", "", "bi-alarm"));
                else if (resto.TotalDays <= 5)
                    avisos.Add(new("cutoff", resto.TotalHours <= 48 ? Nivel.Urgente : Nivel.Atencion, "Enviar la matriz antes del cut-off",
                        $"Vence el {Fecha(op.CutOffMatriz.Value)}.", "#det-matriz-bl", "", "bi-alarm"));
            }

            if (!esImpo && !zarpo && !enPuerto && op.LateArrival.HasValue)
            {
                var resto = op.LateArrival.Value - ahora;
                if (resto.TotalHours < 0)
                    avisos.Add(new("stacking", Nivel.Urgente, "Falta registrar el ingreso a puerto", $"El plazo de ingreso fue el {Fecha(op.LateArrival.Value)}.",
                        "#det-lar", "[name=LlegadaPuertoReal]", "bi-door-closed"));
                else if (resto.TotalHours <= 48)
                    avisos.Add(new("stacking", Nivel.Atencion, "Cierre de ingreso a puerto próximo", $"Cierra el {Fecha(op.LateArrival.Value)}.",
                        "#det-lar", "", "bi-door-closed"));
            }
            if (!zarpo && string.Equals(op.EstadoLar, "SOLICITADO LAR", StringComparison.OrdinalIgnoreCase))
                avisos.Add(new("lar", Nivel.Atencion, "LAR solicitado sin autorización", "Actualiza el estado cuando la naviera responda.",
                    "#det-lar", "[name=EstadoLar]", "bi-clock-history"));

            if (!zarpo && op.EtdPol.HasValue && op.EtdPol.Value.Date < ahora.Date)
                avisos.Add(new("zarpe", Nivel.Urgente, "Confirmar el zarpe", $"La ETD era el {Fecha(op.EtdPol.Value)}. Registra el Zarpe Real.",
                    "#det-maritimo", "[name=EtdReal]", "bi-water"));
            if (!arribo && op.EtaPod.HasValue && op.EtaPod.Value.Date < ahora.Date)
                avisos.Add(new("arribo", Nivel.Atencion, "Confirmar el arribo", $"La ETA era el {Fecha(op.EtaPod.Value)}. Registra el Arribo Efectivo.",
                    "#det-maritimo", "[name=EtaReal]", "bi-geo-alt"));

            if (!string.IsNullOrWhiteSpace(op.Transbordo))
            {
                var estado = TransbordoHelpers.EstadoTransbordo(op.GestionTransbordo);
                if (estado == "VENCIDO" || estado == "CRITICO")
                    avisos.Add(new("transbordo", estado == "VENCIDO" ? Nivel.Urgente : Nivel.Atencion,
                        estado == "VENCIDO" ? "Transbordo con plazo vencido" : "Transbordo por vencer",
                        "Confirma la nueva nave de conexión.", "#det-maritimo", "[name=NuevaNaveConfirmada]", "bi-arrow-left-right"));
            }
        }

        private static void Transporte(Operacione op, bool enPuerto, DateTime ahora, List<Aviso> avisos)
        {
            if (enPuerto) return;
            var terrestres = op.OperacionesTerrestres?.ToList() ?? new List<OperacionesTerrestre>();
            var filas = new List<(string Sufijo, string Nombre, OperacionesTerrestre? T, string? Contenedor, string? Sello)>
            {
                (op.Id.ToString(), ContenedorEtiquetaHelper.Etiqueta(op.NumeroContenedor, 1),
                    terrestres.FirstOrDefault(x => x.IdUnidadTecnica == null), op.NumeroContenedor, op.NumeroSello)
            };
            foreach (var u in (op.Unidadestecnicas ?? new List<Unidadestecnica>()).OrderBy(x => x.Id))
                filas.Add(("u" + u.Id, ContenedorEtiquetaHelper.Etiqueta(u.NroContenedor, filas.Count + 1),
                    terrestres.FirstOrDefault(x => x.IdUnidadTecnica == u.Id), u.NroContenedor, u.NumeroSello));

            bool varios = filas.Count > 1;
            foreach (var f in filas)
            {
                string raiz = "#ter-cont-det-" + f.Sufijo;
                string sufijo = varios ? $" · {f.Nombre}" : "";
                var faltan = new List<string>();
                string ancla = "";
                void Falta(bool falta, string nombre, string campo)
                {
                    if (!falta) return;
                    faltan.Add(nombre);
                    if (ancla == "") ancla = $"{raiz} [name={campo}]";
                }
                Falta(Vacio(f.T?.EmpresaTransporte), "empresa de transporte", "EmpresaTransporte");
                Falta(Vacio(f.T?.NombreConductor), "conductor", "NombreConductor");
                Falta(Vacio(f.T?.Patente), "patente", "Patente");
                Falta(!(f.T?.FechaCarga).HasValue, "fecha de carga", "FechaCarga");

                var carga = f.T?.FechaCarga;
                bool cerca = carga.HasValue && carga.Value > ahora && (carga.Value - ahora).TotalHours <= 48;
                bool pasada = carga.HasValue && carga.Value <= ahora;
                if (faltan.Count > 0)
                    avisos.Add(new("transporte-" + f.Sufijo, cerca || pasada ? Nivel.Urgente : Nivel.Pendiente, "Completar transporte" + sufijo,
                        $"Falta completar: {Lista(faltan)}." + (cerca ? $" La carga es el {Fecha(carga!.Value)}." : ""), "#det-transporte", ancla, "bi-truck"));

                if (pasada && f.T?.LlegadaPlanta == null && f.T?.SalidaPlanta == null && !AvanceOperacionHelper.SalioDePlanta(op))
                    avisos.Add(new("planta-" + f.Sufijo, Nivel.Atencion, "Registrar la llegada a planta" + sufijo,
                        $"La presentación era el {Fecha(carga!.Value)}.", "#det-transporte", $"{raiz} [data-hub-sec=ruta]", "bi-building"));

                if ((cerca || pasada) && (Vacio(f.Contenedor) || Vacio(f.Sello)))
                    avisos.Add(new("contenedor-" + f.Sufijo, Nivel.Atencion, "Registrar contenedor y sello" + sufijo,
                        "Se necesitan para la asignación completa al cliente.", "#det-transporte", $"{raiz} [name=NumeroContenedor]", "bi-box-seam"));
            }

            var correos = PanelServicioHelper.CorreosTransporte(op);
            var principal = AvanceOperacionHelper.TerrestrePrincipal(op);
            if (!correos.Solicitud.Enviado && !Vacio(principal?.EmpresaTransporte) && Vacio(principal?.NombreConductor))
                avisos.Add(new("correo-solicitud", Nivel.Pendiente, "Enviar la solicitud al transportista",
                    "Hay empresa asignada y aún no consta el correo de solicitud.", "#det-transporte", $"#ter-cont-det-{op.Id} [data-hub-sec=solicitud]", "bi-envelope"));
            else if (!correos.Final.Enviado && !Vacio(principal?.NombreConductor) && !Vacio(op.NumeroContenedor) && !Vacio(op.NumeroSello))
                avisos.Add(new("correo-final", Nivel.Pendiente, "Enviar la asignación completa al cliente",
                    "Ya están el conductor, el contenedor y el sello.", "#det-transporte", $"#ter-cont-det-{op.Id} [data-hub-sec=final]", "bi-envelope-check"));
        }

        private static void Documental(Operacione op, bool reqTerrestre, bool esImpo, bool zarpo,
            IEnumerable<DocumentoAdicionalOperacion> documentos, DateTime ahora, List<Aviso> avisos)
        {
            var d = OperacionesPanelEstado.Principal(op);

            if (!reqTerrestre && !zarpo)
            {
                var faltan = new List<string>();
                if (Vacio(op.NumeroContenedor)) faltan.Add("N° de contenedor");
                if (!op.Tara.HasValue) faltan.Add("tara");
                if (Vacio(op.NumeroSello)) faltan.Add("N° de sello");
                if (faltan.Count > 0)
                    avisos.Add(new("datos-contenedor", Nivel.Pendiente, "Datos del contenedor", $"Falta completar: {Lista(faltan)}.",
                        "#det-documental", ".doc-contenedor", "bi-box-seam"));
            }

            if (d?.IdAgenciaAduana == null && Vacio(d?.AgenciaAduana))
            {
                avisos.Add(new("agencia", Nivel.Atencion, "Seleccionar la agencia de aduana",
                    "Es el primer paso: habilita los trámites documentales.", "#det-documental", "doc:aduana", "bi-building-check"));
                return;
            }

            // DUS: lo pendiente es el envío del legalizado (el primer DUS no se envía).
            DocumentoAdicionalOperacion? Ultimo(string clave) => documentos
                .Where(x => x.IdUnidadTecnica == d?.IdUnidadTecnica && x.ClaveDocumento == clave)
                .OrderByDescending(x => x.FechaRegistro).FirstOrDefault();
            var legal = Ultimo("dus-legalizado");
            var envio = Ultimo("dus-envio");
            bool faltaLegalizado = Vacio(d?.Din) && !Vacio(d?.DusDin) && Ultimo("dus-primer") != null
                && (legal == null || envio == null || envio.FechaRegistro < legal.FechaRegistro);
            if (faltaLegalizado)
                avisos.Add(new("dus-legalizado", zarpo ? Nivel.Atencion : Nivel.Pendiente, "Falta enviar el DUS legalizado",
                    legal == null ? "Adjunta el legalizado y envíalo." : "El legalizado está adjunto: falta enviarlo.",
                    "#det-documental", "doc:aduana", "bi-send-exclamation"));

            bool urgente = !zarpo && op.CutOffMatriz.HasValue && (op.CutOffMatriz.Value - ahora).TotalHours <= 48;
            var secciones = new Dictionary<string, string> { ["dus"] = "aduana", ["ori"] = "origen", ["fit"] = "fito", ["san"] = "sani", ["cap"] = "cap" };
            foreach (var c in PanelServicioHelper.CertificadosDe(op))
            {
                if (!secciones.TryGetValue(c.Clave, out var seccion)) continue;
                if (c.Clave == "ori" && esImpo) continue;
                if (c.Clave == "dus" && faltaLegalizado) continue;
                bool rechazado = c.Estado.Texto.StartsWith("Rechazado", StringComparison.OrdinalIgnoreCase);
                if (c.Estado.Clase == "danger")
                    avisos.Add(new("cert-" + c.Clave, rechazado ? Nivel.Urgente : urgente ? Nivel.Atencion : Nivel.Pendiente,
                        $"{c.Nombre}: {c.Estado.Texto.ToLower(Es)}", c.Estado.Detalle, "#det-documental", "doc:" + seccion,
                        rechazado ? "bi-x-octagon" : "bi-file-earmark-plus"));
                else if (c.Estado.Clase == "warning")
                    avisos.Add(new("cert-" + c.Clave, Nivel.Pendiente, $"{c.Nombre}: {c.Estado.Texto.ToLower(Es)}", c.Estado.Detalle,
                        "#det-documental", "doc:" + seccion, "bi-hourglass-split"));
            }

            if (zarpo)
            {
                var fullSet = PanelServicioHelper.FullSet(op);
                if (fullSet.Clase == "warning")
                    avisos.Add(new("fullset", Nivel.Atencion, "Enviar el Full Set", fullSet.Detalle, "#det-documental", "doc:fullset", "bi-envelope-paper"));
            }
        }

        private static void Gate(Operacione op, List<Aviso> avisos)
        {
            bool directo = op.GestionaGate == "Cliente gestiona directo";
            var faltan = new List<string>();
            string ancla = "";
            if (Vacio(op.TipoGate)) { faltan.Add("tipo de Gate"); ancla = "[name=TipoGate]"; }
            if (Vacio(op.GestionaGate)) { faltan.Add("quién lo gestiona"); if (ancla == "") ancla = "[name=GestionaGate]"; }
            else if (!directo && Vacio(op.PagoGate)) { faltan.Add("el pago"); if (ancla == "") ancla = "[name=PagoGate]"; }
            if (faltan.Count > 0)
                avisos.Add(new("gate", Nivel.Pendiente, "Completar el Gate", $"Falta completar: {Lista(faltan)}.", "#det-gate", ancla, "bi-box-arrow-right"));
        }
    }
}
