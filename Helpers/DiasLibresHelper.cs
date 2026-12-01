namespace AtilsonCargoSpa.Helpers
{
    /// <summary>
    /// 18-nov-2026 (Comercial): los días libres en destino tienen que decir si son de
    /// Demurrage, Detention o Combinado. Se guarda el código en TipoDiasLibresDestino
    /// (TarifasMaritimas y TarifasClientes; ver Sql/2026-11_ajustes_18nov.sql).
    /// </summary>
    public static class DiasLibresHelper
    {
        public const string Demurrage = "DEMURRAGE";
        public const string Detention = "DETENTION";
        public const string Combinado = "COMBINADO";

        public static readonly (string Valor, string Texto)[] Opciones =
        {
            (Demurrage, "Demurrage"), (Detention, "Detention"), (Combinado, "Combinado (Dem + Det)")
        };

        /// <summary>Normaliza a DEMURRAGE / DETENTION / COMBINADO, o null si no se informó.</summary>
        public static string? Normalizar(string? tipo)
        {
            string t = (tipo ?? "").Trim().ToUpperInvariant();
            if (t == "") return null;
            if (t.StartsWith("DEM")) return Demurrage;
            if (t.StartsWith("DET")) return Detention;
            if (t.StartsWith("COMB") || t.Contains("DEM") && t.Contains("DET")) return Combinado;
            return null;
        }

        public static string Texto(string? tipo) => Normalizar(tipo) switch
        {
            Demurrage => "Demurrage",
            Detention => "Detention",
            Combinado => "Combinado",
            _ => ""
        };

        /// <summary>«7 Demurrage», «7» o «0» si no hay días.</summary>
        public static string Etiqueta(object? dias, string? tipo)
        {
            string d = dias?.ToString()?.Trim() ?? "";
            if (d == "") d = "0";
            string t = Texto(tipo);
            return t == "" ? d : d + " " + t;
        }
    }
}
