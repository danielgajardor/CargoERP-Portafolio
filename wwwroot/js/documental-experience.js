/* ATILSON · Experiencia documental: acciones independientes y datos persistentes. */
(() => {
    'use strict';
    const qs = (sel, ctx = document) => ctx.querySelector(sel);
    const token = () => Array.from(document.querySelectorAll('input[name="__RequestVerificationToken"]'))
        .map(x => x.value).find(x => x && x.length > 15) || '';
    const aviso = (tipo, mensaje) => {
        if (window.Swal) Swal.fire({ icon: tipo, title: tipo === 'success' ? 'Guardado' : 'Revisa la información',
            text: mensaje, confirmButtonColor: '#173d5d', target: document.body });
        else if (tipo !== 'success') window.alert(mensaje);
    };
    const toast = (mensaje) => {
        if (window.Swal) Swal.fire({ toast: true, position: 'top-end', icon: 'success',
            title: mensaje, timer: 1900, showConfirmButton: false, timerProgressBar: false, target: document.body });
    };
    const accion = async (idOp, handler, data) => {
        const anti = token();
        if (!anti) throw new Error('No se encontró el token de seguridad. Recarga el detalle.');
        const url = '/Operaciones/Detalle/' + encodeURIComponent(idOp) + '?handler=' + encodeURIComponent(handler);
        const res = await fetch(url, { method: 'POST', credentials: 'same-origin',
            headers: { 'RequestVerificationToken': anti, 'Accept': 'application/json' }, body: data });
        const raw = await res.text();
        let payload;
        try { payload = JSON.parse(raw); }
        catch { throw new Error('El servidor no devolvió una respuesta válida. Comprueba tu sesión e inténtalo de nuevo.'); }
        if (!res.ok || !payload.success) throw new Error(payload.message || ('Error HTTP ' + res.status));
        return payload;
    };
    const datosPanel = idBase => {
        const form = document.getElementById('doc-global-form-v3-' + idBase);
        if (!form) throw new Error('No se encontró el panel documental de esta operación.');
        const idOp = qs('input[name="IdOperacion"]', form)?.value;
        if (!idOp) throw new Error('No se encontró el número interno de operación.');
        return { form, idOp, unidad: qs('input[name="IdUnidadTecnica"]', form)?.value || null };
    };
    const datosBase = info => {
        const f = new FormData();
        f.append('IdOperacion', info.idOp);
        if (info.unidad) f.append('IdUnidadTecnica', info.unidad);
        return f;
    };
    const mantener = (idBase, panel) => {
        try {
            sessionStorage.setItem('atilson-doc-pane-pendiente', 'pane-' + panel + '-' + idBase);
            sessionStorage.setItem('atilson-doc-vista', 'det-documental');
        } catch (_) {}
    };
    const ocupado = (btn, active, html) => {
        if (!btn) return;
        if (active) { btn.dataset.htmlAnterior = btn.innerHTML; btn.disabled = true; btn.innerHTML = '<span class="spinner-border spinner-border-sm"></span> Guardando'; }
        else { btn.disabled = false; btn.innerHTML = html || btn.dataset.htmlAnterior || 'Guardar'; }
    };

    // DUS: el servidor es el único que confirma las etapas. El primer DUS no lleva archivo;
    // solo el legalizado se adjunta y se envía. No hay sincronización financiera.
    window.registrarEtapaDus = async (idBase, etapa, boton) => {
        if (!['primer', 'legalizado'].includes(etapa)) return;
        let info;
        try { info = datosPanel(idBase); }
        catch (error) { aviso('warning', error.message); return; }
        const contenedor = document.getElementById('doc-dus-flow-' + idBase);
        if (!contenedor) return;
        const numero = document.getElementById('dus-numero-' + idBase)?.value.trim() || '';
        const archivo = document.getElementById('dus-archivo-' + etapa + '-' + idBase)?.files?.[0];
        if (etapa === 'primer' && !numero) {
            aviso('warning', 'Ingresa el número DUS antes de registrarlo.');
            document.getElementById('dus-numero-' + idBase)?.focus();
            return;
        }
        if (etapa === 'legalizado' && !archivo) {
            aviso('warning', 'Adjunta el DUS legalizado que recibiste de la agencia.');
            return;
        }
        if (etapa === 'legalizado' && archivo.size > 12 * 1024 * 1024) {
            aviso('warning', 'El respaldo no debe superar 12 MB.');
            return;
        }
        const titulo = etapa === 'primer' ? 'Registrar primer DUS' : 'Guardar DUS legalizado';
        const descripcion = etapa === 'primer'
            ? 'Se registrará el número con la agencia. No se adjunta ni se envía ningún archivo.'
            : 'Se guardará como DUS legalizado. Después podrás enviarlo al cliente.';
        let confirmado;
        if (window.Swal) {
            confirmado = (await Swal.fire({
                icon: 'question', title: titulo, text: descripcion,
                showCancelButton: true, confirmButtonText: 'Confirmar registro',
                cancelButtonText: 'Volver', confirmButtonColor: '#3d3155',
                target: document.body
            })).isConfirmed;
        } else confirmado = window.confirm(descripcion);
        if (!confirmado) return;
        const fd = datosBase(info);
        fd.append('etapa', etapa);
        if (etapa === 'primer') fd.append('numeroDus', numero);
        if (etapa === 'legalizado') fd.append('archivo', archivo);
        await ejecutarDus(idBase, info, 'GestionDus', fd, boton, 'Etapa DUS registrada.');
    };

    const ejecutarDus = (idBase, info, handler, fd, boton, mensajeBase) =>
        ejecutarGestion(idBase, info, 'aduana', handler, fd, boton, mensajeBase);

    async function ejecutarGestion(idBase, info, pane, handler, fd, boton, mensajeBase) {
        try {
            ocupado(boton, true);
            const respuesta = await accion(info.idOp, handler, fd);
            // Crear el aviso ANTES del refresco AJAX para que nunca se pierda
            // aunque la nueva ficha no pueda obtenerse por un fallo de red.
            const notificado = window.notificarAccionDocumental?.(
                idBase, respuesta.message || mensajeBase, 'success', respuesta.registroId);
            mantener(idBase, pane);
            try {
                await window.refrescarDocumentalSinRecarga(idBase);
                if (!notificado) aviso('success', respuesta.message || mensajeBase);
            } catch (error) {
                aviso('warning', 'La gestión quedó guardada, pero el panel no se actualizó: ' +
                    error.message + '. Recarga el detalle para verla.');
            }
        } catch (error) {
            ocupado(boton, false);
            aviso('error', error.message || 'No se pudo registrar la gestión.');
        }
    }

    // Contenedor, tara y sello en servicios sin transporte (30-nov).
    window.nombreFotoContenedor = input => {
        const texto = input.closest('label')?.querySelector('[data-foto-nombre]');
        if (!texto) return;
        texto.dataset.original = texto.dataset.original || texto.textContent;
        texto.textContent = input.files?.[0]?.name || texto.dataset.original;
    };
    window.guardarDatosContenedor = async (form, evento) => {
        evento?.preventDefault();
        const boton = form.querySelector('button[type="submit"]');
        const idOp = form.dataset.idOp;
        const fd = new FormData(form);
        fd.append('idOperacion', idOp);
        if (form.dataset.idUnidad) fd.append('idUnidadTecnica', form.dataset.idUnidad);
        try {
            ocupado(boton, true);
            const respuesta = await accion(idOp, 'GuardarDatosContenedor', fd);
            toast(respuesta.message || 'Datos del contenedor guardados.');
            if (typeof window.refrescarDetalle === 'function') await window.refrescarDetalle({ origen: form });
            else window.location.reload();
        } catch (error) {
            aviso('error', error.message || 'No se pudieron guardar los datos del contenedor.');
        } finally {
            if (boton?.isConnected) ocupado(boton, false);
        }
        return false;
    };

    // Certificado de origen: misma trazabilidad que el Sanitario (30-nov).
    const datosOrigen = (idBase, idUnidad) => {
        const info = datosPanel(idBase);
        const fd = new FormData();
        fd.append('idOperacion', info.idOp);
        if (idUnidad) fd.append('idUnidadTecnica', idUnidad);
        return { info, fd };
    };
    const dialogoOrigen = opciones => Swal.fire(Object.assign({
        target: document.body, showCancelButton: true, cancelButtonText: 'Volver', confirmButtonColor: '#3d3155'
    }, opciones));

    window.origenEnviarCliente = async (idBase, idUnidad, boton) => {
        if (!window.Swal) return;
        let datos;
        try { datos = datosOrigen(idBase, idUnidad); } catch (error) { aviso('warning', error.message); return; }
        const r = await dialogoOrigen({
            title: 'Enviar certificado de origen al cliente',
            text: 'Recibirá un enlace para ver el certificado, aprobarlo o pedir cambios.',
            input: 'text', inputPlaceholder: 'correo@cliente.cl; otro@cliente.cl',
            inputValue: document.getElementById('detalle-op-data')?.dataset.correoCliente || '',
            confirmButtonText: 'Enviar correo',
            inputValidator: v => (v || '').trim() ? undefined : 'Ingresa el correo del cliente.'
        });
        if (!r.isConfirmed) return;
        datos.fd.append('tipo', 'ori');
        datos.fd.append('correoDestino', r.value.trim());
        await ejecutarGestion(idBase, datos.info, 'origen', 'EnviarCertificadoCliente', datos.fd, boton, 'Certificado enviado al cliente.');
    };

    window.origenRespuesta = async (idBase, idUnidad, estado, boton) => {
        if (!window.Swal) return;
        let datos;
        try { datos = datosOrigen(idBase, idUnidad); } catch (error) { aviso('warning', error.message); return; }
        const aprobado = estado === 'aprobado';
        const r = await dialogoOrigen(aprobado
            ? { icon: 'question', title: 'Registrar aprobación', text: 'Quedará registrado el visto bueno del cliente para este certificado.', confirmButtonText: 'Registrar aprobación' }
            : { title: 'Registrar rechazo', input: 'textarea', inputPlaceholder: 'Motivo o cambios que pidió el cliente', confirmButtonText: 'Registrar rechazo',
                inputValidator: v => (v || '').trim().length >= 4 ? undefined : 'Escribe el motivo (mínimo 4 caracteres).' });
        if (!r.isConfirmed) return;
        datos.fd.append('tipo', 'ori');
        datos.fd.append('estado', estado);
        datos.fd.append('observaciones', aprobado ? '' : r.value.trim());
        await ejecutarGestion(idBase, datos.info, 'origen', 'RegistrarRevisionManual', datos.fd, boton,
            aprobado ? 'Origen aprobado por el cliente.' : 'Rechazo del certificado de origen registrado.');
    };

    window.origenEnviarEntidad = async (idBase, idUnidad, boton) => {
        if (!window.Swal) return;
        let datos;
        try { datos = datosOrigen(idBase, idUnidad); } catch (error) { aviso('warning', error.message); return; }
        const booking = document.getElementById('detalle-op-data')?.dataset.numeroBooking || '';
        const r = await dialogoOrigen({
            title: 'Enviar a la entidad certificadora', confirmButtonText: 'Enviar correo',
            html: '<div class="text-start">' +
                '<label class="form-label small fw-bold" for="swOriPara">Para</label>' +
                '<input id="swOriPara" class="form-control form-control-sm mb-2" placeholder="correo@entidad.cl">' +
                '<label class="form-label small fw-bold" for="swOriAsunto">Asunto</label>' +
                '<input id="swOriAsunto" class="form-control form-control-sm mb-2">' +
                '<label class="form-label small fw-bold" for="swOriMsg">Mensaje (opcional)</label>' +
                '<textarea id="swOriMsg" class="form-control form-control-sm" rows="3" placeholder="Se adjunta el último respaldo guardado."></textarea></div>',
            didOpen: () => {
                document.getElementById('swOriAsunto').value = 'CERTIFICADO DE ORIGEN' + (booking ? ' // BK: ' + booking : '');
                document.getElementById('swOriPara').focus();
            },
            preConfirm: () => {
                const para = document.getElementById('swOriPara').value.trim();
                if (!para) { Swal.showValidationMessage('Ingresa el correo de la entidad.'); return false; }
                return { para, asunto: document.getElementById('swOriAsunto').value, mensaje: document.getElementById('swOriMsg').value };
            }
        });
        if (!r.isConfirmed) return;
        datos.fd.append('correoDestino', r.value.para);
        datos.fd.append('asunto', r.value.asunto);
        datos.fd.append('mensaje', r.value.mensaje);
        await ejecutarGestion(idBase, datos.info, 'origen', 'EnviarOrigenEntidad', datos.fd, boton, 'Certificado enviado a la entidad.');
    };

    // «Adjuntar certificado final»: abre la edición si hace falta y el selector de archivo.
    window.origenAdjuntarFinal = (idBase, idInput) => {
        let input = idInput ? document.getElementById(idInput) : null;
        if (!input) {
            const pane = document.getElementById('pane-origen-' + idBase);
            if (!pane) return;
            if (!pane.classList.contains('edit-mode')) pane.querySelector('.btn-edit-inline')?.click();
            input = Array.from(pane.querySelectorAll('input[type="file"][name^="UploadOri"]')).find(x => !x.disabled);
        }
        if (!input) { aviso('warning', 'No hay un espacio disponible para adjuntar. Agrega una reemisión o solicita el desbloqueo.'); return; }
        input.addEventListener('change', () => {
            if (input.files?.length) aviso('success', 'Archivo seleccionado. Usa «Guardar borrador» para registrarlo.');
        }, { once: true });
        input.click();
    };

    // Único DUS que se envía: el legalizado.
    window.enviarDusLegalizado = async (idBase, boton) => {
        let info;
        try { info = datosPanel(idBase); }
        catch (error) { aviso('warning', error.message); return; }
        const correo = document.getElementById('detalle-op-data')?.dataset.correoCliente || '';
        if (!window.Swal) return;
        const r = await Swal.fire({
            title: 'Enviar DUS legalizado', target: document.body, showCancelButton: true,
            confirmButtonText: 'Enviar correo', cancelButtonText: 'Volver', confirmButtonColor: '#3d3155',
            html: '<div class="text-start">' +
                '<label class="form-label small fw-bold" for="swDusPara">Para</label>' +
                '<input id="swDusPara" class="form-control form-control-sm mb-2" placeholder="correo@cliente.cl; otro@cliente.cl">' +
                '<label class="form-label small fw-bold" for="swDusCc">CC (opcional)</label>' +
                '<input id="swDusCc" class="form-control form-control-sm mb-2">' +
                '<label class="form-label small fw-bold" for="swDusMsg">Mensaje (opcional)</label>' +
                '<textarea id="swDusMsg" class="form-control form-control-sm" rows="3" placeholder="Si lo dejas vacío se usa el mensaje estándar."></textarea></div>',
            didOpen: () => { const para = document.getElementById('swDusPara'); para.value = correo; para.focus(); },
            preConfirm: () => {
                const para = document.getElementById('swDusPara').value.trim();
                if (!para) { Swal.showValidationMessage('Ingresa el correo del destinatario.'); return false; }
                return { para, cc: document.getElementById('swDusCc').value.trim(), mensaje: document.getElementById('swDusMsg').value };
            }
        });
        if (!r.isConfirmed) return;
        const fd = datosBase(info);
        fd.append('correoDestino', r.value.para);
        fd.append('copiaCc', r.value.cc);
        fd.append('mensaje', r.value.mensaje);
        fd.append('registroManual', 'false');
        await ejecutarDus(idBase, info, 'EnviarDusLegalizado', fd, boton, 'DUS legalizado enviado.');
    };

    window.marcarDusEnviado = async (idBase, boton) => {
        let info;
        try { info = datosPanel(idBase); }
        catch (error) { aviso('warning', error.message); return; }
        const texto = 'Quedará registrado que el DUS legalizado ya se envió por otro medio. No se manda ningún correo.';
        const ok = window.Swal
            ? (await Swal.fire({ icon: 'question', title: 'Registrar envío', text: texto, target: document.body,
                showCancelButton: true, confirmButtonText: 'Registrar', cancelButtonText: 'Volver', confirmButtonColor: '#3d3155' })).isConfirmed
            : window.confirm(texto);
        if (!ok) return;
        const fd = datosBase(info);
        fd.append('registroManual', 'true');
        await ejecutarDus(idBase, info, 'EnviarDusLegalizado', fd, boton, 'Envío registrado.');
    };

    // Reconciliación en vivo con Razor: se consulta SOLO el panel Documental.
    // La interfaz sigue respondiendo al servidor, no inventa estados de aprobación
    // ni pinta como enviado algo que no quedó confirmado en la base de datos.
    let versionRefrescoDocumental = 0;
    window.refrescarDocumentalSinRecarga = async (idBase, options = {}) => {
        const version = ++versionRefrescoDocumental;
        const actual = document.getElementById('doc-global-form-v3-' + idBase);
        if (!actual) throw new Error('No se encontró la ficha para actualizar.');
        const info = datosPanel(idBase);
        const area = actual.querySelector('.pro-content-area');
        const activo = Array.from(area?.children || []).find(el =>
            el.id?.startsWith('pane-') && el.style.display !== 'none')?.id || '';
        const botonActivo = actual.querySelector('.pro-sidebar .pro-nav-btn.active')?.id;
        // Si el usuario estaba editando un post-it mientras guardó otro campo,
        // preservar el ID de edición además del texto para no crear uno duplicado.
        const idNotaEnEdicion = actual.querySelector('.doc-postit-editor')?.dataset.editId || '';
        const detallesActuales = Array.from(actual.querySelectorAll('details'));
        const abiertos = detallesActuales.map((x, i) => x.open ? i : -1).filter(i => i >= 0);
        const anteriorScroll = window.scrollY;
        const focoPrevio = document.activeElement?.id || '';

        // Un guardado no debe borrar otros cambios aún sin guardar. Conservar
        // inputs editados, casillas y archivos seleccionados de otras fichas.
        const selects = 'input,textarea,select';
        const todos = Array.from(actual.querySelectorAll(selects));
        const pendientes = [];
        todos.forEach(el => {
            // Agencia es un dato de SQL ya confirmado: JAMÁS restaurar un
            // valor antiguo o vacío encima de la respuesta fresca del servidor.
            if (el.name === 'docUpdates.IdAgenciaAduana') return;
            if (!el.name && !el.id && !el.dataset.field && !el.dataset.fieldFile) return;
            if (el.type === 'hidden' || el.type === 'submit' || el.disabled || el.readOnly) return;
            const archivo = el.type === 'file' ? Array.from(el.files || []) : null;
            const modificado = el.type === 'file' ? archivo.length > 0 :
                ['checkbox', 'radio'].includes(el.type) ? el.checked !== el.defaultChecked :
                el.tagName === 'SELECT' ? Array.from(el.options).some(o => o.selected !== o.defaultSelected) :
                el.value !== el.defaultValue;
            if (!modificado) return;
            const porNombre = el.name
                ? todos.filter(x => x.name === el.name).indexOf(el) : -1;
            pendientes.push({
                id: el.id, nombre: el.name, ordinal: porNombre, type: el.type,
                valor: el.value, checked: el.checked, archivos: archivo,
                campo: el.dataset.field, campoArchivo: el.dataset.fieldFile
            });
        });

        const url = '/Operaciones/Detalle/' + encodeURIComponent(info.idOp) +
            '?handler=PanelDocumental&id=' + encodeURIComponent(info.idOp);
        // La actualización general de la vista ya trae la página: no se pide dos veces.
        let documento = options.documento;
        if (!documento) {
            const respuesta = await fetch(url, {
                method: 'GET', credentials: 'same-origin',
                headers: { 'Accept': 'text/html', 'X-Requested-With': 'XMLHttpRequest' },
                cache: 'no-store'
            });
            if (!respuesta.ok) throw new Error('Los cambios se guardaron, pero el panel devolvió HTTP ' + respuesta.status);
            documento = new DOMParser().parseFromString(await respuesta.text(), 'text/html');
        }
        const nuevo = documento.getElementById('doc-global-form-v3-' + idBase);
        if (!nuevo) throw new Error('No se recibió una ficha documental válida del servidor.');
        // Si otra acción más reciente terminó primero, evitar sobreescribirla
        // con una respuesta vieja que llegue después.
        if (version !== versionRefrescoDocumental) return false;


        const nuevaArea = nuevo.querySelector('.pro-content-area');
        if (activo && nuevaArea) {
            const panelElegido = nuevo.querySelector('[id="' + activo + '"]');
            if (panelElegido) {
                Array.from(nuevaArea.children).forEach(el => {
                    if (el.id?.startsWith('pane-') && el.className.includes('pro-pane-'))
                        el.style.display = el === panelElegido ? 'block' : 'none';
                });
            }
        }
        if (botonActivo) {
            nuevo.querySelectorAll('.pro-sidebar .pro-nav-btn').forEach(b => b.classList.remove('active'));
            nuevo.querySelector('[id="' + botonActivo + '"]')?.classList.add('active');
        }
        nuevo.classList.add('doc-live-fresh');
        // La ventana «Enviar Full Set» se mueve al final de la página al abrirla: quitar la copia anterior.
        window.dtQuitarModalesMovidos?.(nuevo);
        actual.replaceWith(nuevo);
        // Los selectores mejorados de Agencia se re-inicializan tras reemplazar
        // los nodos; los demás eventos son delegados al documento.
        if (window.jQuery?.fn?.select2) {
            window.jQuery(nuevo).find('select.select2-enable').each(function() {
                if (!window.jQuery(this).hasClass('select2-hidden-accessible'))
                    window.jQuery(this).select2({ width: '100%' });
            });
        }
        nuevo.querySelectorAll('.pro-content-area input[type="file"]').forEach(input => {
            if (!input.accept) input.accept = window.AtilsonArchivos.accept;
        });
        ordenarTrazabilidadDocumental();
        iniciarMuralPostit();
        window.validarBloqueoAgencia?.(idBase);
        if (idNotaEnEdicion) {
            const notaEnEdicion = nuevo.querySelector('.doc-postit-card[data-note-id="' + idNotaEnEdicion + '"]');
            const editorEnEdicion = nuevo.querySelector('.doc-postit-editor');
            if (notaEnEdicion && editorEnEdicion && notaEnEdicion.dataset.noteArchived !== 'true') {
                editorEnEdicion.dataset.editId = idNotaEnEdicion;
                const btnGuardar = editorEnEdicion.querySelector('.doc-note-submit');
                if (btnGuardar) btnGuardar.innerHTML = '<i class="bi bi-check2"></i> Guardar cambios';
                const cancelar = editorEnEdicion.querySelector('.doc-postit-cancel');
                if (cancelar) cancelar.hidden = false;
                const tituloEditor = editorEnEdicion.querySelector('[id^="doc-postit-editor-title-"]');
                if (tituloEditor) tituloEditor.textContent = 'Editar apunte';
                const pin = editorEnEdicion.querySelector('[id^="nota-fijada-"]');
                if (pin) pin.disabled = true;
            }
        }
        // El historial se convierte en <details> al inicializar; recuperar el
        // estado después de crear esas nuevas secciones evita abrir otra tarjeta.
        const detallesNuevos = Array.from(nuevo.querySelectorAll('details'));
        abiertos.forEach(index => { if (detallesNuevos[index]) detallesNuevos[index].open = true; });
        pendientes.forEach(item => {
            let destino = item.id ? nuevo.querySelector('[id="' + item.id + '"]') : null;
            if (!destino && item.nombre) {
                const equivalentes = Array.from(nuevo.querySelectorAll('[name]'))
                    .filter(x => x.name === item.nombre);
                destino = equivalentes[item.ordinal] || null;
            }
            if (!destino && (item.campo || item.campoArchivo)) {
                const datasetKey = item.campo ? 'field' : 'fieldFile';
                const valor = item.campo || item.campoArchivo;
                destino = Array.from(nuevo.querySelectorAll('[data-' + (item.campo ? 'field' : 'field-file') + ']'))
                    .find(x => x.dataset[datasetKey] === valor) || null;
            }
            if (!destino || destino.disabled || destino.readOnly) return;
            if (item.archivos) {
                if (!item.archivos.length || typeof DataTransfer !== 'function') return;
                try {
                    const dt = new DataTransfer();
                    item.archivos.forEach(archivo => dt.items.add(archivo));
                    destino.files = dt.files;
                    destino.dispatchEvent(new Event('change', { bubbles: false }));
                } catch (_) { /* El navegador puede impedir restaurar una selección de archivo. */ }
            } else if (['checkbox', 'radio'].includes(item.type)) {
                destino.checked = item.checked;
            } else {
                destino.value = item.valor;
            }
        });
        if (focoPrevio && options.restaurarFoco) {
            nuevo.querySelector('[id="' + focoPrevio + '"]')?.focus({ preventScroll: true });
        }
        requestAnimationFrame(() => {
            window.scrollTo({ top: anteriorScroll, left: window.scrollX, behavior: 'auto' });
        });
        try {
            // No conservar una instrucción pendiente de recarga anterior.
            sessionStorage.removeItem('atilson-doc-pane-pendiente');
        } catch (_) {}
        window.dispatchEvent(new CustomEvent('atilson:documental-actualizado', {
            detail: { idOperacion: info.idOp, idPanel: idBase, desdeVista: !!options.documento }
        }));
        return true;
    };

    async function reflejarGuardado(idBase, mensaje) {
        // La acción ya terminó en SQL; notificar con cierre manual antes de
        // refrescar para no perder el aviso si la consulta HTML falla.
        if (!window.notificarAccionDocumental?.(idBase, mensaje, 'success')) toast(mensaje);
        try {
            await window.refrescarDocumentalSinRecarga(idBase);
        } catch (err) {
            // El POST ya se guardó: un fallo al leer el panel no es un fallo de guardado.
            // Pedir una actualización manual, sin perder el lugar del usuario.
            if (window.Swal) {
                await Swal.fire({
                    icon: 'warning', title: 'Guardado correctamente',
                    text: 'El cambio se registró, pero no se pudo renovar la vista: ' + err.message +
                          '. Puedes actualizar la página cuando quieras.',
                    confirmButtonText: 'Entendido', confirmButtonColor: '#173d5d',
                    target: document.body
                });
            }
        }
    }

    // Guarda el número como borrador, SIN confirmar ni enviar a Finanzas.
    window.guardarSubcertNumero = async (clave, idBase, btn) => {
        try {
            const info = datosPanel(idBase);
            const row = document.getElementById('row-' + clave + '-v3-' + idBase);
            const input = row && qs('input[name^="docUpdates.Num"]', row);
            if (!input || input.disabled || input.readOnly) return;
            const num = input.value.trim();
            if (!num) { aviso('warning', 'Ingresa el número de ' + clave.toUpperCase() + ' antes de guardar.'); input.focus(); return; }
            if ((clave === 'cod' || clave === 'cla') && !/^[0-9]+$/.test(num)) {
                aviso('warning', 'CODAUT y CLAVE deben contener exclusivamente dígitos.');
                input.focus(); return;
            }
            if (clave === 'nep' && (!qs('input[name="docUpdates.NumCod1"]', info.form)?.value.trim() ||
                                   !qs('input[name="docUpdates.NumCla1"]', info.form)?.value.trim())) {
                aviso('warning', 'Registra y guarda primero CODAUT y CLAVE.'); return;
            }
            const fd = datosBase(info);
            fd.append('CertKey', clave);
            fd.append('EnviarFinanzas', 'false');
            fd.append('SinNumero', 'false');
            fd.append(input.name, num);
            ocupado(btn, true);
            await accion(info.idOp, 'GuardarCertificado', fd);
            mantener(idBase, 'sub');
            await reflejarGuardado(idBase, 'Número guardado correctamente');
        } catch (e) {
            ocupado(btn, false);
            aviso('error', e.message || 'No fue posible guardar el número.');
        }
    };

    // Envío financiero voluntario: acción distinta de Guardar número.
    window.enviarSubcertFinanzas = async (clave, idBase, btn) => {
        try {
            const info = datosPanel(idBase);
            const row = document.getElementById('row-' + clave + '-v3-' + idBase);
            const input = row && qs('input[name^="docUpdates.Num"]', row);
            if (!input) return;
            const numeroGuardado = input.dataset.numeroGuardado || '';
            if (!numeroGuardado) {
                aviso('warning', 'Primero guarda el número del subcertificado.');
                return;
            }
            if (input.value.trim() !== numeroGuardado.trim()) {
                aviso('warning', 'Hay cambios sin guardar en el número. Guarda el número antes de enviarlo a Finanzas.');
                return;
            }
            const confirmado = window.Swal
                ? (await Swal.fire({
                    icon: 'question', title: 'Enviar a Finanzas',
                    text: 'El número de ' + clave.toUpperCase() + ' quedará confirmado y bloqueado para edición hasta que Finanzas autorice su desbloqueo.',
                    showCancelButton: true, confirmButtonText: 'Enviar a Finanzas',
                    cancelButtonText: 'Volver', confirmButtonColor: '#173d5d',
                    target: document.body
                })).isConfirmed
                : window.confirm('¿Enviar ' + clave.toUpperCase() + ' a Finanzas y bloquear su edición?');
            if (!confirmado) return;
            const fd = datosBase(info);
            fd.append('CertKey', clave);
            fd.append('EnviarFinanzas', 'true');
            fd.append('SinNumero', 'false');
            fd.append(input.name, numeroGuardado);
            ocupado(btn, true);
            await accion(info.idOp, 'GuardarCertificado', fd);
            mantener(idBase, 'sub');
            await reflejarGuardado(idBase, 'Enviado a Finanzas');
        } catch (e) {
            ocupado(btn, false);
            aviso('error', e.message || 'No se pudo enviar a Finanzas.');
        }
    };

    window.actualizarNombreRespaldoSubcert = input => {
        const cont = input.closest('.doc-shared-file');
        const texto = cont && qs('.doc-shared-file-name', cont);
        if (texto) texto.textContent = input.files?.[0]?.name || 'Ningún archivo seleccionado';
    };

    // Misma ruta de archivo físico para los destinos elegidos: no hay subidas duplicadas.
    window.guardarRespaldoCompartidoSubcert = async (idBase, btn) => {
        try {
            const info = datosPanel(idBase);
            const panel = document.getElementById('pane-sub-' + idBase);
            const file = qs('input[data-shared-pdf]', panel)?.files?.[0];
            if (!file) { aviso('warning', 'Selecciona un archivo.'); return; }
            if (!window.AtilsonArchivos.permitido(file.name) || file.size > 15 * 1024 * 1024 || file.size < 1) {
                aviso('warning', 'Usa ' + window.AtilsonArchivos.descripcion + ', de hasta 15 MB.'); return;
            }
            const destinos = Array.from(panel.querySelectorAll('.doc-shared-target input:checked:not(:disabled)'))
                .map(el => el.value);
            if (!destinos.length) { aviso('warning', 'Selecciona al menos un subcertificado como destino.'); return; }
            if (destinos.includes('nep') && (!qs('input[name="docUpdates.NumCod1"]', info.form)?.value.trim() ||
                                          !qs('input[name="docUpdates.NumCla1"]', info.form)?.value.trim())) {
                aviso('warning', 'Para asociar NEPPEX, primero guarda CODAUT y CLAVE.'); return;
            }
            const fd = datosBase(info);
            fd.append('archivo', file);
            destinos.forEach(x => fd.append('destinos', x));
            ocupado(btn, true);
            await accion(info.idOp, 'GuardarRespaldoSubcertCompartido', fd);
            const archivoGuardado = qs('input[data-shared-pdf]', panel);
            if (archivoGuardado) archivoGuardado.value = '';
            mantener(idBase, 'sub');
            await reflejarGuardado(idBase, 'Respaldo asociado a ' + destinos.map(x => x.toUpperCase()).join(', '));
        } catch (e) {
            ocupado(btn, false);
            aviso('error', e.message || 'No fue posible guardar el respaldo.');
        }
    };

    // Respaldo adicional abierto desde el visor compacto. Reutiliza el endpoint
    // de retirada y conserva intactos números, reemisiones y otros adjuntos.
    window.quitarRespaldoAdicional = async btn => {
        const d = btn.dataset;
        const confirmado = window.Swal
            ? (await Swal.fire({
                icon: 'warning', title: 'Quitar respaldo adicional',
                text: 'El respaldo dejará de aparecer en esta versión. Esta operación no elimina el número ni genera cargos.',
                showCancelButton: true, confirmButtonText: 'Quitar',
                cancelButtonText: 'Volver', confirmButtonColor: '#ad4d54', target: document.body
            })).isConfirmed
            : window.confirm('¿Quitar este respaldo adicional de la versión?');
        if (!confirmado) return;
        try {
            const fd = new FormData();
            fd.append('idOperacion', d.idOp);
            if (d.idUnidad) fd.append('idUnidadTecnica', d.idUnidad);
            const clave = d.clave === 'capturaaga' ? 'base-capturaAga' :
                ['factura','packing','guia','instructivo','booking','extra','libreven','fullset','dhl'].includes(d.clave)
                    ? 'base-' + d.clave : d.clave;
            fd.append('certKey', clave);
            fd.append('slot', d.slot);
            fd.append('idAdjunto', d.idAdjunto);
            await accion(d.idOp, 'QuitarRespaldoDocumental', fd);
            const grupo = [...document.querySelectorAll('.doc-adj[data-adjunto-doc]')]
                .find(g => g.dataset.idOp === d.idOp &&
                    g.dataset.clave === d.clave && g.dataset.slot === d.slot &&
                    (g.dataset.idUnidad || '') === (d.idUnidad || ''));
            const pane = grupo?.closest('[id^="pane-"]');
            if (pane) {
                try {
                    sessionStorage.setItem('atilson-doc-pane-pendiente', pane.id);
                    sessionStorage.setItem('atilson-doc-vista', 'det-documental');
                } catch (_) {}
            }
            const idBase = document.querySelector('form.doc-corp[id^="doc-global-form-v3-"]')?.id.replace('doc-global-form-v3-', '') || d.idOp;
            await reflejarGuardado(idBase, 'Respaldo retirado');
        } catch (e) {
            aviso('error', e.message || 'No se pudo quitar el respaldo adicional.');
        }
    };

    // Retirar el vínculo del archivo antes de Finanzas. El servidor valida
    // que ese certificado/versión no esté bloqueado, incluso ante POST manual.
    window.quitarRespaldoDocumental = async (clave, slot, idBase, btn, unidadOverride, idAdjunto) => {
        const info = datosPanel(idBase);
        const destino = idAdjunto ? 'este respaldo adicional' : 'el archivo principal';
        const confirmado = window.Swal
            ? (await Swal.fire({
                icon: 'warning',
                title: 'Quitar archivo',
                text: '¿Retirar ' + destino + '? El número del certificado y el historial de actividad se conservarán. Solo se permite antes del envío a Finanzas.',
                showCancelButton: true, confirmButtonText: 'Quitar archivo',
                cancelButtonText: 'Conservar', confirmButtonColor: '#b45353',
                reverseButtons: true, target: document.body
            })).isConfirmed
            : window.confirm('¿Quitar ' + destino + ' de este documento?');
        if (!confirmado) return;
        try {
            const fd = datosBase(info);
            if (unidadOverride !== undefined && unidadOverride !== null && unidadOverride !== '') {
                fd.set('IdUnidadTecnica', String(unidadOverride));
            }
            // No se envía el número del documento; nunca se altera el valor guardado.
            fd.append('certKey', clave);
            fd.append('slot', String(slot || 1));
            if (idAdjunto) fd.append('idAdjunto', String(idAdjunto));
            ocupado(btn, true);
            await accion(info.idOp, 'QuitarRespaldoDocumental', fd);
            const panel = clave === 'base-fullset' ? 'fullset' : clave.startsWith('base-') ? 'base' :
                ['cod', 'cla', 'coa', 'dt', 'nep'].includes(clave) ? 'sub' :
                clave === 'ori' ? 'origen' : clave === 'fit' ? 'fito' : clave === 'san' ? 'sani' : 'cap';
            mantener(idBase, panel);
            await reflejarGuardado(idBase, 'Archivo retirado correctamente');
        } catch (e) {
            ocupado(btn, false);
            aviso('error', e.message || 'No se pudo quitar el respaldo.');
        }
    };

    const preguntarPackingEnInstructivo = async () => {
        if (!window.Swal) return window.confirm('¿El packing list viene incluido en este instructivo?');
        const r = await Swal.fire({
            icon: 'question', title: '¿Trae el packing list?',
            text: 'Si viene dentro de este instructivo, quedará marcado como cargado.',
            showDenyButton: true, showCancelButton: true,
            confirmButtonText: 'Sí, viene incluido', denyButtonText: 'No, va aparte', cancelButtonText: 'Cancelar',
            confirmButtonColor: '#443094', denyButtonColor: '#64748b', target: document.body
        });
        return r.isConfirmed ? true : r.isDenied ? false : null;
    };
    window.marcarPackingInstructivo = async (idBase, incluido, btn) => {
        try {
            const info = datosPanel(idBase);
            if (!incluido) {
                const ok = window.Swal
                    ? (await Swal.fire({ icon: 'warning', title: 'Quitar la marca',
                        text: 'El packing list volverá a quedar pendiente. El instructivo no cambia.',
                        showCancelButton: true, confirmButtonText: 'Quitar marca', cancelButtonText: 'Conservar',
                        confirmButtonColor: '#b45353', target: document.body })).isConfirmed
                    : window.confirm('¿Volver a dejar pendiente el packing list?');
                if (!ok) return;
            }
            const fd = datosBase(info);
            fd.append('incluido', String(incluido));
            ocupado(btn, true);
            await accion(info.idOp, 'PackingEnInstructivo', fd);
            mantener(idBase, 'base');
            await reflejarGuardado(idBase, incluido ? 'Packing list cargado desde el instructivo' : 'Packing list pendiente');
        } catch (e) {
            ocupado(btn, false);
            aviso('error', e.message || 'No se pudo actualizar el packing list.');
        }
    };

    // Full Set en un solo archivo: se sube desde la sección Full Set y queda registrado.
    window.subirFullSetArchivo = async (idBase, btn) => {
        try {
            const info = datosPanel(idBase);
            const caja = btn.closest('[data-fs-unico]');
            const archivo = qs('input[type="file"]', caja)?.files?.[0];
            if (!archivo) { aviso('warning', 'Selecciona el archivo del Full Set.'); return; }
            if (!window.AtilsonArchivos.permitido(archivo.name) || archivo.size < 1 || archivo.size > 25 * 1024 * 1024) {
                aviso('warning', 'Usa ' + window.AtilsonArchivos.descripcion + ', de máximo 25 MB.'); return;
            }
            if (caja.dataset.tieneArchivo === 'true') {
                const r = window.Swal
                    ? (await Swal.fire({ icon: 'question', title: 'Reemplazar el Full Set',
                        text: 'El archivo actual se reemplazará por «' + archivo.name + '». El historial se conserva.',
                        showCancelButton: true, confirmButtonText: 'Reemplazar', cancelButtonText: 'Cancelar',
                        confirmButtonColor: '#443094', target: document.body })).isConfirmed
                    : window.confirm('¿Reemplazar el archivo del Full Set?');
                if (!r) return;
            }
            const fd = new FormData();
            fd.append('idOperacion', info.idOp);
            fd.append('archivo', archivo);
            fd.append('referencia', qs('[data-fs-referencia]', caja)?.value.trim() || '');
            ocupado(btn, true);
            await accion(info.idOp, 'SubirFullSetArchivo', fd);
            qs('input[type="file"]', caja).value = '';
            mantener(idBase, 'fullset');
            await reflejarGuardado(idBase, 'Full Set cargado: ya puedes enviarlo');
        } catch (e) {
            ocupado(btn, false);
            aviso('error', e.message || 'No se pudo subir el Full Set.');
        }
    };

    // Centro de avisos documentales. No se auto-descarta: solo X, incluso
    // tras un refresco AJAX o un reload. Aislado por usuario y operación.
    const avisosFallback = new Map();
    function datosAvisosDoc(idBase) {
        const form = document.getElementById('doc-global-form-v3-' + idBase);
        if (!form) return null;
        const usuario = form.dataset.notifUsuario || 'Equipo';
        const operacion = form.querySelector('input[name="IdOperacion"]')?.value || idBase;
        const unidad = form.querySelector('input[name="IdUnidadTecnica"]')?.value || 'principal';
        return { form, key: ['atilson-doc-avisos-v1', usuario, operacion, unidad].join(':') };
    }
    function leerAvisosDoc(idBase) {
        const datos = datosAvisosDoc(idBase);
        if (!datos) return [];
        try {
            const valor = JSON.parse(localStorage.getItem(datos.key) || '[]');
            return Array.isArray(valor) ? valor.filter(v => v && v.id && v.texto).slice(0, 60) : [];
        } catch (_) { return avisosFallback.get(datos.key) || []; }
    }
    function guardarAvisosDoc(idBase, avisos) {
        const datos = datosAvisosDoc(idBase);
        if (!datos) return;
        avisosFallback.set(datos.key, avisos);
        try { localStorage.setItem(datos.key, JSON.stringify(avisos)); } catch (_) {}
    }
    const nombreAvisoDoc = tipo => ({
        success: 'Confirmado', warning: 'Atención', danger: 'Rechazado', info: 'Información'
    }[tipo] || 'Actualización');
    function elementoAvisoDoc(avisoDoc, idBase, flotante) {
        const item = document.createElement('article');
        item.className = 'doc-notif-entry doc-notif-entry--' +
            (['success','warning','danger','info'].includes(avisoDoc.tipo) ? avisoDoc.tipo : 'info');
        item.setAttribute('role', 'status');
        const head = document.createElement('div');
        head.className = 'doc-notif-entry__head';
        const titulo = document.createElement('strong');
        titulo.textContent = avisoDoc.titulo || nombreAvisoDoc(avisoDoc.tipo);
        const cerrar = document.createElement('button');
        cerrar.type = 'button';
        cerrar.className = 'doc-notif-entry__close';
        cerrar.setAttribute('aria-label', 'Descartar aviso');
        cerrar.title = 'Cerrar este aviso';
        cerrar.innerHTML = '<i class="bi bi-x-lg" aria-hidden="true"></i>';
        cerrar.addEventListener('click', e => {
            e.stopPropagation();
            const restantes = leerAvisosDoc(idBase).filter(x => x.id !== avisoDoc.id);
            guardarAvisosDoc(idBase, restantes);
            renderAvisosDocumental(idBase);
        });
        head.append(titulo, cerrar);
        const cuerpo = document.createElement('p');
        cuerpo.textContent = avisoDoc.texto;
        item.append(head, cuerpo);
        if (avisoDoc.fecha) {
            const time = document.createElement('small');
            const d = new Date(avisoDoc.fecha);
            time.textContent = Number.isNaN(d.getTime()) ? '' : d.toLocaleString('es-CL', {
                day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit'
            });
            item.appendChild(time);
        }
        if (flotante) item.classList.add('doc-notif-entry--floating');
        return item;
    }
    function renderAvisosDocumental(idBase) {
        const datos = datosAvisosDoc(idBase);
        if (!datos) return;
        const avisos = leerAvisosDoc(idBase);
        const btn = datos.form.querySelector('.doc-notif-bell');
        const numero = datos.form.querySelector('[data-doc-notif-count]');
        const popover = datos.form.querySelector('[data-doc-notif-popover]');
        const lista = datos.form.querySelector('[data-doc-notif-list]');
        if (!btn || !numero || !popover || !lista) return;
        numero.textContent = String(avisos.length > 99 ? '99+' : avisos.length);
        numero.hidden = avisos.length === 0;
        btn.classList.toggle('has-unread', avisos.length > 0);
        lista.replaceChildren();
        if (!avisos.length) {
            const vacio = document.createElement('p');
            vacio.className = 'doc-notif-empty';
            vacio.textContent = 'Sin avisos pendientes de cerrar.';
            lista.appendChild(vacio);
        } else avisos.forEach(n => lista.appendChild(elementoAvisoDoc(n, idBase, false)));

        // Mostrar como máximo los dos avisos más recientes en pantalla. El resto
        // continúa pendiente en la campana: nunca se descarta automáticamente.
        const idStack = 'doc-notif-stack-' + idBase;
        let stack = document.getElementById(idStack);
        if (!stack) {
            stack = document.createElement('div');
            stack.id = idStack;
            stack.className = 'doc-notif-stack';
            stack.setAttribute('aria-live','polite');
            document.body.appendChild(stack);
        }
        stack.replaceChildren();
        avisos.slice(0, 2).forEach(n => stack.appendChild(elementoAvisoDoc(n, idBase, true)));
        if (avisos.length > 2) {
            const resto = document.createElement('button');
            resto.type = 'button';
            resto.className = 'doc-notif-stack__more';
            resto.textContent = '+' + (avisos.length - 2) + ' avisos pendientes · abrir campana';
            resto.addEventListener('click', () => {
                popover.hidden = false;
                btn.setAttribute('aria-expanded', 'true');
            });
            stack.appendChild(resto);
        }
        if (!avisos.length) stack.remove();
    }
    window.abrirNotificacionesDocumental = idBase => {
        const datos = datosAvisosDoc(idBase);
        if (!datos) return;
        const popover = datos.form.querySelector('[data-doc-notif-popover]');
        const btn = datos.form.querySelector('.doc-notif-bell');
        if (!popover) return;
        popover.hidden = !popover.hidden;
        btn?.setAttribute('aria-expanded', String(!popover.hidden));
    };
    window.notificarAccionDocumental = (idBase, texto, tipo = 'success', registroId) => {
        const id = String(idBase).replace(/^v3-/, '');
        if (!datosAvisosDoc(id)) return false;
        const avisos = leerAvisosDoc(id);
        const nuevo = {
            id: String(registroId || (Date.now() + '-' + Math.random().toString(36).slice(2))),
            tipo, titulo: nombreAvisoDoc(tipo), texto: String(texto || 'Actualización registrada'),
            fecha: new Date().toISOString()
        };
        if (!avisos.some(v => v.id === nuevo.id)) {
            avisos.unshift(nuevo);
            guardarAvisosDoc(id, avisos.slice(0, 60));
        }
        renderAvisosDocumental(id);
        return true;
    };
    document.addEventListener('click', e => {
        document.querySelectorAll('.doc-notif-wrap').forEach(wrap => {
            if (wrap.contains(e.target)) return;
            const popover = wrap.querySelector('[data-doc-notif-popover]');
            if (popover && !popover.hidden) {
                popover.hidden = true;
                wrap.querySelector('.doc-notif-bell')?.setAttribute('aria-expanded','false');
            }
        });
    });
    function iniciarAvisosDocumental() {
        document.querySelectorAll('form.doc-corp[id^="doc-global-form-v3-"]').forEach(form => {
            renderAvisosDocumental(form.id.replace('doc-global-form-v3-', ''));
        });
    }
    window.addEventListener('atilson:documental-actualizado', iniciarAvisosDocumental);

    // El mural contiene exclusivamente notas. La bitácora de cada certificado
    // permanece en su propia ficha y jamás se introduce en el mural.
    let filtroNotasActual = 'activas';

    function obtenerEditorPostit(idBase) {
        const panel = document.getElementById('pane-notas-' + idBase);
        const editor = document.getElementById('doc-postit-editor-' + idBase);
        return {
            panel, editor,
            titulo: document.getElementById('nota-titulo-' + idBase),
            texto: document.getElementById('nota-texto-' + idBase),
            categoria: document.getElementById('nota-tipo-' + idBase),
            fijada: document.getElementById('nota-fijada-' + idBase),
            colores: editor?.querySelectorAll('input[name="nota-color-' + idBase + '"]') || [],
            btn: editor?.querySelector('.doc-note-submit'),
            cancelar: document.getElementById('nota-cancelar-' + idBase),
            encabezado: document.getElementById('doc-postit-editor-title-' + idBase)
        };
    }

    window.cancelarEdicionNotaDocumental = idBase => {
        const e = obtenerEditorPostit(idBase);
        if (!e.editor) return;
        e.editor.dataset.editId = '';
        if (e.titulo) e.titulo.value = '';
        if (e.texto) e.texto.value = '';
        if (e.categoria) e.categoria.value = 'general';
        if (e.fijada) { e.fijada.checked = false; e.fijada.disabled = false; }
        e.colores.forEach(c => { c.checked = c.value === 'amarillo'; });
        if (e.encabezado) e.encabezado.textContent = 'Nuevo apunte';
        if (e.btn) e.btn.innerHTML = '<i class="bi bi-plus-lg"></i> Guardar apunte';
        if (e.cancelar) e.cancelar.hidden = true;
    };

    window.editarNotaDocumental = (idBase, btn) => {
        const card = btn.closest('.doc-postit-card[data-note-id]');
        const e = obtenerEditorPostit(idBase);
        if (!card || !e.editor) return;
        e.editor.dataset.editId = card.dataset.noteId;
        if (e.titulo) e.titulo.value = card.querySelector('.doc-postit-card__title')?.textContent.trim() || '';
        if (e.texto) e.texto.value = card.querySelector('.doc-postit-card__text')?.textContent.trim() || '';
        if (e.categoria) e.categoria.value = card.dataset.noteCategoria || 'general';
        e.colores.forEach(c => { c.checked = c.value === card.dataset.noteColor; });
        if (e.fijada) { e.fijada.checked = card.dataset.noteFijada === 'true'; e.fijada.disabled = true; }
        if (e.encabezado) e.encabezado.textContent = 'Editar apunte';
        if (e.btn) e.btn.innerHTML = '<i class="bi bi-check2"></i> Guardar cambios';
        if (e.cancelar) e.cancelar.hidden = false;
        e.editor.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
        e.titulo?.focus({ preventScroll: true });
    };

    window.guardarNotaDocumental = async (idBase, btn) => {
        const e = obtenerEditorPostit(idBase);
        const info = datosPanel(idBase);
        const editarId = e.editor?.dataset.editId || '';
        const titulo = e.titulo?.value.trim() || '';
        const texto = e.texto?.value.trim() || '';
        const categoria = e.categoria?.value || 'general';
        const color = Array.from(e.colores).find(x => x.checked)?.value || 'amarillo';
        if (!texto || texto.length > 1500 || titulo.length > 90) {
            aviso('warning', 'Escribe un apunte de hasta 1500 caracteres y un título de máximo 90.');
            e.texto?.focus(); return;
        }
        const fd = datosBase(info);
        fd.append('titulo', titulo);
        fd.append('nota', texto);
        fd.append('categoria', categoria);
        fd.append('color', color);
        if (editarId) fd.append('idNota', editarId);
        else fd.append('fijada', e.fijada?.checked ? 'true' : 'false');
        try {
            ocupado(btn, true);
            await accion(info.idOp, editarId ? 'EditarNotaDocumental' : 'AgregarNotaDocumental', fd);
            window.cancelarEdicionNotaDocumental(idBase);
            mantener(idBase, 'notas');
            await reflejarGuardado(idBase, editarId ? 'Apunte actualizado' : 'Apunte guardado');
        } catch (error) {
            ocupado(btn, false);
            aviso('error', error.message || 'No se pudo guardar el apunte.');
        }
    };

    window.cambiarEstadoNotaDocumental = async (idBase, idNota, accionNota, btn) => {
        if (accionNota === 'archivar') {
            const ok = window.Swal
                ? (await Swal.fire({
                    icon: 'question', title: 'Archivar apunte',
                    text: 'El apunte dejará el mural activo, pero podrás recuperarlo desde Archivados.',
                    showCancelButton: true, confirmButtonText: 'Archivar',
                    cancelButtonText: 'Cancelar', confirmButtonColor: '#365c78', target: document.body
                })).isConfirmed
                : window.confirm('¿Archivar este apunte? Podrás restaurarlo.');
            if (!ok) return;
        }
        const info = datosPanel(idBase);
        const fd = datosBase(info);
        fd.append('idNota', String(idNota));
        fd.append('accion', accionNota);
        try {
            ocupado(btn, true);
            await accion(info.idOp, 'CambiarEstadoNotaDocumental', fd);
            mantener(idBase, 'notas');
            await reflejarGuardado(idBase, {
                fijar: 'Apunte fijado', desfijar: 'Apunte desfijado',
                archivar: 'Apunte archivado', restaurar: 'Apunte restaurado'
            }[accionNota] || 'Apunte actualizado');
        } catch (error) {
            ocupado(btn, false);
            aviso('error', error.message || 'No se pudo actualizar el apunte.');
        }
    };

    window.filtrarNotasDocumental = (idBase, modo, btn) => {
        if (!['activas','archivadas'].includes(modo)) return;
        filtroNotasActual = modo;
        const panel = document.getElementById('pane-notas-' + idBase);
        if (!panel) return;
        panel.querySelectorAll('[data-note-filter]').forEach(b => {
            b.classList.toggle('active', b.dataset.noteFilter === modo);
            b.setAttribute('aria-pressed', b.dataset.noteFilter === modo ? 'true' : 'false');
        });
        let visibles = 0;
        panel.querySelectorAll('.doc-postit-card[data-note-archived]').forEach(card => {
            const mostrar = (card.dataset.noteArchived === 'true') === (modo === 'archivadas');
            card.style.display = mostrar ? '' : 'none';
            if (mostrar) visibles++;
        });
        const empty = document.getElementById('doc-postit-empty-' + idBase);
        if (empty) {
            empty.style.display = visibles ? 'none' : '';
            empty.querySelector('strong').textContent = modo === 'archivadas'
                ? 'No hay apuntes archivados' : 'Aún no hay apuntes';
            empty.querySelector('span').textContent = modo === 'archivadas'
                ? 'Los apuntes archivados aparecerán aquí y podrás restaurarlos.'
                : 'Crea el primero para dejar un recordatorio al equipo.';
        }
    };

    function iniciarMuralPostit() {
        document.querySelectorAll('form.doc-corp[id^="doc-global-form-v3-"]').forEach(form => {
            const idBase = form.id.replace('doc-global-form-v3-', '');
            window.filtrarNotasDocumental(idBase, filtroNotasActual);
            form.querySelectorAll('[data-postit-local-time]').forEach(el => {
                const utc = el.getAttribute('datetime');
                if (!utc) return;
                const fecha = new Date(utc);
                if (!Number.isNaN(fecha.getTime())) {
                    el.textContent = fecha.toLocaleString('es-CL', {
                        day: '2-digit', month: 'short', year: 'numeric',
                        hour: '2-digit', minute: '2-digit'
                    });
                }
            });
        });
        mostrarApuntesEnDocumento();
    }

    // Los apuntes ya están vinculados a un documento en su categoría persistida.
    // Se muestran en su ficha, sin crear copias ni mezclar la bitácora de gestiones.
    function mostrarApuntesEnDocumento() {
        document.querySelectorAll('form.doc-corp[id^="doc-global-form-v3-"]').forEach(form => {
            form.querySelectorAll('.doc-inline-notes').forEach(el => el.remove());
            const idBase = form.id.replace('doc-global-form-v3-', '');
            const nombres = {
                ori: 'Origen', fit: 'Fitosanitario', san: 'Sanitario',
                cap: 'Captura', base: 'Documentos Base', dus: 'DUS',
                coa: 'COA', dt: 'DT', cod: 'CODAUT', cla: 'CLAVE', nep: 'NEPPEX',
                instructivo: 'Instructivo de embarque', capturaaga: 'Captura AGA',
                booking: 'Booking ATILSON', guia: 'Guía de despacho',
                factura: 'Factura de exportación', packing: 'Packing list',
                extra: 'Certificado extra / HACCP', libreven: 'Certificado de libre venta',
                dhl: 'DHL / Courier'
            };
            const paneles = { ori:'origen', fit:'fito', san:'sani', cap:'cap', base:'base' };
            const notasPorDocumento = new Map();
            form.querySelectorAll('.doc-postit-card[data-note-categoria][data-note-archived="false"]').forEach(card => {
                const categoria = card.dataset.noteCategoria;
                if (!Object.prototype.hasOwnProperty.call(nombres, categoria)) return;
                if (!notasPorDocumento.has(categoria)) notasPorDocumento.set(categoria, []);
                notasPorDocumento.get(categoria).push(card);
            });
            notasPorDocumento.forEach((notas, categoria) => {
                const bloque = document.createElement('section');
                bloque.className = 'doc-inline-notes';
                bloque.setAttribute('aria-label', 'Apuntes internos de ' + nombres[categoria]);
                const cabecera = document.createElement('button');
                cabecera.type = 'button';
                cabecera.className = 'doc-inline-notes__toggle';
                cabecera.setAttribute('aria-expanded', 'false');
                cabecera.innerHTML = '<i class="bi bi-sticky" aria-hidden="true"></i><span>Apunte interno</span><span class="doc-inline-notes__count"></span><i class="bi bi-chevron-down" aria-hidden="true"></i>';
                cabecera.querySelector('.doc-inline-notes__count').textContent = String(notas.length);
                bloque.appendChild(cabecera);
                const contenido = document.createElement('div');
                contenido.className = 'doc-inline-notes__body';
                contenido.hidden = true;
                notas.forEach(card => {
                    const apunte = document.createElement('div');
                    const color = card.dataset.noteColor || 'amarillo';
                    apunte.className = 'doc-inline-notes__item doc-inline-notes__item--' +
                        (['amarillo','azul','verde','rosa','lila'].includes(color) ? color : 'amarillo');
                    const titulo = card.querySelector('.doc-postit-card__title')?.textContent.trim();
                    if (titulo) {
                        const h = document.createElement('strong');
                        h.textContent = titulo;
                        apunte.appendChild(h);
                    }
                    const cuerpo = document.createElement('p');
                    cuerpo.textContent = card.querySelector('.doc-postit-card__text')?.textContent.trim() || '';
                    apunte.appendChild(cuerpo);
                    contenido.appendChild(apunte);
                });
                const abrir = document.createElement('button');
                abrir.type = 'button';
                abrir.className = 'doc-inline-notes__mural';
                abrir.textContent = 'Ver o editar en el mural';
                abrir.addEventListener('click', () => window.openProTab?.(idBase, 'notas'));
                contenido.appendChild(abrir);
                bloque.appendChild(contenido);
                cabecera.addEventListener('click', () => {
                    contenido.hidden = !contenido.hidden;
                    bloque.classList.toggle('is-open', !contenido.hidden);
                    cabecera.setAttribute('aria-expanded', String(!contenido.hidden));
                });

                if (categoria === 'dus') {
                    const etapa = form.querySelector('[id="doc-dus-flow-' + idBase + '"]');
                    if (etapa) etapa.insertAdjacentElement('afterend', bloque);
                } else if (paneles[categoria]) {
                    const panel = form.querySelector('[id="pane-' + paneles[categoria] + '-' + idBase + '"]');
                    if (!panel) return;
                    const ayuda = panel.querySelector('.doc-modalidad-ayuda');
                    const ancla = ayuda || panel.querySelector('.doc-workflow-heading') ||
                        panel.querySelector('.pro-stepper') || panel.querySelector('.pro-title');
                    if (ancla) ancla.insertAdjacentElement(
                        ayuda || ancla.classList.contains('doc-workflow-heading') ? 'afterend' : 'beforebegin', bloque);
                    else panel.prepend(bloque);
                } else {
                    // Los subcertificados comparten Captura, pero la nota queda
                    // bajo la fila específica sin desordenar sus columnas.
                    const fila = form.querySelector('[data-subcert="' + categoria + '"]') ||
                        form.querySelector('[data-base-doc="' + categoria + '" i]');
                    if (fila) fila.appendChild(bloque);
                }
            });
        });
    }

    // Un documento base se guarda por separado sin arrastrar otros campos documentales.
    window.actualizarArchivoBase = input => {
        const row = input.closest('[data-base-doc]');
        const nombre = row?.querySelector('.doc-base-selected');
        if (nombre) nombre.textContent = input.files?.[0]?.name || '';
        row?.classList.toggle('doc-base-row--dirty', !!input.files?.length);
    };

    window.guardarDocumentoBaseIndividual = async (clave, idBase, btn) => {
        try {
            const info = datosPanel(idBase);
            const row = document.getElementById('doc-base-' + clave + '-' + idBase);
            if (!row || row.dataset.bloqueado === 'true') return;
            const campo = row.querySelector('input[name^="docUpdates."]');
            const archivo = row.querySelector('input.doc-base-file')?.files?.[0];
            const numero = campo?.value.trim() || '';
            if (!numero && !archivo && row.dataset.guardado !== 'true') {
                aviso('warning', 'Ingresa una referencia o adjunta un archivo antes de guardar.');
                campo?.focus(); return;
            }
            if (archivo && (archivo.size < 1 || archivo.size > 12 * 1024 * 1024 ||
                !window.AtilsonArchivos.permitido(archivo.name))) {
                aviso('warning', 'Usa ' + window.AtilsonArchivos.descripcion + ', de máximo 12 MB.'); return;
            }
            const fd = datosBase(info);
            fd.append('Campo', clave);
            fd.append('Valor', numero);
            if (archivo) fd.append('Archivo', archivo);
            // Al cargar el instructivo se pregunta si trae el packing list.
            const filaPacking = document.getElementById('doc-base-packing-' + idBase);
            if (clave === 'instructivo' && archivo && filaPacking?.dataset.preguntarPacking === 'true') {
                const incluye = await preguntarPackingEnInstructivo();
                if (incluye === null) return;
                fd.append('PackingIncluido', String(incluye));
            }
            ocupado(btn, true);
            await accion(info.idOp, 'GuardarDocBase', fd);
            const inputArchivo = row.querySelector('input.doc-base-file');
            if (inputArchivo) inputArchivo.value = '';
            mantener(idBase, 'base');
            await reflejarGuardado(idBase, 'Documento guardado como borrador');
        } catch (e) {
            ocupado(btn, false);
            aviso('error', e.message || 'No se pudo guardar el documento.');
        }
    };

    window.enviarDocumentoBaseFinanzas = async (clave, idBase, btn) => {
        try {
            const info = datosPanel(idBase);
            const row = document.getElementById('doc-base-' + clave + '-' + idBase);
            if (!row || row.dataset.bloqueado === 'true' || row.dataset.guardado !== 'true') return;
            const input = row.querySelector('input[name^="docUpdates."]');
            if ((input?.value.trim() || '') !== (input?.dataset.valorGuardado || '').trim() ||
                row.querySelector('input.doc-base-file')?.files?.length) {
                aviso('warning', 'Hay cambios sin guardar. Guarda primero el documento y luego envíalo a Finanzas.');
                return;
            }
            const confirmado = window.Swal
                ? (await Swal.fire({
                    icon: 'question', title: 'Remitir documento a Finanzas',
                    text: 'Finanzas recibirá el documento para revisión y quedará bloqueado para edición. Esta acción no crea nuevos cobros ni gastos.',
                    showCancelButton: true, confirmButtonText: 'Enviar a Finanzas',
                    cancelButtonText: 'Volver', confirmButtonColor: '#173d5d',
                    target: document.body
                })).isConfirmed
                : window.confirm('¿Remitir el documento a Finanzas y bloquear su edición?');
            if (!confirmado) return;
            const fd = datosBase(info);
            fd.append('Campo', clave);
            ocupado(btn, true);
            await accion(info.idOp, 'EnviarDocumentoBaseFinanzas', fd);
            mantener(idBase, 'base');
            await reflejarGuardado(idBase, 'Documento remitido a Finanzas');
        } catch (e) {
            ocupado(btn, false);
            aviso('error', e.message || 'No se pudo remitir el documento.');
        }
    };

    document.addEventListener('keydown', e => {
        if (e.key !== 'Enter' || !e.target.matches('.doc-sub-num')) return;
        e.preventDefault();
        const row = e.target.closest('.doc-sub-item');
        row?.querySelector('.doc-sub-save')?.click();
    });

    // Archivo elegido en el navegador, todavía no persistido: se puede deshacer
    // sin llamar al servidor ni afectar los respaldos ya guardados.
    function habilitarCancelarSeleccionArchivo() {
        document.addEventListener('change', event => {
            const input = event.target;
            if (!(input instanceof HTMLInputElement) || input.type !== 'file' ||
                !input.closest('.doc-corp .pro-content-area')) return;
            if (input.nextElementSibling?.classList.contains('doc-pending-selection')) {
                input.nextElementSibling.remove();
            }
            if (!input.files?.length) return;
            const seleccionado = input.files[0].name;
            const avisoLocal = document.createElement('span');
            avisoLocal.className = 'doc-pending-selection';
            const nombre = document.createElement('span');
            nombre.className = 'doc-pending-selection__name';
            nombre.textContent = seleccionado;
            const quitar = document.createElement('button');
            quitar.type = 'button';
            quitar.innerHTML = '<i class="bi bi-x-circle"></i> Quitar selección';
            quitar.title = 'Deshacer este archivo pendiente. No elimina respaldos guardados.';
            avisoLocal.append(nombre, quitar);
            input.after(avisoLocal);
            quitar.addEventListener('click', () => {
                input.value = '';
                avisoLocal.remove();
                if (input.matches('.doc-base-file') && typeof window.actualizarArchivoBase === 'function')
                    window.actualizarArchivoBase(input);
                if (input.matches('[data-shared-pdf]') && typeof window.actualizarNombreRespaldoSubcert === 'function')
                    window.actualizarNombreRespaldoSubcert(input);
                const match = (input.getAttribute('onchange') || '').match(/registrarActividadSubcert\('([^']+)',\s*'([^']+)'/);
                if (match) {
                    const logEl = document.getElementById('log-' + match[1] + '-txt-' + match[2]);
                    const pendiente = Array.from(logEl?.children || []).find(el =>
                        el.textContent.includes(seleccionado) && /PENDIENTE (DE )?GUARDAD/.test(el.textContent.toUpperCase()));
                    pendiente?.remove();
                }
            });
        });
    }

    // Separar visualmente el avance actual del historial: no se borra ni altera
    // ningún dato persistido ni se reemplazan los manejadores de los pasos.
    function ordenarTrazabilidadDocumental() {
        const contenedor = document.querySelector('.doc-corp .pro-content-area');
        if (!contenedor) return;
        const aplica = el => !!el.closest('[id^="pane-origen-"], [id^="pane-fito-"], [id^="pane-sani-"], [id^="pane-cap-"]');

        contenedor.querySelectorAll('.pro-stepper').forEach(stepper => {
            if (!aplica(stepper) || stepper.closest('.doc-trace-frame')) return;
            const marco = document.createElement('section');
            marco.className = 'doc-trace-frame';
            marco.setAttribute('aria-label', 'Estado del trámite');
            const cab = document.createElement('header');
            cab.className = 'doc-trace-frame__head';
            cab.innerHTML = '<span><i class="bi bi-diagram-3" aria-hidden="true"></i> Estado del trámite</span>' +
                '<small>Los hitos completados y pendientes se distinguen por color</small>';
            stepper.parentNode.insertBefore(marco, stepper);
            marco.appendChild(cab);
            marco.appendChild(stepper);
        });

        contenedor.querySelectorAll('.log-incidencias-wrap').forEach(log => {
            if (!aplica(log) || log.closest('.doc-history-details')) return;
            const entradas = Array.from(log.children).filter(e =>
                e.tagName === 'DIV' && e.textContent.trim().length > 0);
            entradas.forEach(item => {
                item.classList.add('doc-trace-event');
                const texto = item.textContent.toUpperCase();
                item.classList.add(/RECHAZ|OBSERVACI[ÓO]N|ERROR/.test(texto) ? 'doc-trace-event--rejected' :
                    /APROBADO|CONFIRMADO|VISADO|ACEPTADO/.test(texto) ? 'doc-trace-event--approved' :
                    /ENV[IÍ]O|ENVIADO|ADJUNTO|SUBI/.test(texto) ? 'doc-trace-event--info' : 'doc-trace-event--neutral');
            });
            const details = document.createElement('details');
            details.className = 'doc-history-details';
            if (entradas.length > 0 && entradas.length <= 2) details.open = true;
            const summary = document.createElement('summary');
            summary.className = 'doc-history-details__header';
            const cant = entradas.length ? entradas.length + (entradas.length === 1 ? ' registro' : ' registros') : 'Sin registros';
            summary.innerHTML = '<span><i class="bi bi-clock-history"></i><strong>Historial de gestiones</strong>' +
                '<em></em></span><i class="bi bi-chevron-down doc-history-details__arrow"></i>';
            summary.querySelector('em').textContent = cant;
            log.parentNode.insertBefore(details, log);
            const tituloAntiguo = Array.from(details.parentElement.querySelectorAll('h6.pro-label'))
                .find(e => /registro de actividad/i.test(e.textContent));
            if (tituloAntiguo) tituloAntiguo.remove();
            details.appendChild(summary);
            details.appendChild(log);
            log.classList.add('doc-activity-feed');
            log.setAttribute('role', 'log');
            log.setAttribute('aria-label', 'Historial del certificado');
            const refrescar = () => {
                const items = Array.from(log.children).filter(e =>
                    e.tagName === 'DIV' && e.textContent.trim());
                items.forEach(item => {
                    if (!item.classList.contains('doc-trace-event')) {
                        item.classList.add('doc-trace-event');
                        const texto = item.textContent.toUpperCase();
                        item.classList.add(/RECHAZ|OBSERVACI[ÓO]N|ERROR/.test(texto) ? 'doc-trace-event--rejected' :
                            /APROBADO|CONFIRMADO|VISADO|ACEPTADO/.test(texto) ? 'doc-trace-event--approved' :
                            /ENV[IÍ]O|ENVIADO|ADJUNTO|SUBI/.test(texto) ? 'doc-trace-event--info' : 'doc-trace-event--neutral');
                    }
                });
                const contador = summary.querySelector('em');
                if (contador) contador.textContent = items.length
                    ? items.length + (items.length === 1 ? ' registro' : ' registros') : 'Sin registros';
            };
            new MutationObserver(refrescar).observe(log, { childList: true });
        });
    }

    // La Matriz y el B/L dejan de competir con Marítimo por el espacio.
    function prepararMatrizBl() {
        const target = document.getElementById('det-matriz-bl');
        const workflow = document.querySelector('.mbl-workflow');
        if (!target || !workflow) return;
        if (workflow.parentElement !== target) target.appendChild(workflow);
        const collapse = workflow.querySelector('[id^="matriz-bl-collapse-"]');
        if (collapse && !collapse.classList.contains('show')) {
            const bs = window.bootstrap;
            if (bs?.Collapse) bs.Collapse.getOrCreateInstance(collapse, { toggle: false }).show();
            else collapse.classList.add('show');
        }
        const btnToggle = workflow.querySelector('.op-toggle');
        if (btnToggle) btnToggle.setAttribute('aria-expanded', 'true');
    }
    function restaurarPestanas() {
        try {
            const recordarDoc = sessionStorage.getItem('atilson-doc-vista');
            if (recordarDoc === 'det-documental') {
                sessionStorage.removeItem('atilson-doc-vista');
                const boton = document.querySelector('[data-bs-target="#det-documental"]');
                if (boton && window.bootstrap?.Tab) bootstrap.Tab.getOrCreateInstance(boton).show();
            }
            if (sessionStorage.getItem('atilson-matriz-tab') === 'true') {
                sessionStorage.removeItem('atilson-matriz-tab');
                const boton = document.querySelector('[data-bs-target="#det-matriz-bl"]');
                if (boton && window.bootstrap?.Tab) bootstrap.Tab.getOrCreateInstance(boton).show();
            }
        } catch (_) {}
    }
    document.addEventListener('click', e => {
        if (e.target.closest('#det-matriz-bl .mbl-save-action, #det-matriz-bl [id^="btn-guardar-corr-bl-"]')) {
            try { sessionStorage.setItem('atilson-matriz-tab', 'true'); } catch (_) {}
        }
    });
    // Navegación (30-nov): se recuerda la última sección de cada operación y el resumen
    // del final permite saltar directo al documento.
    const claveSeccion = idBase => 'atilson-doc-seccion-' + idBase;
    function recordarSecciones() {
        const abrir = window.openProTab;
        if (typeof abrir !== 'function' || abrir.recuerda) return;
        window.openProTab = function (idBase, seccion) {
            const resultado = abrir.apply(this, arguments);
            const nombre = seccion === 'sub' ? 'cap' : seccion;
            const panel = document.getElementById('pane-' + nombre + '-' + idBase);
            if (panel && panel.style.display !== 'none') {
                try { sessionStorage.setItem(claveSeccion(idBase), nombre); } catch (_) {}
            }
            return resultado;
        };
        window.openProTab.recuerda = true;
    }
    // El panel de notas abre la operación directamente en sus apuntes (?seccion=notas), una sola vez.
    let seccionPedida = new URLSearchParams(location.search).get('seccion') === 'notas' ? 'notas' : null;
    function reabrirSeccion() {
        const pedida = seccionPedida;
        seccionPedida = null;
        document.querySelectorAll('form.doc-corp[id^="doc-global-form-v3-"]').forEach(form => {
            const idBase = form.id.replace('doc-global-form-v3-', '');
            let seccion = pedida;
            if (!seccion) { try { seccion = sessionStorage.getItem(claveSeccion(idBase)); } catch (_) {} }
            if (!seccion || seccion === 'aduana') return;
            const boton = document.getElementById('btn-' + seccion + '-' + idBase) ||
                document.getElementById('sidebar-btn-' + seccion + '-' + idBase);
            if (!boton || boton.style.display === 'none') return;
            // Sin agencia guardada los certificados siguen cerrados: no mostrar el aviso solo.
            if (!form.dataset.agenciaPersistida && !['fullset', 'notas'].includes(seccion)) return;
            window.openProTab(idBase, seccion);
        });
    }
    document.addEventListener('click', e => {
        const enlace = e.target.closest('[data-doc-ir]');
        if (!enlace) return;
        const { docIr: seccion, docFila: fila, docPanel: idBase } = enlace.dataset;
        if (seccion === 'matriz') {
            const pestana = document.querySelector('[data-bs-target="#det-matriz-bl"]');
            if (pestana && window.bootstrap?.Tab) {
                window.bootstrap.Tab.getOrCreateInstance(pestana).show();
                pestana.scrollIntoView({ behavior: 'smooth', block: 'start' });
            }
            return;
        }
        window.openProTab?.(idBase, seccion);
        const panel = document.getElementById('pane-' + seccion + '-' + idBase);
        if (!panel || panel.style.display === 'none') return;
        const destino = fila ? document.getElementById('doc-base-' + fila + '-' + idBase)
            : document.getElementById('doc-global-form-v3-' + idBase);
        if (!destino) return;
        destino.scrollIntoView({ behavior: 'smooth', block: fila ? 'center' : 'start' });
        if (fila) {
            destino.classList.add('doc-resaltado');
            setTimeout(() => destino.classList.remove('doc-resaltado'), 2200);
        }
    });

    const iniciar = () => {
        // Mismo selector de formatos en evidencias principales, anexos y archivos compartidos.
        document.querySelectorAll('.doc-corp .pro-content-area input[type="file"]').forEach(input => {
            if (!input.accept) input.accept = window.AtilsonArchivos.accept;
        });
        prepararMatrizBl();
        ordenarTrazabilidadDocumental();
        iniciarMuralPostit();
        iniciarAvisosDocumental();
        habilitarCancelarSeleccionArchivo();
        restaurarPestanas();
        recordarSecciones();
        reabrirSeccion();
    };
    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', iniciar);
    else iniciar();
    // Si la pestaña Documental se vuelve a pintar completa, ordenar de nuevo sus bloques.
    window.dtIniciarDocumental = () => { ordenarTrazabilidadDocumental(); iniciarMuralPostit(); iniciarAvisosDocumental(); };
})();
