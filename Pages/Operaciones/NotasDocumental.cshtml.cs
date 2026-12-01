using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AtilsonCargoSpa.Helpers;
using AtilsonCargoSpa.Models;
using AtilsonCargoSpa.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace AtilsonCargoSpa.Pages.Operaciones
{
    /// <summary>Panel dedicado a las notas de Documental de todas las operaciones (solo consulta).</summary>
    public class NotasDocumentalModel : PageModel
    {
        private readonly AtilsonContext _context;

        public NotasDocumentalModel(AtilsonContext context) => _context = context;

        public const int TamanoPagina = 50;

        [BindProperty(SupportsGet = true)] public string? Buscar { get; set; }
        [BindProperty(SupportsGet = true)] public int? Cliente { get; set; }
        [BindProperty(SupportsGet = true)] public string? Documento { get; set; }
        /// <summary>activas (por defecto), fijadas, archivadas o todas.</summary>
        [BindProperty(SupportsGet = true)] public string? Estado { get; set; }
        /// <summary>Estado actual del certificado de la nota: listo, proceso o pendiente.</summary>
        [BindProperty(SupportsGet = true)] public string? Certificado { get; set; }
        [BindProperty(SupportsGet = true)] public string? Autor { get; set; }
        [BindProperty(SupportsGet = true)] public DateTime? Desde { get; set; }
        [BindProperty(SupportsGet = true)] public DateTime? Hasta { get; set; }
        [BindProperty(SupportsGet = true)] public int Pagina { get; set; } = 1;

        public NotasDocumentalVista Vista { get; set; } = new();

        public async Task OnGetAsync()
        {
            var (notas, habilitado) = await NotasDocumentalConsulta.TodasAsync(_context);
            var ids = notas.Select(n => n.IdOperacion).Distinct().ToList();
            var operaciones = ids.Count == 0 ? new List<Operacione>() : await _context.Operaciones.AsNoTracking().AsSplitQuery()
                .Include(o => o.IdClienteNavigation)
                .Include(o => o.OperacionesDocumentales)
                .Include(o => o.Unidadestecnicas)
                .Where(o => ids.Contains(o.Id) && !o.IsDeleted)
                .ToListAsync();
            Vista = NotasDocumentalVista.Construir(notas, operaciones, new NotasDocumentalVista.Filtros(
                Buscar, Cliente, Documento, Estado, Certificado, Autor, Desde, Hasta, Pagina), TamanoPagina);
            Vista.Habilitado = habilitado;
        }
    }
}
