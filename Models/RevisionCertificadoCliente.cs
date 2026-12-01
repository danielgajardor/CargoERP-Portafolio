using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace AtilsonCargoSpa.Models
{
    [Table("RevisionesCertificadosCliente")]
    public class RevisionCertificadoCliente
    {
        [Key] public Guid Token { get; set; }
        public int IdOperacion { get; set; }
        public int? IdUnidadTecnica { get; set; }
        public string Tipo { get; set; } = "";
        public int SlotDocumento { get; set; }
        public string CorreoDestino { get; set; } = "";
        public string RutaArchivo { get; set; } = "";
        public string Estado { get; set; } = "PENDIENTE";
        public DateTime FechaEnvio { get; set; }
        public DateTime FechaExpiracion { get; set; }
        public DateTime? FechaRespuesta { get; set; }
        public string? Comentarios { get; set; }
    }
}