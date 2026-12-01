/* =========================================================================
   ATILSON · Modo claro / oscuro: sistema y portal de clientes (nov-2026)

   El modo claro usa las hojas de estilo tal cual están. En modo oscuro este archivo
   lee en el navegador los colores de esas hojas (y de los atributos style) y crea su
   equivalente con la paleta oscura de ATILSON en hojas aparte, sin tocar las vistas ni su
   HTML: cada módulo queda construido igual y cualquier cambio futuro de CSS queda cubierto.

   Los estilos propios del tema (menú, barra superior, controles) están en
   wwwroot/css/tema-atilson.css.
   La elección se guarda en este navegador.
   ========================================================================= */
(function () {
    'use strict';

    var CLAVE = 'atilson-tema';
    var raiz = document.documentElement;
    var PREFIJO = ':root[data-tema="oscuro"]';
    // El menú y las barras tienen sus colores definidos en tema-atilson.css.
    var DEL_TEMA = /\.sidebar(?![\w])|\.sidebar-(?:nav|title|header|user-footer|collapsed)|\.barra-(?:superior|movil)/;

    /* ---------- Colores ---------- */
    var NOMBRES = {
        white: '#ffffff', black: '#000000', gray: '#808080', grey: '#808080', silver: '#c0c0c0',
        whitesmoke: '#f5f5f5', lightgray: '#d3d3d3', lightgrey: '#d3d3d3', red: '#ff0000',
        darkred: '#8b0000', green: '#008000', darkgreen: '#006400', blue: '#0000ff', navy: '#000080',
        orange: '#ffa500', yellow: '#ffff00', gold: '#ffd700', purple: '#800080'
    };
    // url(...) y var(--nombre) van primero para no tocar lo que llevan dentro.
    var RE_COLOR = /url\((?:"[^"]*"|'[^']*'|[^)]*)\)|var\(\s*--[\w-]+|#[0-9a-f]{3,8}\b|(?:rgb|hsl)a?\([^()]*\)|(?<![\w-])(?:white|black|gray|grey|silver|whitesmoke|lightgray|lightgrey|red|darkred|green|darkgreen|blue|navy|orange|yellow|gold|purple)(?![\w-])/gi;

    function numero(v, base) {
        var n = parseFloat(v);
        return /%$/.test(v) ? n * base / 100 : n;
    }
    function leerColor(texto) {
        var t = texto.trim().toLowerCase();
        if (NOMBRES[t]) t = NOMBRES[t];
        if (t.charAt(0) === '#') {
            var h = t.slice(1);
            if (h.length === 3 || h.length === 4) h = h.replace(/./g, '$&$&');
            if (h.length !== 6 && h.length !== 8) return null;
            return [parseInt(h.slice(0, 2), 16), parseInt(h.slice(2, 4), 16), parseInt(h.slice(4, 6), 16),
                h.length === 8 ? parseInt(h.slice(6, 8), 16) / 255 : 1];
        }
        var m = t.match(/^(rgb|hsl)a?\(([^()]*)\)$/);
        if (!m) return null;
        var p = m[2].split(/[\s,\/]+/).filter(Boolean);
        if (p.length < 3) return null;
        var a = p.length > 3 ? numero(p[3], 1) : 1, rgb;
        if (m[1] === 'rgb') rgb = [numero(p[0], 255), numero(p[1], 255), numero(p[2], 255)];
        else {
            var hh = parseFloat(p[0]) / 360, s = parseFloat(p[1]) / 100, l = parseFloat(p[2]) / 100;
            var f = function (n) {
                var k = (n + hh * 12) % 12;
                return (l - s * Math.min(l, 1 - l) * Math.max(-1, Math.min(k - 3, 9 - k, 1))) * 255;
            };
            rgb = [f(0), f(8), f(4)];
        }
        if (rgb.some(isNaN) || isNaN(a)) return null;
        return [rgb[0], rgb[1], rgb[2], a];
    }
    function lineal(c) { c /= 255; return c <= 0.04045 ? c / 12.92 : Math.pow((c + 0.055) / 1.055, 2.4); }
    function gamma(c) { return c <= 0.0031308 ? 12.92 * c : 1.055 * Math.pow(c, 1 / 2.4) - 0.055; }
    // OKLCH: L (claridad percibida 0..1), C (intensidad), H (tono).
    function aLch(rgb) {
        var r = lineal(rgb[0]), g = lineal(rgb[1]), b = lineal(rgb[2]);
        var l = Math.cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        var L = 0.2104542553 * l + 0.793617785 * m - 0.0040720468 * s;
        var A = 1.9779984951 * l - 2.428592205 * m + 0.4505937099 * s;
        var B = 0.0259040371 * l + 0.7827717662 * m - 0.808675766 * s;
        return { L: L, C: Math.sqrt(A * A + B * B), H: (Math.atan2(B, A) * 180 / Math.PI + 360) % 360, a: rgb[3] };
    }
    function aRgb(c) {
        var C = c.C, v;
        for (var i = 0; i < 24; i++) {
            var A = C * Math.cos(c.H * Math.PI / 180), B = C * Math.sin(c.H * Math.PI / 180);
            var l = Math.pow(c.L + 0.3963377774 * A + 0.2158037573 * B, 3);
            var m = Math.pow(c.L - 0.1055613458 * A - 0.0638541728 * B, 3);
            var s = Math.pow(c.L - 0.0894841775 * A - 1.291485548 * B, 3);
            v = [4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
                -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
                -0.0041960863 * l - 0.7034186147 * m + 1.707614701 * s];
            if (v.every(function (x) { return x >= -0.001 && x <= 1.001; })) break;
            C *= 0.9;
        }
        return v.map(function (x) { return Math.round(Math.max(0, Math.min(1, gamma(Math.max(0, x)))) * 255); });
    }
    function escribir(c) {
        var v = c.rgb || aRgb(c);
        return c.a >= 1 ? 'rgb(' + v.join(', ') + ')' : 'rgba(' + v.join(', ') + ', ' + Math.round(c.a * 1000) / 1000 + ')';
    }
    function hex(h, a) { var c = aLch(leerColor(h)); c.a = a === undefined ? 1 : a; c.rgb = leerColor(h).slice(0, 3); return c; }
    function lch(L, C, H, a) { return { L: L, C: C, H: H, a: a }; }
    function luminancia(c) { var v = c.rgb || aRgb(c); return 0.2126 * lineal(v[0]) + 0.7152 * lineal(v[1]) + 0.0722 * lineal(v[2]); }
    function contraste(a, b) { var x = luminancia(a), y = luminancia(b); return (Math.max(x, y) + 0.05) / (Math.min(x, y) + 0.05); }

    // Blancos, grises y azul pizarra: pasan a los neutros morados de ATILSON.
    function esNeutro(c) {
        if (c.C < 0.008) return true;
        if (c.H < 225 || c.H > 300) return false;
        return c.L >= 0.88 ? c.C < 0.0135 : c.C < 0.056;
    }
    function esTinte(c) { return c.L >= 0.82 && c.C < 0.115; }
    function escalon(c, tabla) {
        for (var i = 0; i < tabla.length; i++) if (c.L >= tabla[i][0]) return hex(tabla[i][1], c.a);
        return c;
    }
    var FONDOS = [[0.992, '#1e1739'], [0.975, '#221b40'], [0.955, '#271f48'], [0.915, '#2f2756'], [0.84, '#3a3168'], [0.65, '#52487f'], [0.45, '#4c4276'], [0.3, '#3a2e6b'], [0, '#2c2255']];
    var BORDES = [[0.99, '#1e1739'], [0.9, '#352b5c'], [0.82, '#463a76'], [0.6, '#5a4f8c'], [0.35, '#5f5493'], [0, '#6f64a3']];
    var TEXTOS = [[0.62, '#9d94c0'], [0.47, '#b6aed0'], [0.35, '#dad4ef'], [0, '#f3f0fc']];
    var TARJETA = hex('#1e1739');

    var convertir = {
        fondo: function (c) {
            if (c.a === 0) return c;
            // Veladuras: las claras sobre fondos oscuros y las oscuras (fondos de ventanas) se mantienen.
            if (c.L > 0.9 && c.a < 0.45 && esNeutro(c)) return c;
            if (c.L < 0.3 && c.a < 0.2) return lch(1, 0, 0, c.a);
            if (c.L < 0.3 && c.a < 0.95) return c;
            if (esNeutro(c)) return escalon(c, FONDOS);
            if (esTinte(c)) return lch(Math.min(0.38, 0.27 + (1 - c.L) * 0.55), Math.max(0.035, Math.min(0.085, 0.03 + c.C)), c.H, c.a);
            // Fondos muy oscuros (cabeceras): suben un poco sin perder su degradado.
            if (c.L < 0.32) return lch(0.215 + c.L * 0.36, c.C, c.H, c.a);
            return c;
        },
        borde: function (c) {
            if (c.a === 0 || (c.L > 0.9 && c.a < 0.45 && esNeutro(c))) return c;
            if (esNeutro(c)) return escalon(c, BORDES);
            // Líneas casi blancas con un leve tinte: quedan tan discretas como en el modo claro.
            if (c.L >= 0.87 && c.C < 0.045) return lch(0.34, c.C + 0.055, c.H, c.a);
            if (c.L >= 0.8 && c.C < 0.19) return lch(0.46, Math.min(0.1, c.C + 0.03), c.H, c.a);
            if (c.L < 0.4) return lch(0.55, c.C, c.H, c.a);
            return c;
        },
        sombra: function (c) {
            if (c.a === 0) return c;
            if (esNeutro(c) && c.L >= 0.99) return c.a > 0.3 ? hex('#1e1739', c.a) : c;
            if (esNeutro(c) && c.L > 0.8) return escalon(c, BORDES);
            // Líneas y anillos de color pálido dibujados con sombra: se oscurecen como un borde.
            if (c.a > 0.5 && esTinte(c)) return convertir.borde(c);
            if (c.L < 0.35) return lch(c.L * 0.5, c.C * 0.5, c.H, Math.min(0.75, c.a * 1.6));
            return c;
        },
        texto: function (c, sobre) {
            if (c.a === 0) return c;
            // Texto sobre un color vivo (amarillo, celeste…): se respeta el original.
            if (sobre && sobre.L > 0.6 && sobre.a > 0.6) return c;
            if (c.L >= 0.8) return c;
            var r = esNeutro(c) ? escalon(c, TEXTOS) : lch(Math.max(0.79, c.L), Math.min(c.C, 0.14), c.H, c.a);
            var base = sobre && sobre.a > 0.6 ? sobre : TARJETA;
            for (var i = 0; i < 10 && r.L < 0.97 && contraste(r, base) < 4.4; i++) r = lch(r.L + 0.03, r.C, r.H, r.a);
            return r;
        }
    };

    /* ---------- Variables CSS ---------- */
    var variables = {};      // nombre -> { valores: [], usos: {texto, fondo, borde, sombra} }
    function variable(n) { return variables[n] || (variables[n] = { valores: [], usos: {} }); }
    function categoria(c) {
        if (esNeutro(c) || c.C < 0.056) return c.L < 0.45 ? 'oscuro' : c.L < 0.82 ? 'medio' : 'claro';
        if (c.L < 0.4) return 'oscuro';
        return (esTinte(c) ? 'tinte' : 'vivo') + Math.round(c.H / 50);
    }
    // Una variable se reemplaza por su valor cuando todas sus definiciones se parecen;
    // así cada uso (texto, fondo o borde) se convierte según su papel.
    // Variables que el HTML o un script fija en cada elemento (p. ej. el color de cada
    // naviera): su valor depende del elemento, así que no se reemplazan en las hojas.
    // --opi-acento-suave cambia según la vista (Marítimo, Transporte, Documental): tampoco.
    var enLinea = new Set(['--opi-acento-suave']);
    function anotarEnLinea(estilo) {
        var nuevas = [];
        (estilo.match(/--[\w-]+(?=\s*:)/g) || []).forEach(function (n) {
            if (!enLinea.has(n)) { enLinea.add(n); nuevas.push(n); }
        });
        return nuevas;
    }
    function resoluble(n) {
        if (enLinea.has(n)) return false;
        if (n.indexOf('--bs-') === 0) return /-rgb$/.test(n);
        var v = variables[n];
        if (!v || !v.valores.length) return false;
        var cats = {};
        for (var i = 0; i < v.valores.length; i++) {
            var m = v.valores[i].match(RE_COLOR);
            if (!m && !/var\(/.test(v.valores[i])) return false;
            var c = m && leerColor(m[0]);
            if (c) cats[categoria(aLch(c))] = true;
        }
        return Object.keys(cats).length <= 1;
    }
    var RE_VAR = /var\(\s*(--[\w-]+)\s*(?:,\s*((?:[^()]|\((?:[^()]|\([^()]*\))*\))*))?\)/g;
    function resolver(valor, hondo) {
        if (valor.indexOf('var(') < 0) return valor;
        return valor.replace(RE_VAR, function (todo, n) {
            if (/-rgb$/.test(n) || !resoluble(n) || hondo > 4) return todo;
            return resolver(variables[n].valores[0].trim(), (hondo || 0) + 1);
        });
    }
    function rolPorUso(n) {
        if (/(^|-)(bg|background|fondo|surface|soft|tint)(-|$)/.test(n)) return 'fondo';
        if (/(^|-)(border|borde|line|linea|stroke)(-|$)/.test(n)) return 'borde';
        if (/(^|-)(shadow|sombra)(-|$)/.test(n)) return 'sombra';
        if (/(^|-)(text|txt|color|ink|muted|texto)(-|$)/.test(n)) return 'texto';
        var u = (variables[n] || { usos: {} }).usos;
        return Object.keys(u).sort(function (a, b) { return u[b] - u[a]; })[0] || null;
    }

    /* ---------- Declaraciones ---------- */
    function partir(texto, sep) {
        var partes = [], nivel = 0, comilla = '', ini = 0;
        for (var i = 0; i < texto.length; i++) {
            var ch = texto.charAt(i);
            if (comilla) { if (ch === '\\') i++; else if (ch === comilla) comilla = ''; continue; }
            if (ch === '"' || ch === "'") comilla = ch;
            else if (ch === '(' || ch === '[') nivel++;
            else if (ch === ')' || ch === ']') nivel--;
            else if (ch === sep && nivel === 0) { partes.push(texto.slice(ini, i)); ini = i + 1; }
        }
        partes.push(texto.slice(ini));
        return partes;
    }
    function leerDeclaraciones(cssText) {
        var lista = [];
        partir(cssText, ';').forEach(function (d) {
            var i = d.indexOf(':');
            if (i < 0) return;
            var prop = d.slice(0, i).trim(), valor = d.slice(i + 1).trim(), imp = false;
            if (/!\s*important$/i.test(valor)) { imp = true; valor = valor.replace(/!\s*important$/i, '').trim(); }
            if (prop.indexOf('--') !== 0) prop = prop.toLowerCase();
            lista.push([prop, valor, imp]);
        });
        return lista;
    }
    function papel(prop) {
        if (/^(color|fill|stroke|caret-color|-webkit-text-fill-color|text-decoration-color)$/.test(prop)) return 'texto';
        if (/^background(-color|-image)?$/.test(prop)) return 'fondo';
        if (/^(border(-(top|right|bottom|left|block|inline)(-(start|end))?)?(-color)?|outline(-color)?|column-rule-color|scrollbar-color)$/.test(prop)) return 'borde';
        if (/^(box|text)-shadow$/.test(prop)) return 'sombra';
        return null;
    }
    function pintar(valor, rol, sobre) {
        // rgba(var(--bs-x-rgb), opacidad): se convierte el color y se conserva la opacidad.
        valor = valor.replace(/rgba?\(\s*var\(\s*(--[\w-]+-rgb)\s*\)\s*(?:,\s*((?:[^()]|\([^()]*\))*))?\)/g, function (todo, n, alfa) {
            var v = variables[n], p = v && v.valores[0] && leerColor('rgb(' + v.valores[0] + ')');
            if (!p) return todo;
            var r = convertir[rol](aLch(p), sobre), rgb = r.rgb || aRgb(r);
            return alfa ? 'rgba(' + rgb.join(', ') + ', ' + alfa.trim() + ')' : 'rgb(' + rgb.join(', ') + ')';
        });
        return valor.replace(RE_COLOR, function (m) {
            if (/^(url|var)\(/i.test(m)) return m;
            if (/^rgba?\(/i.test(m) && m.indexOf('var(') >= 0) return m;
            var c = leerColor(m);
            if (!c) return m;
            var entrada = aLch(c), r = convertir[rol](entrada, sobre);
            return r === entrada ? m : escribir(r);
        });
    }
    function colorDe(valor) {
        var m = valor.match(RE_COLOR) || [];
        var lista = [];
        for (var i = 0; i < m.length; i++) { var c = !/^(url|var)/i.test(m[i]) && leerColor(m[i]); if (c) lista.push(aLch(c)); }
        return lista;
    }
    // Fondo (ya convertido) que la misma regla pone detrás del texto.
    function fondoDeRegla(decls) {
        var hallado = null;
        decls.forEach(function (d) {
            if (!/^background(-color|-image)?$/.test(d[0])) return;
            var v = resolver(d[1]);
            var t = v.match(/rgba?\(\s*var\(\s*(--[\w-]+-rgb)/);
            var colores = [];
            if (t && variables[t[1]]) { var p = leerColor('rgb(' + variables[t[1]].valores[0] + ')'); if (p) colores = [aLch(p)]; }
            else colores = colorDe(v);
            colores = colores.filter(function (c) { return c.a > 0.5; }).map(convertir.fondo);
            if (!colores.length) return;
            var L = colores.reduce(function (s, c) { return s + c.L; }, 0) / colores.length;
            hallado = colores.length === 1 ? colores[0] : lch(L, colores[0].C, colores[0].H, 1);
        });
        return hallado;
    }
    var RE_TROZO_COLOR = /(?:rgb|hsl)a?\((?:[^()]|\([^()]*\))*\)|var\((?:[^()]|\((?:[^()]|\([^()]*\))*\))*\)|#[0-9a-f]{3,8}\b|\b(?:transparent|currentcolor|inherit|initial|unset|white|black|gray|grey|red|green|blue|orange|yellow|purple|navy|silver)\b/gi;

    // Devuelve las declaraciones de color en su versión oscura (atajos separados en
    // sus propiedades de color para no alterar anchos, estilos ni posiciones).
    function convertirDeclaraciones(decls, nombres) {
        var sobre = fondoDeRegla(decls), salida = [];
        function poner(p, v, imp) { salida.push([p, v, imp]); }
        decls.forEach(function (d) {
            var prop = d[0], imp = d[2];
            if (prop.indexOf('--') === 0) {
                if (!resoluble(prop) && !/-rgb$/.test(prop) && colorDe(d[1]).length) {
                    var r = rolPorUso(prop);
                    if (r) poner(prop, pintar(d[1], r), imp);
                }
                return;
            }
            var rol = papel(prop);
            if (!rol) return;
            var valor = resolver(d[1]);
            if (prop === 'background') {
                if (/^(inherit|initial|unset)$/i.test(valor)) { poner('background-color', valor, imp); poner('background-image', valor, imp); return; }
                var imagenes = [], color = null, soloVar = null;
                partir(valor, ',').forEach(function (capa) {
                    var img = capa.match(/(?:repeating-)?(?:linear|radial|conic)-gradient\((?:[^()]|\((?:[^()]|\([^()]*\))*\))*\)|url\((?:"[^"]*"|'[^']*'|[^)]*)\)/i);
                    if (img) { imagenes.push(img[0]); capa = capa.replace(img[0], ' '); }
                    var trozos = capa.match(RE_TROZO_COLOR);
                    if (trozos) color = trozos[trozos.length - 1];
                    if (!img && /^\s*var\(/.test(capa)) soloVar = capa.trim();
                });
                if (soloVar && !imagenes.length && color === soloVar) { poner('background', pintar(soloVar, rol), imp); return; }
                poner('background-color', color ? pintar(color, rol) : 'transparent', imp);
                poner('background-image', imagenes.length ? pintar(imagenes.join(', '), rol) : 'none', imp);
                return;
            }
            if (/^(border(-(top|right|bottom|left|block|inline)(-(start|end))?)?|outline)$/.test(prop)) {
                var c = valor.match(RE_TROZO_COLOR);
                poner(prop + '-color', c ? pintar(c[c.length - 1], rol) : 'currentcolor', imp);
                return;
            }
            poner(prop, pintar(valor, rol, rol === 'texto' ? sobre : null), imp);
        });
        if (nombres) nombres.forEach(function (n) { salida.push(n); });
        return salida;
    }
    function texto(lista) { return lista.map(function (d) { return d[0] + ':' + d[1] + (d[2] ? ' !important' : ''); }).join(';'); }

    /* ---------- Hojas de estilo ---------- */
    var animaciones = {};
    var generada = null;
    function reglasDe(hoja) { try { return hoja.cssRules; } catch (e) { return null; } }
    function recorrer(reglas, fn) {
        for (var i = 0; i < reglas.length; i++) {
            var r = reglas[i];
            fn(r);
            if (r.cssRules && !r.selectorText && !r.name) recorrer(r.cssRules, fn);
            if (r.styleSheet) { var sub = reglasDe(r.styleSheet); if (sub) recorrer(sub, fn); }
        }
    }
    function hojasPropias() {
        return Array.prototype.filter.call(document.styleSheets, function (h) {
            var n = h.ownerNode;
            if (n && n.hasAttribute && n.hasAttribute('data-tema-propio')) return false;
            return !(h.media && h.media.mediaText && /^\s*print\s*$/i.test(h.media.mediaText));
        });
    }
    // Variables que tema-atilson.css fija para ambos modos (colores de marca): son las que
    // de verdad se ven en claro, así que mandan sobre un «:root» anterior (p. ej. site.css).
    function variablesDelTema(base) {
        var claras = {}, reglas = base && base.sheet && reglasDe(base.sheet);
        if (!reglas) return claras;
        Array.prototype.forEach.call(reglas, function (r) {
            if (r.selectorText !== ':root') return;
            leerDeclaraciones(r.style.cssText).forEach(function (d) {
                if (d[0].indexOf('--') === 0 && d[0].indexOf('--at-') !== 0) claras[d[0]] = d[1];
            });
        });
        // Las que el tema cambia en modo oscuro se dejan como variables.
        recorrer(reglas, function (r) {
            if (!r.selectorText || r.selectorText.indexOf('oscuro') < 0) return;
            leerDeclaraciones(r.style.cssText).forEach(function (d) { delete claras[d[0]]; });
        });
        return claras;
    }
    function inventariar(hojas) {
        variables = {}; animaciones = {};
        Array.prototype.forEach.call(document.querySelectorAll('[style*="--"]'), function (el) { anotarEnLinea(el.getAttribute('style')); });
        var usos = [];
        var base = document.getElementById('tema-atilson'), delTema = variablesDelTema(base);
        hojas.forEach(function (h) {
            var anterior = !!(base && h.ownerNode && (h.ownerNode.compareDocumentPosition(base) & Node.DOCUMENT_POSITION_FOLLOWING));
            var reglas = reglasDe(h);
            if (!reglas) return;
            recorrer(reglas, function (r) {
                if (r.type === 7) {
                    var conColor = Array.prototype.some.call(r.cssRules, function (k) {
                        return leerDeclaraciones(k.style.cssText).some(function (d) { return papel(d[0]); });
                    });
                    if (conColor) animaciones[r.name] = true;
                }
                if (!r.style || !r.selectorText) return;
                leerDeclaraciones(r.style.cssText).forEach(function (d) {
                    if (d[0].indexOf('--') === 0) {
                        if (!(anterior && r.selectorText === ':root' && delTema.hasOwnProperty(d[0]))) variable(d[0]).valores.push(d[1]);
                    }
                    else if (d[1].indexOf('var(') >= 0 && papel(d[0])) usos.push([d[1], papel(d[0])]);
                });
            });
        });
        Object.keys(delTema).forEach(function (n) {
            var v = variable(n);
            if (!v.valores.length) v.valores.push(delTema[n]);
        });
        usos.forEach(function (u) {
            var m, re = /var\(\s*(--[\w-]+)/g;
            while ((m = re.exec(u[0]))) { var v = variable(m[1]); v.usos[u[1]] = (v.usos[u[1]] || 0) + 1; }
        });
    }
    function prefijar(selector) {
        return partir(selector, ',').map(function (s) {
            s = s.trim();
            if (/^:root(?![\w-])/.test(s)) return ':root' + PREFIJO + s.slice(5);
            if (/^html(?![\w-])/.test(s)) return 'html' + PREFIJO + s.slice(4);
            return PREFIJO + ' ' + s;
        }).join(',');
    }
    function convertirReglas(reglas) {
        var css = '';
        for (var i = 0; i < reglas.length; i++) {
            var r = reglas[i];
            if (r.type === 1) {
                if (DEL_TEMA.test(r.selectorText)) continue;
                var extra = [];
                var anim = r.style.getPropertyValue('animation-name');
                if (anim && anim !== 'initial') {
                    var nombres = anim.split(',').map(function (n) { n = n.trim(); return animaciones[n] ? n + '--osc' : n; }).join(', ');
                    extra.push(['animation-name', nombres, r.style.getPropertyPriority('animation-name') === 'important']);
                }
                var lista = convertirDeclaraciones(leerDeclaraciones(r.style.cssText), extra);
                if (lista.length) css += prefijar(r.selectorText) + '{' + texto(lista) + '}\n';
            } else if (r.type === 4) {
                if (/\bprint\b/i.test(r.media.mediaText) && !/screen/i.test(r.media.mediaText)) continue;
                var dentro = convertirReglas(r.cssRules);
                if (dentro) css += '@media ' + r.media.mediaText + '{' + dentro + '}\n';
            } else if (r.type === 12) {
                var s = convertirReglas(r.cssRules);
                if (s) css += '@supports ' + r.conditionText + '{' + s + '}\n';
            } else if (r.type === 7 && animaciones[r.name]) {
                var pasos = '';
                for (var k = 0; k < r.cssRules.length; k++) {
                    var paso = r.cssRules[k], decls = leerDeclaraciones(paso.style.cssText);
                    var otras = decls.filter(function (d) { return !papel(d[0]); });
                    pasos += paso.keyText + '{' + texto(otras.concat(convertirDeclaraciones(decls))) + '}';
                }
                css += '@keyframes ' + r.name + '--osc{' + pasos + '}\n';
            } else if (r.type === 3 && r.styleSheet) {
                var imp = reglasDe(r.styleSheet);
                if (imp) css += convertirReglas(imp);
            } else if (r.cssRules) css += convertirReglas(r.cssRules);
        }
        return css;
    }
    function generarHojas() {
        var hojas = hojasPropias();
        inventariar(hojas);
        var css = '';
        hojas.forEach(function (h) {
            var reglas = reglasDe(h);
            if (!reglas) return;
            var cuerpo = convertirReglas(reglas);
            var medio = h.media && h.media.mediaText;
            if (cuerpo) css += medio && medio !== 'all' ? '@media ' + medio + '{' + cuerpo + '}\n' : cuerpo;
        });
        if (!generada) {
            generada = document.createElement('style');
            generada.id = 'tema-oscuro-generado';
            generada.setAttribute('data-tema-propio', '');
            var base = document.getElementById('tema-atilson');
            if (base) base.parentNode.insertBefore(generada, base); else document.head.appendChild(generada);
        }
        generada.textContent = '@media screen{\n' + css + '}';
    }

    /* ---------- Atributos style ---------- */
    // El HTML de los módulos no se toca (hay pantallas que lo copian o lo guardan, como los
    // historiales documentales): por cada estilo en línea con colores se escribe una regla
    // aparte que solo vale en modo oscuro.
    var RE_CON_COLOR = /color|background|border|shadow|outline|fill|stroke|--/i;
    var hojaLinea = null, vistos = new Set();
    function entreComillas(t) {
        return '"' + t.replace(/["\\]/g, '\\$&').replace(/\n/g, '\\a ').replace(/\r/g, '\\d ').replace(/\f/g, '\\c ') + '"';
    }
    // ¿Algún color del estilo se ve distinto en oscuro?
    function cambiaEnOscuro(decls) {
        var sobre = fondoDeRegla(decls);
        return decls.some(function (d) {
            var prop = d[0], propia = prop.indexOf('--') === 0;
            var rol = propia ? (!resoluble(prop) && !/-rgb$/.test(prop) && colorDe(d[1]).length ? rolPorUso(prop) : null) : papel(prop);
            if (!rol) return false;
            var base = propia ? d[1] : resolver(d[1]);
            return pintar(base, rol, rol === 'texto' ? sobre : null) !== base;
        });
    }
    function adaptar(el) {
        if (!el.getAttribute) return;
        var atributo = el.getAttribute('style');
        if (!atributo || !RE_CON_COLOR.test(atributo)) return;
        // Contenido que llega después con una variable propia: se rehacen las hojas.
        if (atributo.indexOf('--') >= 0 && anotarEnLinea(atributo).some(function (n) { return variables[n] && variables[n].valores.length; })) regenerarPronto();
        var clave = el.localName + '|' + atributo;
        if (vistos.has(clave) || (el.closest && el.closest('.sidebar, .barra-superior, .barra-movil'))) return;
        vistos.add(clave);
        var decls = leerDeclaraciones(atributo);
        if (!cambiaEnOscuro(decls)) return;
        var lista = convertirDeclaraciones(decls).map(function (d) { return [d[0], d[1], true]; });
        try {
            hojaLinea.sheet.insertRule(':where(html[data-tema="oscuro"]) ' + el.localName + '[style=' + entreComillas(atributo) + ']{' + texto(lista) + '}',
                hojaLinea.sheet.cssRules.length);
        } catch (e) { /* un estilo que no se puede expresar como regla queda como está */ }
    }
    function adaptarArbol(nodo) {
        if (nodo.nodeType !== 1) return;
        if (nodo.hasAttribute('style')) adaptar(nodo);
        Array.prototype.forEach.call(nodo.querySelectorAll('[style]'), adaptar);
    }
    function quitarLinea() {
        if (hojaLinea) hojaLinea.remove();
        hojaLinea = null;
        vistos.clear();
    }
    function prepararLinea() {
        quitarLinea();
        hojaLinea = document.createElement('style');
        hojaLinea.id = 'tema-oscuro-en-linea';
        hojaLinea.media = 'screen';
        hojaLinea.setAttribute('data-tema-propio', '');
        generada.parentNode.insertBefore(hojaLinea, generada.nextSibling);
        if (document.body) adaptarArbol(document.body);
    }

    /* ---------- Activar / desactivar ---------- */
    var observador = null, pendiente = 0;
    function preparar() { generarHojas(); prepararLinea(); }
    function regenerarPronto() { clearTimeout(pendiente); pendiente = setTimeout(preparar, 30); }
    function esHoja(n) {
        return n.nodeType === 1 && !n.hasAttribute('data-tema-propio') &&
            (n.tagName === 'STYLE' || (n.tagName === 'LINK' && /stylesheet/i.test(n.rel)));
    }
    function observar() {
        if (observador) return;
        observador = new MutationObserver(function (cambios) {
            cambios.forEach(function (m) {
                if (m.type === 'attributes') { adaptar(m.target); return; }
                Array.prototype.forEach.call(m.addedNodes, function (n) {
                    if (esHoja(n)) { if (n.tagName === 'LINK') n.addEventListener('load', regenerarPronto); regenerarPronto(); }
                    else adaptarArbol(n);
                });
            });
        });
        observador.observe(raiz, { subtree: true, childList: true, attributes: true, attributeFilter: ['style'] });
    }
    function activar() {
        try {
            preparar();
            observar();
        } catch (e) {
            if (window.console) console.warn('Tema oscuro: no se pudo preparar la vista', e);
        } finally {
            raiz.removeAttribute('data-tema-preparando');
        }
    }
    function desactivar() {
        if (observador) { observador.disconnect(); observador = null; }
        clearTimeout(pendiente);
        quitarLinea();
    }
    function actual() { return raiz.getAttribute('data-tema') === 'oscuro' ? 'oscuro' : 'claro'; }
    function rotular() {
        var oscuro = actual() === 'oscuro';
        Array.prototype.forEach.call(document.querySelectorAll('[data-tema-boton]'), function (b) {
            var nombre = oscuro ? 'Cambiar a modo claro' : 'Cambiar a modo oscuro';
            b.setAttribute('aria-pressed', oscuro ? 'true' : 'false');
            b.setAttribute('title', nombre);
            b.setAttribute('aria-label', nombre);
            var i = b.querySelector('i'), t = b.querySelector('[data-tema-texto]');
            if (i) i.className = 'bi ' + (oscuro ? 'bi-sun-fill' : 'bi-moon-stars-fill');
            if (t) t.textContent = oscuro ? 'Claro' : 'Oscuro';
        });
    }
    function cambiar(tema, sinGuardar) {
        tema = tema === 'oscuro' ? 'oscuro' : 'claro';
        if (!sinGuardar) { try { localStorage.setItem(CLAVE, tema); } catch (e) { /* sin almacenamiento */ } }
        if (tema === actual()) { rotular(); return; }
        if (tema === 'oscuro') { raiz.setAttribute('data-tema', tema); activar(); }
        else { desactivar(); raiz.setAttribute('data-tema', tema); }
        rotular();
        document.dispatchEvent(new CustomEvent('atilson:tema', { detail: tema }));
    }

    window.AtilsonTema = { actual: actual, cambiar: cambiar, refrescar: function () { if (actual() === 'oscuro') activar(); } };

    document.addEventListener('click', function (e) {
        var b = e.target.closest && e.target.closest('[data-tema-boton]');
        if (b) cambiar(actual() === 'oscuro' ? 'claro' : 'oscuro');
    });
    window.addEventListener('storage', function (e) { if (e.key === CLAVE) cambiar(e.newValue, true); });
    // Al imprimir, las páginas salen siempre en claro.
    var antesDeImprimir = null;
    window.addEventListener('beforeprint', function () { antesDeImprimir = actual(); if (antesDeImprimir === 'oscuro') cambiar('claro', true); });
    window.addEventListener('afterprint', function () { if (antesDeImprimir === 'oscuro') cambiar('oscuro', true); antesDeImprimir = null; });

    if (actual() === 'oscuro') activar();
    rotular();
    // Las hojas que terminan de cargar después (librerías externas) se incorporan al final.
    window.addEventListener('load', function () { if (actual() === 'oscuro') regenerarPronto(); });
})();
