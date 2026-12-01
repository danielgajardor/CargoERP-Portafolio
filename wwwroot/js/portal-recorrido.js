/* =========================================================================
   Recorrido guiado animado del Portal de Clientes (proyecto de título).

   JavaScript puro, sin librerías. Estilos en wwwroot/css/portal-recorrido.css.
   - Se abre con cualquier elemento [data-recorrido] y con el botón flotante.
   - Recorre varias páginas: el avance se guarda en sessionStorage y continúa
     al cargar la siguiente.
   - Solo señala elementos de la pantalla: no envía formularios ni cambia datos.

   Para editar textos o pasos, modificar la lista SECCIONES.
   ========================================================================= */
(function () {
    'use strict';

    var body = document.body;
    if (!body.classList.contains('portal-clientes')) return;

    var CLAVE = 'recorrido-portal:' + (body.getAttribute('data-at-usuario') || '');
    var DURACION = 7500; // milisegundos por paso en reproducción automática

    // Cada paso: [selectores CSS (se usa el primero visible), título, texto]
    var SECCIONES = [
        { ruta: '/PortalCliente/Index', nombre: 'Inicio', icono: 'bi-house-door-fill', pasos: [
            [['.pc-hero'], 'Tu punto de partida', 'Resumen del portal con accesos para cotizar, solicitar un servicio y revisar itinerarios.'],
            [['.pc-kpis', '.pc-kpi'], 'Indicadores', 'Cargas activas, embarques finalizados y saldo pendiente de un vistazo.'],
            [['.pc-alert', '.pc-resumen'], 'Lo que requiere tu atención', 'Aquí aparecen los pendientes, como un borrador de B/L por revisar.']
        ] },
        { ruta: '/PortalCliente/Operaciones', nombre: 'Mis operaciones', icono: 'bi-box-seam', pasos: [
            [['.pc-toolbar'], 'Busca y filtra', 'Encuentra un embarque por booking o contenedor y filtra por estado.'],
            [['.pc-ships > :first-child', '.pc-ships', '.pc-empty'], 'Cada embarque', 'Ruta, avance e hitos. Al abrirlo ves transporte, documentos y estado de cuenta.']
        ] },
        { ruta: '/PortalCliente/SolicitarCotizacion', nombre: 'Solicitar cotización', icono: 'bi-calculator', pasos: [
            [['.af-flow', '.af-head'], 'Del requerimiento a la oferta', 'Este es el camino que sigue tu solicitud.'],
            [['.af-panel', '.af-wrap'], 'Completa el formulario', 'Elige los servicios y describe tu carga. El recorrido no envía nada.']
        ] },
        { ruta: '/PortalCliente/MisCotizaciones', nombre: 'Mis cotizaciones', icono: 'bi-chat-square-text', pasos: [
            [['.mc-filters', '.mc-head'], 'Seguimiento', 'Filtra tus cotizaciones según su estado.'],
            [['.mc-list > :first-child', '.mc-list', '.mc-empty'], 'Tus propuestas', 'Detalle de cada cotización solicitada y su respuesta.']
        ] },
        { ruta: '/PortalCliente/SolicitarReserva', nombre: 'Solicitar servicio', icono: 'bi-calendar-check', pasos: [
            [['.af-flow', '.af-head'], 'Reserva un servicio', 'Aquí comienza una nueva solicitud de embarque.'],
            [['.af-panel', '.af-wrap'], 'Datos de la reserva', 'Servicios, ruta, salida, carga y planta.']
        ] },
        { ruta: '/PortalCliente/Itinerarios', nombre: 'Itinerarios de naves', icono: 'bi-calendar2-week', pasos: [
            [['.it-search'], 'Busca una ruta', 'Indica puerto de origen y destino para ver las salidas.'],
            [['.it-results-head', '.it-empty'], 'Próximas salidas', 'Fechas de zarpe y arribo para planificar tu carga.']
        ] },
        { ruta: '/PortalCliente/Facturas', nombre: 'Estado de cuenta', icono: 'bi-cash-coin', pasos: [
            [['.pc-fhero'], 'Tu cuenta', 'Saldo y avance de pagos.'],
            [['.pc-kpis'], 'Cifras clave', 'Totales facturados, pagados y pendientes.'],
            [['.pc-tools', '.pc-panel', '.pc-empty'], 'Detalle y descargas', 'Filtra tus movimientos y descarga el estado de cuenta en PDF o Excel.']
        ] },
        { ruta: '/PortalCliente/Documentos', nombre: 'Matriz y documentos', icono: 'bi-folder-check', pasos: [
            [['.pc-dhero'], 'Bóveda documental', 'Los documentos de tus embarques, en un solo lugar.'],
            [['#pcCarpetas .pc-toolbar'], 'Encuentra una carpeta', 'Busca por booking, contenedor o puerto, o filtra por estado.'],
            [['.pc-folders > :first-child', '.pc-empty'], 'Carpeta por operación', 'Pulsa «Probar» y ábrela para ver y descargar certificados.']
        ] },
        { ruta: '/PortalCliente/MisUbicaciones', nombre: 'Mis plantas', icono: 'bi-geo-alt-fill', pasos: [
            [['.ub-lista', '.ub-vacio', '.af-section'], 'Tus plantas', 'Lugares de carga registrados por tu empresa.'],
            [['.ub-form'], 'Agrega una planta', 'Registra una dirección para usarla en tus reservas.']
        ] },
        { ruta: '/PortalCliente/Notificaciones', nombre: 'Avisos', icono: 'bi-bell-fill', pasos: [
            [['.av-filtros', '.af-head'], 'Tus avisos', 'Filtra novedades por tipo o revisa solo las no leídas.'],
            [['.av-pref'], 'Preferencias', 'Elige qué avisos quieres recibir por correo.']
        ] },
        { ruta: '/PortalCliente/Soporte', nombre: 'Soporte', icono: 'bi-headset', pasos: [
            [['.so-app', '.so'], 'Habla con el equipo', 'Crea una consulta y sigue la conversación desde aquí.']
        ] },
        { ruta: '/PortalCliente/Perfil', nombre: 'Mi perfil', icono: 'bi-person-circle', pasos: [
            [['.pf-grid', '.pf'], 'Tu cuenta', 'Datos personales, foto y seguridad.']
        ] }
    ];

    var reducir = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    var estado = leer();          // { s: sección, p: paso, solo: bool, auto: bool, pausa: bool }
    var capa = null, foco = null, tarjeta = null, pildora = null, lanzador = null;
    var objetivo = null, cuadro = null, reloj = null, restante = DURACION, inicioReloj = 0, devolverFoco = null;

    /* ---------- Utilidades ---------- */
    function leer() { try { return JSON.parse(sessionStorage.getItem(CLAVE)); } catch (e) { return null; } }
    function guardar() {
        try {
            if (estado) sessionStorage.setItem(CLAVE, JSON.stringify(estado));
            else sessionStorage.removeItem(CLAVE);
        } catch (e) { }
    }
    function normal(ruta) {
        var r = ruta.toLowerCase().replace(/\/+$/, '').replace(/\/index$/, '');
        return r || '/portalcliente';
    }
    function estoyEn(ruta) { return normal(location.pathname) === normal(ruta); }
    function el(etiqueta, clase, texto) {
        var e = document.createElement(etiqueta);
        if (clase) e.className = clase;
        if (texto != null) e.textContent = texto;
        return e;
    }
    function icono(nombre) { var i = el('i', 'bi ' + nombre); i.setAttribute('aria-hidden', 'true'); return i; }
    function boton(clase, texto, ic, accion) {
        var b = el('button', clase);
        b.type = 'button';
        if (ic) b.appendChild(icono(ic));
        if (texto) b.appendChild(el('span', '', texto));
        b.addEventListener('click', accion);
        return b;
    }
    function visible(e) {
        if (!e) return false;
        var r = e.getBoundingClientRect(), s = getComputedStyle(e);
        return r.width > 4 && r.height > 4 && s.visibility !== 'hidden' && s.display !== 'none' &&
            r.right > 0 && r.left < window.innerWidth;
    }
    function buscar(selectores) {
        for (var i = 0; i < selectores.length; i++) {
            var lista = document.querySelectorAll(selectores[i]);
            for (var j = 0; j < lista.length; j++) if (visible(lista[j])) return lista[j];
        }
        return null;
    }

    /* ---------- Lanzador: recorrido completo o por sección ---------- */
    function abrirLanzador() {
        cerrarTodo();
        devolverFoco = document.activeElement;
        lanzador = el('dialog', 'rg-lanzador');
        lanzador.setAttribute('aria-label', 'Recorrido guiado');
        var cab = el('div', 'rg-lanzador__cab');
        cab.appendChild(el('p', 'rg-eyebrow', 'Portal de clientes'));
        cab.appendChild(el('h2', '', 'Recorrido guiado'));
        cab.appendChild(el('p', '', 'Mira todo el portal o prueba una sola sección.'));
        cab.appendChild(boton('rg-play', 'Reproducir recorrido completo', 'bi-play-fill', function () { comenzar(0, false); }));
        var cerrar = boton('rg-x', '', 'bi-x-lg', function () { lanzador.close(); });
        cerrar.setAttribute('aria-label', 'Cerrar');
        cab.appendChild(cerrar);
        var rejilla = el('div', 'rg-rejilla');
        SECCIONES.forEach(function (sec, n) {
            var b = boton('rg-seccion', sec.nombre, sec.icono, function () { comenzar(n, true); });
            b.style.setProperty('--i', n);
            rejilla.appendChild(b);
        });
        lanzador.appendChild(cab);
        lanzador.appendChild(rejilla);
        lanzador.addEventListener('click', function (e) { if (e.target === lanzador) lanzador.close(); });
        lanzador.addEventListener('keydown', function (e) { e.stopPropagation(); });
        lanzador.addEventListener('close', function () { if (lanzador) { lanzador.remove(); lanzador = null; } });
        body.appendChild(lanzador);
        lanzador.showModal();
    }

    function comenzar(seccion, solo) {
        if (lanzador) lanzador.close();
        estado = { s: seccion, p: 0, solo: solo, auto: !reducir, pausa: false };
        guardar();
        ir();
    }

    /* Lleva a la página del paso actual o lo muestra si ya estamos en ella. */
    function ir() {
        var sec = SECCIONES[estado.s];
        if (!sec) { terminar(false); return; }
        if (estoyEn(sec.ruta)) { mostrar(); return; }
        quitarCapa();
        var cortina = el('div', 'rg-cortina');
        var c = el('div');
        c.appendChild(icono(sec.icono));
        c.appendChild(el('p', 'rg-eyebrow', 'Siguiente sección'));
        c.appendChild(el('h2', '', sec.nombre));
        cortina.appendChild(c);
        body.appendChild(cortina);
        guardar();
        setTimeout(function () { location.assign(sec.ruta); }, reducir ? 0 : 850);
    }

    /* ---------- Capa de foco y tarjeta ---------- */
    function crearCapa() {
        if (capa) return;
        devolverFoco = devolverFoco || document.activeElement;
        if (window.menuMovil) window.menuMovil(false);
        document.querySelectorAll('.pc-reveal').forEach(function (x) { x.classList.add('in'); });
        capa = el('div', 'rg-capa');
        foco = el('div', 'rg-foco');
        tarjeta = el('section', 'rg-tarjeta');
        tarjeta.setAttribute('role', 'dialog');
        tarjeta.setAttribute('aria-modal', 'true');
        tarjeta.setAttribute('aria-labelledby', 'rgTitulo');
        tarjeta.tabIndex = -1;
        capa.appendChild(foco);
        capa.appendChild(tarjeta);
        body.appendChild(capa);
        body.classList.add('rg-activo');
        seguir();
    }
    function quitarCapa() {
        detenerReloj();
        cancelAnimationFrame(cuadro);
        if (capa) capa.remove();
        capa = foco = tarjeta = objetivo = null;
        body.classList.remove('rg-activo');
    }
    function quitarPildora() { if (pildora) { pildora.remove(); pildora = null; } }
    function cerrarTodo() { quitarCapa(); quitarPildora(); }

    function mostrar() {
        quitarPildora();
        crearCapa();
        var sec = SECCIONES[estado.s], paso = sec.pasos[estado.p];
        guardar();
        objetivo = buscar(paso[0]);
        if (objetivo) {
            var alto = objetivo.getBoundingClientRect().height;
            objetivo.scrollIntoView({ behavior: reducir ? 'auto' : 'smooth', block: alto > window.innerHeight * .55 ? 'start' : 'center' });
        }
        dibujarTarjeta(sec, paso);
        restante = DURACION;
        detenerReloj();
        if (estado.auto && !estado.pausa) iniciarReloj();
    }

    function dibujarTarjeta(sec, paso) {
        tarjeta.textContent = '';
        tarjeta.classList.remove('rg-entra');
        void tarjeta.offsetWidth; // reinicia la animación de entrada
        tarjeta.classList.add('rg-entra');

        var total = SECCIONES.reduce(function (n, x) { return n + x.pasos.length; }, 0);
        var hechos = SECCIONES.slice(0, estado.s).reduce(function (n, x) { return n + x.pasos.length; }, 0) + estado.p + 1;
        var avance = estado.solo ? (estado.p + 1) / sec.pasos.length : hechos / total;

        var barra = el('div', 'rg-barra'), relleno = el('span');
        relleno.style.width = (avance * 100) + '%';
        barra.appendChild(relleno);
        tarjeta.appendChild(barra);

        var cab = el('div', 'rg-tarjeta__cab'), ic = el('span', 'rg-icono');
        ic.appendChild(icono(sec.icono));
        cab.appendChild(ic);
        var tx = el('div');
        tx.appendChild(el('p', 'rg-eyebrow', sec.nombre + ' · ' + (estado.p + 1) + ' de ' + sec.pasos.length));
        var h = el('h3', '', paso[1]);
        h.id = 'rgTitulo';
        tx.appendChild(h);
        cab.appendChild(tx);
        var x = boton('rg-x', '', 'bi-x-lg', function () { terminar(false); });
        x.setAttribute('aria-label', 'Salir del recorrido');
        cab.appendChild(x);
        tarjeta.appendChild(cab);

        var texto = el('p', 'rg-texto', objetivo ? paso[2] : paso[2] + ' (Este bloque no está disponible en esta pantalla ahora).');
        texto.setAttribute('aria-live', 'polite');
        tarjeta.appendChild(texto);

        var pie = el('div', 'rg-pie');
        var atras = boton('rg-btn', '', 'bi-arrow-left', anterior);
        atras.setAttribute('aria-label', 'Paso anterior');
        atras.disabled = estado.p === 0 && (estado.solo || estado.s === 0);
        pie.appendChild(atras);
        var reproducir = boton('rg-btn rg-pausa', '', estado.auto && !estado.pausa ? 'bi-pause-fill' : 'bi-play-fill', alternar);
        reproducir.setAttribute('aria-label', estado.auto && !estado.pausa ? 'Pausar' : 'Reproducir');
        pie.appendChild(reproducir);
        pie.appendChild(boton('rg-btn rg-probar', 'Probar', 'bi-hand-index-thumb', probar));
        var ultimo = estado.p === sec.pasos.length - 1 && (estado.solo || estado.s === SECCIONES.length - 1);
        pie.appendChild(boton('rg-btn rg-principal', ultimo ? 'Finalizar' : 'Siguiente', ultimo ? 'bi-check-lg' : 'bi-arrow-right', siguiente));
        tarjeta.appendChild(pie);

        var tiempo = el('div', 'rg-tiempo' + (estado.auto && !estado.pausa ? ' corre' : ''));
        tiempo.style.setProperty('--rg-duracion', DURACION + 'ms');
        tarjeta.appendChild(tiempo);
        tarjeta.focus({ preventScroll: true });
    }

    /* El foco y la tarjeta siguen al elemento aunque la página se mueva. */
    function seguir() {
        if (!capa) return;
        // Corrige el posible zoom de la página al convertir puntos de pantalla.
        var escala = capa.getBoundingClientRect().width / (capa.offsetWidth || 1) || 1;
        var ancho = window.innerWidth, alto = window.innerHeight, m = 8;
        var r = objetivo && objetivo.isConnected ? objetivo.getBoundingClientRect() : null;
        var caja = tarjeta.getBoundingClientRect(), x, y;
        if (r) {
            var movil = ancho < 700;
            var arriba = Math.max(m, r.top - m), izq = Math.max(m, r.left - m);
            var abajo = Math.min(alto - m, r.bottom + m), der = Math.min(ancho - m, r.right + m);
            // Un bloque muy alto deja espacio para la tarjeta.
            var limite = alto - caja.height - 3 * m;
            if (abajo - arriba > limite && alto - abajo < caja.height + m && arriba < caja.height + m) abajo = Math.max(arriba + 80, limite);
            colocar(foco, izq, arriba, der - izq, Math.max(0, abajo - arriba), escala);
            if (movil) {
                x = (ancho - caja.width) / 2;
                y = (arriba + abajo) / 2 > alto / 2 ? m : alto - caja.height - m;
            } else if (alto - abajo >= caja.height + 2 * m) { x = izq; y = abajo + 12; }
            else if (arriba >= caja.height + 2 * m) { x = izq; y = arriba - caja.height - 12; }
            else if (ancho - der >= caja.width + 2 * m) { x = der + 12; y = arriba; }
            else if (izq >= caja.width + 2 * m) { x = izq - caja.width - 12; y = arriba; }
            else { x = ancho - caja.width - 16; y = alto - caja.height - 16; }
        } else {
            colocar(foco, ancho / 2, alto / 2, 0, 0, escala);
            x = (ancho - caja.width) / 2;
            y = (alto - caja.height) / 2;
        }
        x = Math.max(m, Math.min(x, ancho - caja.width - m));
        y = Math.max(m, Math.min(y, alto - caja.height - m));
        tarjeta.style.left = (x / escala) + 'px';
        tarjeta.style.top = (y / escala) + 'px';
        cuadro = requestAnimationFrame(seguir);
    }
    function colocar(e, x, y, w, h, escala) {
        e.style.left = (x / escala) + 'px';
        e.style.top = (y / escala) + 'px';
        e.style.width = (w / escala) + 'px';
        e.style.height = (h / escala) + 'px';
    }

    /* ---------- Reproducción ---------- */
    function iniciarReloj() { inicioReloj = Date.now(); reloj = setTimeout(siguiente, restante); }
    function detenerReloj() { clearTimeout(reloj); reloj = null; }
    function alternar() {
        var barra = tarjeta.querySelector('.rg-tiempo');
        var corriendo = estado.auto && !estado.pausa;
        if (corriendo) {
            estado.pausa = true;
            restante = Math.max(800, restante - (Date.now() - inicioReloj));
            detenerReloj();
            barra.classList.add('detenida');
        } else {
            estado.auto = true;
            estado.pausa = false;
            if (!barra.classList.contains('corre')) { restante = DURACION; barra.classList.add('corre'); }
            barra.classList.remove('detenida');
            iniciarReloj();
        }
        guardar();
        var b = tarjeta.querySelector('.rg-pausa');
        b.querySelector('i').className = 'bi ' + (corriendo ? 'bi-play-fill' : 'bi-pause-fill');
        b.setAttribute('aria-label', corriendo ? 'Reproducir' : 'Pausar');
    }
    function siguiente() {
        if (!estado) return;
        detenerReloj();
        if (estado.p < SECCIONES[estado.s].pasos.length - 1) estado.p++;
        else if (!estado.solo && estado.s < SECCIONES.length - 1) { estado.s++; estado.p = 0; }
        else { terminar(true); return; }
        guardar();
        ir();
    }
    function anterior() {
        detenerReloj();
        if (estado.p > 0) estado.p--;
        else if (!estado.solo && estado.s > 0) { estado.s--; estado.p = SECCIONES[estado.s].pasos.length - 1; }
        else return;
        guardar();
        ir();
    }

    /* «Probar»: se oculta la capa para usar la pantalla y luego continuar. */
    function probar() {
        quitarCapa();
        estado.probando = true;
        guardar();
        mostrarPildora();
    }
    function mostrarPildora() {
        quitarPildora();
        var sec = SECCIONES[estado.s];
        pildora = el('div', 'rg-pildora');
        pildora.appendChild(boton('rg-btn rg-principal', 'Continuar: ' + sec.nombre, 'bi-play-fill', function () {
            estado.probando = false;
            estado.pausa = true;
            ir();
        }));
        var x = boton('rg-btn', '', 'bi-x-lg', function () { terminar(false); });
        x.setAttribute('aria-label', 'Salir del recorrido');
        pildora.appendChild(x);
        body.appendChild(pildora);
    }

    function terminar(completado) {
        var solo = estado && estado.solo;
        estado = null;
        guardar();
        cerrarTodo();
        if (completado) celebrar(solo);
        else if (devolverFoco && devolverFoco.isConnected && devolverFoco.focus) devolverFoco.focus({ preventScroll: true });
        devolverFoco = null;
    }

    function celebrar(solo) {
        var fiesta = el('div', 'rg-fiesta');
        if (!reducir) {
            var colores = ['#6d2d9e', '#a855f7', '#22c55e', '#f59e0b', '#38bdf8', '#f43f5e'];
            for (var i = 0; i < 90; i++) {
                var c = el('i', 'rg-confeti');
                c.style.left = Math.random() * 100 + '%';
                c.style.background = colores[i % colores.length];
                c.style.animationDelay = Math.random() * .7 + 's';
                c.style.animationDuration = 2 + Math.random() * 1.8 + 's';
                c.style.setProperty('--x', (Math.random() * 240 - 120) + 'px');
                fiesta.appendChild(c);
            }
        }
        var caja = el('div', 'rg-final');
        caja.setAttribute('role', 'status');
        var ic = el('span', 'rg-icono');
        ic.appendChild(icono('bi-check-lg'));
        caja.appendChild(ic);
        caja.appendChild(el('h2', '', solo ? 'Sección completada' : 'Recorrido completado'));
        var fila = el('div', 'rg-pie');
        fila.appendChild(boton('rg-btn', 'Ver secciones', 'bi-grid', function () { fiesta.remove(); abrirLanzador(); }));
        fila.appendChild(boton('rg-btn rg-principal', 'Listo', 'bi-check-lg', function () { fiesta.remove(); }));
        caja.appendChild(fila);
        fiesta.appendChild(caja);
        body.appendChild(fiesta);
    }

    /* ---------- Teclado: flechas, espacio y Escape ---------- */
    window.addEventListener('keydown', function (e) {
        if (!capa) return;
        if (e.key === 'Tab') { // el foco se queda en la tarjeta
            var lista = Array.prototype.filter.call(tarjeta.querySelectorAll('button'), function (b) { return !b.disabled; });
            var i = lista.indexOf(document.activeElement);
            e.preventDefault();
            lista[(i + (e.shiftKey ? -1 : 1) + lista.length) % lista.length].focus();
        } else if (e.key === 'Escape') { e.preventDefault(); terminar(false); }
        else if (e.key === 'ArrowRight') { e.preventDefault(); siguiente(); }
        else if (e.key === 'ArrowLeft') { e.preventDefault(); anterior(); }
        else if (e.key === ' ' && !(e.target.closest && e.target.closest('button'))) { e.preventDefault(); alternar(); }
        // El buscador del portal («/» y Ctrl + K) no se abre sobre el recorrido.
        else if (e.key === '/' || ((e.ctrlKey || e.metaKey) && (e.key || '').toLowerCase() === 'k')) e.preventDefault();
        else return; // Enter, F5, copiar, etc. funcionan como siempre
        e.stopPropagation();
    }, true);

    // Con la pestaña oculta no avanza solo.
    document.addEventListener('visibilitychange', function () {
        if (document.hidden && capa && estado && estado.auto && !estado.pausa) alternar();
    });

    /* ---------- Inicio ---------- */
    document.querySelectorAll('[data-recorrido]').forEach(function (b) { b.addEventListener('click', abrirLanzador); });
    var flotante = boton('rg-flotante', 'Recorrido guiado', 'bi-play-fill', abrirLanzador);
    flotante.setAttribute('aria-haspopup', 'dialog');
    body.appendChild(flotante);

    // Al cerrar sesión se olvida el recorrido.
    document.querySelectorAll('.btn-logout').forEach(function (b) {
        b.addEventListener('click', function () { estado = null; guardar(); });
    });

    function reanudar() {
        if (!estado || !SECCIONES[estado.s]) return;
        var sec = SECCIONES[estado.s];
        // Si la persona cambió de página por su cuenta, no se la fuerza: puede continuar.
        if (estado.probando || !estoyEn(sec.ruta)) { estado.probando = true; guardar(); mostrarPildora(); }
        else setTimeout(mostrar, 450);
    }
    if (document.readyState === 'complete') reanudar();
    else window.addEventListener('load', reanudar);
    // Volver con el botón «atrás» recupera la página guardada: se quita la cortina.
    window.addEventListener('pageshow', function (e) {
        if (!e.persisted) return;
        document.querySelectorAll('.rg-cortina').forEach(function (c) { c.remove(); });
        cerrarTodo();
        estado = leer();
        reanudar();
    });
})();
