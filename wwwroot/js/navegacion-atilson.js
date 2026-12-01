/* =========================================================================
   ATILSON · Navegación del portal interno y del portal de clientes (nov-2026)

   - Buscador «Ir a» (Ctrl + K o /): salta a cualquier sección y busca bookings.
   - Ruta de la barra superior: cambia de pantalla dentro de la misma sección.
   - Menú contraído: muestra las opciones de cada sección al pasar por encima.
   - Marca la sección en la que se está (también en Detalle y otras subpantallas),
     recuerda la posición del menú y avisa mientras carga la página siguiente.

   Todo se arma a partir del menú lateral ya dibujado, así que respeta las vistas
   permitidas a cada usuario. No modifica los módulos.
   Estilos en wwwroot/css/tema-atilson.css.
   ========================================================================= */
(function () {
    'use strict';

    var body = document.body;
    var menu = document.getElementById('sidebarMenu');
    if (!menu) return;

    var esPortal = body.classList.contains('portal-clientes');
    var INICIO = esPortal ? '/portalcliente' : '/app/dashboard';
    var usuario = body.getAttribute('data-at-usuario') || '';
    var CLAVE_RECIENTES = 'atilson-recientes:' + (esPortal ? 'portal:' : 'erp:') + usuario;
    var CLAVE_SCROLL = 'atilson-menu-scroll:' + (esPortal ? 'portal' : 'erp');

    function escritorio() { return window.innerWidth >= 992; }
    function contraido() { return escritorio() && body.classList.contains('sidebar-collapsed'); }

    function crear(etiqueta, clase, texto) {
        var e = document.createElement(etiqueta);
        if (clase) e.className = clase;
        if (texto != null) e.textContent = texto;
        return e;
    }
    function icono(nombre) {
        var i = crear('i', 'bi ' + nombre);
        i.setAttribute('aria-hidden', 'true');
        return i;
    }
    function sinTildes(t) { return (t || '').normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase(); }
    /* Ruta comparable: sin barra final ni «/Index», en minúsculas. */
    function normal(camino) {
        var p = camino.replace(/\/+$/, '').replace(/\/Index$/i, '').toLowerCase();
        return p === '' || p === '/index' ? INICIO : p;
    }
    function deUrl(href) {
        var u = new URL(href, location.href);
        return { camino: normal(u.pathname), consulta: u.search.toLowerCase() };
    }
    /* Nombre de una opción del menú, sin los números rojos. */
    function nombreDe(enlace) {
        var copia = (enlace.querySelector('.nav-text') || enlace).cloneNode(true);
        copia.querySelectorAll('span, i').forEach(function (x) { x.remove(); });
        return copia.textContent.replace(/\s+/g, ' ').trim();
    }
    function iconoDe(enlace) {
        var i = enlace && enlace.querySelector('i.icon-main');
        var c = i && Array.prototype.find.call(i.classList, function (n) { return n.indexOf('bi-') === 0; });
        return c || 'bi-arrow-right-short';
    }

    /* ---------- El menú como lista de pantallas ---------- */
    var paginas = [];
    (function leerMenu() {
        var grupo = esPortal ? 'Portal de clientes' : 'Inicio';
        Array.prototype.forEach.call(menu.children, function (li) {
            if (li.classList.contains('sidebar-title')) { grupo = li.textContent.trim(); return; }
            if (li.classList.contains('d-none')) return;
            var principal = li.querySelector(':scope > a.nav-link');
            if (!principal) return;
            if (principal.getAttribute('data-bs-toggle') === 'collapse') {
                var seccion = nombreDe(principal);
                li.querySelectorAll('.collapse a.nav-link').forEach(function (a) {
                    if (a.closest('li').classList.contains('d-none') || !a.getAttribute('href')) return;
                    paginas.push({ titulo: nombreDe(a), seccion: seccion, grupo: 'c:' + seccion, href: a.getAttribute('href'), icono: iconoDe(principal), enlace: a, principal: principal });
                });
            } else if (principal.getAttribute('href')) {
                paginas.push({ titulo: nombreDe(principal), seccion: grupo, grupo: 't:' + grupo, href: principal.getAttribute('href'), icono: iconoDe(principal), enlace: principal });
            }
        });
    })();

    /* ---------- Dónde estamos ---------- */
    var aqui = deUrl(location.href);
    function buscarPagina(camino, consulta) {
        var mismas = paginas.filter(function (p) { return deUrl(p.href).camino === camino; });
        if (!mismas.length) return null;
        return mismas.filter(function (p) { var q = deUrl(p.href).consulta; return q && consulta && consulta.indexOf(q.slice(1)) >= 0; })[0] || mismas[0];
    }
    var actual = buscarPagina(aqui.camino, aqui.consulta);
    var padre = null;
    if (!actual) {
        var camino = aqui.camino;
        if (camino.indexOf('/operaciones/') === 0) camino = '/operaciones';
        else if (camino.indexOf('/app/equipo') === 0 || camino === '/app/clientes/solicitudes') camino = '/app/administracion';
        else if (camino.indexOf('/portalcliente/aprobarbl') === 0) camino = '/portalcliente/operaciones';
        while (!padre && camino) {
            padre = buscarPagina(camino, aqui.consulta);
            camino = camino.slice(0, camino.lastIndexOf('/'));
        }
    }
    var marcada = actual || padre;

    function marcarMenu() {
        if (!marcada) return;
        var a = marcada.enlace;
        menu.querySelectorAll('.nav-link.active').forEach(function (x) { if (x !== a && x !== marcada.principal) x.classList.remove('active'); });
        a.classList.add('active');
        if (actual) a.setAttribute('aria-current', 'page');
        var caja = a.closest('.collapse');
        if (caja && marcada.principal) {
            marcada.principal.classList.add('active');
            marcada.principal.setAttribute('aria-expanded', 'true');
            if (!body.classList.contains('sidebar-collapsed')) caja.classList.add('show');
        }
    }

    /* La posición del menú se mantiene al cambiar de página. */
    var cajaMenu = menu;
    function restaurarMenu() {
        try { var y = sessionStorage.getItem(CLAVE_SCROLL); if (y) cajaMenu.scrollTop = parseInt(y, 10) || 0; } catch (e) { }
        var a = menu.querySelector('.nav-link.sub-link.active') || menu.querySelector('.nav-link.active');
        if (!a || !a.offsetParent) return;
        var r = a.getBoundingClientRect(), c = cajaMenu.getBoundingClientRect();
        if (r.bottom > c.bottom || r.top < c.top) a.scrollIntoView({ block: 'nearest' });
    }
    window.addEventListener('pagehide', function () { try { sessionStorage.setItem(CLAVE_SCROLL, cajaMenu.scrollTop); } catch (e) { } });

    /* En pantallas angostas las pestañas de vistas se deslizan: la actual queda a la vista. */
    function mostrarVistaActual() {
        document.querySelectorAll('.contenido-pagina .workspace-nav').forEach(function (nav) {
            var a = nav.querySelector('.active');
            if (!a || nav.scrollWidth <= nav.clientWidth) return;
            var r = a.getBoundingClientRect(), c = nav.getBoundingClientRect();
            nav.scrollLeft += (r.left + r.width / 2) - (c.left + c.width / 2);
        });
    }

    /* ---------- Cuadro flotante (ruta superior y menú contraído) ---------- */
    var flotante = null, anclaFlotante = null, cierreFlotante = null;
    function cerrarFlotante() {
        clearTimeout(cierreFlotante);
        if (!flotante) return;
        flotante.remove(); flotante = null;
        if (anclaFlotante && anclaFlotante.hasAttribute('aria-expanded') && anclaFlotante.classList.contains('at-migas__seccion')) anclaFlotante.setAttribute('aria-expanded', 'false');
        anclaFlotante = null;
    }
    function programarCierre() { clearTimeout(cierreFlotante); cierreFlotante = setTimeout(cerrarFlotante, 220); }
    /* Ubica el cuadro en puntos de pantalla, aunque la página esté dibujada con zoom. */
    function ubicar(caja, x, y) {
        caja.style.left = '0px'; caja.style.top = '0px';
        var a = caja.getBoundingClientRect();
        caja.style.left = '100px'; caja.style.top = '100px';
        var b = caja.getBoundingClientRect();
        var fx = (b.left - a.left) / 100 || 1, fy = (b.top - a.top) / 100 || 1;
        var maxX = window.innerWidth - b.width - 8, maxY = window.innerHeight - b.height - 8;
        caja.style.left = (Math.max(8, Math.min(x, maxX)) - a.left) / fx + 'px';
        caja.style.top = (Math.max(8, Math.min(y, maxY)) - a.top) / fy + 'px';
    }
    function abrirFlotante(ancla, titulo, lista, lado) {
        cerrarFlotante();
        var caja = crear('div', 'at-flotante' + (lado ? ' at-flotante--menu' : ''));
        if (titulo) caja.appendChild(crear('p', 'at-flotante__titulo', titulo));
        lista.forEach(function (p) {
            var a = crear('a', 'at-flotante__item' + (marcada && p.enlace === marcada.enlace ? ' activo' : ''));
            a.href = p.href;
            a.appendChild(icono(p.icono));
            a.appendChild(crear('span', '', p.titulo));
            var n = p.enlace.querySelector('[class*="nav-badge"]:not([hidden])');
            if (n && n.textContent.trim()) a.appendChild(crear('b', '', n.textContent.trim()));
            caja.appendChild(a);
        });
        body.appendChild(caja);
        flotante = caja; anclaFlotante = ancla;
        var r = ancla.getBoundingClientRect();
        if (lado) ubicar(caja, document.querySelector('.sidebar').getBoundingClientRect().right + 6, r.top - 4);
        else ubicar(caja, r.left - 6, r.bottom + 8);
        caja.addEventListener('mouseenter', function () { clearTimeout(cierreFlotante); });
        caja.addEventListener('mouseleave', function () { if (lado) programarCierre(); });
    }
    document.addEventListener('pointerdown', function (e) {
        if (flotante && !flotante.contains(e.target) && !(anclaFlotante && anclaFlotante.contains(e.target))) cerrarFlotante();
    });
    document.addEventListener('keydown', function (e) {
        if (e.key !== 'Escape' || !flotante) return;
        var a = anclaFlotante; cerrarFlotante(); if (a && a.focus) a.focus();
    });
    window.addEventListener('resize', cerrarFlotante);

    /* ---------- Ruta de la barra superior ---------- */
    function prepararRuta() {
        var ruta = document.querySelector('.barra-superior .ruta-actual');
        if (!ruta || !marcada) return;
        var hermanas = paginas.filter(function (p) { return p.grupo === marcada.grupo; });
        if (marcada.grupo === 't:Inicio') return;
        var tituloVista = (ruta.querySelector('b') || {}).textContent || document.title.split(' - ')[0];
        ruta.textContent = '';
        var seccion;
        if (hermanas.length > 1) {
            seccion = crear('button', 'at-migas__seccion', marcada.seccion);
            seccion.type = 'button';
            seccion.title = 'Ver las pantallas de ' + marcada.seccion;
            seccion.setAttribute('aria-expanded', 'false');
            seccion.appendChild(icono('bi-chevron-down'));
            seccion.addEventListener('click', function () {
                if (flotante && anclaFlotante === seccion) { cerrarFlotante(); return; }
                abrirFlotante(seccion, marcada.seccion, hermanas, false);
                seccion.setAttribute('aria-expanded', 'true');
                var primero = flotante.querySelector('.activo') || flotante.querySelector('a');
                if (primero) primero.focus({ preventScroll: true });
            });
        } else seccion = crear('span', '', marcada.seccion);
        ruta.appendChild(seccion);
        function separador() { ruta.appendChild(icono('bi-chevron-right')); }
        if (!actual) {
            separador();
            var enlace = crear('a', 'at-migas__enlace', marcada.titulo);
            enlace.href = marcada.href;
            ruta.appendChild(enlace);
        }
        var ultimo = tituloVista.trim();
        if (ultimo && ultimo !== marcada.seccion && (actual || ultimo !== marcada.titulo)) {
            separador();
            ruta.appendChild(crear('b', '', ultimo));
        }
    }

    /* ---------- Menú contraído: opciones de cada sección al pasar por encima ---------- */
    function mostrarOpciones(li) {
        var principal = li.querySelector(':scope > a.nav-link');
        if (!principal) return;
        var lista = paginas.filter(function (p) { return p.principal ? p.principal === principal : p.enlace === principal; });
        if (!lista.length) return;
        // El globo propio reemplaza al del navegador.
        if (principal.title) { principal.setAttribute('data-titulo', principal.title); principal.removeAttribute('title'); }
        abrirFlotante(principal, lista[0].principal ? lista[0].seccion : '', lista, true);
    }
    menu.querySelectorAll(':scope > li.nav-item:not(.sidebar-title)').forEach(function (li) {
        li.addEventListener('mouseenter', function () { if (contraido()) { clearTimeout(cierreFlotante); mostrarOpciones(li); } });
        li.addEventListener('mouseleave', function () { if (contraido()) programarCierre(); });
        li.addEventListener('focusin', function () { if (contraido()) mostrarOpciones(li); });
    });
    // En captura sobre window: con el menú contraído, tocar una sección muestra sus opciones.
    window.addEventListener('click', function (e) {
        if (!contraido() || !e.target.closest) return;
        var t = e.target.closest('#sidebarMenu [data-bs-toggle="collapse"]');
        if (!t) return;
        e.preventDefault(); e.stopPropagation();
        mostrarOpciones(t.closest('li'));
        var a = flotante && flotante.querySelector('a');
        if (a) a.focus({ preventScroll: true });
    }, true);

    /* ---------- Visitados hace poco ---------- */
    function leerRecientes() {
        try { var l = JSON.parse(localStorage.getItem(CLAVE_RECIENTES) || '[]'); return Array.isArray(l) ? l : []; } catch (e) { return []; }
    }
    function esteDestino() {
        var q = new URLSearchParams(location.search);
        ['handler', 'correoBooking'].forEach(function (k) { q.delete(k); });
        var s = q.toString();
        return location.pathname + (s ? '?' + s : '');
    }
    function anotarVisita() {
        if (!padre) return; // las pantallas del menú ya salen siempre
        var titulo = document.title.split(' - ')[0].trim();
        if (!titulo) return;
        var href = esteDestino();
        var lista = leerRecientes().filter(function (r) { return r.href !== href; });
        lista.unshift({ href: href, titulo: titulo, seccion: marcada.seccion + ' · ' + marcada.titulo, icono: marcada.icono });
        try { localStorage.setItem(CLAVE_RECIENTES, JSON.stringify(lista.slice(0, 6))); } catch (e) { }
    }

    /* ---------- Buscador «Ir a» ---------- */
    var principalOps = paginas.filter(function (p) { return deUrl(p.href).camino === (esPortal ? '/portalcliente/operaciones' : '/operaciones'); })[0];

    function destinos() {
        var lista = paginas.map(function (p) { return { titulo: p.titulo, sub: p.seccion, href: p.href, icono: p.icono }; });
        if (!esPortal && principalOps) {
            [['Marítimo', '/Operaciones/Maritimo', 'bi-water'], ['Transporte', '/Operaciones/Transporte', 'bi-truck'],
             ['Documental', '/Operaciones/Documental', 'bi-file-earmark-check'], ['Históricos', '/Operaciones/Historicos', 'bi-clock-history']].forEach(function (v) {
                lista.push({ titulo: v[0], sub: 'Operaciones · Vistas', href: v[1], icono: v[2] });
            });
            lista.push({ titulo: 'Nueva operación', sub: 'Operaciones', href: '/Operaciones/Create', icono: 'bi-plus-circle' });
        }
        var perfil = document.querySelector('.sidebar .user-perfil');
        if (perfil && !lista.some(function (d) { return d.titulo === 'Mi perfil'; }))
            lista.push({ titulo: 'Mi perfil', sub: 'Mi cuenta', href: perfil.getAttribute('href'), icono: 'bi-person-circle' });
        return lista;
    }
    function acciones() {
        var oscuro = document.documentElement.getAttribute('data-tema') === 'oscuro';
        var boton = document.querySelector('[data-tema-boton]');
        return boton ? [{ titulo: oscuro ? 'Cambiar a modo claro' : 'Cambiar a modo oscuro', sub: 'Apariencia', icono: oscuro ? 'bi-sun' : 'bi-moon-stars', accion: function () { boton.click(); } }] : [];
    }

    var dialogo, campo, listado, opciones = [], elegida = 0;
    function puntaje(d, palabras, frase) {
        var t = sinTildes(d.titulo), todo = t + ' ' + sinTildes(d.sub);
        if (!palabras.every(function (p) { return todo.indexOf(p) >= 0; })) return 0;
        if (t.indexOf(frase) === 0) return 4;
        if ((' ' + t).indexOf(' ' + frase) >= 0) return 3;
        return t.indexOf(frase) >= 0 ? 2 : 1;
    }
    function pintar() {
        var texto = campo.value.trim(), grupos = [];
        if (!texto) {
            var esta = esteDestino();
            var recientes = leerRecientes().filter(function (r) { return r.href !== esta; }).slice(0, 4);
            if (recientes.length) grupos.push(['Visitados hace poco', recientes.map(function (r) { return { titulo: r.titulo, sub: r.seccion, href: r.href, icono: r.icono }; })]);
            grupos.push(['Ir a', destinos()]);
            grupos.push(['Acciones', acciones()]);
        } else {
            var frase = sinTildes(texto), palabras = frase.split(/\s+/);
            var vistos = {};
            var encontrados = destinos().concat(leerRecientes().map(function (r) { return { titulo: r.titulo, sub: r.seccion, href: r.href, icono: r.icono }; }), acciones())
                .map(function (d) { return { d: d, n: puntaje(d, palabras, frase) }; })
                .filter(function (x) { if (!x.n) return false; var k = x.d.href || x.d.titulo; if (vistos[k]) return false; vistos[k] = 1; return true; })
                .sort(function (a, b) { return b.n - a.n; })
                .map(function (x) { return x.d; });
            var bookings = null;
            if (principalOps && texto.length >= 2) {
                var url = esPortal
                    ? principalOps.href + '?SearchString=' + encodeURIComponent(texto)
                    : principalOps.href + '?Buscar=' + encodeURIComponent(texto) + '&Historial=true';
                bookings = [esPortal ? 'Buscar en tus embarques' : 'Buscar en operaciones', [{
                    titulo: 'Buscar «' + texto + '»',
                    sub: esPortal ? 'Booking o contenedor en Mis operaciones' : 'Booking, contenedor, cliente o nave en el Main Board',
                    href: url, icono: 'bi-search'
                }]];
            }
            if (encontrados.length) grupos.push(['Ir a', encontrados]);
            // Un texto con números suele ser un booking o contenedor: va primero.
            if (bookings) { if (/\d/.test(texto) || !encontrados.length) grupos.unshift(bookings); else grupos.push(bookings); }
        }
        listado.textContent = ''; opciones = [];
        grupos.forEach(function (g) {
            if (!g[1].length) return;
            var cab = crear('p', 'at-paleta__grupo', g[0]); cab.setAttribute('role', 'presentation'); listado.appendChild(cab);
            g[1].forEach(function (d) {
                var o = crear(d.href ? 'a' : 'button', 'at-paleta__item');
                if (d.href) o.href = d.href; else o.type = 'button';
                o.id = 'atOpcion' + opciones.length; o.setAttribute('role', 'option'); o.tabIndex = -1;
                var ic = crear('span', 'at-paleta__icono'); ic.appendChild(icono(d.icono)); o.appendChild(ic);
                var tx = crear('span', 'at-paleta__texto'); tx.appendChild(crear('b', '', d.titulo)); tx.appendChild(crear('small', '', d.sub || '')); o.appendChild(tx);
                o.appendChild(icono('bi-arrow-return-left'));
                var n = opciones.length;
                o.addEventListener('mousemove', function () { elegir(n, false); });
                o.addEventListener('click', function () {
                    if (d.accion) { cerrar(); d.accion(); }
                    else setTimeout(cerrar, 0);
                });
                listado.appendChild(o); opciones.push(o);
            });
        });
        if (!opciones.length) listado.appendChild(crear('p', 'at-paleta__vacio', 'No hay secciones con ese nombre.'));
        listado.scrollTop = 0;
        elegir(0, false);
    }
    function elegir(n, mover) {
        if (!opciones.length) { campo.removeAttribute('aria-activedescendant'); return; }
        elegida = (n + opciones.length) % opciones.length;
        opciones.forEach(function (o, i) { var si = i === elegida; o.classList.toggle('elegida', si); o.setAttribute('aria-selected', si ? 'true' : 'false'); });
        campo.setAttribute('aria-activedescendant', opciones[elegida].id);
        if (mover) { if (elegida === 0) listado.scrollTop = 0; else opciones[elegida].scrollIntoView({ block: 'nearest' }); }
    }
    function construir() {
        dialogo = crear('dialog', 'at-paleta');
        dialogo.setAttribute('aria-label', 'Ir a una sección o buscar');
        var caja = crear('div', 'at-paleta__caja');
        var cab = crear('div', 'at-paleta__cab');
        cab.appendChild(icono('bi-search'));
        campo = crear('input', 'at-paleta__campo');
        campo.type = 'text'; campo.autocomplete = 'off'; campo.spellcheck = false;
        campo.setAttribute('role', 'combobox'); campo.setAttribute('aria-expanded', 'true'); campo.setAttribute('aria-controls', 'atPaletaLista');
        campo.setAttribute('aria-label', 'Buscar');
        cab.appendChild(campo);
        var salir = crear('button', 'at-paleta__cerrar'); salir.type = 'button'; salir.setAttribute('aria-label', 'Cerrar'); salir.appendChild(icono('bi-x-lg'));
        salir.addEventListener('click', cerrar);
        cab.appendChild(salir);
        listado = crear('div', 'at-paleta__lista'); listado.id = 'atPaletaLista'; listado.setAttribute('role', 'listbox');
        var pie = crear('p', 'at-paleta__pie');
        [['↑ ↓', 'moverse'], ['Enter', 'abrir'], ['Esc', 'cerrar']].forEach(function (k) {
            var s = crear('span'); s.appendChild(crear('kbd', '', k[0])); s.appendChild(document.createTextNode(' ' + k[1])); pie.appendChild(s);
        });
        caja.appendChild(cab); caja.appendChild(listado); caja.appendChild(pie);
        dialogo.appendChild(caja);
        body.appendChild(dialogo);
        campo.addEventListener('input', pintar);
        dialogo.addEventListener('click', function (e) { if (e.target === dialogo) cerrar(); });
        dialogo.addEventListener('keydown', function (e) {
            e.stopPropagation();
            if (e.key === 'ArrowDown') { e.preventDefault(); elegir(elegida + 1, true); }
            else if (e.key === 'ArrowUp') { e.preventDefault(); elegir(elegida - 1, true); }
            else if (e.key === 'Enter' && e.target === campo) {
                e.preventDefault();
                var o = opciones[elegida];
                if (!o) return;
                if ((e.ctrlKey || e.metaKey) && o.href) { window.open(o.href, '_blank', 'noopener'); cerrar(); }
                else o.click();
            } else if (e.key === 'Escape') { e.preventDefault(); cerrar(); }
            else if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') { e.preventDefault(); cerrar(); }
        });
    }
    function abrir() {
        // Con una ventana emergente abierta no se interrumpe lo que se está haciendo.
        if (document.querySelector('.modal.show, .swal2-container:not(.swal2-top-end):not(.swal2-bottom-end)')) return;
        if (!dialogo) construir();
        if (dialogo.open || !dialogo.showModal) return;
        cerrarFlotante();
        if (window.menuMovil) window.menuMovil(false);
        campo.value = '';
        campo.placeholder = window.innerWidth < 600 ? 'Sección, booking o contenedor'
            : esPortal ? 'Escribe una sección, un booking o un contenedor' : 'Escribe una sección, un booking, un contenedor o un cliente';
        dialogo.showModal();
        pintar();
        campo.focus();
    }
    function cerrar() { if (dialogo && dialogo.open) dialogo.close(); }

    document.querySelectorAll('[data-at-buscar]').forEach(function (b) { b.addEventListener('click', abrir); });
    document.querySelectorAll('[data-at-menu]').forEach(function (b) { b.addEventListener('click', function () { if (window.menuMovil) window.menuMovil(true); }); });
    if (/Mac|iPhone|iPad/.test(navigator.platform || '')) document.querySelectorAll('.at-buscar kbd').forEach(function (k) { k.textContent = '⌘ K'; });
    document.addEventListener('keydown', function (e) {
        if ((e.ctrlKey || e.metaKey) && !e.altKey && !e.shiftKey && (e.key || '').toLowerCase() === 'k') { e.preventDefault(); abrir(); return; }
        if (e.key === '/' && !e.ctrlKey && !e.metaKey && !e.altKey && !e.defaultPrevented) {
            var t = e.target;
            if (t && (t.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(t.tagName) || (t.closest && t.closest('.select2-container')))) return;
            e.preventDefault(); abrir();
        }
    });

    /* ---------- Aviso de carga entre páginas ---------- */
    var barra = null, esperaBarra = null, topeBarra = null;
    function quitarCarga() {
        clearTimeout(esperaBarra); clearTimeout(topeBarra);
        if (barra) { barra.remove(); barra = null; }
    }
    function iniciarCarga() {
        quitarCarga();
        esperaBarra = setTimeout(function () {
            barra = crear('div', 'at-progreso'); barra.setAttribute('role', 'progressbar'); barra.setAttribute('aria-label', 'Cargando');
            body.appendChild(barra);
        }, 160);
        topeBarra = setTimeout(quitarCarga, 12000);
    }
    /* Descargas y archivos no cambian de página. */
    var ES_ARCHIVO = /handler=|\/uploads\/|pdf|descargar|exportar|excel|\.(?:docx?|xlsx?|csv|zip|png|jpe?g|webp|eml)(?:$|\?)/i;
    window.addEventListener('click', function (e) {
        if (e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey || !e.target.closest) return;
        var a = e.target.closest('a[href]');
        if (!a || a.hasAttribute('download') || (a.target && a.target !== '_self')) return;
        var h = a.getAttribute('href');
        if (!h || h.charAt(0) === '#' || /^(?:javascript|mailto|tel|blob|data):/i.test(h)) return;
        var u = new URL(a.href, location.href);
        if (u.origin !== location.origin || ES_ARCHIVO.test(u.pathname + u.search)) return;
        if (u.pathname === location.pathname && u.search === location.search && u.hash) return;
        // Se revisa después: otro código de la página puede haber cancelado el clic.
        setTimeout(function () { if (!e.defaultPrevented) iniciarCarga(); }, 0);
    });
    window.addEventListener('pageshow', quitarCarga);

    /* ---------- Inicio ---------- */
    function iniciar() {
        marcarMenu();
        restaurarMenu();
        prepararRuta();
        anotarVisita();
        mostrarVistaActual();
    }
    // Después del código del menú de cada plantilla.
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', iniciar);
    else iniciar();
})();
