"""Recorre la aplicación en marcha como cliente y como equipo interno, y llena los formularios."""
import datetime as dt
import glob
import html
import os
import re
import sys
import time

import requests
import urllib3
from bd import conectar, consultar

urllib3.disable_warnings()
BASE = "https://localhost:7046"
CLAVE = os.environ["CLAVE_PRUEBA"]
con = conectar()
fallos, aciertos = [], 0


def comprobar(ok, nombre, detalle=""):
    global aciertos
    if ok:
        aciertos += 1
    else:
        fallos.append(f"{nombre} :: {detalle}")
        print(f"FALLA {nombre} :: {detalle}")


def resumen(r):
    texto = r.text
    m = re.search(r'<div class="titleerror">(.*?)</div>', texto, re.S) or re.search(r"<title>(.*?)</title>", texto, re.S)
    errores = re.findall(r"<li>([^<]{5,200})</li>", re.search(r'validation-summary-errors.*?</ul>', texto, re.S).group(0)) \
        if "validation-summary-errors" in texto else []
    return f"HTTP {r.status_code} {r.headers.get('Location', '')} {html.unescape(m.group(1).strip()[:300]) if m else ''} {errores}"


for _ in range(90):
    try:
        requests.get(BASE + "/Login", verify=False, timeout=5)
        break
    except Exception:
        time.sleep(2)
else:
    sys.exit("La aplicación no arrancó")


def token(sesion, ruta):
    r = sesion.get(BASE + ruta, timeout=60)
    m = re.search(r'name="__RequestVerificationToken" type="hidden" value="([^"]+)"', r.text)
    if not m:
        raise RuntimeError(f"Sin formulario en {ruta}: {resumen(r)}")
    return m.group(1)


def entrar(correo, tipo):
    s = requests.Session()
    s.verify = False
    datos = {"Correo": correo, "Password": CLAVE, "TipoAcceso": tipo, "__RequestVerificationToken": token(s, "/Login")}
    r = s.post(BASE + "/Login", data=datos, allow_redirects=False, timeout=60)
    comprobar(r.status_code == 302, f"ingreso {correo}", resumen(r))
    return s


def abrir(s, ruta, nombre, esperado=(200,)):
    r = s.get(BASE + ruta, allow_redirects=False, timeout=90)
    comprobar(r.status_code in esperado, f"{nombre} GET {ruta}", resumen(r))
    return r


def uno(sql, *a):
    filas = consultar(con, sql, *a)
    return filas[0] if filas else None


NECESITAN_DATO = {"/App/PerfilEquipo": 404, "/Operaciones/Edit": 404, "/Operaciones/OrdenCompraPdf": 404,
                  "/Operaciones/SolicitudProveedor": 404, "/Finanzas/NotaCobro": 404}


def formulario(s, pagina, handler, datos, nombre, condicion, esperado=(200, 302)):
    datos = {"__RequestVerificationToken": token(s, pagina), **datos}
    separador = "&" if "?" in handler else "?"
    r = s.post(BASE + handler, data=datos, allow_redirects=False, timeout=90)
    comprobar(r.status_code in esperado and condicion(r), nombre, resumen(r) + " " + r.text[:200])
    return r


def paginas(carpeta):
    for f in sorted(glob.glob(f"Pages/{carpeta}/**/*.cshtml", recursive=True)):
        if os.path.basename(f).startswith("_"):
            continue
        primera = open(f, encoding="utf-8-sig").readline()
        if primera.startswith("@page"):
            yield f[len("Pages"):-len(".cshtml")], "{id:int}" in primera


# ---------------------------------------------------------------- Portal de clientes
for n in (1, 2, 3):
    correo = f"cliente{n}@demo.test"
    s = entrar(correo, "cliente")
    empresa = uno("SELECT IdCliente FROM Usuarios WHERE Correo = %s", correo)[0]
    ops = consultar(con, "SELECT o.Id, d.Id FROM operaciones o JOIN OperacionesDocumentales d ON d.IdOperacion = o.Id "
                         "WHERE o.IdCliente = %s AND o.IsDeleted = 0 AND o.EsHistorica = 0 ORDER BY o.Id", empresa)
    for ruta, con_id in paginas("PortalCliente"):
        abrir(s, f"{ruta}/{ops[0][0]}" if con_id else ruta, correo, (200,) if not con_id else (200, 302))

    # Documentos propios y ajenos
    for tipo, mime in (("matriz", "pdf"), ("origen", "pdf"), ("sanitario", "pdf"), ("factura", "pdf")):
        for extra in ("", "&descargar=true"):
            r = abrir(s, f"/PortalCliente/Documentos?handler=Archivo&idOperacion={ops[0][0]}&idDocumento={ops[0][1]}&tipo={tipo}{extra}", correo)
            comprobar(mime in r.headers.get("Content-Type", ""), f"{correo} documento {tipo}", r.headers.get("Content-Type"))
    ajena = uno("SELECT TOP 1 o.Id, d.Id FROM operaciones o JOIN OperacionesDocumentales d ON d.IdOperacion = o.Id "
                "WHERE o.IdCliente <> %s AND o.IsDeleted = 0", empresa)
    r = s.get(BASE + f"/PortalCliente/Documentos?handler=Archivo&idOperacion={ajena[0]}&idDocumento={ajena[1]}&tipo=matriz", allow_redirects=False)
    comprobar(r.status_code == 302 and "pdf" not in r.headers.get("Content-Type", ""), f"{correo} no abre documento ajeno", resumen(r))
    abrir(s, "/App/Dashboard", f"{correo} bloqueado en zona interna", (302,))

    # Naves de una ruta
    salida = uno("SELECT TOP 1 Id, IdPuertoOrigen, IdPuertoDestino FROM ItinerariosNaves WHERE Etd > GETDATE() ORDER BY Etd")
    r = abrir(s, f"/PortalCliente/SolicitarReserva?handler=Salidas&pol={salida[1]}&pod={salida[2]}", correo)
    comprobar("IdItinerario" in r.text, f"{correo} selector de naves", "sin salidas")
    abrir(s, f"/PortalCliente/SolicitarReserva?itinerario={salida[0]}", correo)

    planta = uno("SELECT TOP 1 Nombre FROM Plantas WHERE IdCliente = %s AND Activo = 1", empresa)[0]
    ciudad = uno("SELECT TOP 1 Id FROM ciudades ORDER BY Id")[0]
    deposito = uno("SELECT TOP 1 NombreDeposito FROM depositos ORDER BY Id")[0]
    naviera = uno("SELECT TOP 1 Id FROM navieras WHERE Activo = 1 ORDER BY Id")[0]
    manana = (dt.date.today() + dt.timedelta(days=10)).isoformat()

    def enviar(ruta, nombre, campos):
        datos = {"__RequestVerificationToken": token(s, ruta)}
        datos.update({(k if k.startswith(("Otra", "Guardar")) else "NuevaCotizacion." + k): v for k, v in campos.items()})
        antes = uno("SELECT COUNT(*) FROM Cotizaciones WHERE IdCliente = %s", empresa)[0]
        r = s.post(BASE + ruta, data=datos, allow_redirects=False, timeout=90)
        despues = uno("SELECT COUNT(*) FROM Cotizaciones WHERE IdCliente = %s", empresa)[0]
        comprobar(r.status_code == 302 and despues == antes + 1, f"{correo} {nombre}", resumen(r))
        if r.status_code == 302:
            abrir(s, r.headers["Location"], f"{correo} confirmación {nombre}")

    mar = {"IdPuertoOrigen": salida[1], "IdPuertoDestino": salida[2], "TipoContenedor": "40' DRY HC"}
    ter = {"PlantaCarga": planta}
    doc = {"TipoCargaDocumental": "FRUTA FRESCA"}
    cot = "/PortalCliente/SolicitarCotizacion"
    for servicio, campos in (("EXP MAR", mar), ("EXP TER", {**ter, "IdPuertoTerrestre": salida[1]}), ("EXP DOC", doc),
                             ("EXP MAR+TER", {**mar, **ter}), ("EXP INTEGRAL (MAR+TER+DOC)", {**mar, **ter, **doc})):
        enviar(cot, f"cotización {servicio}", {"TipoServicio": servicio, "Mercancia": "Fruta demo", "Comentarios": "Prueba", **campos})
    enviar(cot, "cotización con otra planta", {"TipoServicio": "EXP TER", "PlantaCarga": "__OTRA__", "IdPuertoTerrestre": salida[1],
           "OtraPlantaNombre": f"PLANTA NUEVA {n}", "OtraPlantaIdCiudad": ciudad, "GuardarOtraPlanta": "true"})

    res = "/PortalCliente/SolicitarReserva"
    base_mar = {**mar, "CantidadContenedores": 2}
    embarque = {"NumeroBooking": "BKDEMO1", "IdNaviera": naviera, "Nave": "DEMO AURORA"}
    tierra = {**ter, "DepositoRetiro": deposito, "FechaCarga": manana + "T10:00"}
    for nombre, campos in (
            ("reserva con nave", {"TipoServicio": "EXP MAR", **base_mar, "IdItinerario": salida[0]}),
            ("reserva con fecha tentativa", {"TipoServicio": "EXP MAR", **base_mar, "FechaTentativaEmbarque": manana}),
            ("reserva reefer", {"TipoServicio": "EXP MAR", **base_mar, "TipoContenedor": "40' REEFER", "IdItinerario": salida[0],
                                "Temperatura": "-18.5", "Humedad": 80, "CondicionReefer": "NORMAL", "Ventilacion": "20"}),
            ("reserva integral", {"TipoServicio": "EXP INTEGRAL (MAR+TER+DOC)", **base_mar, **tierra, "IdItinerario": salida[0]}),
            ("reserva solo terrestre", {"TipoServicio": "EXP TER", **embarque, **tierra, "IdPuertoTerrestre": salida[1]}),
            ("reserva solo documental", {"TipoServicio": "EXP DOC", **embarque, "NumeroInstructivo": "INS-1"})):
        enviar(res, nombre, {"Comentarios": "Prueba", "Mercancia": "Fruta demo", **campos})

    # ---- Resto de formularios del portal
    u = "/PortalCliente/MisUbicaciones"
    formulario(s, u, u + "?handler=GuardarPlanta", {"Planta.Nombre": f"BODEGA PRUEBA {n}", "Planta.IdCiudad": ciudad,
               "Planta.Direccion": "Camino Demo 123", "Planta.UrlGoogleMaps": "https://maps.google.com/?q=-33.6,-70.7"},
               f"{correo} guardar planta",
               lambda r: uno("SELECT COUNT(*) FROM Plantas WHERE Nombre = %s AND IdCliente = %s", (f"BODEGA PRUEBA {n}", empresa))[0] == 1)
    nueva = uno("SELECT Id FROM Plantas WHERE Nombre = %s", f"BODEGA PRUEBA {n}")
    if nueva:
        formulario(s, u, f"{u}?handler=QuitarPlanta&id={nueva[0]}", {}, f"{correo} quitar planta",
                   lambda r: not uno("SELECT Activo FROM Plantas WHERE Id = %s", nueva[0])[0])

    so = "/PortalCliente/Soporte"
    formulario(s, so + "?nueva=true", so + "?handler=Crear", {"Tipo": "Otro", "Detalle": "Consulta de prueba automática"},
               f"{correo} crear consulta", lambda r: r.status_code == 302)
    ticket = uno("SELECT TOP 1 Id FROM TicketsSoporte WHERE IdCliente = %s ORDER BY Id DESC", empresa)
    comprobar(ticket is not None, f"{correo} consulta guardada")
    if ticket:
        abrir(s, f"{so}?t={ticket[0]}", correo)
        formulario(s, f"{so}?t={ticket[0]}", f"{so}?handler=Escribir&id={ticket[0]}", {"texto": "Mensaje adicional"},
                   f"{correo} escribir en consulta", lambda r: r.status_code == 302)
        abrir(s, f"{so}?handler=Mensajes&t={ticket[0]}&desde=0", correo)
        formulario(s, f"{so}?t={ticket[0]}", f"{so}?handler=Cerrar&id={ticket[0]}", {}, f"{correo} cerrar consulta",
                   lambda r: r.status_code == 302)

    nt = "/PortalCliente/Notificaciones"
    formulario(s, nt, nt + "?handler=LeerTodas", {}, f"{correo} leer notificaciones", lambda r: r.status_code == 302)
    formulario(s, nt, nt + "?handler=Preferencias", {}, f"{correo} preferencias", lambda r: r.status_code == 302)

    propia = ops[0][0]
    formulario(s, "/PortalCliente/Operaciones", "/PortalCliente/Operaciones?handler=SolicitarRoleo",
               {"idOperacion": propia, "tipo": "ROLEO", "comentario": "Prueba"}, f"{correo} solicitar roleo",
               lambda r: r.json().get("success") is True)
    formulario(s, f"/PortalCliente/AprobarBL/{propia}", f"/PortalCliente/AprobarBL/{propia}?handler=Aprobar", {},
               f"{correo} aprobar BL", lambda r: r.status_code == 302)
    formulario(s, f"/PortalCliente/AprobarBL/{propia}", f"/PortalCliente/AprobarBL/{propia}?handler=Rechazar",
               {"comentario": "Corregir consignatario"}, f"{correo} pedir cambios BL", lambda r: r.status_code == 302)

    abrir(s, "/PortalCliente/MisCotizaciones", correo)
    abrir(s, "/PortalCliente/Index", correo)

# ---------------------------------------------------------------- Equipo interno
a = entrar("admin@demo.test", "interno")
op = uno("SELECT TOP 1 Id FROM operaciones WHERE IsDeleted = 0 AND EsHistorica = 0 ORDER BY Id")[0]
for carpeta in ("App", "Operaciones", "Finanzas", "Comercial", "Integraciones"):
    for ruta, con_id in paginas(carpeta):
        esperado = (200, 302) if con_id or ruta.endswith(("/Edit", "/Create")) else (200,)
        if ruta in NECESITAN_DATO:
            esperado = (NECESITAN_DATO[ruta],)
        abrir(a, f"{ruta}/{op}" if con_id else ruta, "admin", esperado)
abrir(a, f"/Operaciones/Edit?id={op}", "admin", (200, 302))
abrir(a, f"/Operaciones/SolicitudProveedor?id={op}", "admin")
abrir(a, "/App/PerfilEquipo?id=" + str(uno("SELECT Id FROM Usuarios WHERE Rol <> 'Cliente'")[0]), "admin")

cotizacion = uno("SELECT TOP 1 Id FROM Cotizaciones WHERE TipoSolicitud = 'COTIZACION' AND TipoServicio = 'EXP MAR' ORDER BY Id DESC")
if cotizacion:
    abrir(a, f"/Operaciones/Cotizaciones?id={cotizacion[0]}", "admin")
    datos = {"__RequestVerificationToken": token(a, f"/Operaciones/Cotizaciones?id={cotizacion[0]}"),
             "Respuesta.IdCotizacion": cotizacion[0], "Respuesta.MontoMaritimo": "1500", "Respuesta.MonedaMaritimo": "USD",
             "Respuesta.ValidaHasta": (dt.date.today() + dt.timedelta(days=15)).isoformat(), "Respuesta.ComentarioRespuesta": "Demo"}
    r = a.post(BASE + "/Operaciones/Cotizaciones?handler=Responder", data=datos, allow_redirects=False, timeout=90)
    estado = uno("SELECT Estado FROM Cotizaciones WHERE Id = %s", cotizacion[0])[0]
    comprobar(r.status_code == 302 and estado == "RESPONDIDA", "admin responde cotización", f"{resumen(r)} estado={estado}")

for tipo in ("RESERVA", "COTIZACION"):
    fila = uno("SELECT TOP 1 Id FROM Cotizaciones WHERE TipoSolicitud = %s ORDER BY Id DESC", tipo)
    if fila:
        abrir(a, f"/Operaciones/Create?handler=CotizacionData&id={fila[0]}", "admin", (200, 400, 404))
        abrir(a, f"/Operaciones/Create?cotizacion={fila[0]}", "admin")

# Crear una operación a partir de una reserva enviada por un cliente
reserva = uno("SELECT TOP 1 c.IdCliente, c.IdNaviera, c.IdPuertoOrigen, c.IdPuertoDestino, c.Nave, c.IdItinerario "
              "FROM Cotizaciones c WHERE c.TipoSolicitud = 'RESERVA' AND c.IdItinerario IS NOT NULL ORDER BY c.Id DESC")
if reserva:
    formulario(a, "/Operaciones/Create", "/Operaciones/Create",
               {"Operacione.NumeroBooking": "PRUEBA-RESERVA-1", "Operacione.IdCliente": reserva[0], "Operacione.IdNaviera": reserva[1],
                "Operacione.IdPuertoOrigen": reserva[2], "Operacione.IdPuertoDestino": reserva[3], "Operacione.Nave": reserva[4],
                "Operacione.IdItinerario": reserva[5], "Operacione.IdTipoCarga": 1, "Operacione.TipoContenedor": "40' DRY HC"},
               "admin crea operación desde reserva",
               lambda r: uno("SELECT COUNT(*) FROM operaciones WHERE NumeroBooking = 'PRUEBA-RESERVA-1'")[0] == 1)

# Pantallas de Hapag-Lloyd sin credenciales: deben avisar, no fallar
for ruta in ("/App/Integraciones/HapagLloyd?Origen=CLSAI&Destino=PECLL", "/App/Integraciones/TrackAndTrace?Referencia=HLXU1234567"):
    abrir(a, ruta, "admin hapag sin credenciales")

print(f"\nComprobaciones correctas: {aciertos}\nFallas: {len(fallos)}")
for f in fallos:
    print(" -", f)
sys.exit(1 if fallos else 0)
