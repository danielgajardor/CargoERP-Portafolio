"""Crea la base desechable con los mismos scripts de estructura que usa el proyecto."""
import time
from bd import BASE, conectar, ejecutar_script

for intento in range(60):
    try:
        maestro = conectar("master")
        break
    except Exception:
        time.sleep(3)
else:
    raise SystemExit("SQL Server no respondió")

maestro.cursor().execute(f"CREATE DATABASE {BASE}")
con = conectar()
for script in ("01_schema.sql", "05_actualizacion_noviembre.sql",
               "06_actualizacion_15_noviembre.sql", "08_actualizacion_01_dic_2026.sql",
               "12_columnas_opcionales.sql", "12_columnas_opcionales.sql"):
    ejecutar_script(con, f"sql/{script}")
