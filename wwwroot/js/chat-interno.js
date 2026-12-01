// Chat del equipo (nov-2026): ERP › Chat del equipo (Pages/App/Chat.cshtml).
// La conversación abierta pregunta por mensajes nuevos cada 3 s y la lista cada 8 s,
// solo mientras la pestaña está visible. Todo el texto se inserta como texto (nunca HTML).
(function () {
    'use strict';
    const nodoDatos = document.getElementById('chatDatos');
    if (!nodoDatos) return;
    const datos = JSON.parse(nodoDatos.textContent);
    const YO = datos.yo;
    const EQUIPO = datos.equipo || [];
    const ISOTIPO = '/img/marca/atilson-isotipo-blanco.svg';
    const token = (document.querySelector('input[name="__RequestVerificationToken"]') || {}).value || '';
    const esMovil = () => window.matchMedia('(max-width: 900px)').matches;
    const $ = id => document.getElementById(id);

    const app = $('chatApp'), items = $('chatItems'), filtro = $('chatFiltro');
    const panelPersonas = $('chatPersonas'), listaPersonas = $('chatPersonasLista'), btnNuevo = $('chatNuevo');
    const vacio = $('chatVacio'), cab = $('chatCab'), cabAv = $('chatCabAv'), cabNombre = $('chatCabNombre'), cabSub = $('chatCabSub');
    const zona = $('chatMensajes'), form = $('chatForm'), caja = $('chatTexto'), btnEnviar = $('chatEnviar'), ayuda = $('chatAyuda');
    const cabPerfil = $('chatCabPerfil'), abrirBuscar = $('chatBuscarAbrir'), panelBuscar = $('chatBuscarPanel');
    const grupoFotoCambiar = $('chatGrupoFotoCambiar'), grupoFotoArchivo = $('chatGrupoFotoArchivo'), grupoFotoRestablecer = $('chatGrupoFotoRestablecer');
    const buscarTexto = $('chatBuscarTexto'), buscarForm = $('chatBuscarForm'), resultadosBuscar = $('chatBuscarResultados');
    const barraRespuesta = $('chatRespondiendo'), respuestaTexto = $('chatRespuestaTexto');
    const archivoInput = $('chatArchivoInput'), archivoPrevio = $('chatAdjuntoPrevio'), archivoNombre = $('chatAdjuntoNombre');
    const emojiAbrir = $('chatEmojiAbrir'), emojiPanel = $('chatEmojis');
    const visor = $('chatVisor'), visorImagen = $('chatVisorImagen');
    const emojisReaccion = ['👍','❤️','😂','✅','🎉','👀'];
    const emojisTexto = ['😀','😃','😄','😁','😂','🤣','😊','😍','🥰','😘','😎','🤔','😅','😢','😮','👏','🙌','👍','👎','❤️','💜','🔥','🎉','✅','👀','🙏','💪','🚢','🚚','📦'];

    let convs = datos.conversaciones || [];
    let actual = null;          // conversación abierta (resumen)
    let mensajes = [];          // mensajes cargados de la conversación abierta
    let leidoPorOtro = 0, hayMas = false, cargando = false, tempId = -1;
    let leidoEnviado = 0;
    let respuestaSeleccionada = null;
    let archivoSeleccionado = null;
    let estadosEquipo = {};

    // ------------------------------------------------------------ utilidades
    function el(tag, clase, texto) {
        const e = document.createElement(tag);
        if (clase) e.className = clase;
        if (texto != null) e.textContent = texto;
        return e;
    }
    const fecha = s => new Date(s);
    const mismoDia = (a, b) => a.getFullYear() === b.getFullYear() && a.getMonth() === b.getMonth() && a.getDate() === b.getDate();
    const hora = d => d.toLocaleTimeString('es-CL', { hour: '2-digit', minute: '2-digit', hour12: false });
    function fechaLista(s) {
        if (!s) return '';
        const d = fecha(s), hoy = new Date(), ayer = new Date(); ayer.setDate(hoy.getDate() - 1);
        if (mismoDia(d, hoy)) return hora(d);
        if (mismoDia(d, ayer)) return 'Ayer';
        if ((hoy - d) < 6 * 864e5) return d.toLocaleDateString('es-CL', { weekday: 'short' }).replace('.', '');
        return d.toLocaleDateString('es-CL', { day: '2-digit', month: '2-digit', year: '2-digit' });
    }
    function fechaDia(d) {
        const hoy = new Date(), ayer = new Date(); ayer.setDate(hoy.getDate() - 1);
        if (mismoDia(d, hoy)) return 'Hoy';
        if (mismoDia(d, ayer)) return 'Ayer';
        const t = d.toLocaleDateString('es-CL', { weekday: 'long', day: 'numeric', month: 'long', year: d.getFullYear() === hoy.getFullYear() ? undefined : 'numeric' });
        return t.charAt(0).toUpperCase() + t.slice(1);
    }
    function sinTildes(s) { return (s || '').toLowerCase().normalize('NFD').replace(/[̀-ͯ]/g, ''); }

    function avatar(foto, iniciales, grupo, chico) {
        const a = el('div', 'ch-av' + (grupo ? ' grupo' : '') + (chico ? ' chico' : ''));
        a.setAttribute('aria-hidden', 'true');
        if (grupo) { const i = el('img'); i.src = foto || ISOTIPO; i.alt = ''; if (foto) a.classList.add('personalizado'); a.appendChild(i); }
        else if (foto) { const i = el('img'); i.src = foto; i.alt = ''; i.loading = 'lazy'; a.appendChild(i); }
        else a.textContent = iniciales || '?';
        return a;
    }

    // Texto con enlaces clicables (solo http/https), sin interpretar HTML.
    function textoConEnlaces(nodo, texto) {
        const re = /\bhttps?:\/\/[^\s<>"']+/gi;
        let ultimo = 0, m;
        while ((m = re.exec(texto))) {
            let url = m[0].replace(/[).,;:!?]+$/, '');
            if (m.index > ultimo) nodo.appendChild(document.createTextNode(texto.slice(ultimo, m.index)));
            const a = el('a', null, url); a.href = url; a.target = '_blank'; a.rel = 'noopener noreferrer';
            nodo.appendChild(a);
            ultimo = m.index + url.length;
            re.lastIndex = ultimo;
        }
        if (ultimo < texto.length) nodo.appendChild(document.createTextNode(texto.slice(ultimo)));
    }

    async function pedir(url, opciones) {
        const r = await fetch(url, Object.assign({ credentials: 'same-origin', headers: { 'Accept': 'application/json' } }, opciones || {}));
        if (!r.ok) {
            let error = 'No se pudo completar la acción. Intenta de nuevo.';
            try { const j = await r.json(); if (j && j.error) error = j.error; } catch (e) { /* sin cuerpo */ }
            if (r.status === 401 || r.redirected) error = 'Tu sesión terminó. Recarga la página para seguir.';
            throw new Error(error);
        }
        return r.json();
    }
    function enviarForm(handler, campos) {
        const fd = new FormData();
        Object.keys(campos).forEach(k => fd.append(k, campos[k]));
        return pedir('/App/Chat?handler=' + handler, { method: 'POST', body: fd, headers: { 'RequestVerificationToken': token, 'Accept': 'application/json' } });
    }

    // Contador del menú lateral y del título de la pestaña.
    const tituloBase = document.title.replace(/^\(\d+\)\s*/, '');
    function actualizarTotal() {
        const total = convs.reduce((s, c) => s + (c.noLeidos || 0), 0);
        const badge = document.getElementById('navChatBadge');
        if (badge) { badge.textContent = total > 99 ? '99+' : total; badge.hidden = total === 0; }
        document.title = (total > 0 ? '(' + total + ') ' : '') + tituloBase;
    }

    // ------------------------------------------------------------ lista
    function pintarLista() {
        const q = sinTildes(filtro.value.trim());
        items.textContent = '';
        const visibles = convs.filter(c => !q || sinTildes(c.titulo).includes(q));
        visibles.forEach(c => {
            const b = el('button', 'ch-item' + (actual && actual.id === c.id ? ' activo' : '') + (c.noLeidos ? ' sin-leer' : ''));
            b.type = 'button'; b.setAttribute('role', 'listitem'); b.dataset.id = c.id;
            const avLista = avatar(c.fotoUrl, c.iniciales, c.tipo === 'GENERAL');
            if (c.idOtro && estadosEquipo[c.idOtro]?.enLinea) avLista.classList.add('conectado');
            b.appendChild(avLista);
            b.appendChild(el('b', null, c.titulo));
            b.appendChild(el('time', null, fechaLista(c.ultimaFecha)));
            let prev = c.ultimoTexto ? (c.tipo === 'GENERAL' || c.ultimoMio ? c.ultimoAutor + ': ' : '') + c.ultimoTexto.split('\n')[0] : (c.tipo === 'GENERAL' ? 'Grupo de todo el equipo' : 'Sin mensajes todavía');
            b.appendChild(el('span', 'prev', prev));
            if (c.noLeidos) {
                const n = el('span', 'ch-n', c.noLeidos > 99 ? '99+' : String(c.noLeidos));
                n.setAttribute('aria-label', c.noLeidos + ' sin leer');
                b.appendChild(n);
            } else b.appendChild(el('span'));
            b.addEventListener('click', () => abrir(c.id));
            items.appendChild(b);
        });
        // Al buscar, también aparecen las personas con las que aún no hay conversación.
        if (q) {
            const conConv = new Set(convs.filter(c => c.idOtro).map(c => c.idOtro));
            const personas = EQUIPO.filter(p => !conConv.has(p.id) && sinTildes(p.nombre + ' ' + (p.cargo || '')).includes(q));
            personas.forEach(p => items.appendChild(botonPersona(p)));
            if (!visibles.length && !personas.length) items.appendChild(el('div', 'ch-sin-resultados', 'Nadie coincide con la búsqueda.'));
        }
        actualizarTotal();
    }

    function botonPersona(p) {
        const b = el('button', 'ch-persona');
        b.type = 'button'; b.setAttribute('role', 'listitem');
        const avPersona = avatar(p.fotoUrl, p.iniciales);
        if (estadosEquipo[p.id]?.enLinea) avPersona.classList.add('conectado');
        b.appendChild(avPersona);
        b.appendChild(el('b', null, p.nombre));
        b.appendChild(el('small', null, p.cargo || p.correo));
        b.addEventListener('click', () => conversarCon(p.id));
        return b;
    }

    function pintarPersonas() {
        listaPersonas.textContent = '';
        if (!EQUIPO.length) { listaPersonas.appendChild(el('div', 'ch-sin-resultados', 'Aún no hay más personas en el equipo.')); return; }
        EQUIPO.forEach(p => listaPersonas.appendChild(botonPersona(p)));
    }

    function mostrarPersonas(ver) {
        panelPersonas.hidden = !ver;
        btnNuevo.setAttribute('aria-expanded', ver ? 'true' : 'false');
        if (ver) { pintarPersonas(); const b = listaPersonas.querySelector('button'); if (b) b.focus(); }
    }

    async function conversarCon(idUsuario) {
        try {
            const r = await enviarForm('Abrir', { idUsuario });
            mostrarPersonas(false);
            filtro.value = '';
            await refrescarLista(r.id);
            abrir(r.id);
        } catch (e) { alertaBreve(e.message); }
    }

    async function refrescarLista(incluir) {
        try {
            const inc = incluir || (actual ? actual.id : '');
            convs = await pedir('/App/Chat?handler=Conversaciones' + (inc ? '&incluir=' + inc : ''));
            if (actual) {
                const a = convs.find(c => c.id === actual.id);
                if (a) {
                    const anteriorFoto = actual.fotoUrl;
                    actual = a;
                    if (document.hasFocus() && cercaDelFinal()) a.noLeidos = 0;
                    if (a.tipo === 'GENERAL' && a.fotoUrl !== anteriorFoto) actualizarFotoCabecera(a);
                }
            }
            pintarLista();
        } catch (e) { /* se reintenta en la próxima vuelta */ }
    }

    // ------------------------------------------------------------ conversación
    function actualizarFotoCabecera(c) {
        const av = avatar(c.fotoUrl, c.iniciales, c.tipo === 'GENERAL');
        cabAv.className = av.className;
        cabAv.textContent = '';
        while (av.firstChild) cabAv.appendChild(av.firstChild);
        if (grupoFotoCambiar) grupoFotoCambiar.hidden = c.tipo !== 'GENERAL';
        if (grupoFotoRestablecer) grupoFotoRestablecer.hidden = c.tipo !== 'GENERAL' || !c.fotoUrl;
    }
    async function abrir(id) {
        const c = convs.find(x => x.id === id);
        if (!c) return;
        actual = c; mensajes = []; leidoPorOtro = 0; hayMas = false; leidoEnviado = 0;
        limpiarRespuesta(); limpiarAdjunto(); panelBuscar.hidden = true; emojiPanel.hidden = true;
        app.classList.add('con-hilo');
        vacio.hidden = true; cab.hidden = false; zona.hidden = false; form.hidden = false; ayuda.hidden = false;
        actualizarFotoCabecera(c);
        cabNombre.textContent = c.titulo;
        cabPerfil.hidden = !(c.tipo === 'PRIVADA' && c.idOtro);
        if (!cabPerfil.hidden) cabPerfil.href = '/App/PerfilEquipo?id=' + encodeURIComponent(c.idOtro);
        cabSub.textContent = '';
        if (c.tipo === 'GENERAL') cabSub.textContent = 'Todo el equipo, ' + (c.subtitulo || '');
        else {
            const candado = el('i', 'bi bi-lock-fill'); candado.setAttribute('aria-hidden', 'true');
            cabSub.appendChild(candado);
            cabSub.appendChild(document.createTextNode((estadosEquipo[c.idOtro]?.enLinea ? ' En línea · ' : ' ') + (c.subtitulo ? c.subtitulo + ' · ' : '') + 'Conversación privada'));
        }
        zona.textContent = '';
        zona.appendChild(el('div', 'ch-inicio', 'Cargando mensajes…'));
        caja.placeholder = c.tipo === 'GENERAL' ? 'Escribe al equipo' : 'Escribe a ' + c.titulo.split(' ')[0];
        pintarLista();
        try { history.replaceState(null, '', '/App/Chat?c=' + id); } catch (e) { /* sin historial */ }
        try {
            const r = await pedir('/App/Chat?handler=Mensajes&id=' + id);
            if (!actual || actual.id !== id) return;
            mensajes = r.mensajes; leidoPorOtro = r.leidoPorOtro; hayMas = r.hayMas;
            pintarMensajes(true);
            marcarLeido();
        } catch (e) {
            zona.textContent = '';
            zona.appendChild(el('div', 'ch-inicio', e.message));
        }
        if (!esMovil()) caja.focus();
    }

    function cercaDelFinal() { return zona.scrollHeight - zona.scrollTop - zona.clientHeight < 80; }

    function limpiarRespuesta() {
        respuestaSeleccionada = null;
        barraRespuesta.hidden = true;
        respuestaTexto.textContent = '';
    }
    function seleccionarRespuesta(m) {
        if (!m || m.id <= 0) return;
        respuestaSeleccionada = { id: m.id, autor: m.mio ? 'Tú' : m.autor, texto: m.texto || (m.adjunto ? 'Archivo adjunto' : '') };
        respuestaTexto.textContent = 'Respondiendo a ' + respuestaSeleccionada.autor + ': ' + respuestaSeleccionada.texto.slice(0,110);
        barraRespuesta.hidden = false;
        caja.focus();
    }
    function limpiarAdjunto() {
        archivoSeleccionado = null;
        archivoInput.value = '';
        archivoNombre.textContent = '';
        archivoPrevio.hidden = true;
    }
    function abrirVisor(url) {
        visorImagen.src = url;
        if (typeof visor.showModal === 'function') visor.showModal();
        else window.open(url, '_blank', 'noopener,noreferrer');
    }
    async function alternarReaccion(m, emoji) {
        if (!actual || m.id <= 0) return;
        try {
            const r = await enviarForm('Reaccion', { id: actual.id, mensajeId: m.id, emoji });
            m.reacciones = r.reacciones || [];
            pintarMensajes(false);
        } catch (e) { alertaBreve(e.message); }
    }
    function contenidoExtra(cuerpo, m) {
        if (m.idRespuesta) {
            const r = el('div', 'ch-cita');
            r.appendChild(el('b', null, m.respuestaAutor || 'Mensaje anterior'));
            r.appendChild(el('span', null, m.respuestaTexto || 'Mensaje original'));
            cuerpo.appendChild(r);
        }
        if (m.adjunto) {
            const a = m.adjunto;
            const cont = el('div', 'ch-archivo');
            if (a.esImagen) {
                const foto = el('img', 'ch-imagen');
                foto.src = a.url;
                foto.alt = 'Imagen adjunta: ' + a.nombre;
                foto.loading = 'lazy';
                foto.tabIndex = 0;
                foto.addEventListener('click', () => abrirVisor(a.url));
                foto.addEventListener('keydown', e => { if (e.key === 'Enter') abrirVisor(a.url); });
                cont.appendChild(foto);
            } else {
                const enlace = el('a', 'ch-pdf', null);
                enlace.href = a.url;
                enlace.target = '_blank';
                enlace.rel = 'noopener noreferrer';
                enlace.appendChild(el('i', 'bi bi-file-earmark-pdf'));
                enlace.appendChild(el('span', null, a.nombre));
                cont.appendChild(enlace);
            }
            const bajar = el('a', 'ch-descargar', 'Descargar · ' + (a.tamano / 1024 / 1024).toFixed(2) + ' MB');
            bajar.href = a.url + '&descargar=true';
            cont.appendChild(bajar);
            cuerpo.appendChild(cont);
        }
        if (m.reacciones && m.reacciones.length) {
            const chips = el('div', 'ch-reacciones');
            m.reacciones.forEach(r => {
                const b = el('button', 'ch-reaccion' + (r.mia ? ' mia' : ''), r.emoji + ' ' + r.cantidad);
                b.type = 'button';
                b.title = r.mia ? 'Quitar mi reacción' : 'Reaccionar';
                b.addEventListener('click', () => alternarReaccion(m, r.emoji));
                chips.appendChild(b);
            });
            cuerpo.appendChild(chips);
        }
        if (m.id > 0 && !m.estado) {
            const acciones = el('div', 'ch-acciones');
            const resp = el('button', null, '↩ Responder');
            resp.type = 'button';
            resp.addEventListener('click', () => seleccionarRespuesta(m));
            acciones.appendChild(resp);
            const react = el('button', null, '☺ Reaccionar');
            react.type = 'button';
            const opciones = el('div', 'ch-reaccion-opciones');
            opciones.hidden = true;
            emojisReaccion.forEach(emoji => {
                const b = el('button', null, emoji);
                b.type = 'button';
                b.setAttribute('aria-label', 'Reaccionar con ' + emoji);
                b.addEventListener('click', () => alternarReaccion(m, emoji));
                opciones.appendChild(b);
            });
            react.addEventListener('click', () => { opciones.hidden = !opciones.hidden; });
            acciones.appendChild(react);
            acciones.appendChild(opciones);
            cuerpo.appendChild(acciones);
        }
    }

    function pintarMensajes(alFinal) {
        const estabaAbajo = alFinal || cercaDelFinal();
        zona.textContent = '';
        if (hayMas) {
            const mas = el('button', 'ch-mas', 'Ver mensajes anteriores');
            mas.type = 'button';
            mas.addEventListener('click', cargarAnteriores);
            zona.appendChild(mas);
        }
        if (!mensajes.length) {
            zona.appendChild(el('div', 'ch-inicio', actual.tipo === 'GENERAL'
                ? 'Todavía no hay mensajes en el grupo. Lo que escribas aquí lo ve todo el equipo.'
                : 'Esta es una conversación privada entre tú y ' + actual.titulo + '. Escribe el primer mensaje.'));
        }
        let anterior = null;
        mensajes.forEach((m, i) => {
            const d = fecha(m.fecha);
            const siguiente = mensajes[i + 1];
            if (!anterior || !mismoDia(fecha(anterior.fecha), d)) zona.appendChild(el('div', 'ch-dia', fechaDia(d)));
            const continua = a => a && a.idUsuario === m.idUsuario && mismoDia(fecha(a.fecha), d) && Math.abs(fecha(a.fecha) - d) < 5 * 60e3;
            const primero = !continua(anterior), ultimo = !continua(siguiente);
            const fila = el('div', 'ch-msg ' + (m.mio ? 'mio' : 'otro') + (primero ? ' primero' : '') + (ultimo ? ' ultimo' : '') + (m.estado ? ' ' + m.estado : ''));
            fila.dataset.id = m.id;
            if (!m.mio) fila.appendChild(avatar(m.fotoUrl, m.iniciales, false, true));
            const cuerpo = el('div', 'cuerpo');
            if (!m.mio && primero && actual.tipo === 'GENERAL') cuerpo.appendChild(el('span', 'autor', m.autor));
            const burbuja = el('div', 'burbuja');
            if (m.texto) textoConEnlaces(burbuja, m.texto);
            if (m.texto) cuerpo.appendChild(burbuja);
            contenidoExtra(cuerpo, m);
            if (ultimo || m.estado) {
                let pie = m.estado === 'enviando' ? 'Enviando…' : m.estado === 'error' ? (m.error || 'No se envió') + '. Toca para reintentar.' : hora(d);
                const t = el('span', 'hora', pie);
                if (m.estado !== 'enviando' && m.estado !== 'error') { t.title = d.toLocaleString('es-CL'); }
                cuerpo.appendChild(t);
            }
            if (m.estado === 'error') { fila.style.cursor = 'pointer'; fila.addEventListener('click', () => reintentar(m)); }
            fila.appendChild(cuerpo);
            zona.appendChild(fila);
            anterior = m;
        });
        // "Visto" bajo mi último mensaje, si la otra persona ya lo leyó (solo privadas).
        if (actual.tipo !== 'GENERAL') {
            const misMensajes = mensajes.filter(m => m.mio && m.id > 0);
            const ultimoMio = misMensajes[misMensajes.length - 1];
            const ultimoTotal = mensajes[mensajes.length - 1];
            if (ultimoMio && ultimoTotal === ultimoMio && leidoPorOtro >= ultimoMio.id) zona.appendChild(el('div', 'ch-visto', 'Visto'));
        }
        if (estabaAbajo) zona.scrollTop = zona.scrollHeight;
    }

    async function cargarAnteriores() {
        if (cargando || !mensajes.length) return;
        cargando = true;
        const altoAntes = zona.scrollHeight;
        try {
            const primero = mensajes.find(m => m.id > 0);
            const r = await pedir('/App/Chat?handler=Mensajes&id=' + actual.id + '&antes=' + (primero ? primero.id : 0));
            mensajes = r.mensajes.concat(mensajes);
            hayMas = r.hayMas;
            pintarMensajes(false);
            zona.scrollTop = zona.scrollHeight - altoAntes;
        } catch (e) { alertaBreve(e.message); }
        cargando = false;
    }

    const ultimoIdConfirmado = () => mensajes.reduce((mx, m) => m.id > mx ? m.id : mx, 0);

    function marcarLeido() {
        if (!actual || document.hidden) return;
        const hasta = ultimoIdConfirmado();
        if (hasta <= leidoEnviado) return;
        leidoEnviado = hasta;
        const c = convs.find(x => x.id === actual.id);
        if (c) { c.noLeidos = 0; pintarLista(); }
        enviarForm('Leido', { id: actual.id, hasta }).catch(() => { leidoEnviado = 0; });
    }

    async function buscarNuevos() {
        if (!actual || document.hidden) return;
        const id = actual.id;
        try {
            const r = await pedir('/App/Chat?handler=Mensajes&id=' + id + '&despues=' + ultimoIdConfirmado());
            if (!actual || actual.id !== id) return;
            const conocidos = new Set(mensajes.map(m => m.id));
            const nuevos = r.mensajes.filter(m => !conocidos.has(m.id));
            const cambioVisto = r.leidoPorOtro !== leidoPorOtro;
            leidoPorOtro = r.leidoPorOtro;
            if (nuevos.length || cambioVisto) {
                // Los pendientes (id negativo) quedan al final.
                const pendientes = mensajes.filter(m => m.id < 0);
                mensajes = mensajes.filter(m => m.id > 0).concat(nuevos).sort((a, b) => a.id - b.id).concat(pendientes);
                pintarMensajes(false);
            }
            if (nuevos.length && cercaDelFinal() && document.hasFocus()) marcarLeido();
        } catch (e) { /* se reintenta */ }
    }

    // ------------------------------------------------------------ enviar
    async function enviar(texto, existente, respuesta, archivo) {
        if (!actual) return;
        const id = actual.id;
        const m = existente || {
            id: tempId--, idConversacion: id, idUsuario: YO, autor: 'Tú',
            texto: texto || (archivo ? '📎 ' + archivo.name : ''),
            fecha: new Date().toISOString(), mio: true
        };
        m._texto = texto;
        m._respuestaId = respuesta?.id || null;
        m._archivo = archivo || null;
        if (respuesta) {
            m.idRespuesta = respuesta.id;
            m.respuestaAutor = respuesta.autor;
            m.respuestaTexto = respuesta.texto;
        }
        m.estado = 'enviando'; delete m.error;
        if (!existente) mensajes.push(m);
        pintarMensajes(true);
        try {
            const campos = { id, texto };
            if (respuesta) campos.respuestaId = respuesta.id;
            if (archivo) campos.archivo = archivo;
            const r = await enviarForm(archivo ? 'Adjuntar' : 'Enviar', campos);
            if (!actual || actual.id !== id) return;
            mensajes = mensajes.filter(x => x !== m && x.id !== r.id);
            mensajes.push(r);
            mensajes.sort((a, b) => (a.id < 0) - (b.id < 0) || a.id - b.id);
            leidoEnviado = Math.max(leidoEnviado, r.id);
            pintarMensajes(true);
            refrescarLista();
        } catch (e) {
            m.estado = 'error'; m.error = e.message;
            pintarMensajes(true);
        }
    }
    function reintentar(m) {
        const respuesta = m._respuestaId ? { id: m._respuestaId, autor: m.respuestaAutor, texto: m.respuestaTexto } : null;
        enviar(m._texto || '', m, respuesta, m._archivo);
    }

    function ajustarAlto() {
        caja.style.height = 'auto';
        caja.style.height = Math.min(caja.scrollHeight + 2, 160) + 'px';
    }
    caja.addEventListener('input', ajustarAlto);
    caja.addEventListener('keydown', e => {
        if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) { e.preventDefault(); form.requestSubmit ? form.requestSubmit() : form.dispatchEvent(new Event('submit', { cancelable: true })); }
    });
    archivoInput.addEventListener('change', () => {
        const f = archivoInput.files && archivoInput.files[0];
        if (!f) { limpiarAdjunto(); return; }
        if (f.size > 8 * 1024 * 1024) {
            alertaBreve('El archivo supera los 8 MB permitidos.');
            limpiarAdjunto(); return;
        }
        if (!/\.(jpe?g|png|webp|gif|pdf)$/i.test(f.name)) {
            alertaBreve('Solo se permiten JPG, PNG, WEBP, GIF y PDF.');
            limpiarAdjunto(); return;
        }
        archivoSeleccionado = f;
        archivoNombre.textContent = f.name + ' · ' + (f.size / 1024 / 1024).toFixed(2) + ' MB';
        archivoPrevio.hidden = false;
    });
    $('chatAdjuntoQuitar').addEventListener('click', limpiarAdjunto);
    $('chatRespuestaCancelar').addEventListener('click', limpiarRespuesta);
    $('chatVisorCerrar').addEventListener('click', () => { visor.close(); visorImagen.removeAttribute('src'); });
    visor.addEventListener('click', e => { if (e.target === visor) visor.close(); });

    emojisTexto.forEach(emoji => {
        const b = el('button', null, emoji);
        b.type = 'button';
        b.setAttribute('aria-label', 'Insertar emoji ' + emoji);
        b.addEventListener('click', () => {
            const ini = caja.selectionStart, fin = caja.selectionEnd;
            caja.setRangeText(emoji, ini, fin, 'end');
            caja.dispatchEvent(new Event('input'));
            caja.focus();
            emojiPanel.hidden = true;
        });
        emojiPanel.appendChild(b);
    });
    emojiAbrir.addEventListener('click', () => { emojiPanel.hidden = !emojiPanel.hidden; });
    form.addEventListener('submit', e => {
        e.preventDefault();
        const texto = caja.value.trim();
        const archivo = archivoSeleccionado;
        const respuesta = respuestaSeleccionada;
        if (!texto && !archivo) return;
        if (texto.length > 2000) { alertaBreve('El mensaje es muy largo (máximo 2.000 caracteres).'); return; }
        caja.value = ''; ajustarAlto();
        limpiarRespuesta(); limpiarAdjunto(); emojiPanel.hidden = true;
        enviar(texto, null, respuesta, archivo);
        caja.focus();
    });

    function alertaBreve(texto) {
        const a = el('div', 'ch-aviso error');
        a.setAttribute('role', 'alert');
        a.textContent = texto;
        app.parentNode.insertBefore(a, app);
        setTimeout(() => a.remove(), 5000);
    }

    // ------------------------------------------------------------ búsqueda y presencia
    function cerrarBusqueda() {
        panelBuscar.hidden = true;
        buscarTexto.value = '';
        resultadosBuscar.textContent = '';
    }
    abrirBuscar.addEventListener('click', () => {
        panelBuscar.hidden = !panelBuscar.hidden;
        if (!panelBuscar.hidden) buscarTexto.focus();
    });
    $('chatBuscarCerrar').addEventListener('click', cerrarBusqueda);
    buscarForm.addEventListener('submit', async e => {
        e.preventDefault();
        if (!actual) return;
        const q = buscarTexto.value.trim();
        if (q.length < 2) return;
        resultadosBuscar.textContent = '';
        resultadosBuscar.appendChild(el('div', 'ch-inicio', 'Buscando…'));
        try {
            const conversacionId = actual.id;
            const resultados = await pedir('/App/Chat?handler=Buscar&id=' + conversacionId + '&q=' + encodeURIComponent(q));
            if (!actual || actual.id !== conversacionId) return;
            resultadosBuscar.textContent = '';
            if (!resultados.length) resultadosBuscar.appendChild(el('div', 'ch-inicio', 'No encontramos mensajes con ese texto.'));
            resultados.forEach(m => {
                const b = el('button', 'ch-resultado');
                b.type = 'button';
                b.appendChild(el('strong', null, m.autor));
                b.appendChild(el('small', null, fechaLista(m.fecha)));
                b.appendChild(el('span', null, m.texto.length > 200 ? m.texto.slice(0, 200) + '…' : m.texto));
                b.addEventListener('click', async () => {
                    if (!actual || actual.id !== conversacionId) return;
                    try {
                        if (!mensajes.some(x => x.id === m.id)) {
                            const r = await pedir('/App/Chat?handler=Mensajes&id=' + conversacionId + '&antes=' + (m.id + 1));
                            mensajes = r.mensajes;
                            leidoPorOtro = r.leidoPorOtro;
                            hayMas = r.hayMas;
                            pintarMensajes(false);
                        }
                        cerrarBusqueda();
                        const fila = [...zona.querySelectorAll('.ch-msg')].find(x => Number(x.dataset.id) === m.id);
                        if (fila) {
                            fila.scrollIntoView({ block: 'center', behavior: 'smooth' });
                            fila.classList.add('destacado');
                            setTimeout(() => fila.classList.remove('destacado'), 2500);
                        }
                    } catch (error) { alertaBreve(error.message); }
                });
                resultadosBuscar.appendChild(b);
            });
        } catch (err) {
            resultadosBuscar.textContent = '';
            resultadosBuscar.appendChild(el('div', 'ch-inicio', err.message));
        }
    });

    async function refrescarPresencia() {
        if (document.hidden) return;
        try {
            const r = await pedir('/App/Directorio?handler=Estados');
            estadosEquipo = {};
            (r.estados || []).forEach(e => { estadosEquipo[e.idUsuario] = e; });
            pintarLista();
            if (!panelPersonas.hidden) pintarPersonas();
            if (actual && actual.tipo === 'PRIVADA') {
                const e = estadosEquipo[actual.idOtro];
                cabSub.textContent = '';
                const candado = el('i', 'bi bi-lock-fill');
                cabSub.appendChild(candado);
                const estado = e?.enLinea ? ' En línea · ' : e?.ultimaActividad ? ' Última actividad: ' +
                    new Date(e.ultimaActividad).toLocaleString('es-CL', {dateStyle:'short',timeStyle:'short'}) + ' · ' : ' ';
                cabSub.appendChild(document.createTextNode(estado + (actual.subtitulo ? actual.subtitulo + ' · ' : '') + 'Conversación privada'));
                cabAv.classList.toggle('conectado', !!e?.enLinea);
            }
        } catch (_) { /* no afectar el chat ante fallas de presencia */ }
    }

    async function refrescarReacciones() {
        if (!actual || document.hidden) return;
        const id = actual.id;
        const ids = mensajes.filter(m => m.id > 0).slice(-160).map(m => m.id);
        if (!ids.length) return;
        try {
            const mapa = await pedir('/App/Chat?handler=Reacciones&id=' + id + '&ids=' + ids.join(','));
            if (!actual || actual.id !== id) return;
            let cambio = false;
            mensajes.forEach(m => {
                if (m.id <= 0 || !ids.includes(m.id)) return;
                const nuevas = mapa[m.id] || [];
                if (JSON.stringify(nuevas) !== JSON.stringify(m.reacciones || [])) {
                    m.reacciones = nuevas; cambio = true;
                }
            });
            if (cambio) pintarMensajes(false);
        } catch (_) { /* reintentar la próxima vez */ }
    }

    // ------------------------------------------------------------ foto del grupo
    // Los controles se renderizan únicamente para administradores.
    if (grupoFotoCambiar && grupoFotoArchivo && grupoFotoRestablecer) {
        grupoFotoCambiar.addEventListener('click', () => grupoFotoArchivo.click());
        grupoFotoArchivo.addEventListener('change', async () => {
            const foto = grupoFotoArchivo.files && grupoFotoArchivo.files[0];
            grupoFotoArchivo.value = '';
            if (!foto) return;
            if (!/\.(jpe?g|png|webp|gif)$/i.test(foto.name)) {
                alertaBreve('La foto debe ser JPG, PNG, WEBP o GIF.');
                return;
            }
            if (foto.size > 2 * 1024 * 1024 || foto.size === 0) {
                alertaBreve('La foto debe pesar entre 1 byte y 2 MB.');
                return;
            }
            grupoFotoCambiar.disabled = true;
            try {
                const respuesta = await enviarForm('FotoGrupo', { foto });
                const grupo = convs.find(c => c.tipo === 'GENERAL');
                if (grupo) {
                    grupo.fotoUrl = respuesta.fotoUrl;
                    if (actual && actual.id === grupo.id) {
                        actual = grupo;
                        actualizarFotoCabecera(grupo);
                    }
                    pintarLista();
                }
                await refrescarLista();
            } catch (e) {
                alertaBreve(e.message);
            } finally {
                grupoFotoCambiar.disabled = false;
            }
        });
        grupoFotoRestablecer.addEventListener('click', async () => {
            if (!window.confirm('¿Restaurar el logo original del grupo Equipo Atilson?')) return;
            grupoFotoRestablecer.disabled = true;
            try {
                const respuesta = await enviarForm('RestablecerFotoGrupo', {});
                const grupo = convs.find(c => c.tipo === 'GENERAL');
                if (grupo) {
                    grupo.fotoUrl = respuesta.fotoUrl;
                    if (actual && actual.id === grupo.id) {
                        actual = grupo;
                        actualizarFotoCabecera(grupo);
                    }
                    pintarLista();
                }
                await refrescarLista();
            } catch (e) {
                alertaBreve(e.message);
            } finally {
                grupoFotoRestablecer.disabled = false;
            }
        });
    }

    // ------------------------------------------------------------ eventos
    filtro.addEventListener('input', pintarLista);
    btnNuevo.addEventListener('click', () => mostrarPersonas(panelPersonas.hidden));
    $('chatPersonasCerrar').addEventListener('click', () => { mostrarPersonas(false); btnNuevo.focus(); });
    panelPersonas.addEventListener('keydown', e => { if (e.key === 'Escape') { mostrarPersonas(false); btnNuevo.focus(); } });
    $('chatVolver').addEventListener('click', () => {
        app.classList.remove('con-hilo');
        actual = null;
        pintarLista();
        try { history.replaceState(null, '', '/App/Chat'); } catch (e) { /* sin historial */ }
    });
    zona.addEventListener('scroll', () => { if (cercaDelFinal()) marcarLeido(); });
    window.addEventListener('focus', () => { buscarNuevos(); if (cercaDelFinal()) marcarLeido(); });
    document.addEventListener('visibilitychange', () => { if (!document.hidden) { buscarNuevos(); refrescarLista(); } });

    setInterval(buscarNuevos, 3000);
    setInterval(() => { if (!document.hidden) refrescarLista(); }, 8000);
    setInterval(refrescarPresencia, 30000);
    setInterval(refrescarReacciones, 10000);
    refrescarPresencia();

    pintarLista();
    // En celular se parte en la lista; en escritorio se abre la conversación indicada (o la primera).
    const pedida = new URLSearchParams(location.search).has('c') || new URLSearchParams(location.search).has('con');
    if (datos.abrir && (!esMovil() || pedida)) abrir(datos.abrir);
})();
