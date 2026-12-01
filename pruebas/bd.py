"""Utilidades de la prueba automática. Solo para la base desechable de GitHub Actions."""
import os
import re
import pymssql

BASE = "CargoPortafolio"


def conectar(base=BASE):
    con = pymssql.connect(server="localhost", port="1433", user="sa",
                          password=os.environ["SA_PASSWORD"], database=base,
                          autocommit=True, charset="UTF-8")
    cur = con.cursor()
    cur.execute("SET QUOTED_IDENTIFIER ON; SET ANSI_NULLS ON; SET ANSI_PADDING ON; "
                "SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON;")
    return con


def ejecutar_script(con, ruta):
    """Ejecuta un .sql separado por GO, igual que Visual Studio. Falla ante cualquier error."""
    datos = open(ruta, "rb").read()
    codificacion = "utf-16" if datos[:2] in (b"\xff\xfe", b"\xfe\xff") else "utf-8-sig"
    lotes = re.split(r"(?im)^\s*GO\s*$", datos.decode(codificacion))
    cur = con.cursor()
    resultados = []
    for n, lote in enumerate(lotes, 1):
        if not lote.strip():
            continue
        try:
            cur.execute(lote)
            while True:
                if cur.description:
                    resultados.append(([c[0] for c in cur.description], cur.fetchall()))
                if not cur.nextset():
                    break
        except Exception as e:
            raise SystemExit(f"ERROR en {ruta}, lote {n}: {e}")
    print(f"OK  {ruta}")
    return resultados


def consultar(con, sql, *args):
    cur = con.cursor()
    cur.execute(sql, args or None)
    return cur.fetchall()
