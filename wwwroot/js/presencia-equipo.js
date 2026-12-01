// Presencia aproximada: ping por pestaña visible, no revela IP ni actividad detallada.
(function () {
    'use strict';
    const token = document.querySelector('#presenciaToken input[name="__RequestVerificationToken"]')?.value;
    if (!token) return;
    let enviando = false;
    async function latido() {
        if (enviando || document.hidden) return;
        enviando = true;
        try {
            await fetch('/App/Directorio?handler=Latido', {
                method: 'POST', credentials: 'same-origin',
                headers: { 'RequestVerificationToken': token, 'Accept': 'application/json' }
            });
        } catch (_) { /* El estado se recupera en el próximo latido. */ }
        finally { enviando = false; }
    }
    latido();
    setInterval(latido, 60000);
    document.addEventListener('visibilitychange', () => { if (!document.hidden) latido(); });
})();
