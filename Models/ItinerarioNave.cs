using System;
using System.ComponentModel.DataAnnotations.Schema;

namespace AtilsonCargoSpa.Models
{
    // Salida de nave cargada a mano por Operaciones (oct-2026, minuta Portal Web
    // de Clientes): mientras no haya API de navieras, las ejecutivas ingresan las
    // salidas de las próximas 4-5 semanas y el cliente las ve en el portal como
    // tarjetas tipo buscador de vuelos, para elegir nave al solicitar la reserva.
    // Tabla creada por Sql/2026-10_itinerarios_y_reserva.sql.
    [Table("ItinerariosNaves")]
    public class ItinerarioNave
    {
        public int Id { get; set; }
        public int IdNaviera { get; set; }
        public string Nave { get; set; } = null!;
        public string? NumeroViaje { get; set; }
        public int IdPuertoOrigen { get; set; }
        public int IdPuertoDestino { get; set; }
        public DateOnly Etd { get; set; }
        public DateOnly Eta { get; set; }
        // Hora estimada de zarpe y de arribo (nov-2026, maestro de itinerarios). Las salidas
        // cargadas antes quedan sin hora. Ver Sql/2026-11_itinerarios_respaldo_conceptos.sql.
        public TimeOnly? HoraEtd { get; set; }
        public TimeOnly? HoraEta { get; set; }
        // Fecha y hora en que la nave zarpó de verdad (independiente de la ETD). Se registra
        // después del zarpe y se copia al "ETD Real (Zarpe)" de los bookings de esta salida.
        public DateTime? ZarpeEfectivo { get; set; }
        // Fecha y hora en que la nave arribó a destino (nov-2026, ciclo de la nave). Se copia al
        // "Arribo Efectivo" (EtaReal) de los bookings de esta salida.
        public DateTime? ArriboEfectivo { get; set; }
        public DateTime? CorteDocumental { get; set; }
        // 17-nov-2026: Late y Extra Late de la nave (informativos). Es la fecha límite que informa
        // la naviera para toda la nave: no se copia a los bookings ni depende de si una operación
        // tiene o no un Late en trámite. Ver Sql/2026-11_late_extralate_salidas.sql.
        public DateTime? FechaLate { get; set; }
        public DateTime? FechaExtraLate { get; set; }
        // Stacking de la salida (13-nov-2026), opcional: apertura y cierre, distinto para Dry y Reefer.
        // Se copia a los bookings de la salida según su tipo de carga (Services/FechasNaveServicio.cs).
        // Ver Sql/2026-11_stacking_salidas.sql.
        public DateTime? StackingInicioDry { get; set; }
        public DateTime? StackingFinDry { get; set; }
        public DateTime? StackingInicioReefer { get; set; }
        public DateTime? StackingFinReefer { get; set; }

        // 17-nov-2026: el stacking es UNO por salida (nave + viaje), igual para todos sus bookings,
        // sean Dry o Reefer. Se guarda en las columnas Dry y Reefer a la vez (no se borra ninguna);
        // al leer manda Dry y, si falta, lo que hubiera quedado en Reefer de antes.
        [NotMapped]
        public DateTime? StackingInicio
        {
            get => StackingInicioDry ?? StackingInicioReefer;
            set { StackingInicioDry = value; StackingInicioReefer = value; }
        }
        [NotMapped]
        public DateTime? StackingFin
        {
            get => StackingFinDry ?? StackingFinReefer;
            set { StackingFinDry = value; StackingFinReefer = value; }
        }
        public string? Transbordo { get; set; }
        public string? Observaciones { get; set; }
        public bool Activo { get; set; } = true;
        public DateTime FechaCreacion { get; set; }
        public string? UsuarioCreador { get; set; }
        public DateTime? FechaModificacion { get; set; }
        public string? UsuarioModificador { get; set; }

        [ForeignKey("IdNaviera")]
        public virtual Naviera? IdNavieraNavigation { get; set; }

        [ForeignKey("IdPuertoOrigen")]
        public virtual Puerto? IdPuertoOrigenNavigation { get; set; }

        [ForeignKey("IdPuertoDestino")]
        public virtual Puerto? IdPuertoDestinoNavigation { get; set; }

        [NotMapped]
        public int DiasTransito => Eta.DayNumber - Etd.DayNumber;

        [NotMapped]
        public DateTime EtdFechaHora => Etd.ToDateTime(HoraEtd ?? TimeOnly.MinValue);

        [NotMapped]
        public DateTime EtaFechaHora => Eta.ToDateTime(HoraEta ?? TimeOnly.MinValue);

        [NotMapped]
        public string NaveViaje => string.IsNullOrWhiteSpace(NumeroViaje) ? Nave : $"{Nave} / {NumeroViaje}";

        // Horizonte que ve el cliente: "salidas a 4-5 semanas plazo".
        public const int SemanasHorizonte = 5;
    }
}
