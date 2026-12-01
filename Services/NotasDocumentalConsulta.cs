using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AtilsonCargoSpa.Helpers;
using AtilsonCargoSpa.Models;
using Microsoft.EntityFrameworkCore;

namespace AtilsonCargoSpa.Services
{
    public static class NotasDocumentalConsulta
    {
        /// <summary>
        /// Todas las notas de las operaciones vigentes (incluidas las anteriores al mural).
        /// Habilitado = false mientras no se ejecute el script de la tabla de apuntes.
        /// </summary>
        public static async Task<(List<NotasDocumental.Item> Notas, bool Habilitado)> TodasAsync(AtilsonContext db)
        {
            var notas = new List<NotasDocumental.Item>();
            bool habilitado = true;
            try
            {
                var filas = await db.NotasInternasOperacion.AsNoTracking()
                    .Where(n => db.Operaciones.Any(o => o.Id == n.IdOperacion && !o.IsDeleted))
                    .ToListAsync();
                notas.AddRange(filas.Select(NotasDocumental.Desde));
            }
            catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == 208)
            {
                habilitado = false;
            }

            const string marca = "doc-note-entry";
            var anteriores = await db.OperacionesDocumentales.AsNoTracking()
                .Where(d => db.Operaciones.Any(o => o.Id == d.IdOperacion && !o.IsDeleted) &&
                    ((d.LogOrigen != null && d.LogOrigen.Contains(marca)) || (d.LogFitosanitario != null && d.LogFitosanitario.Contains(marca)) ||
                     (d.LogSanitario != null && d.LogSanitario.Contains(marca)) || (d.LogCaptura != null && d.LogCaptura.Contains(marca)) ||
                     (d.LogCoa != null && d.LogCoa.Contains(marca)) || (d.LogDt != null && d.LogDt.Contains(marca)) ||
                     (d.LogCodaut != null && d.LogCodaut.Contains(marca)) || (d.LogClave != null && d.LogClave.Contains(marca)) ||
                     (d.LogNeppex != null && d.LogNeppex.Contains(marca))))
                .ToListAsync();
            notas.AddRange(anteriores.SelectMany(NotasDocumental.Anteriores));
            return (notas, habilitado);
        }
    }
}
