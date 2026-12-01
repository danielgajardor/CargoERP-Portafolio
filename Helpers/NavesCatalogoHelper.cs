using AtilsonCargoSpa.Models;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace AtilsonCargoSpa.Helpers
{
    // Catálogo de naves (tabla dbo.naves, nov-2026). Las naves se eligen de esta lista al agregar
    // una salida en Itinerarios, para no tener "MSC ANNA" y "MSC ANA" como dos naves distintas.
    // La salida sigue guardando el nombre como texto (ItinerariosNaves.Nave): el zarpe, los roleos
    // y el buscador de Create no cambian. El N° de viaje no va aquí: es distinto en cada salida.
    public static class NavesCatalogoHelper
    {
        // Mayúsculas, sin espacios dobles ni en los extremos (mismo largo máximo que la columna).
        public static string Normalizar(string? nombre)
        {
            string n = Regex.Replace((nombre ?? "").Trim(), @"\s+", " ").ToUpperInvariant();
            return n.Length > 100 ? n[..100] : n;
        }

        // Para comparar nombres parecidos: sin tildes, espacios ni signos.
        private static string Clave(string nombre)
        {
            var sb = new StringBuilder();
            foreach (char c in Normalizar(nombre).Normalize(NormalizationForm.FormD))
                if (char.IsLetterOrDigit(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                    sb.Append(c);
            return sb.ToString();
        }

        // ---------------------------------------------------------------------------------
        // 20-nov-2026: una nave puede operar con varias navieras. Son las de cada registro de la
        // nave en el catálogo (naves.IdNaviera, la armadora; antes una misma nave se repetía por
        // naviera) más las marcadas en Maestros › Naves (dbo.NavesNavieras).
        // ---------------------------------------------------------------------------------
        public sealed record NavieraOpcion(int Id, string Nombre, bool Armadora);

        /// <summary>Por nave (nombre normalizado): Ids de las navieras que la operan según el catálogo.</summary>
        public static async Task<Dictionary<string, HashSet<int>>> NavierasPorNaveAsync(AtilsonContext db, IEnumerable<string?> naves)
        {
            var nombres = naves.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => Normalizar(n)).Distinct().ToList();
            var mapa = nombres.ToDictionary(n => n, _ => new HashSet<int>());
            if (nombres.Count == 0) return mapa;
            var registros = await db.Naves.AsNoTracking().Where(n => !n.IsDeleted && nombres.Contains(n.Nombre))
                .Select(n => new { n.Id, n.Nombre, n.IdNaviera }).ToListAsync();
            var ids = registros.Select(r => r.Id).ToList();
            var adicionales = ids.Count == 0 ? new List<NaveNaviera>()
                : await db.NavesNavieras.AsNoTracking().Where(x => ids.Contains(x.IdNave)).ToListAsync();
            foreach (var r in registros)
            {
                if (!mapa.TryGetValue(Normalizar(r.Nombre), out var set)) continue;
                if (r.IdNaviera != null) set.Add(r.IdNaviera.Value);
                foreach (var a in adicionales.Where(a => a.IdNave == r.Id)) set.Add(a.IdNaviera);
            }
            return mapa;
        }

        /// <summary>
        /// Navieras que se pueden elegir para un booking de una salida: primero la de la salida
        /// (armadora), luego las demás que operan la nave, en orden alfabético.
        /// </summary>
        public static List<NavieraOpcion> OpcionesSalida(int idNavieraSalida, string? nave,
            Dictionary<string, HashSet<int>> mapa, IReadOnlyDictionary<int, string> nombresNavieras)
        {
            var lista = new List<NavieraOpcion>
            {
                new(idNavieraSalida, nombresNavieras.TryGetValue(idNavieraSalida, out var n0) ? n0 : "Naviera #" + idNavieraSalida, true)
            };
            if (!string.IsNullOrWhiteSpace(nave) && mapa.TryGetValue(Normalizar(nave), out var ids))
                lista.AddRange(ids.Where(id => id != idNavieraSalida && nombresNavieras.ContainsKey(id))
                    .Select(id => new NavieraOpcion(id, nombresNavieras[id], false)).OrderBy(x => x.Nombre));
            return lista;
        }

        /// <summary>¿La naviera puede vender esta salida? (la de la salida o una que opera la nave).</summary>
        public static async Task<bool> NavieraPermitidaAsync(AtilsonContext db, int idNavieraSalida, string? nave, int idNaviera)
        {
            if (idNaviera == idNavieraSalida) return true;
            var mapa = await NavierasPorNaveAsync(db, new[] { nave });
            return !string.IsNullOrWhiteSpace(nave) && mapa.TryGetValue(Normalizar(nave), out var ids) && ids.Contains(idNaviera);
        }

        public static Task<List<Nafe>> ActivasAsync(AtilsonContext db) =>
            db.Naves.AsNoTracking().Where(n => !n.IsDeleted).OrderBy(n => n.Nombre).ToListAsync();

        // La misma nave ya registrada (de esta naviera o, si no, de otra: una salida puede venderla
        // una naviera distinta de la que opera el buque).
        public static Nafe? Existente(IEnumerable<Nafe> catalogo, string nombre, int? idNaviera)
        {
            string n = Normalizar(nombre);
            var iguales = catalogo.Where(x => !x.IsDeleted && Normalizar(x.Nombre) == n).ToList();
            return iguales.FirstOrDefault(x => x.IdNaviera == idNaviera) ?? iguales.FirstOrDefault();
        }

        // Nombres muy parecidos (un error de tipeo, una letra de más o de menos) que no son el mismo.
        public static List<Nafe> Parecidas(IEnumerable<Nafe> catalogo, string nombre, int max = 4)
        {
            string clave = Clave(nombre);
            if (clave.Length < 3) return new List<Nafe>();
            int tolerancia = clave.Length <= 6 ? 1 : 2;
            return catalogo
                .Where(x => !x.IsDeleted)
                .Select(x => new { Nave = x, Clave = Clave(x.Nombre) })
                .Where(x => x.Clave != clave
                    && (Distancia(x.Clave, clave) <= tolerancia
                        || (Math.Min(x.Clave.Length, clave.Length) >= 5 && (x.Clave.Contains(clave) || clave.Contains(x.Clave)))))
                .OrderBy(x => Distancia(x.Clave, clave))
                .Select(x => x.Nave)
                .Take(max)
                .ToList();
        }

        // Asegura que la nave esté en el catálogo. Si no está (en ninguna naviera), la agrega al
        // contexto con la naviera indicada, sin guardar: quien llama hace SaveChanges junto con la
        // salida. "catalogo" se actualiza para las filas siguientes de una carga masiva.
        public static (Nafe Nave, bool Creada) Asegurar(AtilsonContext db, List<Nafe> catalogo, string nombre, int idNaviera, string? usuario)
        {
            var existente = Existente(catalogo, nombre, idNaviera);
            if (existente != null) return (existente, false);
            var ahora = DateTime.Now;
            var nueva = new Nafe
            {
                Nombre = Normalizar(nombre),
                IdNaviera = idNaviera,
                IsDeleted = false,
                FechaCreacion = ahora,
                FechaModificacion = ahora,
                UsuarioCreador = Recortar(usuario, 50) ?? "Sistema",
                UsuarioModificador = Recortar(usuario, 50) ?? "Sistema",
            };
            db.Naves.Add(nueva);
            catalogo.Add(nueva);
            return (nueva, true);
        }

        private static string? Recortar(string? s, int largo) =>
            string.IsNullOrWhiteSpace(s) ? null : (s.Length > largo ? s[..largo] : s);

        // Distancia de Levenshtein (nombres cortos: el costo es despreciable).
        private static int Distancia(string a, string b)
        {
            var d = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++)
                for (int j = 1; j <= b.Length; j++)
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            return d[a.Length, b.Length];
        }
    }
}
