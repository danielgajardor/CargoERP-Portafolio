using System.Collections.Generic;

namespace AtilsonCargoSpa.Models
{
    public sealed class AdjuntosInlineVm
    {
        public int IdOperacion { get; set; }
        public int? IdUnidadTecnica { get; set; }
        public string Clave { get; set; } = "";
        public int Slot { get; set; } = 1;
        public string Titulo { get; set; } = "";
        public bool Bloqueado { get; set; } // Ya confirmado en Finanzas: solo consulta.
        public List<DocumentoAdicionalOperacion> Documentos { get; set; } = new();
    }
}
