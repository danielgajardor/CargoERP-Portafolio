using System.Collections.Generic;

namespace AtilsonCargoSpa.Models
{
    public class DocumentoAdicionalPanelVm
    {
        public int IdOperacion { get; set; }
        public int? IdUnidadTecnica { get; set; }
        public string Clave { get; set; } = "";
        public string Titulo { get; set; } = "";
        public List<DocumentoAdicionalOperacion> Documentos { get; set; } = new();
    }
}
