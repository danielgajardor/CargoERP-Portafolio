using System;
using System.Collections.Generic;
using System.Linq;
using AtilsonCargoSpa.Models;

namespace AtilsonCargoSpa.Helpers
{
    /// <summary>
    /// 30-nov: menú lateral y resumen de las pestañas Marítimo y Transporte del Detalle, con la
    /// misma lógica que el Centro documental. Solo describe el estado; no guarda ni cambia datos.
    /// </summary>
    public static class CentrosDetalle
    {
        public sealed record Seccion(string Clave, string Nombre, string Icono, string Grupo, string Clase, string Estado);
        public sealed record Item(string Nombre, string Seccion);

        public sealed class Centro
        {
            public string Id { get; init; } = "";
            public string Titulo { get; init; } = "";
            public string Subtitulo { get; init; } = "";
            public string Icono { get; init; } = "";
            public List<Seccion> Secciones { get; } = new();
            public List<Item> Faltan { get; } = new();
            public List<Item> PorConfirmar { get; } = new();
            public List<Item> Listos { get; } = new();
            public int Total => Faltan.Count + PorConfirmar.Count + Listos.Count;
        }

        private static bool Vacio(string? v) => string.IsNullOrWhiteSpace(v);

        private static string Faltantes(int n) => n == 1 ? "Falta 1 dato" : $"Faltan {n} datos";

        /// Agrega un dato al resumen y devuelve 1 si falta (para contar por sección).
        private static int Dato(Centro c, string seccion, string nombre, bool listo)
        {
            (listo ? c.Listos : c.Faltan).Add(new Item(nombre, seccion));
            return listo ? 0 : 1;
        }

        private static void Confirmar(Centro c, string seccion, string nombre) => c.PorConfirmar.Add(new Item(nombre, seccion));

        // ------------------------------------------------------------------ Marítimo

        public static Centro Maritimo(Operacione op, bool tarifaPendiente, DateTime ahora)
        {
            var c = new Centro
            {
                Id = $"mar-{op.Id}", Titulo = "Centro marítimo", Icono = "bi-water",
                Subtitulo = "Naviera, itinerario, cierres y novedades del embarque"
            };
            bool esImpo = new[] { 8, 9, 10, 11, 12, 13, 14 }.Contains(op.IdTipoServicio ?? 0);
            var terr = op.OperacionesTerrestres?.FirstOrDefault(x => x.IdUnidadTecnica == null);

            int faltanIti = Dato(c, "itinerario", "Naviera", op.IdNaviera > 0)
                + Dato(c, "itinerario", "Nave / viaje", !Vacio(op.Nave))
                + Dato(c, "itinerario", "Puerto de origen", op.IdPuertoOrigen.HasValue)
                + Dato(c, "itinerario", "Puerto de destino", op.IdPuertoDestino.HasValue)
                + Dato(c, "itinerario", "ETD", op.EtdPol.HasValue)
                + Dato(c, "itinerario", "ETA", op.EtaPod.HasValue);
            string porConfirmarIti = "";
            if (op.EtdReal.HasValue) c.Listos.Add(new Item("Zarpe real", "itinerario"));
            else if (op.EtdPol.HasValue && op.EtdPol.Value.Date < ahora.Date) { Confirmar(c, "itinerario", "Zarpe real"); porConfirmarIti = "Confirmar zarpe"; }
            if (op.EtaReal.HasValue) c.Listos.Add(new Item("Arribo real", "itinerario"));
            else if (op.EtaPod.HasValue && op.EtaPod.Value.Date < ahora.Date) { Confirmar(c, "itinerario", "Arribo real"); if (porConfirmarIti == "") porConfirmarIti = "Confirmar arribo"; }
            c.Secciones.Add(new("itinerario", "Embarque e itinerario", "bi-signpost-2", "Gestión principal",
                faltanIti > 0 ? "danger" : porConfirmarIti != "" ? "warning" : "ok",
                faltanIti > 0 ? Faltantes(faltanIti) : porConfirmarIti != "" ? porConfirmarIti : "Completo"));

            // En importación los cierres de exportación no se exigen: solo se informan los que existan.
            int faltanFechas = 0, fechas = 0;
            foreach (var (nombre, valor, exigido) in new[]
            {
                ("Stacking IN", op.FechaStacking, !esImpo),
                ("Stacking OUT", op.LateArrival, !esImpo),
                ("Corte documental", op.CutOffMatriz, !esImpo),
                ("Late arrival término", op.ElarDate, false)
            })
            {
                if (!valor.HasValue && !exigido) continue;
                fechas++;
                faltanFechas += Dato(c, "fechas", nombre, valor.HasValue);
            }
            c.Secciones.Add(new("fechas", "Fechas y cierres", "bi-calendar-week", "Gestión principal",
                faltanFechas > 0 ? "danger" : fechas == 0 ? "neutral" : "ok",
                faltanFechas > 0 ? Faltantes(faltanFechas) : fechas == 0 ? "Sin cierres registrados" : "Completo"));

            int faltanCond = Dato(c, "condiciones", "Condición de tarifa", !Vacio(op.TipoTarifaMaritima))
                + Dato(c, "condiciones", "Condición de pago", op.CondicionPago is >= 1 and <= 5)
                + Dato(c, "condiciones", "Propietario de contrato", !Vacio(op.PropietarioContrato));
            // El depósito de retiro vacío es propio de exportación.
            if (!esImpo || !Vacio(terr?.DepositoRetiro))
                faltanCond += Dato(c, "condiciones", "Depósito de retiro", !Vacio(terr?.DepositoRetiro));
            if (tarifaPendiente) Confirmar(c, "condiciones", "Tarifa de flete (Comercial)");
            c.Secciones.Add(new("condiciones", "Condiciones y cobro", "bi-cash-coin", "Gestión principal",
                faltanCond > 0 ? "danger" : tarifaPendiente ? "warning" : "ok",
                faltanCond > 0 ? Faltantes(faltanCond) : tarifaPendiente ? "Tarifa pendiente" : "Completo"));

            if (!Vacio(op.Transbordo))
            {
                var estado = TransbordoHelpers.EstadoTransbordo(op.GestionTransbordo);
                var (clase, texto) = estado switch
                {
                    "RESUELTO" => ("ok", "Nave confirmada"),
                    "VENCIDO" => ("danger", "Plazo vencido"),
                    "CRITICO" => ("warning", "Plazo por vencer"),
                    "PENDIENTE" => ("warning", "En tránsito"),
                    _ => ("warning", "Sin datos de arribo")
                };
                if (estado == "RESUELTO") c.Listos.Add(new Item("Nave de conexión", "transbordo"));
                else Confirmar(c, "transbordo", "Nave de conexión");
                c.Secciones.Add(new("transbordo", "Transbordo", "bi-arrow-left-right", "Novedades", clase, texto));
            }

            var roleos = op.RoleosCancelaciones?.ToList() ?? new List<RoleoCancelacion>();
            int abiertos = 0;
            if (roleos.Any(r => r.PenalidadConfirmada == "POR_DETERMINAR")) { Confirmar(c, "roleo", "Penalidad por confirmar"); abiertos++; }
            if (roleos.Any(r => r.DatosNuevosPendientes)) { Confirmar(c, "roleo", "Itinerario nuevo"); abiertos++; }
            c.Secciones.Add(new("roleo", "Roleo / Cancelación / No Show", "bi-exclamation-diamond", "Novedades",
                abiertos > 0 ? "warning" : roleos.Count == 0 ? "neutral" : "ok",
                abiertos > 0 ? "Por resolver" : roleos.Count == 0 ? "Sin registros" : roleos.Count == 1 ? "1 registrado" : $"{roleos.Count} registrados"));
            return c;
        }

        // ------------------------------------------------------------------ Transporte

        /// <param name="idUnidad">null para el primer contenedor (el que lleva los cobros del booking).</param>
        /// <param name="depositoMaritimo">Con tramo marítimo el depósito se define allá (del booking); null si se define aquí.</param>
        public static Centro Transporte(Operacione op, OperacionesTerrestre? t, int? idUnidad, string sufijo, string? etiqueta,
            bool tarifaPendiente, string? pagadoPor, string? responsable, string? depositoMaritimo)
        {
            var c = new Centro
            {
                Id = $"ter-{sufijo}", Icono = "bi-truck",
                Titulo = "Centro de transporte" + (Vacio(etiqueta) ? "" : $" — {etiqueta}"),
                Subtitulo = "Ruta, transportista, asignación y seguimiento del camión"
            };
            var unidad = idUnidad.HasValue ? op.Unidadestecnicas?.FirstOrDefault(u => u.Id == idUnidad.Value) : null;
            string? contenedor = idUnidad.HasValue ? unidad?.NroContenedor : op.NumeroContenedor;
            string? sello = idUnidad.HasValue ? unidad?.NumeroSello : op.NumeroSello;
            decimal? tara = idUnidad.HasValue ? unidad?.Tara : op.Tara;
            var correos = idUnidad.HasValue ? null : PanelServicioHelper.CorreosTransporte(op);
            bool solicitudEnviada = correos?.Solicitud.Enviado ?? t?.SolicitudEnviada == true;
            // Por contenedor solo existe la marca de «asignación enviada».
            bool finalEnviado = correos?.Final.Enviado ?? t?.AsignacionEnviada == true;

            int faltanRuta = Dato(c, "ruta", depositoMaritimo == null ? "Depósito de retiro" : "Depósito (se define en Marítimo)",
                    !Vacio(t?.DepositoRetiro) || !Vacio(depositoMaritimo))
                + Dato(c, "ruta", "Planta de carga", !Vacio(t?.PlantaCarga))
                + Dato(c, "ruta", "Puerto de entrega", !Vacio(t?.PuertoEntrega))
                + Dato(c, "ruta", "Presentación en planta", t?.FechaCarga.HasValue == true);
            c.Secciones.Add(new("ruta", "Ruta y horarios", "bi-signpost-split", "Programación",
                faltanRuta > 0 ? "danger" : "ok", faltanRuta > 0 ? Faltantes(faltanRuta) : "Completa"));

            bool puedeSeguir = !Vacio(t?.DepositoRetiro) && !Vacio(t?.PlantaCarga) && !Vacio(t?.PuertoEntrega);
            c.Secciones.Add(new("gps", "Seguimiento GPS", "bi-geo-alt", "Programación",
                "neutral", puedeSeguir ? "Disponible" : "Requiere la ruta"));

            bool hayConductor = !Vacio(t?.NombreConductor);
            int faltaEmpresa = Dato(c, "solicitud", "Empresa de transporte", !Vacio(t?.EmpresaTransporte));
            bool enviarSolicitud = faltaEmpresa == 0 && !solicitudEnviada && !hayConductor;
            if (enviarSolicitud) Confirmar(c, "solicitud", "Enviar la solicitud");
            else if (solicitudEnviada) c.Listos.Add(new Item("Solicitud enviada", "solicitud"));
            c.Secciones.Add(new("solicitud", "Solicitud de servicio", "bi-send", "Asignación",
                faltaEmpresa > 0 ? "danger" : enviarSolicitud ? "warning" : "ok",
                faltaEmpresa > 0 ? "Falta la empresa" : enviarSolicitud ? "Pendiente de envío" : solicitudEnviada ? "Enviada" : "Registrada"));

            int faltanPre = Dato(c, "preliminar", "Conductor", hayConductor)
                + Dato(c, "preliminar", "Patente", !Vacio(t?.Patente));
            c.Secciones.Add(new("preliminar", "Asignación preliminar", "bi-person-check", "Asignación",
                faltanPre > 0 ? "danger" : "ok", faltanPre > 0 ? Faltantes(faltanPre) : "Conductor asignado"));

            int faltanFin = Dato(c, "final", "N° de contenedor", !Vacio(contenedor))
                + Dato(c, "final", "N° de sello", !Vacio(sello))
                + Dato(c, "final", "Tara", tara.HasValue);
            bool enviarFinal = faltanFin == 0 && hayConductor && !finalEnviado;
            if (enviarFinal) Confirmar(c, "final", "Enviar la asignación completa");
            else if (finalEnviado) c.Listos.Add(new Item("Asignación enviada", "final"));
            c.Secciones.Add(new("final", "Asignación final", "bi-check2-all", "Asignación",
                faltanFin > 0 ? "danger" : enviarFinal ? "warning" : "ok",
                faltanFin > 0 ? Faltantes(faltanFin) : enviarFinal ? "Pendiente de envío" : finalEnviado ? "Enviada" : "Completa"));

            if (!idUnidad.HasValue)
            {
                if (tarifaPendiente) Confirmar(c, "cobro", "Tarifa de flete (Comercial)");
                string Nombre(string? v, string porDefecto) =>
                    (Vacio(v) ? porDefecto : v!).ToUpperInvariant() switch
                    {
                        "CLIENTE" => "Cliente", "AGENCIA" => "Agencia", "PROVEEDOR" => "Proveedor", _ => "Atilson"
                    };
                c.Secciones.Add(new("cobro", "Cobro del flete", "bi-cash-coin", "Cobro",
                    tarifaPendiente ? "warning" : "ok",
                    tarifaPendiente ? "Tarifa pendiente" : $"Paga {Nombre(pagadoPor, "ATILSON")} · Resp. {Nombre(responsable, "CLIENTE")}"));
            }
            return c;
        }
    }
}
