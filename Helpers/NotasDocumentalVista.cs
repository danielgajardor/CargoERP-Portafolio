using System;
using System.Collections.Generic;
using System.Linq;
using AtilsonCargoSpa.Models;

namespace AtilsonCargoSpa.Helpers
{
    /// <summary>Filtros, orden y paginación del panel de notas.</summary>
    public sealed class NotasDocumentalVista
    {
        public sealed record Filtros(string? Buscar, int? Cliente, string? Documento, string? Estado, string? Certificado,
            string? Autor, DateTime? Desde, DateTime? Hasta, int Pagina);

        public sealed record Fila(NotasDocumental.Item Nota, Operacione Op, string Cliente, string? Contenedor,
            OperacionesPanelEstado.Estado? Certificado);

        public List<Fila> Filas { get; private set; } = new();
        public Filtros Elegidos { get; private set; } = new(null, null, null, "activas", null, null, null, null, 1);
        public List<(int Id, string Nombre)> Clientes { get; private set; } = new();
        public List<string> Autores { get; private set; } = new();
        public List<(string Clave, string Nombre)> Documentos { get; private set; } = new();
        public int Activas { get; private set; }
        public int Fijadas { get; private set; }
        public int Archivadas { get; private set; }
        public int Total { get; private set; }
        public int TotalPaginas { get; private set; } = 1;
        public int Operaciones { get; private set; }
        public bool Habilitado { get; set; } = true;
        public bool HayFiltros => !string.IsNullOrWhiteSpace(Elegidos.Buscar) || Elegidos.Cliente.HasValue ||
            Elegidos.Documento != null || Elegidos.Certificado != null || Elegidos.Autor != null ||
            Elegidos.Desde.HasValue || Elegidos.Hasta.HasValue;

        public static NotasDocumentalVista Construir(IEnumerable<NotasDocumental.Item> notas, IEnumerable<Operacione> operaciones,
            Filtros f, int tamano)
        {
            var porId = operaciones.ToDictionary(o => o.Id);
            var certificados = porId.Values.ToDictionary(o => o.Id,
                o => PanelServicioHelper.CertificadosDe(o).ToDictionary(c => c.Clave, c => c.Estado));
            string NombreCliente(Operacione o) => o.IdClienteNavigation?.RazonSocial ?? "Cliente sin informar";

            var todas = NotasDocumental.Ordenar(notas.Where(n => porId.ContainsKey(n.IdOperacion))).Select(n =>
            {
                var op = porId[n.IdOperacion];
                string? clave = NotasDocumental.ClaveCertificado(n.Categoria);
                string? contenedor = n.IdUnidadTecnica is int u
                    ? op.Unidadestecnicas?.FirstOrDefault(x => x.Id == u)?.NroContenedor : null;
                return new Fila(n, op, NombreCliente(op), contenedor,
                    clave != null && certificados[op.Id].TryGetValue(clave, out var e) ? e : null);
            }).ToList();

            string estado = f.Estado?.ToLowerInvariant() is "fijadas" or "archivadas" or "todas" ? f.Estado!.ToLowerInvariant() : "activas";
            string? certificado = f.Certificado?.ToLowerInvariant() is "listo" or "proceso" or "pendiente" ? f.Certificado!.ToLowerInvariant() : null;
            string? documento = NotasDocumental.Categorias.Any(c => c.Clave == f.Documento) ? f.Documento : null;
            string? autor = string.IsNullOrWhiteSpace(f.Autor) ? null : f.Autor;
            string? buscar = f.Buscar?.Trim();
            bool Contiene(string? texto) => texto != null && texto.Contains(buscar!, StringComparison.OrdinalIgnoreCase);

            var filtradas = todas.Where(x =>
                (string.IsNullOrEmpty(buscar) || Contiene(x.Op.NumeroBooking) || Contiene(x.Cliente) || Contiene(x.Nota.Titulo) ||
                    Contiene(x.Nota.Texto) || Contiene(x.Nota.Autor) || Contiene(x.Contenedor)) &&
                (!f.Cliente.HasValue || x.Op.IdCliente == f.Cliente) &&
                (documento == null || string.Equals(x.Nota.Categoria, documento, StringComparison.OrdinalIgnoreCase)) &&
                (certificado == null || x.Certificado != null && x.Certificado.Clase == (certificado == "listo" ? "ok" : certificado == "proceso" ? "warning" : "danger")) &&
                (autor == null || string.Equals(x.Nota.Autor, autor, StringComparison.OrdinalIgnoreCase)) &&
                (!f.Desde.HasValue || x.Nota.Fecha >= f.Desde.Value.Date) &&
                (!f.Hasta.HasValue || x.Nota.Fecha < f.Hasta.Value.Date.AddDays(1))).ToList();

            var visibles = filtradas.Where(x => estado switch
            {
                "fijadas" => x.Nota.Fijada,
                "archivadas" => x.Nota.Archivada,
                "todas" => true,
                _ => !x.Nota.Archivada
            }).ToList();

            int paginas = Math.Max(1, (int)Math.Ceiling(visibles.Count / (double)tamano));
            int pagina = Math.Clamp(f.Pagina, 1, paginas);
            return new NotasDocumentalVista
            {
                Filas = visibles.Skip((pagina - 1) * tamano).Take(tamano).ToList(),
                Elegidos = new Filtros(buscar, f.Cliente, documento, estado, certificado, autor, f.Desde, f.Hasta, pagina),
                Clientes = todas.GroupBy(x => x.Op.IdCliente)
                    .Select(g => (g.Key, g.First().Cliente)).OrderBy(x => x.Cliente).ToList(),
                Autores = todas.Select(x => x.Nota.Autor).Where(a => !string.IsNullOrWhiteSpace(a))
                    .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(a => a).ToList(),
                Documentos = NotasDocumental.Categorias.Where(c => todas.Any(x => string.Equals(x.Nota.Categoria, c.Clave, StringComparison.OrdinalIgnoreCase))).ToList(),
                Activas = filtradas.Count(x => !x.Nota.Archivada),
                Fijadas = filtradas.Count(x => x.Nota.Fijada),
                Archivadas = filtradas.Count(x => x.Nota.Archivada),
                Total = visibles.Count,
                TotalPaginas = paginas,
                Operaciones = visibles.Select(x => x.Op.Id).Distinct().Count()
            };
        }
    }
}
