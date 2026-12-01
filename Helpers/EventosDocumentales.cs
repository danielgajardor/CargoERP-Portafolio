using System;
using System.Collections.Generic;
using System.Linq;
using AtilsonCargoSpa.Models;

namespace AtilsonCargoSpa.Helpers
{
    /// <summary>
    /// Registro de acciones documentales (qué, quién y cuándo) en la tabla de respaldos
    /// documentales, igual que el DUS: sin cambios en la base de datos (1-dic-2026).
    /// Las claves no superan los 30 caracteres de la columna.
    /// </summary>
    public static class EventosDocumentales
    {
        public const string FullSetCarga = "fs-carga";
        public const string FullSetEnvio = "fs-envio";
        public const string FullSetRetiro = "fs-retiro";
        public const string MatrizSolicitud = "mbl-solicitud";
        public const string MatrizEnvioCliente = "mbl-cliente";
        public const string MatrizCambios = "mbl-cambios";
        public const string MatrizOk = "mbl-ok";
        public const string MatrizEvidencia = "mbl-naviera";
        public const string MatrizRespaldo = "mbl-respaldo";
        public const string MatrizBl = "mbl-bl";
        public const string PackingEnInstructivo = "packing-inst";

        /// <summary>Registros propios del sistema: no son documentos que se envíen al cliente.</summary>
        public static bool EsInterno(string? clave) => clave != null &&
            (clave.StartsWith("fs-", StringComparison.OrdinalIgnoreCase) ||
             clave.StartsWith("mbl-", StringComparison.OrdinalIgnoreCase) ||
             clave.Equals(PackingEnInstructivo, StringComparison.OrdinalIgnoreCase) ||
             clave.Equals("dus-envio", StringComparison.OrdinalIgnoreCase) ||
             clave.Equals("dus-primer", StringComparison.OrdinalIgnoreCase));

        public static DocumentoAdicionalOperacion Crear(int idOperacion, int? idUnidadTecnica, string clave,
            string detalle, string? usuario, string? ruta = null, string? numero = null, DateTime? fecha = null) => new()
        {
            IdOperacion = idOperacion, IdUnidadTecnica = idUnidadTecnica, ClaveDocumento = clave, SlotDocumento = 1,
            Numero = Recortar(numero, 100), RutaArchivo = Recortar(ruta, 400),
            NombreOriginal = Recortar((detalle ?? "").Replace('\r', ' ').Replace('\n', ' '), 240),
            FechaRegistro = fecha ?? DateTime.Now, UsuarioRegistro = Recortar(usuario ?? "Operaciones", 150)
        };

        /// <summary>Eventos de una clave (o de un grupo «prefijo-»), del más reciente al más antiguo.</summary>
        public static List<DocumentoAdicionalOperacion> De(IEnumerable<DocumentoAdicionalOperacion>? todos, string clave) =>
            (todos ?? Enumerable.Empty<DocumentoAdicionalOperacion>())
                .Where(x => clave.EndsWith('-') ? x.ClaveDocumento.StartsWith(clave, StringComparison.OrdinalIgnoreCase)
                    : string.Equals(x.ClaveDocumento, clave, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.FechaRegistro).ThenByDescending(x => x.Id).ToList();

        private static string Recortar(string? texto, int maximo)
        {
            string t = (texto ?? "").Trim();
            return t.Length > maximo ? t[..maximo] : t;
        }
    }

    /// <summary>
    /// El packing list que viene dentro del instructivo queda cargado apuntando al mismo archivo,
    /// así los tableros, el Full Set y el portal lo cuentan como cargado.
    /// </summary>
    public static class PackingInstructivo
    {
        public static bool Incluido(OperacionesDocumentale? d) =>
            d != null && !string.IsNullOrWhiteSpace(d.RutaPacking) &&
            string.Equals(d.RutaPacking, d.RutaInstructivo, StringComparison.OrdinalIgnoreCase);

        /// <summary>Al reemplazar el instructivo, el packing list vinculado sigue apuntando al vigente.</summary>
        public static void Revincular(OperacionesDocumentale d, bool estabaIncluido, string? instructivoAnterior)
        {
            if (estabaIncluido && string.Equals(d.RutaPacking, instructivoAnterior, StringComparison.OrdinalIgnoreCase))
                d.RutaPacking = d.RutaInstructivo;
        }
    }
}
