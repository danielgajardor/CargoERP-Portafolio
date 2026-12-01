using System;
using System.ComponentModel.DataAnnotations.Schema;

namespace AtilsonCargoSpa.Models
{
    /// <summary>
    /// Documento adicional real asociado a un certificado o documento base:
    /// NO es una reemisión ni genera automáticamente un segundo cobro en Finanzas.
    /// </summary>
    [Table("DocumentosAdicionalesOperacion")]
    public class DocumentoAdicionalOperacion
    {
        public int Id { get; set; }
        public int IdOperacion { get; set; }
        public int? IdUnidadTecnica { get; set; }
        /// <summary>1=Principal; 2..4=Reemisión 1..3. En documentos base y subcertificados, 1.</summary>
        public int SlotDocumento { get; set; } = 1;
        public string ClaveDocumento { get; set; } = "";
        public string Numero { get; set; } = "";
        public string RutaArchivo { get; set; } = "";
        public string NombreOriginal { get; set; } = "";
        public DateTime FechaRegistro { get; set; }
        public string UsuarioRegistro { get; set; } = "";
    }
}
