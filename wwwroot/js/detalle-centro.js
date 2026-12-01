/* =========================================================================
   CENTRO DE LA OPERACIÓN (30-nov)
   Pendientes con botón «Ir», plazos, recordatorios propios e insignias de
   pendientes en las pestañas del Detalle.
   ========================================================================= */
(function () {
    'use strict';
    const raiz = document.querySelector('.dt-premium');
    if (!raiz) return;

    const guardar = (k, v) => { try { localStorage.setItem(k, v); } catch (_) { /* sin almacenamiento */ } };
    const leer = k => { try { return localStorage.getItem(k); } catch (_) { return null; } };
    const centro = () => document.getElementById('dtCentro');
    const idOp = () => centro()?.dataset.op || raiz.dataset.opId || '0';
    const escapar = t => String(t ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

    // ---------- Insignias en las pestañas ----------
    function pintarInsignias() {
        document.querySelectorAll('#detalleTabs .dt-tab-badge').forEach(b => b.remove());
        const porPestana = new Map();
        centro()?.querySelectorAll('[data-aviso]').forEach(li => {
            const tab = li.dataset.tab;
            const dato = porPestana.get(tab) || { n: 0, nivel: 'is-pen' };
            dato.n++;
            if (li.classList.contains('is-urg')) dato.nivel = 'is-urg';
            else if (li.classList.contains('is-ate') && dato.nivel !== 'is-urg') dato.nivel = 'is-ate';
            porPestana.set(tab, dato);
        });
        porPestana.forEach((dato, tab) => {
            const boton = document.querySelector('#detalleTabs [data-bs-target="' + tab + '"]');
            if (!boton) return;
            const b = document.createElement('span');
            b.className = 'dt-tab-badge ' + dato.nivel;
            b.textContent = dato.n;
            b.title = dato.n === 1 ? '1 pendiente en esta pestaña' : dato.n + ' pendientes en esta pestaña';
            boton.appendChild(b);
        });
    }

    // ---------- Ir al dato ----------
    function mostrarContenedores(destino, pane) {
        const cadena = [];
        for (let p = destino; p && p !== pane; p = p.parentElement) cadena.unshift(p);
        cadena.forEach(p => {
            if (p.classList.contains('tab-pane') && !p.classList.contains('active')) {
                const pill = pane.querySelector('[data-bs-target="#' + p.id + '"]');
                if (pill) window.bootstrap?.Tab.getOrCreateInstance(pill).show();
            }
            if (p.classList.contains('collapse') && !p.classList.contains('show'))
                window.bootstrap?.Collapse.getOrCreateInstance(p, { toggle: false }).show();
            if (p.tagName === 'DETAILS') p.open = true;
        });
        // Marítimo y Transporte: abrir la sección del menú que contiene el dato.
        window.dtHubMostrarDestino?.(destino);
    }

    function ir(tab, ancla) {
        const boton = document.querySelector('#detalleTabs [data-bs-target="' + tab + '"]');
        if (boton) window.bootstrap?.Tab.getOrCreateInstance(boton).show();
        const pane = document.querySelector(tab);
        if (!pane) return;
        let destino = null;
        if (ancla && ancla.startsWith('doc:')) {
            const seccion = ancla.slice(4);
            const ficha = pane.querySelector('form[id^="doc-global-form-v3-"]');
            if (ficha) {
                const idBase = ficha.id.replace('doc-global-form-v3-', '');
                window.openProTab?.(idBase, seccion);
                const panel = document.getElementById('pane-' + seccion + '-' + idBase);
                destino = panel && panel.style.display !== 'none' ? panel : ficha;
            }
        } else if (ancla) {
            destino = ancla.startsWith('#') ? document.querySelector(ancla) : pane.querySelector(ancla);
        }
        if (destino) mostrarContenedores(destino, pane);
        setTimeout(() => {
            let objetivo = destino || document.getElementById('detalleTabs');
            if (objetivo.matches('input, select, textarea'))
                objetivo = objetivo.closest('[class*="col-"], .op-field') || objetivo.parentElement;
            // Si el dato está oculto (vista resumen), se destaca el bloque visible que lo contiene.
            while (objetivo && objetivo !== pane && !objetivo.getClientRects().length) objetivo = objetivo.parentElement;
            objetivo = objetivo || pane;
            const alto = objetivo.getBoundingClientRect().height;
            objetivo.scrollIntoView({ behavior: 'smooth', block: alto > window.innerHeight * .7 ? 'start' : 'center' });
            if (destino && objetivo !== pane) {
                objetivo.classList.add('dt-destello');
                setTimeout(() => objetivo.classList.remove('dt-destello'), 2400);
            }
        }, 280);
    }

    // ---------- Recordatorios propios (guardados en este navegador) ----------
    const claveRec = () => 'atilson-recordatorios-' + idOp();
    const enMemoria = new Map();
    function recordatorios() {
        try {
            const v = JSON.parse(leer(claveRec()) || 'null');
            if (Array.isArray(v)) return v.filter(r => r && r.id && r.texto);
        } catch (_) { /* dato dañado */ }
        return enMemoria.get(claveRec()) || [];
    }
    function guardarRecordatorios(lista) {
        enMemoria.set(claveRec(), lista);
        guardar(claveRec(), JSON.stringify(lista));
    }
    function pintarRecordatorios() {
        const caja = centro()?.querySelector('[data-rec-lista]');
        if (!caja) return;
        const lista = recordatorios().sort((a, b) => (a.fecha || '9').localeCompare(b.fecha || '9'));
        if (!lista.length) {
            caja.innerHTML = '<li class="dt-rec-vacio">Anota algo que no quieras olvidar. Si le pones fecha, te avisa mientras tengas esta vista abierta.</li>';
            return;
        }
        caja.innerHTML = lista.map(r => {
            const f = r.fecha ? new Date(r.fecha) : null;
            const vencido = f && f <= new Date();
            const cuando = f ? f.toLocaleString('es-CL', { weekday: 'short', day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit' }) : 'Sin fecha';
            return `<li class="dt-rec ${vencido ? 'is-vencido' : ''}"><span><b>${escapar(r.texto)}</b><small>${escapar(cuando)}</small></span>` +
                `<button type="button" data-rec-listo="${escapar(r.id)}" title="Marcar como hecho" aria-label="Marcar como hecho: ${escapar(r.texto)}"><i class="bi bi-check2"></i></button></li>`;
        }).join('');
    }
    function agregarRecordatorio() {
        const texto = centro()?.querySelector('[data-rec-texto]');
        const fecha = centro()?.querySelector('[data-rec-fecha]');
        if (!texto) return;
        if (!texto.value.trim()) { texto.focus(); return; }
        const lista = recordatorios();
        lista.push({ id: Date.now().toString(36) + Math.random().toString(36).slice(2, 6), texto: texto.value.trim(), fecha: fecha?.value || '', avisado: false });
        guardarRecordatorios(lista);
        texto.value = '';
        if (fecha) fecha.value = '';
        pintarRecordatorios();
        texto.focus();
    }
    function avisarVencidos() {
        if (window.Swal?.isVisible()) return;
        const lista = recordatorios();
        const pendiente = lista.find(r => r.fecha && !r.avisado && new Date(r.fecha) <= new Date());
        if (!pendiente) return;
        pendiente.avisado = true;
        guardarRecordatorios(lista);
        pintarRecordatorios();
        window.Swal?.fire({ icon: 'info', title: 'Recordatorio', text: pendiente.texto, confirmButtonText: 'Entendido', confirmButtonColor: '#3d3155' });
    }

    // ---------- Estado y cambios ----------
    function aplicarPlegado() {
        const c = centro();
        if (!c) return;
        const cerrado = leer('atilson-centro-cerrado') === '1';
        c.classList.toggle('is-plegado', cerrado);
        c.querySelector('[data-centro-toggle]')?.setAttribute('aria-expanded', String(!cerrado));
    }

    let anteriores = null;
    let borrador = { texto: '', fecha: '' };
    let verTodos = false;

    function pintarCambios() {
        const actuales = new Set(Array.from(centro()?.querySelectorAll('[data-aviso]') || []).map(x => x.dataset.aviso));
        if (anteriores) {
            const resueltos = [...anteriores].filter(k => !actuales.has(k)).length;
            const nuevos = [...actuales].filter(k => !anteriores.has(k)).length;
            const partes = [];
            if (resueltos) partes.push(resueltos === 1 ? '✓ 1 pendiente resuelto' : `✓ ${resueltos} pendientes resueltos`);
            if (nuevos) partes.push(nuevos === 1 ? '1 aviso nuevo' : `${nuevos} avisos nuevos`);
            const caja = centro()?.querySelector('[data-centro-cambio]');
            if (caja && partes.length) {
                caja.textContent = partes.join(' · ');
                setTimeout(() => { if (caja.isConnected) caja.textContent = ''; }, 9000);
            }
        }
        anteriores = actuales;
    }

    function pintarMas() {
        const c = centro();
        const boton = c?.querySelector('[data-centro-mas]');
        if (!boton) return;
        c.classList.toggle('ver-todos', verTodos);
        boton.textContent = verTodos ? 'Ver menos' : `Ver ${boton.dataset.total} más`;
    }

    function iniciar() {
        aplicarPlegado();
        pintarInsignias();
        pintarRecordatorios();
        pintarCambios();
        pintarMas();
        const texto = centro()?.querySelector('[data-rec-texto]');
        const fecha = centro()?.querySelector('[data-rec-fecha]');
        if (texto) texto.value = borrador.texto;
        if (fecha) fecha.value = borrador.fecha;
    }

    // El panel se vuelve a pintar después de cada guardado: todo va delegado.
    document.addEventListener('click', e => {
        const irBtn = e.target.closest('[data-ir-tab]');
        if (irBtn) { e.preventDefault(); ir(irBtn.dataset.irTab, irBtn.dataset.irAncla || ''); return; }
        if (e.target.closest('[data-centro-toggle]')) {
            guardar('atilson-centro-cerrado', centro()?.classList.contains('is-plegado') ? '0' : '1');
            aplicarPlegado();
            return;
        }
        if (e.target.closest('[data-centro-mas]')) { verTodos = !verTodos; pintarMas(); return; }
        if (e.target.closest('[data-rec-agregar]')) { agregarRecordatorio(); return; }
        const listo = e.target.closest('[data-rec-listo]');
        if (listo) {
            guardarRecordatorios(recordatorios().filter(r => r.id !== listo.dataset.recListo));
            pintarRecordatorios();
        }
    });
    document.addEventListener('input', e => {
        if (e.target.matches?.('[data-rec-texto]')) borrador.texto = e.target.value;
        if (e.target.matches?.('[data-rec-fecha]')) borrador.fecha = e.target.value;
    });
    document.addEventListener('click', e => {
        if (e.target.closest('[data-rec-agregar]')) borrador = { texto: '', fecha: '' };
    });
    document.addEventListener('keydown', e => {
        if (e.key === 'Enter' && e.target.matches?.('[data-rec-texto], [data-rec-fecha]')) {
            e.preventDefault();
            agregarRecordatorio();
            borrador = { texto: '', fecha: '' };
        }
    });

    window.dtCentroIniciar = iniciar;
    document.addEventListener('DOMContentLoaded', () => {
        iniciar();
        avisarVencidos();
        setInterval(() => { avisarVencidos(); pintarRecordatorios(); }, 30000);
    });
})();
