using System;
using System.ComponentModel.DataAnnotations.Schema;

namespace AtilsonCargoSpa.Models
{
    [Table("PresenciaUsuarios")]
    public class PresenciaUsuario
    {
        public int IdUsuario { get; set; }
        public DateTime UltimaActividad { get; set; }
    }

    [Table("ChatArchivos")]
    public class ChatArchivo
    {
        public int Id { get; set; }
        public int IdMensaje { get; set; }
        public string NombreOriginal { get; set; } = "";
        public string NombreInterno { get; set; } = "";
        public string Mime { get; set; } = "";
        public long TamanoBytes { get; set; }
        public DateTime FechaSubida { get; set; }
    }

    [Table("ChatReacciones")]
    public class ChatReaccion
    {
        public int Id { get; set; }
        public int IdMensaje { get; set; }
        public int IdUsuario { get; set; }
        public string Emoji { get; set; } = "";
    }
}
