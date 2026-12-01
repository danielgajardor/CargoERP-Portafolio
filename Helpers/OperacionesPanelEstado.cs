using System;
using System.Linq;
using AtilsonCargoSpa.Models;

namespace AtilsonCargoSpa.Helpers
{
    /// <summary>Estados informativos obtenidos de datos persistidos, sin cambiar los flujos de gestión.</summary>
    public static class OperacionesPanelEstado
    {
        public sealed record Estado(string Texto, string Clase, string Detalle);

        public static string TipoServicio(int? s) => s switch
        {
            1 => "EXP INTEGRAL", 2 => "EXP MAR + TER", 3 => "EXP MAR + DOC",
            4 => "EXP TER + DOC", 5 => "EXP MAR", 6 => "EXP TER", 7 => "EXP DOC",
            8 => "IMP INTEGRAL", 9 => "IMP MAR + TER", 10 => "IMP MAR + DOC",
            11 => "IMP TER + DOC", 12 => "IMP MAR", 13 => "IMP TER", 14 => "IMP DOC",
            _ => "SERVICIO POR DEFINIR"
        };

        public static OperacionesDocumentale? Principal(Operacione op) =>
            op.OperacionesDocumentales?.OrderBy(d => d.IdUnidadTecnica.HasValue).ThenBy(d => d.Id).FirstOrDefault();

        public static string Modalidad(OperacionesDocumentale? d) =>
            d == null ? "Sin definir" : d.AplicaSernapesca ? "Sernapesca" : d.AplicaSag ? "SAG" : "Sin trámites SAG/Sernapesca";

        public static string Agencia(OperacionesDocumentale? d) =>
            d?.IdAgenciaAduanaNavigation?.NombreAgencia ?? d?.AgenciaAduana ?? "Sin agencia asignada";

        public static Estado EstadoMatriz(OperacionesDocumentale? d)
        {
            if (d == null) return new("No cargado", "danger", "No existe documentación de matriz/B/L");
            string estado = (d.EstadoDocumental ?? "").ToUpperInvariant();
            if (estado.Contains("RECHAZADO") || estado.Contains("CAMBIOS"))
                return new("Rechazado / cambios", "danger", "B/L observado o rechazado");
            if (estado.Contains("B/L APROBADO"))
                return new("Aprobado", "ok", "Aprobación de B/L registrada");
            if (!string.IsNullOrWhiteSpace(d.EvidenciaMatriz) || d.MatrizPresentada ||
                !string.IsNullOrWhiteSpace(d.NumeroBL) || !string.IsNullOrWhiteSpace(d.RutaBL))
                return new("En revisión", "warning", "Cargado, a la espera de aprobación de B/L");
            return new("No cargado", "danger", "Sin respaldo de matriz/B/L");
        }

        public static Estado Origen(OperacionesDocumentale? d)
        {
            if (d?.OrigenAutovisativo == true)
                return new("Autovisativo · OK", "ok", "Declaración autovisada: no exige certificado físico de origen");
            if (d == null) return new("No cargado", "danger", "No hay certificado de origen");
            bool respaldo = Existe(d.EvidenciaOrigen1, d.EvidenciaOrigen2, d.EvidenciaOrigen3,
                d.EvidenciaOrigen4, d.RutaCertificadoOrigen);
            bool numero = Existe(d.RemisionOrigen1, d.RemisionOrigen2, d.NumOri3, d.NumOri4);
            var traza = OrigenTrazabilidad.Leer(d.LogOrigen);
            bool final = traza.Final || (d.CertsBloqueados ?? "").Split(',').Contains("ori");
            if (!final && traza.Rechazado) return new("Rechazado", "danger", "Origen: el cliente solicitó correcciones");
            if (!final && traza.Aprobado && !traza.EnviadoEntidad) return new("Aprobado", "ok", "Origen: V°B° del cliente confirmado");
            if (!final && traza.EnviadoEntidad) return new("En la entidad", "warning", "Origen enviado a la entidad; falta el certificado final");
            if (!final && traza.EnviadoCliente) return new("Pendiente V°B°", "warning", "Origen enviado al cliente, sin respuesta");
            if (respaldo) return new("Cargado", "ok", numero ? "Número y respaldo guardados" : "Respaldo cargado; sin número registrado");
            if (numero) return new("Falta respaldo", "warning", "Número registrado, falta PDF");
            return new("No cargado", "danger", "Pendiente de certificado o selección Autovisativo");
        }

        // Resoluciones oficiales nuevas se registran al inicio del log.
        // No confundirlas con el V°B° del cliente ni con aprobaciones anteriores.
        private static bool? UltimaResolucionEntidad(string? log, string entidad)
        {
            string l = log ?? "";
            int apr = l.IndexOf("RESOLUCIÓN " + entidad + " (APROBADO)", StringComparison.OrdinalIgnoreCase);
            int rec = l.IndexOf("RESOLUCIÓN " + entidad + " (RECHAZADO)", StringComparison.OrdinalIgnoreCase);
            if (apr < 0 && rec < 0) return null;
            return apr >= 0 && (rec < 0 || apr < rec);
        }

        public static Estado Fito(OperacionesDocumentale? d)
        {
            if (d?.AplicaSag != true) return new("No aplica", "neutral", "No se seleccionó SAG");
            string log = d.LogFitosanitario ?? "";
            bool? sag = UltimaResolucionEntidad(log, "SAG");
            if (sag == false) return new("Rechazado", "danger", "Última resolución SAG rechazada");
            if (sag == true) return new("Aprobado", "ok", "Última resolución SAG aprobada");
            if (UltimoRechazo(log)) return new("Rechazado", "danger", "Fitosanitario observado");
            if (d.FechaVBFito.HasValue) return new("Aprobado", "ok", "V°B° de fitosanitario registrado");
            bool respaldado = Existe(d.EvidenciaFito1, d.EvidenciaFito2, d.EvidenciaFito3, d.EvidenciaFito4);
            if (respaldado && d.FechaEnvioFito.HasValue)
                return new("En revisión", "warning", "Fitosanitario enviado; en espera de aprobación");
            if (respaldado) return new("Cargado", "ok", "Fitosanitario disponible");
            if (Existe(d.CertFitosanitario, d.NumFit2, d.NumFit3, d.NumFit4))
                return new("Falta respaldo", "warning", "Existe número, falta PDF");
            return new("No cargado", "danger", "Fitosanitario SAG pendiente");
        }

        /// <summary>
        /// Prioridad: estado estructurado de la última revisión, luego datos heredados.
        /// Jamás interpretar "recepción" como aprobación.
        /// </summary>
        private static Estado RevisionConCliente(string? estructurado, DateTime? envio, DateTime? visto,
            string? log, bool respaldo, bool numero, string nombre)
        {
            string e = (estructurado ?? "").ToUpperInvariant();
            if (e == "RECHAZADO") return new("Rechazado", "danger", $"{nombre}: cliente solicitó correcciones");
            if (e == "APROBADO") return new("Aprobado", "ok", $"{nombre}: V°B° del cliente confirmado");
            if (e == "PENDIENTE") return new("Pendiente V°B°", "warning", $"{nombre} enviado al cliente, sin respuesta");
            if (e == "SIN_ENVIAR") return respaldo
                ? new("Pendiente envío", "warning", $"{nombre}: versión nueva cargada, requiere enviar al cliente")
                : new("No cargado", "danger", $"{nombre}: sin respaldo");

            if (UltimoRechazo(log)) return new("Rechazado", "danger", $"{nombre}: revisión rechazada");
            if (visto.HasValue || UltimaAprobacion(log)) return new("Aprobado", "ok", $"{nombre}: visto bueno registrado");
            if (envio.HasValue || UltimoEnvio(log)) return new("Pendiente V°B°", "warning", $"{nombre} enviado; cliente sin responder");
            if (respaldo) return new("Pendiente envío", "warning", $"{nombre} cargado, requiere revisión del cliente");
            if (numero) return new("Falta respaldo", "warning", $"{nombre} con número sin documento");
            return new("No cargado", "danger", $"{nombre} no registrado");
        }

        // Los logs heredados agregan la actividad más reciente al inicio.
        private static bool UltimoRechazo(string? log)
        {
            string l = log ?? "";
            int rechazo = l.IndexOf("RESPUESTA CLIENTE (RECHAZO)", StringComparison.OrdinalIgnoreCase);
            int aprobado = PrimerIndice(l, "VISTO BUENO", "RESPUESTA CLIENTE (APROBADO)", "APROBADO");
            return rechazo >= 0 && (aprobado < 0 || rechazo < aprobado);
        }
        private static bool UltimaAprobacion(string? log)
        {
            string l = log ?? "";
            int aprobado = PrimerIndice(l, "VISTO BUENO", "RESPUESTA CLIENTE (APROBADO)", "APROBADO");
            int rechazo = l.IndexOf("RESPUESTA CLIENTE (RECHAZO)", StringComparison.OrdinalIgnoreCase);
            return aprobado >= 0 && (rechazo < 0 || aprobado < rechazo);
        }
        private static bool UltimoEnvio(string? log)
        {
            string l = log ?? "";
            int envio = l.IndexOf("ENVÍO A CLIENTE", StringComparison.OrdinalIgnoreCase);
            int respuesta = PrimerIndice(l, "RESPUESTA CLIENTE (RECHAZO)", "VISTO BUENO", "RESPUESTA CLIENTE (APROBADO)");
            return envio >= 0 && (respuesta < 0 || envio < respuesta);
        }
        private static int PrimerIndice(string l, params string[] valores)
        {
            var encontrados = valores.Select(x => l.IndexOf(x, StringComparison.OrdinalIgnoreCase)).Where(n => n >= 0).ToList();
            return encontrados.Count == 0 ? -1 : encontrados.Min();
        }
        private static bool Existe(params string?[] valores) => valores.Any(v => !string.IsNullOrWhiteSpace(v));

        public static Estado Sanitario(OperacionesDocumentale? d)
        {
            if (d?.AplicaSernapesca != true) return new("No aplica", "neutral", "Sin modalidad Sernapesca");
            return RevisionConCliente(d.EstadoRevisionSanitario, d.FechaEnvioSanitario, d.FechaVBSanitario,
                d.LogSanitario, Existe(d.EvidenciaSanitario1, d.EvidenciaSanitario2, d.EvidenciaSanitario3, d.EvidenciaSanitario4),
                Existe(d.CertSanitario, d.NumSan2, d.NumSan3, d.NumSan4), "Sanitario");
        }
        public static Estado Captura(OperacionesDocumentale? d)
        {
            if (d?.AplicaSernapesca != true) return new("No aplica", "neutral", "Sin modalidad Sernapesca");
            bool? sernapesca = UltimaResolucionEntidad(d.LogCaptura, "SERNAPESCA");
            if (sernapesca == false) return new("Rechazado", "danger", "Última resolución Sernapesca rechazada");
            if (sernapesca == true) return new("Aprobado", "ok", "Última resolución Sernapesca aprobada");
            return RevisionConCliente(d.EstadoRevisionCaptura, d.FechaEnvioCaptura, d.FechaVBCaptura,
                d.LogCaptura, Existe(d.EvidenciaCap1, d.EvidenciaCap2, d.EvidenciaCap3, d.EvidenciaCap4),
                Existe(d.NumCap1, d.NumCap2, d.NumCap3, d.NumCap4), "Captura");
        }
        public static Estado Aduana(OperacionesDocumentale? d)
        {
            if (d == null) return new("No cargado", "danger", "Sin ficha documental");
            if (Existe(d.DusDin, d.Din)) return new("Registrado", "ok", "DUS/DIN registrado");
            return d.IdAgenciaAduana.HasValue ? new("En preparación", "warning", "Agencia asignada; falta DUS/DIN")
                : new("No cargado", "danger", "Falta agencia y DUS/DIN");
        }
        public static Estado Subcertificados(OperacionesDocumentale? d)
        {
            if (d?.AplicaSernapesca != true) return new("No aplica", "neutral", "Disponibles solo en Sernapesca");
            int cantidad = new[] { d.EvidenciaCoa1, d.EvidenciaDt1, d.EvidenciaCod1, d.EvidenciaCla1, d.EvidenciaNep1 }
                .Count(x => !string.IsNullOrWhiteSpace(x));
            return cantidad > 0 ? new($"{cantidad} cargado(s)", "ok", "Subcertificados con respaldo")
                : new("No cargados", "danger", "No hay subcertificados asociados");
        }
        public static Estado Base(OperacionesDocumentale? d)
        {
            if (d == null) return new("No cargados", "danger", "Sin documentos base");
            int otros = new[] { d.RutaFactura, d.RutaGuia, d.RutaPacking, d.RutaInstructivo, d.RutaBL }
                .Count(x => !string.IsNullOrWhiteSpace(x));
            int cargados = otros + 1; // el Booking ATILSON lo genera el sistema
            return cargados >= 4 ? new($"{cargados} cargados", "ok", "Documentos base disponibles")
                : otros > 0 ? new($"{cargados} cargado(s)", "warning", "Documentación base en preparación")
                : new("No cargados", "danger", "Documentación base pendiente (el Booking ATILSON es automático)");
        }

        public static Estado Transporte(OperacionesTerrestre? t)
        {
            if (t == null) return new("Sin asignación", "neutral", "No hay gestión terrestre registrada");
            if (t.FechaCarga.HasValue && !string.IsNullOrWhiteSpace(t.EmpresaTransporte) &&
                !string.IsNullOrWhiteSpace(t.NombreConductor))
                return new("Asignado", "ok", "Transportista, conductor y fecha informados");
            if (t.FechaCarga.HasValue || !string.IsNullOrWhiteSpace(t.EmpresaTransporte))
                return new("En preparación", "warning", "Faltan datos de la asignación terrestre");
            return new("Sin asignación", "neutral", "Transporte pendiente");
        }
    }
}
