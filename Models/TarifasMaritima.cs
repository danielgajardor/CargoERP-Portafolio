using System;
using System.Collections.Generic;

namespace AtilsonCargoSpa.Models;

public partial class TarifasMaritima
{
    public int Id { get; set; }
    public int IdNaviera { get; set; }
    public string Pol { get; set; } = null!;
    public string Pod { get; set; } = null!;
    public string? PaisDestino { get; set; }
    public string Equipamiento { get; set; } = null!;
    public decimal TarifaUsd { get; set; }
    public string? DiasLibresOrigen { get; set; }
    public string? DiasLibresDestino { get; set; }
    // 18-nov-2026: DEMURRAGE / DETENTION / COMBINADO (Helpers/DiasLibresHelper).
    public string? TipoDiasLibresDestino { get; set; }
    public string? Comentarios { get; set; }
    public string? RutaRespaldo { get; set; }

    // --- NUEVO HISTORIAL COMERCIAL ---
    public DateTime? FechaModificacion { get; set; }
    public string? UsuarioModificador { get; set; }

    public DateOnly FechaInicioVigencia { get; set; }
    public DateOnly? FechaFinVigencia { get; set; }
    public bool EsActiva { get; set; } = true;

    public virtual Naviera IdNavieraNavigation { get; set; } = null!;

    public decimal? CostoLateArrival { get; set; }
    public decimal? CostoCorrectorBL { get; set; }
    public decimal? DemurrageDiario { get; set; }

    // ===================== MODALIDAD COLLECT / NO PREPAID =====================
    // Rebate que la naviera nos paga a nosotros por esta ruta/equipo cuando el
    // embarque es Collect (el consignatario le paga el flete directo a la naviera).
    // Se usa en vez de TarifaUsd cuando Operacione.CondicionPago es Collect/Full Collect.
    public decimal? RebateUsd { get; set; }
}