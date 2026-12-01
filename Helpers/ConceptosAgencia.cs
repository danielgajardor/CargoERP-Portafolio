using System;

namespace AtilsonCargoSpa.Helpers
{
    /// <summary>
    /// 18-nov-2026 (reunión con Cristián): los dos cobros de la agencia se renombran porque los
    /// nombres anteriores confundían los roles y las facturas.
    /// <list type="bullet">
    /// <item><b>Servicio de Embarque</b> (antes «Honorarios Agencia de Aduanas»): la gestión
    /// operativa de la agencia de embarque (visaciones, certificados, agenciamiento). Factura la
    /// agencia (ej. Stembex). Afecto a IVA, igual que antes.</item>
    /// <item><b>Honorarios Agente de Aduana</b> (antes «Legalización / Emisión DUS»): la
    /// retribución del agente de aduana por confeccionar, emitir y legalizar el DUS. Factura el
    /// agente de aduana (AgenciasAduana.AgenteAduana). Mantiene la regla de IVA del DUS.</item>
    /// </list>
    /// Las líneas antiguas se reconocen por su nombre anterior y la sincronización las renombra;
    /// el script Sql/2026-11_ajustes_18nov.sql renombra todas de una vez. Las tarifas de costo de
    /// Comercial (TarifasDocumentales) y las ventas del cliente conservan su nombre interno.
    /// </summary>
    public static class ConceptosAgencia
    {
        public const string ServicioEmbarque = "Servicio de Embarque";
        public const string HonorariosAgente = "Honorarios Agente de Aduana";
        public const string ServicioEmbarqueAntes = "Honorarios Agencia de Aduanas";
        public const string HonorariosAgenteAntes = "Legalización / Emisión DUS";

        static bool Empieza(string? c, string prefijo) =>
            !string.IsNullOrEmpty(c) && c.TrimStart().StartsWith(prefijo, StringComparison.OrdinalIgnoreCase);

        public static bool EsServicioEmbarque(string? concepto) =>
            Empieza(concepto, ServicioEmbarque) || Empieza(concepto, ServicioEmbarqueAntes);

        public static bool EsHonorariosAgente(string? concepto) =>
            Empieza(concepto, HonorariosAgente) || Empieza(concepto, HonorariosAgenteAntes);

        /// <summary>Nombre nuevo de una línea con nombre antiguo (conserva el sufijo «(Uxx)»); null si no cambia.</summary>
        public static string? NombreNuevo(string? concepto)
        {
            if (string.IsNullOrEmpty(concepto)) return null;
            string c = concepto.TrimStart();
            if (c.StartsWith(ServicioEmbarqueAntes, StringComparison.OrdinalIgnoreCase))
                return ServicioEmbarque + c.Substring(ServicioEmbarqueAntes.Length);
            if (c.StartsWith(HonorariosAgenteAntes, StringComparison.OrdinalIgnoreCase))
                return HonorariosAgente + c.Substring(HonorariosAgenteAntes.Length);
            return null;
        }

        /// <summary>
        /// Nombre a mostrar de una tarifa de Comercial (el concepto guardado no cambia porque
        /// Finanzas lo busca por ese texto): «HONORARIOS AGENCIA…» → Servicio de embarque y
        /// «LEGALIZACIÓN DUS…» → Honorarios agente de aduana.
        /// </summary>
        public static string EtiquetaTarifa(string? concepto)
        {
            string c = (concepto ?? "").Trim();
            string u = c.ToUpperInvariant();
            if (u.Contains("HONORARIOS AGENCIA")) return "SERVICIO DE EMBARQUE (" + c + ")";
            if (u.Contains("DUS EMBARQUES NORMALES") || u == "LEGALIZACIÓN / EMISIÓN DUS") return "HONORARIOS AGENTE DE ADUANA (" + c + ")";
            return c;
        }

        /// <summary>Nombre anterior de una línea con nombre nuevo (para cruces con datos guardados con el nombre viejo).</summary>
        public static string? NombreAnterior(string? concepto)
        {
            if (string.IsNullOrEmpty(concepto)) return null;
            string c = concepto.TrimStart();
            if (c.StartsWith(ServicioEmbarque, StringComparison.OrdinalIgnoreCase))
                return ServicioEmbarqueAntes + c.Substring(ServicioEmbarque.Length);
            if (c.StartsWith(HonorariosAgente, StringComparison.OrdinalIgnoreCase))
                return HonorariosAgenteAntes + c.Substring(HonorariosAgente.Length);
            return null;
        }
    }
}
