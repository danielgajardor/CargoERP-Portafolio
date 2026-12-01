using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AtilsonCargoSpa.Helpers;
using AtilsonCargoSpa.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace AtilsonCargoSpa.Services
{
    /// <summary>
    /// Anota con fecha, hora y usuario cada cambio de Matriz / B/L, venga de la pantalla que venga
    /// (Detalle, Mainboard, Documental, Editar o el portal del cliente). Los envíos por correo y las
    /// correcciones los registra cada acción con su detalle; aquí no se duplican (1-dic-2026).
    /// </summary>
    public sealed class TrazaMatrizInterceptor : SaveChangesInterceptor
    {
        private readonly IHttpContextAccessor _http;
        private readonly ILogger<TrazaMatrizInterceptor> _log;

        public TrazaMatrizInterceptor(IHttpContextAccessor http, ILogger<TrazaMatrizInterceptor> log)
        {
            _http = http; _log = log;
        }

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
        {
            Registrar(eventData.Context);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Registrar(eventData.Context);
            return ValueTask.FromResult(result);
        }

        private void Registrar(DbContext? contexto)
        {
            if (contexto is not AtilsonContext db) return;
            try
            {
                db.ChangeTracker.DetectChanges();
                var fichas = db.ChangeTracker.Entries<OperacionesDocumentale>()
                    .Where(x => x.State == EntityState.Added || x.State == EntityState.Modified).ToList();
                if (fichas.Count == 0) return;
                var yaAnotados = db.ChangeTracker.Entries<DocumentoAdicionalOperacion>()
                    .Where(x => x.State == EntityState.Added)
                    .Select(x => (x.Entity.IdOperacion, x.Entity.ClaveDocumento)).ToHashSet();

                var user = _http.HttpContext?.User;
                string usuario = user?.FindFirst("IdCliente") != null ? "Cliente (Portal)" : user?.Identity?.Name ?? "Sistema";

                var nuevos = new List<DocumentoAdicionalOperacion>();
                foreach (var ficha in fichas)
                {
                    var d = ficha.Entity;
                    if (d.IdOperacion <= 0) continue;
                    bool creada = ficha.State == EntityState.Added;
                    string? Texto(string propiedad) => creada ? null : ficha.Property(propiedad).OriginalValue as string;
                    bool Cambio(string propiedad, string? actual) =>
                        !string.Equals(Texto(propiedad) ?? "", actual ?? "", StringComparison.Ordinal);
                    void Anotar(string clave, string detalle, string? ruta = null)
                    {
                        if (yaAnotados.Contains((d.IdOperacion, clave))) return;
                        nuevos.Add(EventosDocumentales.Crear(d.IdOperacion, d.IdUnidadTecnica, clave, detalle, usuario, ruta));
                    }

                    bool matrizAntes = !creada && ficha.Property(nameof(d.MatrizPresentada)).OriginalValue as bool? == true;
                    if (d.MatrizPresentada != matrizAntes)
                        Anotar(EventosDocumentales.MatrizSolicitud, d.MatrizPresentada ? "Matriz confirmada" : "Matriz desmarcada");

                    if (Cambio(nameof(d.EvidenciaMatriz), d.EvidenciaMatriz))
                        Anotar(EventosDocumentales.MatrizEvidencia, string.IsNullOrWhiteSpace(d.EvidenciaMatriz)
                            ? "Evidencia de envío a naviera retirada"
                            : string.IsNullOrWhiteSpace(Texto(nameof(d.EvidenciaMatriz))) ? "Evidencia de envío a naviera cargada" : "Evidencia de envío a naviera reemplazada",
                            d.EvidenciaMatriz);

                    if (Cambio(nameof(d.NumeroBL), d.NumeroBL))
                        Anotar(EventosDocumentales.MatrizBl, string.IsNullOrWhiteSpace(Texto(nameof(d.NumeroBL)))
                            ? $"N° de B/L registrado: {d.NumeroBL}" : $"N° de B/L: {Texto(nameof(d.NumeroBL))} → {d.NumeroBL ?? "sin número"}");

                    if (Cambio(nameof(d.RutaBL), d.RutaBL) && !string.IsNullOrWhiteSpace(d.RutaBL))
                        Anotar(EventosDocumentales.MatrizBl, string.IsNullOrWhiteSpace(Texto(nameof(d.RutaBL)))
                            ? "Archivo B/L cargado" : "Archivo B/L reemplazado", d.RutaBL);

                    if (Cambio(nameof(d.EstadoDocumental), d.EstadoDocumental))
                    {
                        string estado = (d.EstadoDocumental ?? "").Trim().ToUpperInvariant();
                        if (estado == "BORRADOR ENVIADO") Anotar(EventosDocumentales.MatrizEnvioCliente, "Borrador de B/L marcado como enviado al cliente", d.RutaBL);
                        else if (estado == "CAMBIOS B/L" || estado == "RECHAZADO") Anotar(EventosDocumentales.MatrizCambios, "B/L con cambios solicitados");
                        else if (estado == "B/L APROBADO") Anotar(EventosDocumentales.MatrizOk, "B/L aprobado");
                    }
                }
                if (nuevos.Count > 0) db.Set<DocumentoAdicionalOperacion>().AddRange(nuevos);
            }
            catch (Exception ex)
            {
                // La trazabilidad nunca debe impedir que se guarde el trabajo.
                _log.LogWarning(ex, "No se pudo anotar la trazabilidad de Matriz / B/L.");
            }
        }
    }
}
