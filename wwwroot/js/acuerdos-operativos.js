// Acuerdos por booking: lista compacta (búsqueda, filtros, páginas), detalle que se carga al
// desplegar y guardado sin recargar la página.
(() => {
    const vista = document.getElementById('aoVista');
    if (!vista) return;

    const POR_PAGINA = 25;
    const items = [...vista.querySelectorAll('[data-ao-item]')];
    const buscar = document.getElementById('aoBuscar');
    const tipo = document.getElementById('aoTipo');
    let filtro = 'todos';
    let pagina = 1;

    const normalizar = texto => (texto || '').toLocaleLowerCase('es').normalize('NFD').replace(/[̀-ͯ]/g, '');
    const escapar = valor => String(valor ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
    const token = () => vista.querySelector('input[name="__RequestVerificationToken"]')?.value
        || document.querySelector('input[name="__RequestVerificationToken"]')?.value || '';
    const avisar = (titulo, icono = 'success') => window.Swal.fire({ toast: true, position: 'top-end', icon: icono, title: titulo, showConfirmButton: false, timer: 2600, timerProgressBar: true });

    items.forEach(item => { item.dataset.indice = normalizar(item.dataset.buscar); });

    // ---------------- Lista: búsqueda, filtros y páginas ----------------
    function aplicarLista() {
        const palabras = normalizar(buscar.value).split(/\s+/).filter(Boolean);
        const coinciden = items.filter(item =>
            palabras.every(p => item.dataset.indice.includes(p))
            && (!tipo.value || item.dataset.tipo === tipo.value)
            && (filtro === 'todos' || item.dataset[filtro] === '1'));
        const paginas = Math.max(1, Math.ceil(coinciden.length / POR_PAGINA));
        pagina = Math.min(Math.max(1, pagina), paginas);
        const visibles = new Set(coinciden.slice((pagina - 1) * POR_PAGINA, pagina * POR_PAGINA));
        items.forEach(item => { item.hidden = !visibles.has(item); });

        document.getElementById('aoSinResultados').hidden = !items.length || coinciden.length > 0;
        const desde = coinciden.length ? (pagina - 1) * POR_PAGINA + 1 : 0;
        const hasta = Math.min(pagina * POR_PAGINA, coinciden.length);
        const sinGuardarOcultos = items.filter(i => i.hidden && i.classList.contains('tiene-cambios')).length;
        document.getElementById('aoResumen').textContent = `Mostrando ${desde}–${hasta} de ${coinciden.length} booking${coinciden.length === 1 ? '' : 's'}`
            + (sinGuardarOcultos ? ` · ${sinGuardarOcultos} con cambios sin guardar fuera de esta vista` : '');
        document.getElementById('aoPagina').textContent = `${pagina} / ${paginas}`;
        document.getElementById('aoAnterior').disabled = pagina <= 1;
        document.getElementById('aoSiguiente').disabled = pagina >= paginas;
    }

    function contarFiltros() {
        ['falta', 'interplanta', 'plana'].forEach(clave => {
            const marca = vista.querySelector(`[data-ao-cuenta="${clave}"]`);
            if (marca) marca.textContent = items.filter(i => i.dataset[clave] === '1').length;
        });
    }

    buscar.addEventListener('input', () => { pagina = 1; aplicarLista(); });
    tipo.addEventListener('change', () => { pagina = 1; aplicarLista(); });
    document.getElementById('aoAnterior').addEventListener('click', () => { pagina--; aplicarLista(); });
    document.getElementById('aoSiguiente').addEventListener('click', () => { pagina++; aplicarLista(); });

    // ---------------- Detalle de un booking ----------------
    async function cargar(item, pestana) {
        const detalle = item.querySelector('.ao-detalle');
        if (item.dataset.cargando === '1') return;
        item.dataset.cargando = '1';
        if (!detalle.querySelector('[data-ao-panel]'))
            detalle.innerHTML = '<div class="ao-cargando" role="status"><span class="spinner-border spinner-border-sm" aria-hidden="true"></span> Cargando las líneas del booking…</div>';
        else detalle.classList.add('esta-actualizando');
        try {
            const respuesta = await fetch(`?handler=Booking&idOperacion=${encodeURIComponent(item.dataset.op)}`, { headers: { 'X-Requested-With': 'fetch' }, cache: 'no-store' });
            const html = await respuesta.text();
            if (!respuesta.ok || !html.includes('data-ao-panel')) throw new Error('respuesta no válida');
            detalle.innerHTML = html;
            const panel = detalle.querySelector('[data-ao-panel]');
            const estado = panel.querySelector('template[data-ao-estado-nuevo]');
            if (estado) item.querySelector('[data-ao-estados]').innerHTML = estado.innerHTML;
            item.dataset.falta = panel.dataset.falta;
            if (pestana) mostrarPestana(panel, pestana);
            revisarPanel(panel);
            contarFiltros();
        } catch {
            if (detalle.querySelector('[data-ao-panel]')) avisar('No se pudo actualizar el booking. Recarga la página.', 'error');
            else detalle.innerHTML = '<div class="ao-cargando ao-cargando--error" role="alert"><i class="bi bi-wifi-off" aria-hidden="true"></i> No se pudieron cargar las líneas. Revisa la conexión o tu sesión. <button type="button" class="ao-btn ao-btn--mini" data-ao-reintentar>Reintentar</button></div>';
        } finally {
            delete item.dataset.cargando;
            detalle.classList.remove('esta-actualizando');
        }
    }

    function alternar(item) {
        const fila = item.querySelector('.ao-fila');
        const detalle = item.querySelector('.ao-detalle');
        const abrir = fila.getAttribute('aria-expanded') !== 'true';
        fila.setAttribute('aria-expanded', String(abrir));
        item.classList.toggle('esta-abierto', abrir);
        detalle.hidden = !abrir;
        // Con cambios sin guardar se conserva lo escrito; si no, se vuelve a leer lo vigente.
        if (abrir && !item.classList.contains('tiene-cambios')) cargar(item, pestanaActiva(item));
    }

    const pestanaActiva = item => item.querySelector('.ao-tab.is-activo')?.dataset.aoTab;

    function mostrarPestana(panel, nombre) {
        if (!panel.querySelector(`[data-ao-pane="${nombre}"]`)) return;
        panel.querySelectorAll('[data-ao-tab]').forEach(boton => {
            const activo = boton.dataset.aoTab === nombre;
            boton.classList.toggle('is-activo', activo);
            boton.setAttribute('aria-selected', String(activo));
        });
        panel.querySelectorAll('[data-ao-pane]').forEach(pane => { pane.hidden = pane.dataset.aoPane !== nombre; });
    }

    // ---------------- Cambios ----------------
    function leerFila(fila) {
        const monto = fila.querySelector('[data-ao-monto]');
        if (!monto || monto.disabled) return null;
        const moneda = fila.querySelector('[data-ao-moneda]');
        const handling = fila.querySelector('[data-ao-handling]');
        const base = fila.dataset.base;
        const texto = monto.value.trim();
        const escribio = monto.validity.badInput || texto !== '';
        const montoCambio = base === '' ? escribio : (texto === '' || Number(texto) !== Number(base));
        const monedaCambio = moneda.value !== fila.dataset.moneda;
        const handlingCambio = !!handling && (handling.validity.badInput || Number(handling.value || 0) !== Number(fila.dataset.handling || 0));
        let error = '';
        if (monto.validity.badInput || (base !== '' && texto === '')) error = 'Ingresa un valor válido.';
        else if (handling?.validity.badInput) error = 'Ingresa un handling válido.';
        else if (base === '' && texto === '' && (monedaCambio || handlingCambio)) error = 'Ingresa primero el valor: aún está por asignar.';
        return {
            fila, monto, moneda, handling, montoCambio, monedaCambio, handlingCambio, error,
            valor: montoCambio ? Number(texto) : Number(base || 0),
            cambiada: montoCambio || monedaCambio || handlingCambio
        };
    }

    function revisarPanel(panel) {
        const item = panel.closest('[data-ao-item]');
        const cambios = [];
        panel.querySelectorAll('[data-ao-linea]').forEach(fila => {
            const datos = leerFila(fila);
            fila.classList.toggle('is-cambiada', !!datos?.cambiada);
            if (datos?.cambiada) cambios.push(datos);
        });
        panel.querySelectorAll('[data-ao-tab]').forEach(boton => {
            const pane = panel.querySelector(`[data-ao-pane="${boton.dataset.aoTab}"]`);
            boton.classList.toggle('tiene-cambios', !!pane?.querySelector('.ao-linea.is-cambiada'));
        });
        const texto = panel.querySelector('[data-ao-cambios]');
        texto.hidden = cambios.length === 0;
        texto.textContent = cambios.length === 1 ? '1 cambio sin guardar' : `${cambios.length} cambios sin guardar`;
        panel.querySelector('[data-ao-descartar]').hidden = cambios.length === 0;
        panel.querySelector('[data-ao-guardar]').disabled = cambios.length === 0;
        item.classList.toggle('tiene-cambios', cambios.length > 0);
        item.querySelector('[data-ao-sin-guardar]').hidden = cambios.length === 0;
        return cambios;
    }

    // Al cambiar la moneda de un cobro convertido se muestra el equivalente guardado; en los
    // demás se avisa que el número pasa a leerse en la nueva moneda.
    function cambiarMoneda(select) {
        const fila = select.closest('[data-ao-linea]');
        const monto = fila.querySelector('[data-ao-monto]');
        const nota = fila.querySelector('[data-ao-nota]');
        const { usd, clp } = fila.dataset;
        const actual = monto.value.trim();
        const sinEditar = actual === '' || Number(actual) === Number(fila.dataset.base || 0) || (usd && Number(actual) === Number(usd)) || (clp && Number(actual) === Number(clp));
        let aviso = '';
        if (usd && clp && sinEditar) {
            monto.value = select.value === 'CLP' ? clp : usd;
            if (select.value === 'CLP') aviso = 'Se muestra el valor en pesos ya registrado.';
        } else if (select.value !== fila.dataset.moneda && actual !== '') {
            aviso = `Revisa el valor: se guardará en ${select.value}.`;
        }
        if (select.value === 'USD' && fila.dataset.refleja === '1' && select.value !== fila.dataset.moneda)
            aviso = 'Finanzas lo reflejará en CLP al dólar del día.';
        nota.textContent = aviso;
        nota.hidden = !aviso;
    }

    function descartar(panel) {
        panel.querySelectorAll('[data-ao-linea]').forEach(fila => {
            const monto = fila.querySelector('[data-ao-monto]');
            if (!monto || monto.disabled) return;
            monto.value = fila.dataset.base;
            fila.querySelector('[data-ao-moneda]').value = fila.dataset.moneda;
            const handling = fila.querySelector('[data-ao-handling]');
            if (handling) handling.value = fila.dataset.handling;
            const nota = fila.querySelector('[data-ao-nota]');
            nota.hidden = true;
            nota.textContent = '';
        });
        revisarPanel(panel);
    }

    async function enviar(url, cuerpo) {
        const respuesta = await fetch(url, {
            method: 'POST',
            headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': token() },
            body: JSON.stringify(cuerpo)
        });
        if (!respuesta.ok) throw new Error(`HTTP ${respuesta.status}`);
        return respuesta.json();
    }

    async function guardar(panel) {
        if (panel.dataset.guardando === '1') return;
        const item = panel.closest('[data-ao-item]');
        const cambios = revisarPanel(panel);
        if (!cambios.length) return;

        const conError = cambios.find(c => c.error);
        if (conError) {
            mostrarPestana(panel, conError.fila.closest('[data-ao-pane]').dataset.aoPane);
            await window.Swal.fire({ icon: 'warning', title: conError.fila.dataset.concepto, text: conError.error, confirmButtonColor: '#6d2d9e' });
            conError.monto.focus();
            return;
        }

        const pedido = await window.Swal.fire({
            title: 'Motivo del cambio',
            text: `${cambios.length === 1 ? '1 línea modificada' : `${cambios.length} líneas modificadas`} en el booking ${panel.dataset.booking}.`,
            input: 'textarea',
            inputPlaceholder: 'Explica el motivo del ajuste…',
            inputAttributes: { maxlength: '500', 'aria-label': 'Motivo del cambio' },
            inputValidator: valor => (!valor || !valor.trim()) ? 'El motivo es obligatorio.' : undefined,
            showCancelButton: true,
            confirmButtonText: 'Guardar acuerdos',
            cancelButtonText: 'Cancelar',
            confirmButtonColor: '#6d2d9e'
        });
        if (!pedido.isConfirmed) return;

        const motivo = pedido.value.trim();
        const envio = cambios.flatMap(c => c.fila.dataset.ids.split(',').map(id => ({
            IdTx: Number(id),
            NuevoMonto: c.valor,
            ProfitHandling: c.handlingCambio ? Number(c.handling.value || 0) : null,
            SoloHandling: c.handlingCambio && !c.montoCambio && !c.monedaCambio,
            Moneda: c.moneda.value,
            Justificacion: motivo
        })));

        const boton = panel.querySelector('[data-ao-guardar]');
        const original = boton.innerHTML;
        panel.dataset.guardando = '1';
        boton.disabled = true;
        boton.innerHTML = '<span class="spinner-border spinner-border-sm" aria-hidden="true"></span> Guardando…';
        try {
            const datos = await enviar(`?handler=GuardarAcuerdos&idOperacion=${encodeURIComponent(panel.dataset.op)}`, envio);
            if (!datos.success) throw new Error(datos.message || 'No se pudo guardar.');
            const pestana = pestanaActiva(item);
            item.classList.remove('tiene-cambios');
            item.querySelector('[data-ao-sin-guardar]').hidden = true;
            await cargar(item, pestana);
            if (datos.omitidos?.length)
                await window.Swal.fire({ icon: 'warning', title: 'Guardado con observaciones', html: `<ul class="ao-omitidos">${datos.omitidos.map(o => `<li>${escapar(o)}</li>`).join('')}</ul>`, confirmButtonColor: '#6d2d9e' });
            else avisar('Acuerdos guardados y reflejados en Finanzas');
        } catch (error) {
            const mensaje = /^HTTP|Failed to fetch|JSON/i.test(error.message) ? 'No se pudo contactar con el servidor. Tus cambios siguen en pantalla.' : error.message;
            window.Swal.fire({ icon: 'error', title: 'No se guardó', text: mensaje, confirmButtonColor: '#6d2d9e' });
        } finally {
            delete panel.dataset.guardando;
            if (panel.isConnected) { boton.innerHTML = original; revisarPanel(panel); }
        }
    }

    async function agregarInterplanta(panel) {
        const item = panel.closest('[data-ao-item]');
        if (item.classList.contains('tiene-cambios')) {
            window.Swal.fire({ icon: 'info', title: 'Guarda o descarta tus cambios', text: 'Antes de añadir la tarifa interplanta.', confirmButtonColor: '#6d2d9e' });
            return;
        }
        const pedido = await window.Swal.fire({
            title: 'Añadir tarifa interplanta',
            html: `<p class="ao-swal-texto">Se agrega la línea de <strong>costo (proveedor)</strong> y de <strong>venta (cliente)</strong> en Transporte.</p>
                   <label class="ao-swal-campo">Tramo<select id="swalTipoTramo" class="form-select"><option value="TARIFA PLANA INTERPLANTA (<20 KM)">Tarifa plana corta (porteo &lt; 20 km)</option><option value="FLETE TERRESTRE (TRAMO INTERPLANTA ADICIONAL)">Tramo largo independiente (&gt; 20 km)</option></select></label>
                   <label class="ao-swal-campo">Monto base<span class="input-group"><select id="swalMonedaTramo" class="form-select" style="max-width:100px;" aria-label="Moneda"><option value="CLP">CLP</option><option value="USD">USD</option></select><input type="number" step="any" min="0" id="swalMontoTramo" class="form-control" placeholder="Costo proveedor" /></span></label>
                   <p class="ao-swal-texto">Después puedes ajustar la venta en la línea cliente.</p>`,
            showCancelButton: true, confirmButtonText: 'Añadir', cancelButtonText: 'Cancelar', confirmButtonColor: '#6d2d9e',
            preConfirm: () => {
                const monto = Number(document.getElementById('swalMontoTramo').value);
                if (!monto || monto <= 0) { window.Swal.showValidationMessage('Ingresa un monto válido.'); return false; }
                return { concepto: document.getElementById('swalTipoTramo').value, monto, moneda: document.getElementById('swalMonedaTramo').value };
            }
        });
        if (!pedido.isConfirmed) return;
        try {
            const datos = await enviar(`?handler=${encodeURIComponent('AñadirTramoInterplanta')}`, { IdOperacion: Number(panel.dataset.op), Concepto: pedido.value.concepto, MontoNeto: pedido.value.monto, Moneda: pedido.value.moneda });
            if (!datos.success) throw new Error(datos.message || 'No se pudo añadir.');
            await cargar(item, pestanaActiva(item));
            avisar('Costo y venta interplanta añadidos');
        } catch (error) {
            const mensaje = /^HTTP|Failed to fetch|JSON/i.test(error.message) ? 'No se pudo contactar con el servidor.' : error.message;
            window.Swal.fire({ icon: 'error', title: 'No se añadió', text: mensaje, confirmButtonColor: '#6d2d9e' });
        }
    }

    async function historial(ids) {
        const cuerpo = document.getElementById('historialComercialBody');
        cuerpo.innerHTML = '<div class="ao-cargando"><span class="spinner-border spinner-border-sm" aria-hidden="true"></span> Cargando historial…</div>';
        window.bootstrap.Modal.getOrCreateInstance(document.getElementById('modalHistorialComercial')).show();
        try {
            const respuesta = await fetch(`?handler=Historial&tipoEntidad=TransaccionFinanciera&ids=${encodeURIComponent(ids)}`, { cache: 'no-store' });
            if (!respuesta.ok) throw new Error();
            const filas = await respuesta.json();
            cuerpo.innerHTML = !filas.length
                ? '<div class="ao-cargando"><i class="bi bi-inbox" aria-hidden="true"></i> Sin cambios registrados todavía.</div>'
                : `<ol class="ao-historial">${filas.map(h => `<li>
                        <header><strong>${escapar(h.usuario)}</strong><time>${escapar(h.fecha)}</time></header>
                        <p class="ao-historial__campo">${escapar(h.campo)}</p>
                        <p class="ao-historial__valores"><s>${escapar(h.valorAnterior || '—')}</s> <i class="bi bi-arrow-right" aria-hidden="true"></i> <b>${escapar(h.valorNuevo || '—')}</b></p>
                        <p class="ao-historial__motivo">${escapar(h.comentario)}</p>
                    </li>`).join('')}</ol>`;
        } catch {
            cuerpo.innerHTML = '<div class="ao-cargando ao-cargando--error">No se pudo cargar el historial.</div>';
        }
    }

    // ---------------- Eventos (delegados: el detalle llega después) ----------------
    vista.addEventListener('click', evento => {
        const filtroBoton = evento.target.closest('[data-ao-filtro]');
        if (filtroBoton) {
            filtro = filtroBoton.dataset.aoFiltro;
            vista.querySelectorAll('[data-ao-filtro]').forEach(b => {
                b.classList.toggle('is-activo', b === filtroBoton);
                b.setAttribute('aria-pressed', String(b === filtroBoton));
            });
            pagina = 1;
            aplicarLista();
            return;
        }
        const fila = evento.target.closest('.ao-fila');
        if (fila) { alternar(fila.closest('[data-ao-item]')); return; }
        if (evento.target.closest('[data-ao-reintentar]')) { cargar(evento.target.closest('[data-ao-item]')); return; }

        const panel = evento.target.closest('[data-ao-panel]');
        if (!panel) return;
        const pestana = evento.target.closest('[data-ao-tab]');
        if (pestana) { mostrarPestana(panel, pestana.dataset.aoTab); return; }
        if (evento.target.closest('[data-ao-guardar]')) { guardar(panel); return; }
        if (evento.target.closest('[data-ao-descartar]')) { descartar(panel); return; }
        if (evento.target.closest('[data-ao-interplanta]')) { agregarInterplanta(panel); return; }
        const botonHistorial = evento.target.closest('[data-ao-historial]');
        if (botonHistorial) { historial(botonHistorial.dataset.aoHistorial); return; }
        if (evento.target.closest('[data-ao-ir-pendiente]')) {
            const pendiente = panel.querySelector('.ao-linea.is-pendiente:not(.is-bloqueada)');
            if (!pendiente) return;
            mostrarPestana(panel, pendiente.closest('[data-ao-pane]').dataset.aoPane);
            pendiente.scrollIntoView({ block: 'center', behavior: 'smooth' });
            pendiente.querySelector('[data-ao-monto]')?.focus({ preventScroll: true });
        }
    });

    vista.addEventListener('input', evento => {
        const campo = evento.target.closest('[data-ao-monto], [data-ao-handling]');
        if (!campo) return;
        if (campo.matches('[data-ao-monto]')) campo.closest('[data-ao-linea]').querySelector('[data-ao-nota]').hidden = true;
        revisarPanel(campo.closest('[data-ao-panel]'));
    });
    vista.addEventListener('change', evento => {
        const select = evento.target.closest('[data-ao-moneda]');
        if (!select) return;
        cambiarMoneda(select);
        revisarPanel(select.closest('[data-ao-panel]'));
    });
    vista.addEventListener('keydown', evento => {
        if (evento.key !== 'Enter' || !evento.target.closest('[data-ao-monto], [data-ao-handling]')) return;
        evento.preventDefault();
        guardar(evento.target.closest('[data-ao-panel]'));
    });
    // La rueda del mouse no debe cambiar un monto sin querer.
    vista.addEventListener('wheel', evento => {
        if (evento.target.matches('input[type="number"]') && evento.target === document.activeElement) evento.target.blur();
    }, { passive: true });

    window.addEventListener('beforeunload', evento => {
        if (!items.some(i => i.classList.contains('tiene-cambios'))) return;
        evento.preventDefault();
        evento.returnValue = '';
    });

    aplicarLista();
})();
