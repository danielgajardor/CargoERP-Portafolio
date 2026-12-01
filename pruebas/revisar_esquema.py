"""Compara lo que el programa espera (modelo EF Core) con las tablas reales de la base."""
import re
import sys
from bd import conectar, consultar

modelo = open(sys.argv[1], encoding="utf-8-sig").read()
esperado = {}
for tabla, cuerpo in re.findall(r"CREATE TABLE \[(?:dbo\]\.\[)?([^\]]+)\] \((.*?)\n\);", modelo, re.S):
    cols = {}
    for linea in cuerpo.split("\n"):
        m = re.match(r"\s*\[([^\]]+)\] ([a-z0-9]+)(\([^)]*\))? (.*)", linea)
        if m:
            cols[m[1].lower()] = (m[1], m[2], "NOT NULL" not in m[4], "DEFAULT" in m[4])
    esperado[tabla.lower()] = (tabla, cols)

con = conectar()
real = {}
for t, c, tipo, nulo, defecto, identidad, calculada in consultar(con, """
    SELECT t.name, c.name, ty.name, c.is_nullable, c.default_object_id, c.is_identity, c.is_computed
    FROM sys.tables t JOIN sys.columns c ON c.object_id = t.object_id
    JOIN sys.types ty ON ty.user_type_id = c.user_type_id"""):
    real.setdefault(t.lower(), {})[c.lower()] = (c, tipo, bool(nulo), defecto != 0, bool(identidad), bool(calculada))

FAMILIAS = [{"nvarchar", "varchar", "nchar", "char", "ntext", "text"},
            {"datetime", "datetime2", "smalldatetime"}, {"decimal", "numeric", "money"}]


def mismo_tipo(a, b):
    return a == b or any(a in f and b in f for f in FAMILIAS)


problemas = []
avisos = []
for clave, (tabla, cols) in sorted(esperado.items()):
    if clave not in real:
        problemas.append(f"FALTA_TABLA {tabla}")
        continue
    for k, (col, tipo, nulo, defecto) in cols.items():
        if k not in real[clave]:
            problemas.append(f"FALTA_COLUMNA {tabla}.{col} {tipo}")
            continue
        _, rtipo, rnulo, rdef, rident, _ = real[clave][k]
        if nulo and not rnulo:
            problemas.append(f"EXIGE_DATO {tabla}.{col} ({rtipo}) el programa puede enviarlo vacío")
        if rnulo and not nulo:
            n = consultar(con, f"SELECT COUNT(*) FROM [{tabla}] WHERE [{col}] IS NULL")[0][0]
            avisos.append(f"ADMITE_VACIO {tabla}.{col} ({rtipo}) filas vacías en la prueba: {n}")
        if not mismo_tipo(tipo, rtipo):
            problemas.append(f"TIPO {tabla}.{col} programa={tipo} base={rtipo}")
    for k, (col, rtipo, rnulo, rdef, rident, calc) in real[clave].items():
        if k not in cols and not rnulo and not rdef and not rident and not calc:
            problemas.append(f"SIN_VALOR {tabla}.{col} ({rtipo}) obligatorio y el programa no lo conoce")

print(f"Tablas del programa revisadas: {len(esperado)}")
for p in problemas + avisos:
    print(p)
print(f"Diferencias: {len(problemas)}")
if "--estricto" in sys.argv and problemas:
    sys.exit(1)
