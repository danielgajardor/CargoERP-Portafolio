using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AtilsonCargoSpa.Models;
using Estado = AtilsonCargoSpa.Helpers.OperacionesPanelEstado.Estado;

namespace AtilsonCargoSpa.Helpers
{
    /// <summary>
    /// 20-nov: datos de las vistas por servicio (Marítimo, Transporte, Documental):
    /// indicadores con filtro, pasos de correos de transporte, tramo completo y estado
    /// documental por certificado. Solo lectura: no modifica flujos ni datos.
    /// </summary>
    public static class PanelServicioHelper
    {
        public sealed record Kpi(string Clave, string Etiqueta, string Icono, string Clase, string Ayuda, int Valor = 0);

        public sealed record Resultado(List<Operacione> Pagina, int Total, int TotalPaginas, int PaginaActual,
            List<Kpi> Kpis, string? Filtro);

        private sealed record Indicador(Kpi Kpi, Func<Operacione, bool> Cumple);

        /// <summary>Calcula indicadores sobre todas las operaciones de la vista, aplica el filtro elegido y pagina.</summary>
        public static Resultado Aplicar(string seccion, List<Operacione> todas, string? filtro, int pagina, int tamano)
        {
            var indicadores = Indicadores(seccion, DateTime.Today);
            var kpis = new List<Kpi> { new("", "Todas", "bi-collection", "todas", "Todas las operaciones de la vista", todas.Count) };
            kpis.AddRange(indicadores.Select(i => i.Kpi with { Valor = todas.Count(i.Cumple) }));

            var elegido = indicadores.FirstOrDefault(i => string.Equals(i.Kpi.Clave, filtro, StringComparison.OrdinalIgnoreCase));
            var filtradas = elegido == null ? todas : todas.Where(elegido.Cumple).ToList();
            int total = filtradas.Count;
            int totalPaginas = Math.Max(1, (int)Math.Ceiling(total / (double)tamano));
            int actual = Math.Clamp(pagina, 1, totalPaginas);
            return new Resultado(filtradas.Skip((actual - 1) * tamano).Take(tamano).ToList(), total, totalPaginas, actual,
                kpis, elegido?.Kpi.Clave);
        }

        private static List<Indicador> Indicadores(string seccion, DateTime hoy) => seccion switch
        {
            "maritimo" => new()
            {
                new(new("zarpe7", "Zarpan en 7 días", "bi-calendar-event", "info", "ETD entre hoy y los próximos 7 días"),
                    o => o.EtdPol.HasValue && o.EtdPol.Value.Date >= hoy && o.EtdPol.Value.Date <= hoy.AddDays(7)),
                new(new("sinnave", "Sin nave", "bi-question-circle", "warning", "Operaciones sin nave asignada"),
                    o => string.IsNullOrWhiteSpace(o.Nave)),
                new(new("blpend", "B/L por aprobar", "bi-file-earmark-text", "warning", "Matriz o B/L sin aprobación"),
                    o => OperacionesPanelEstado.EstadoMatriz(OperacionesPanelEstado.Principal(o)).Clase != "ok"),
                new(new("zarpadas", "Zarpadas", "bi-water", "ok", "ETD anterior a hoy"),
                    o => o.EtdPol.HasValue && o.EtdPol.Value.Date < hoy),
            },
            "transporte" => new()
            {
                new(new("porsolicitar", "Por solicitar", "bi-envelope-exclamation", "danger", "Sin correo de solicitud al transportista"),
                    o => !CorreosTransporte(o).Solicitud.Enviado),
                new(new("sinpreliminar", "Falta preliminar", "bi-envelope", "warning", "Solicitud enviada, sin asignación preliminar ni final"),
                    o => { var p = CorreosTransporte(o); return p.Solicitud.Enviado && !p.Preliminar.Enviado && !p.Final.Enviado; }),
                new(new("sinfinal", "Falta asignación final", "bi-envelope-paper", "warning", "Sin correo de asignación final"),
                    o => { var p = CorreosTransporte(o); return (p.Solicitud.Enviado || p.Preliminar.Enviado) && !p.Final.Enviado; }),
                new(new("cargan", "Cargan hoy / mañana", "bi-truck", "info", "Fecha de carga hoy o mañana"),
                    o => (o.OperacionesTerrestres ?? new List<OperacionesTerrestre>()).Any(t => t.FechaCarga.HasValue &&
                        t.FechaCarga.Value.Date >= hoy && t.FechaCarga.Value.Date <= hoy.AddDays(1))),
                new(new("completas", "Asignación final enviada", "bi-check2-circle", "ok", "Los tres correos o la asignación final enviados"),
                    o => CorreosTransporte(o).Final.Enviado),
            },
            _ => new()
            {
                new(new("pendientes", "Con faltantes", "bi-exclamation-octagon", "danger", "Algún certificado que aplica no está cargado"),
                    o => CertificadosDe(o).Any(c => c.Estado.Clase == "danger")),
                new(new("poraprobar", "Por aprobar / enviar", "bi-hourglass-split", "warning", "Certificados enviados o cargados a la espera de V°B°"),
                    o => CertificadosDe(o).Any(c => c.Estado.Clase == "warning")),
                new(new("sanitario", "Sanitario pendiente", "bi-clipboard2-pulse", "warning", "Sanitario Sernapesca sin aprobación del cliente"),
                    o => { var s = CertificadosDe(o).FirstOrDefault(c => c.Clave == "san"); return s != null && s.Estado.Clase is "warning" or "danger"; }),
                new(new("rechazados", "Rechazados", "bi-x-octagon", "danger", "Algún certificado rechazado u observado"),
                    o => CertificadosDe(o).Any(c => c.Estado.Texto.StartsWith("Rechazado", StringComparison.OrdinalIgnoreCase))),
                new(new("completos", "Completos", "bi-patch-check", "ok", "Todos los certificados que aplican están listos"),
                    o => CertificadosDe(o).Where(c => c.Estado.Clase != "neutral").All(c => c.Estado.Clase == "ok")),
            }
        };

        // ------------------------------------------------------------------ Transporte

        public sealed record Paso(bool Enviado, DateTime? Fecha);
        public sealed record PasosTransporte(Paso Solicitud, Paso Preliminar, Paso Final);

        private static readonly Regex HitoCorreo = new(@"Correo de transporte \((solicitud|preliminar|completa)\) enviado",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly string[] FormatosHito = { "dd'/'MM'/'yyyy HH:mm", "dd'-'MM'-'yyyy HH:mm", "dd'.'MM'.'yyyy HH:mm" };

        /// <summary>
        /// Solicitud, asignación preliminar y final según los hitos «Correo de transporte (tipo) enviado»
        /// del historial; si no hay hitos (datos antiguos) se usan las marcas SolicitudEnviada/AsignacionEnviada.
        /// </summary>
        public static PasosTransporte CorreosTransporte(Operacione op)
        {
            DateTime? fSol = null, fPre = null, fFin = null;
            bool hSol = false, hPre = false, hFin = false;
            foreach (var linea in (op.HistorialCorreos ?? "").Split('\n'))
            {
                var partes = linea.Split('|', 4);
                if (partes.Length < 4) continue;
                var m = HitoCorreo.Match(partes[3]);
                if (!m.Success) continue;
                DateTime? fecha = DateTime.TryParseExact(partes[0].Trim(), FormatosHito, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var f) ? f : null;
                switch (m.Groups[1].Value.ToLowerInvariant())
                {
                    case "solicitud": hSol = true; fSol = Max(fSol, fecha); break;
                    case "preliminar": hPre = true; fPre = Max(fPre, fecha); break;
                    default: hFin = true; fFin = Max(fFin, fecha); break;
                }
            }
            var terr = op.OperacionesTerrestres ?? new List<OperacionesTerrestre>();
            bool marcaSolicitud = terr.Any(t => t.SolicitudEnviada);
            bool marcaAsignacion = terr.Any(t => t.AsignacionEnviada);
            // Antes de los hitos, AsignacionEnviada solo se marcaba con la asignación completa.
            if (marcaAsignacion && !hPre && !hFin) hFin = true;
            return new PasosTransporte(new Paso(hSol || marcaSolicitud, fSol), new Paso(hPre, fPre), new Paso(hFin, fFin));
        }

        private static DateTime? Max(DateTime? a, DateTime? b) => a == null ? b : b == null ? a : (a > b ? a : b);

        /// <summary>Gestión terrestre más informativa de la operación (con transportista primero, luego la principal).</summary>
        public static OperacionesTerrestre? TerrestrePrincipal(Operacione op) =>
            op.OperacionesTerrestres?
                .OrderBy(t => string.IsNullOrWhiteSpace(t.EmpresaTransporte))
                .ThenBy(t => t.IdUnidadTecnica.HasValue).ThenBy(t => t.Id).FirstOrDefault();

        public sealed record Parada(string Tipo, string Nombre, string Icono);

        /// <summary>Depósito de retiro → planta(s) de carga → puerto de entrega (o depósito de devolución).</summary>
        public static List<Parada> Tramo(OperacionesTerrestre? t, Operacione op)
        {
            var paradas = new List<Parada>();
            void Poner(string tipo, string? nombre, string icono)
            {
                if (!string.IsNullOrWhiteSpace(nombre)) paradas.Add(new Parada(tipo, nombre.Trim(), icono));
            }
            Poner("Depósito", t?.DepositoRetiro, "bi-box-seam");
            Poner("Planta", t?.PlantaCarga, "bi-building");
            if (t?.AplicaInterplanta == true)
            {
                Poner("Planta 2", t.PlantaCarga2, "bi-building");
                Poner("Planta 3", t.PlantaCarga3, "bi-building");
            }
            Poner("Puerto", t?.PuertoEntrega ?? op.IdPuertoOrigenNavigation?.NombrePuerto, "bi-water");
            Poner("Devolución", t?.DepositoDevolucion, "bi-box-arrow-in-down");
            return paradas;
        }

        // ------------------------------------------------------------------ Documental

        public sealed record Certificado(string Clave, string Nombre, Estado Estado);

        private static int Gravedad(Estado e) => e.Clase switch { "danger" => 3, "warning" => 2, "ok" => 1, _ => 0 };
        private static bool Informativo(Estado e) => e.Clase is "ok" or "warning"
            || e.Texto.StartsWith("Rechazado", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Estado de un certificado considerando la ficha principal y las fichas por contenedor:
        /// si alguna ficha tiene información (cargado, enviado o rechazado) manda la peor de ellas;
        /// si ninguna la tiene, se muestra el estado de la ficha principal.
        /// </summary>
        public static Estado Agregado(Operacione op, Func<OperacionesDocumentale?, Estado> calcular)
        {
            var principal = OperacionesPanelEstado.Principal(op);
            var docs = op.OperacionesDocumentales ?? new List<OperacionesDocumentale>();
            if (docs.Count <= 1) return calcular(principal);
            var conDatos = docs.Select(calcular).Where(Informativo).ToList();
            if (conDatos.Count == 0) return calcular(principal);
            var peor = conDatos.OrderByDescending(Gravedad).First();
            int fichas = conDatos.Count;
            return fichas > 1 ? peor with { Detalle = peor.Detalle + $" · {fichas} fichas (principal y contenedores)" } : peor;
        }

        public static Estado FullSet(Operacione op)
        {
            var docs = op.OperacionesDocumentales ?? new List<OperacionesDocumentale>();
            if (docs.Any(d => d.DhlEnviadoCliente == true)) return new("Enviado", "ok", "Full Set / courier enviado al cliente");
            if (docs.Any(d => !string.IsNullOrWhiteSpace(d.RutaFullSet) || !string.IsNullOrWhiteSpace(d.RutaDhl)))
                return new("Por enviar", "warning", "Full Set cargado; falta enviarlo al cliente");
            if (op.EtdPol.HasValue && op.EtdPol.Value.Date < DateTime.Today)
                return new("Pendiente", "warning", "La nave zarpó: falta consolidar y enviar el Full Set");
            return new("Antes de zarpe", "neutral", "El Full Set se consolida después del zarpe");
        }

        /// <summary>Columnas de la vista Documental (en orden), con su estado agregado.</summary>
        public static List<Certificado> CertificadosDe(Operacione op)
        {
            var principal = OperacionesPanelEstado.Principal(op);
            return new List<Certificado>
            {
                new("dus", "DUS / DIN", OperacionesPanelEstado.Aduana(principal)),
                new("ori", "Origen / TLC", Agregado(op, OperacionesPanelEstado.Origen)),
                new("fit", "Fito SAG", Agregado(op, OperacionesPanelEstado.Fito)),
                new("san", "Sanitario", Agregado(op, OperacionesPanelEstado.Sanitario)),
                new("cap", "Captura", Agregado(op, OperacionesPanelEstado.Captura)),
                new("sub", "Subcerts", Agregado(op, OperacionesPanelEstado.Subcertificados)),
                new("base", "Docs. base", OperacionesPanelEstado.Base(principal)),
                new("fullset", "Full Set", FullSet(op)),
            };
        }

        // ------------------------------------------------------------------ Marítimo

        /// <summary>Texto corto de cuenta regresiva al zarpe («Hoy», «En 3 días», «Zarpó hace 2 días»).</summary>
        public static (string Texto, string Clase) CuentaZarpe(DateTime? etd)
        {
            if (!etd.HasValue) return ("Sin ETD", "neutral");
            int dias = (etd.Value.Date - DateTime.Today).Days;
            return dias switch
            {
                0 => ("Zarpa hoy", "danger"),
                1 => ("Mañana", "warning"),
                > 1 and <= 7 => ($"En {dias} días", "warning"),
                > 7 => ($"En {dias} días", "info"),
                -1 => ("Zarpó ayer", "ok"),
                _ => ($"Zarpó hace {-dias} días", "ok")
            };
        }
    }
}
