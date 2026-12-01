/* =========================================================================
   CENTROS MARÍTIMO Y TRANSPORTE (30-nov)
   Menú lateral por sección, como el Centro documental. Solo muestra u oculta
   bloques: los formularios siguen completos y se guardan igual que antes.
   ========================================================================= */
(function () {
    'use strict';
    const raiz = document.querySelector('.dt-premium');
    if (!raiz) return;
    const op = raiz.dataset.opId || 'x';
    const memoria = new Map();
    const clave = id => 'dt-hub-' + op + '-' + id;

    function leer(id) {
        if (memoria.has(id)) return memoria.get(id);
        try { return sessionStorage.getItem(clave(id)); } catch (_) { return null; }
    }
    function guardar(id, valor) {
        memoria.set(id, valor);
        try { sessionStorage.setItem(clave(id), valor); } catch (_) { /* almacenamiento bloqueado */ }
    }

    const botones = hub => Array.from(hub.querySelectorAll(':scope > .dt-hub__menu > .dt-hub__btn'));
    const secciones = el => (el.dataset.hubSec || '').split(' ');

    function mostrar(hub, seccion) {
        const lista = botones(hub);
        if (!lista.length) return;
        const boton = lista.find(b => b.dataset.hubIr === seccion) || lista[0];
        const activa = boton.dataset.hubIr;
        hub.dataset.activa = activa;
        guardar(hub.dataset.hub, activa);
        lista.forEach(b => {
            const es = b === boton;
            b.classList.toggle('is-activa', es);
            if (es) b.setAttribute('aria-current', 'true'); else b.removeAttribute('aria-current');
        });
        hub.querySelectorAll('[data-hub-sec]').forEach(el => el.classList.toggle('dt-hub-oculto', !secciones(el).includes(activa)));
        const titulo = hub.querySelector('[data-hub-titulo]');
        if (titulo) titulo.textContent = boton.dataset.hubNombre;
        const icono = hub.querySelector('[data-hub-titulo-icono]');
        if (icono) icono.className = 'bi ' + boton.dataset.hubIcono + ' me-1';
    }

    // Al entrar a «Seguimiento GPS» el mapa queda abierto (solo con la ruta completa).
    function abrirMapa(hub) {
        const caja = hub.querySelector('.ter-ruta-wrap:not(.d-none)');
        if (!caja || caja.querySelector('.collapse.show, .collapsing')) return;
        caja.querySelector('.ter-ruta-toggle')?.click();
    }

    // Abre la sección que contiene un dato (botones «Ir» del Centro de la operación).
    window.dtHubMostrarDestino = function (destino) {
        const bloque = destino?.closest?.('[data-hub-sec]');
        const hub = bloque?.closest('.dt-hub');
        if (!hub) return;
        const lista = secciones(bloque);
        if (!lista.includes(hub.dataset.activa)) mostrar(hub, lista[0]);
    };

    window.dtHubIniciar = function () {
        document.querySelectorAll('.dt-hub[data-hub]').forEach(hub => mostrar(hub, leer(hub.dataset.hub)));
    };

    document.addEventListener('click', e => {
        const ir = e.target.closest('[data-hub-ir]');
        const hub = ir?.closest('.dt-hub');
        if (!hub) return;
        mostrar(hub, ir.dataset.hubIr);
        if (ir.dataset.hubIr === 'gps') abrirMapa(hub);
        if (ir.hasAttribute('data-hub-saltar')) hub.scrollIntoView({ behavior: 'smooth', block: 'start' });
    });

    window.dtHubIniciar();
})();
