using System.Collections.Generic;

namespace AtilsonCargoSpa.Models
{
    public sealed class PanelServicioInformativoVm
    {
        /// <summary>maritimo, transporte o documental</summary>
        public string Seccion { get; set; } = "documental";
        public string Titulo { get; set; } = "";
        public string Descripcion { get; set; } = "";
        public IList<Operacione> Operaciones { get; set; } = new List<Operacione>();
        public string? Buscar { get; set; }
        public int Pagina { get; set; } = 1;
        public int TotalPaginas { get; set; } = 1;
        public int TotalOperaciones { get; set; }
        public IDictionary<int, int> DocumentosAdicionalesPorOperacion { get; set; } = new Dictionary<int, int>();
        /// <summary>20-nov: indicador elegido (filtro rápido) y totales por indicador.</summary>
        public string? Filtro { get; set; }
        /// <summary>20-nov: modalidad (solo Documental): sag, sernapesca, ninguna o null.</summary>
        public string? Modalidad { get; set; }
        /// <summary>1-dic: apuntes de las operaciones visibles (solo Documental).</summary>
        public IDictionary<int, List<AtilsonCargoSpa.Helpers.NotasDocumental.Item>> NotasPorOperacion { get; set; } =
            new Dictionary<int, List<AtilsonCargoSpa.Helpers.NotasDocumental.Item>>();
        /// <summary>Notas activas de todas las operaciones (tarjeta «Notas»).</summary>
        public int NotasActivas { get; set; }
        public IList<AtilsonCargoSpa.Helpers.PanelServicioHelper.Kpi> Kpis { get; set; } = new List<AtilsonCargoSpa.Helpers.PanelServicioHelper.Kpi>();
    }
}
