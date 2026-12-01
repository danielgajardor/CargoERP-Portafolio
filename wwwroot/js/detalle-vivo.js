/* =========================================================================
   DETALLE DE OPERACIÓN SIN RECARGAS (30-nov)
   Después de guardar, subir o enviar algo, se vuelve a pedir la vista al
   servidor y se actualizan solo sus partes (resumen, pestañas y secciones).
   Se conservan la pestaña, la posición, lo desplegado y todo lo que el
   operador haya escrito en otras secciones y todavía no haya guardado.
   ========================================================================= */
(function () {
    'use strict';
    if (!document.querySelector('.dt-premium')) return;

    const PANES = ['det-maritimo', 'det-matriz-bl', 'det-lar', 'det-gate', 'det-transporte', 'det-documental',
        'det-almacenamiento', 'det-courier', 'det-extracostos', 'det-historial'];
    const CAMPOS = 'input, textarea, select';
    const q = (raiz, id) => raiz.querySelector('[id="' + id + '"]');

    // ---------- 1. Recordar qué campos modificó la persona ----------
    const marcar = e => {
        if (e.isTrusted && e.target?.matches?.(CAMPOS)) e.target.dataset.dtTocado = '1';
    };
    document.addEventListener('input', marcar, true);
    document.addEventListener('change', marcar, true);
    if (window.jQuery) {
        window.jQuery(document).on('select2:select select2:unselect', 'select', function () {
            this.dataset.dtTocado = '1';
        });
    }

    // ---------- 2. Conservar y devolver el estado de una sección ----------
    const esDelOrigen = (el, origen) => !!origen && origen.contains(el);

    function capturar(bloque, origen) {
        const todos = Array.from(bloque.querySelectorAll(CAMPOS));
        const campos = [];
        todos.forEach(el => {
            if (esDelOrigen(el, origen) || el.type === 'hidden' || el.disabled) return;
            const archivos = el.type === 'file' ? Array.from(el.files || []) : null;
            if (el.type === 'file' ? !archivos.length : !el.dataset.dtTocado) return;
            campos.push({
                id: el.id, nombre: el.name, tipo: el.type, valor: el.value, marcado: el.checked, archivos,
                ordinal: el.name ? todos.filter(x => x.name === el.name).indexOf(el) : -1,
                lista: el.tagName === 'SELECT'
            });
        });
        const ids = lista => Array.from(lista).map(x => x.id).filter(Boolean);
        return {
            campos,
            edicion: Array.from(bloque.querySelectorAll('.edit-mode[id]'))
                .filter(c => !origen || !(c.contains(origen) || origen.contains(c))).map(c => c.id),
            pastillas: Array.from(bloque.querySelectorAll('[data-bs-toggle="pill"].active'))
                .map(b => b.getAttribute('data-bs-target')),
            abiertos: ids(bloque.querySelectorAll('.collapse.show')),
            cerrados: ids(bloque.querySelectorAll('.collapse:not(.show)')),
            detalles: Array.from(bloque.querySelectorAll('details')).map(d => d.open),
            scrolls: Array.from(bloque.querySelectorAll('[id]'))
                .filter(x => x.scrollTop > 0).map(x => [x.id, x.scrollTop])
        };
    }

    function marcarColapso(bloque, id, abierto) {
        const caja = q(bloque, id);
        if (!caja) return;
        caja.classList.toggle('show', abierto);
        bloque.querySelectorAll('[data-bs-target="#' + id + '"]').forEach(b => {
            b.setAttribute('aria-expanded', String(abierto));
            b.classList.toggle('collapsed', !abierto);
        });
    }

    function restaurarNavegacion(bloque, estado) {
        estado.pastillas.forEach(destino => {
            if (!destino) return;
            const boton = bloque.querySelector('[data-bs-toggle="pill"][data-bs-target="' + destino + '"]');
            const panel = bloque.querySelector(destino);
            if (!boton || !panel) return;
            boton.closest('.nav')?.querySelectorAll('.nav-link').forEach(b => b.classList.remove('active'));
            boton.classList.add('active');
            Array.from(panel.parentElement.children).forEach(p => p.classList.remove('show', 'active'));
            panel.classList.add('show', 'active');
        });
        estado.abiertos.forEach(id => marcarColapso(bloque, id, true));
        estado.cerrados.forEach(id => marcarColapso(bloque, id, false));
        Array.from(bloque.querySelectorAll('details')).forEach((d, i) => {
            if (i < estado.detalles.length) d.open = estado.detalles[i];
        });
    }

    function restaurarCampos(bloque, estado) {
        estado.edicion.forEach(id => {
            const boton = bloque.querySelector('[onclick*="toggleEditMode(\'' + id + '\'"]');
            if (boton && typeof window.toggleEditMode === 'function') window.toggleEditMode(id, boton);
        });
        const destinoDe = item => {
            if (item.id) { const porId = q(bloque, item.id); if (porId) return porId; }
            if (!item.nombre) return null;
            return Array.from(bloque.querySelectorAll('[name]')).filter(x => x.name === item.nombre)[item.ordinal] || null;
        };
        // Primero listas y casillas (pueden mostrar u ocultar otros campos) y luego los textos.
        const orden = estado.campos.slice().sort((a, b) =>
            Number(!(a.lista || a.tipo === 'checkbox' || a.tipo === 'radio')) -
            Number(!(b.lista || b.tipo === 'checkbox' || b.tipo === 'radio')));
        orden.forEach(item => {
            const el = destinoDe(item);
            if (!el || el.disabled) return;
            if (item.archivos) {
                if (typeof DataTransfer !== 'function') return;
                try {
                    const dt = new DataTransfer();
                    item.archivos.forEach(a => dt.items.add(a));
                    el.files = dt.files;
                    el.dispatchEvent(new Event('change', { bubbles: true }));
                } catch (_) { /* el navegador puede impedir recuperar el archivo */ }
            } else if (item.tipo === 'checkbox' || item.tipo === 'radio') {
                if (el.checked !== item.marcado) { el.checked = item.marcado; el.dispatchEvent(new Event('change', { bubbles: true })); }
            } else if (item.lista) {
                if (el.value !== item.valor) { el.value = item.valor; el.dispatchEvent(new Event('change', { bubbles: true })); }
                window.jQuery?.(el).trigger('change.select2');
            } else {
                el.value = item.valor;
            }
            el.dataset.dtTocado = '1';
        });
        estado.scrolls.forEach(([id, y]) => { const x = q(bloque, id); if (x) x.scrollTop = y; });
    }

    function activarSelectores(bloque) {
        const $ = window.jQuery;
        if (!$?.fn?.select2) return;
        $(bloque).find('select.select2-enable').each(function () {
            if (!$(this).hasClass('select2-hidden-accessible')) $(this).select2({ width: '100%' });
        });
    }

    function soltarSelectores(bloque) {
        const $ = window.jQuery;
        if (!$?.fn?.select2) return;
        $(bloque).find('select.select2-hidden-accessible').each(function () {
            try { $(this).select2('destroy'); } catch (_) { /* ya retirado */ }
        });
    }

    // Algunas ventanas se mueven al final de la página al abrirlas: quitar la copia anterior.
    window.dtQuitarModalesMovidos = function (nuevo) {
        nuevo.querySelectorAll('.modal[id]').forEach(n => {
            document.querySelectorAll('body > [id="' + n.id + '"]').forEach(m => {
                if (!m.classList.contains('show')) m.remove();
            });
        });
    };

    // Cambia el contenido de un bloque por la versión del servidor, sin perder el trabajo en curso.
    function reemplazar(actual, nuevo, origen) {
        const estado = capturar(actual, origen && actual.contains(origen) ? origen : null);
        const rutas = Array.from(actual.querySelectorAll('[id^="seguimiento-collapse-"].show'))
            .map(c => c.id.replace('seguimiento-collapse-', ''));
        actual.querySelectorAll('[id^="seguimiento-collapse-"]').forEach(c =>
            window.dtCerrarSeguimiento?.(c.id.replace('seguimiento-collapse-', '')));
        soltarSelectores(actual);
        const copia = document.importNode(nuevo, true);
        window.dtQuitarModalesMovidos(copia);
        actual.replaceChildren(...Array.from(copia.childNodes));
        window.dtHubIniciar?.(); // se mantiene la sección abierta del menú
        restaurarNavegacion(actual, estado);
        activarSelectores(actual);
        restaurarCampos(actual, estado);
        rutas.forEach(sufijo => window.dtReanudarSeguimiento?.(sufijo));
    }

    // ---------- 3. Pestaña Documental ----------
    async function refrescarDocumental(actual, nuevo, doc, origen) {
        const panelesNuevos = Array.from(nuevo.querySelectorAll('form[id^="doc-global-form-v3-"]'));
        const panelesActuales = Array.from(actual.querySelectorAll('form[id^="doc-global-form-v3-"]'));
        if (!panelesNuevos.length || panelesNuevos.length !== panelesActuales.length ||
            typeof window.refrescarDocumentalSinRecarga !== 'function') {
            reemplazar(actual, nuevo, origen);
            return;
        }
        // Bloques alrededor de la ficha: depósito, referencias y contenedores.
        ['[id^="form-deposito-doc-"]', '.doc-context-strip', '.doc-contenedor'].forEach(sel => {
            const a = actual.querySelector(sel), n = nuevo.querySelector(sel);
            if (a && n) reemplazar(a, n, origen);
        });
        for (const panel of panelesActuales) {
            await window.refrescarDocumentalSinRecarga(panel.id.replace('doc-global-form-v3-', ''), { documento: doc });
        }
    }

    // La Matriz / B/L llega dentro de Marítimo: ubicarla igual que al abrir la página.
    function prepararMatriz(doc) {
        const destino = doc.getElementById('det-matriz-bl');
        const flujo = doc.querySelector('#det-maritimo .mbl-workflow');
        if (!destino || !flujo) return;
        destino.appendChild(flujo);
        flujo.querySelector('[id^="matriz-bl-collapse-"]')?.classList.add('show');
        flujo.querySelector('.op-toggle')?.setAttribute('aria-expanded', 'true');
    }

    function barra(activa) {
        let el = document.getElementById('dt-vivo-barra');
        if (!el) {
            el = document.createElement('div');
            el.id = 'dt-vivo-barra';
            el.className = 'dt-vivo-barra';
            el.setAttribute('role', 'status');
            el.setAttribute('aria-live', 'polite');
            el.innerHTML = '<span></span><em class="visually-hidden"></em>';
            document.body.appendChild(el);
        }
        el.classList.toggle('is-activa', activa);
        el.querySelector('em').textContent = activa ? 'Actualizando la vista' : 'Vista actualizada';
    }

    function inicializar() {
        window.inicializarBuscadorTransporte?.();
        window.aplicarExclusionTramites?.();
        window.enlazarNavesDetalle?.();
        window.dtIniciarDocumental?.();
        window.pintarEstadosDocumentales?.();
        window.gpsMostrarOrigenConfigurado?.();
        document.querySelectorAll('[data-embl]').forEach(b => window.emisionBlRefrescar?.(b));
        const token = document.querySelector('input[name="__RequestVerificationToken"]:not(.anti-forgery-token-input)');
        if (token) document.querySelectorAll('.anti-forgery-token-input').forEach(i => { i.value = token.value; });
        window.dtCentroIniciar?.();
        window.dtRefrescarPanel?.();
    }

    async function pedirVista() {
        const respuesta = await fetch(window.location.pathname, {
            method: 'GET', credentials: 'same-origin', cache: 'no-store', headers: { 'Accept': 'text/html' }
        });
        // Sesión vencida: ahí sí corresponde ir al ingreso.
        if (/\/(login|account)/i.test(new URL(respuesta.url).pathname)) { window.location.reload(); return {}; }
        if (!respuesta.ok) throw new Error('HTTP ' + respuesta.status);
        const doc = new DOMParser().parseFromString(await respuesta.text(), 'text/html');
        if (!doc.querySelector('.dt-premium')) throw new Error('Respuesta inesperada del servidor');
        return { doc };
    }

    async function ejecutar(opciones) {
        const { doc } = await pedirVista();
        if (!doc) return false;
        // Si cambió el tipo de servicio (aparecen o desaparecen pestañas) hay que abrir la vista de nuevo.
        if (PANES.some(id => !!document.getElementById(id) !== !!doc.getElementById(id))) {
            window.location.reload();
            return false;
        }
        prepararMatriz(doc);
        const posicion = window.scrollY;
        const contenedor = document.querySelector('.dt-premium > .tab-content');
        if (contenedor) contenedor.style.minHeight = contenedor.offsetHeight + 'px';

        pintarResumen(doc);

        const origen = opciones.origen && opciones.origen.isConnected ? opciones.origen : null;
        for (const id of PANES) {
            const actual = document.getElementById(id), nuevo = doc.getElementById(id);
            if (!actual || !nuevo) continue;
            try {
                if (id === 'det-documental') await refrescarDocumental(actual, nuevo, doc, origen);
                else reemplazar(actual, nuevo, origen);
            } catch (error) {
                console.error('No se pudo actualizar la sección ' + id, error);
                throw error;
            }
        }
        inicializar();
        requestAnimationFrame(() => {
            window.scrollTo({ top: posicion, left: window.scrollX, behavior: 'auto' });
            if (contenedor) contenedor.style.minHeight = '';
        });
        window.dispatchEvent(new CustomEvent('atilson:detalle-actualizado'));
        return true;
    }

    // Las actualizaciones se hacen de a una, en orden.
    let cola = Promise.resolve();
    window.refrescarDetalle = function (opciones = {}) {
        const turno = cola.then(async () => {
            barra(true);
            try { return await ejecutar(opciones); }
            catch (error) {
                console.error(error);
                if (window.Swal) {
                    const r = await window.Swal.fire({
                        icon: 'warning', title: 'La vista quedó desactualizada',
                        text: 'Los cambios guardados no se pierden, pero no se pudo actualizar la pantalla. Revisa la conexión.',
                        showCancelButton: true, confirmButtonText: 'Recargar ahora', cancelButtonText: 'Seguir aquí',
                        confirmButtonColor: '#3d3155', target: document.body
                    });
                    if (r.isConfirmed) window.location.reload();
                }
                return false;
            } finally { barra(false); }
        });
        cola = turno.catch(() => false);
        return turno;
    };

    // Resumen, centro e indicadores de las pestañas; no toca las secciones que se están editando.
    function pintarResumen(doc) {
        const datos = document.getElementById('detalle-op-data'), datosNuevos = doc.getElementById('detalle-op-data');
        if (datos && datosNuevos) Array.from(datosNuevos.attributes).forEach(a => datos.setAttribute(a.name, a.value));
        const resumen = document.getElementById('dt-hero-vivo'), resumenNuevo = doc.getElementById('dt-hero-vivo');
        if (resumen && resumenNuevo) {
            resumenNuevo.querySelectorAll('script').forEach(s => s.remove());
            resumen.replaceChildren(...Array.from(document.importNode(resumenNuevo, true).childNodes));
        }
        document.querySelectorAll('#detalleTabs [data-bs-target]').forEach(boton => {
            const n = doc.querySelector('#detalleTabs [data-bs-target="' + boton.getAttribute('data-bs-target') + '"]');
            if (n && boton.innerHTML !== n.innerHTML) boton.innerHTML = n.innerHTML;
        });
    }

    let esperaResumen = null;
    window.addEventListener('atilson:documental-actualizado', e => {
        if (e.detail?.desdeVista) return; // ya viene dentro de una actualización completa
        clearTimeout(esperaResumen);
        esperaResumen = setTimeout(() => {
            cola = cola.then(async () => {
                const { doc } = await pedirVista();
                if (!doc) return;
                pintarResumen(doc);
                window.dtCentroIniciar?.();
                window.dtRefrescarPanel?.();
            }).catch(error => console.warn('No se pudo actualizar el resumen', error));
        }, 500);
    });

    // Aviso breve y actualización: lo usan los guardados y envíos de la vista.
    window.dtGuardado = function (mensaje, opciones) {
        if (window.Swal) {
            window.Swal.fire({ icon: 'success', title: mensaje || 'Cambios guardados', toast: true,
                position: 'top-end', timer: 2600, timerProgressBar: true, showConfirmButton: false, target: document.body });
        }
        return window.refrescarDetalle(opciones);
    };

    // Enter dentro de un formulario guarda con su botón, sin recargar la página.
    document.addEventListener('submit', e => {
        const form = e.target;
        if (e.defaultPrevented || !form.closest?.('.dt-premium')) return;
        e.preventDefault();
        const boton = form.querySelector('.btn-save-inline, .mbl-save-action, [onclick*="guardarFormularioDetalle"]');
        if (boton && boton.offsetParent !== null && !boton.disabled) boton.click();
    });
})();
