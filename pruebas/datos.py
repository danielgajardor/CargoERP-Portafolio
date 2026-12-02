"""Datos ficticios mínimos para la base desechable (equivalen a los datos demo del proyecto).

Reproducen a propósito la situación real de la base académica: la primera empresa
queda con Id 0, para comprobar que el script 11 la corrige.
"""
import datetime as dt
import os
from bd import conectar, consultar, ejecutar_script

con = conectar()
HOY = dt.datetime.combine(dt.date.today(), dt.time(9, 0))
CLAVE = os.environ["CLAVE_PRUEBA"]


def columnas(tabla):
    return consultar(con, """
        SELECT c.name, ty.name, c.is_nullable, c.default_object_id, c.is_identity, c.is_computed,
               (SELECT TOP 1 OBJECT_NAME(f.referenced_object_id) FROM sys.foreign_key_columns f
                 WHERE f.parent_object_id = c.object_id AND f.parent_column_id = c.column_id)
        FROM sys.columns c JOIN sys.types ty ON ty.user_type_id = c.user_type_id
        WHERE c.object_id = OBJECT_ID(%s)""", "dbo." + tabla)


def insertar(tabla, **valores):
    """Inserta completando solo las columnas obligatorias que no se indiquen."""
    for nombre, tipo, nulo, defecto, identidad, calculada, referencia in columnas(tabla):
        if nombre in valores or nulo or defecto or identidad or calculada:
            continue
        if referencia:
            fila = consultar(con, f"SELECT TOP 1 Id FROM dbo.[{referencia}] ORDER BY Id")
            valores[nombre] = fila[0][0] if fila else insertar(referencia)
        elif "char" in tipo or "text" in tipo:
            valores[nombre] = "Demo"
        elif tipo.startswith("date") or tipo == "smalldatetime":
            valores[nombre] = HOY
        else:
            valores[nombre] = 0
    nombres = ", ".join(f"[{n}]" for n in valores)
    marcas = ", ".join(["%s"] * len(valores))
    cur = con.cursor()
    cur.execute(f"INSERT INTO dbo.[{tabla}] ({nombres}) OUTPUT INSERTED.Id VALUES ({marcas})", tuple(valores.values()))
    return cur.fetchall()[0][0]


ciudades = [insertar("ciudades", Nombre=n) for n in ("Buin", "Paine", "San Antonio")]
puertos = {n: insertar("puertos", NombrePuerto=n, Pais=p, Activo=1) for n, p in (
    ("SAN ANTONIO", "CHILE"), ("VALPARAISO", "CHILE"), ("CORONEL", "CHILE"), ("CALLAO", "PERU"),
    ("SHANGHAI", "CHINA"), ("ROTTERDAM", "HOLANDA"), ("LOS ANGELES", "ESTADOS UNIDOS"))}
navieras = [insertar("navieras", NombreNaviera=n, Activo=1) for n in ("HAPAG LLOYD", "MSC", "MAERSK")]
depositos = [insertar("depositos", NombreDeposito=n, Activo=1) for n in ("DEPOSITO DEMO UNO", "DEPOSITO DEMO DOS")]

# Primera empresa con Id 0, como en la base académica.
con.cursor().execute("DBCC CHECKIDENT('dbo.clientes', RESEED, 0)")
empresas = [insertar("clientes", RazonSocial=f"Exportadora Demo {n} SpA", Activo=1) for n in ("Valle", "Cobre", "Cerezos")]
assert empresas[0] == 0, empresas

for i, empresa in enumerate(empresas):
    insertar("Plantas", Nombre=f"PLANTA DEMO {i + 1}", IdCliente=empresa, IdCiudad=ciudades[i], Activo=1)
    insertar("Usuarios", NombreCompleto=f"Cliente Demo {i + 1}", Correo=f"cliente{i + 1}@demo.test",
             Password=CLAVE, Rol="Cliente", Activo=1, IdCliente=empresa)
insertar("Usuarios", NombreCompleto="Admin Demo", Correo="admin@demo.test", Password=CLAVE,
         Rol=os.environ["ROL_ADMIN"], Activo=1)

for i in range(9):
    empresa = empresas[i % 3]
    op = insertar("operaciones", NumeroBooking=f"DEMO{i:04d}", IdCliente=empresa, IdNaviera=navieras[i % 3],
                  IdPuertoOrigen=puertos["SAN ANTONIO"], IdPuertoDestino=puertos[("CALLAO", "SHANGHAI", "ROTTERDAM")[i % 3]],
                  IdDeposito=depositos[i % 2], ModalidadCertificado="INDIVIDUAL", TipoContenedor="40' REEFER",
                  EstadoWorkflow=("Reserva", "Zarpe", "Arribado")[i % 3], EtdPol=HOY + dt.timedelta(days=i - 4),
                  EtaPod=HOY + dt.timedelta(days=i + 20), FechaCreacion=HOY, Kilos=20000, CantidadBultos=100)
    insertar("OperacionesDocumentales", IdOperacion=op, Activo=1, AplicaSAG=1, AplicaSernapesca=1,
             EstadoDocumental=("PENDIENTE", "BORRADOR ENVIADO", "B/L APROBADO")[i % 3])
    insertar("OperacionesTerrestres", IdOperacion=op, Activo=1)

print("OK  datos base")

# Tarifa de cliente sin fecha de término: caso real que hacía caer la pantalla Tarifas
cli = consultar(con, "SELECT TOP 1 Id FROM dbo.clientes ORDER BY Id DESC")[0][0]
con.cursor().execute("INSERT INTO dbo.TarifasClientes (IdCliente, Concepto, PrecioPactado, Moneda, FechaInicioVigencia, "
                     "FechaFinVigencia, EsActiva, UsuarioCreador, EsServicioGratuito, AplicaIva) "
                     "VALUES (%s, 'TARIFA SIN FIN', 100, 'USD', GETDATE(), NULL, 1, 'PRUEBA', 0, 0)", (cli,))
con.commit()
for script in ("07_mas_operaciones_demo.sql", "09_documentos_demo.sql", "10_naves_demo.sql",
               "10_naves_demo.sql", "11_corregir_cliente_cero.sql", "11_corregir_cliente_cero.sql",
               "13_tarifas_sin_fecha_fin.sql", "13_tarifas_sin_fecha_fin.sql"):
    for cabeceras, filas in ejecutar_script(con, f"sql/{script}"):
        print("   ", cabeceras, filas[:8])

assert consultar(con, "SELECT COUNT(*) FROM clientes WHERE Id = 0")[0][0] == 0
assert consultar(con, "SELECT COUNT(*) FROM Usuarios WHERE Rol = 'Cliente' AND IdCliente > 0")[0][0] == 3
print("OK  empresa 0 corregida")
