using System;
using System.ComponentModel.DataAnnotations.Schema;

namespace AtilsonCargoSpa.Models
{
    /// <summary>
    /// 20-nov-2026: naviera adicional que opera una nave (además de la armadora, naves.IdNaviera).
    /// Se marca en Maestros › Naves; al crear un booking con una salida de esa nave se puede elegir
    /// cualquiera de ellas, y la elegida es la que se usa para tarifas. Sql/2026-11_naves_navieras.sql.
    /// </summary>
    [Table("NavesNavieras")]
    public class NaveNaviera
    {
        public int Id { get; set; }
        public int IdNave { get; set; }
        public int IdNaviera { get; set; }
        public DateTime FechaCreacion { get; set; }
        public string? UsuarioCreador { get; set; }
    }
}
