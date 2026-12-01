/*
 CargoERP-Portafolio | 12 | Columnas que deben aceptar datos vacios

 La base academica exigia datos que el programa no siempre envia. Por eso
 fallaban "Solicitar cotizacion" y "Solicitar reserva" (Cotizaciones.TipoCarga,
 Origen y Destino), y podian fallar otros guardados internos.

 - Solo funciona en CargoPortafolio (se conecta sola a esa base).
 - Solo permite dejar esas columnas vacias: no borra ni cambia datos.
 - Se puede ejecutar varias veces.
*/
USE CargoPortafolio;   -- se conecta sola a la base academica: no hace falta elegirla en ningun menu
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF DB_NAME() <> N'CargoPortafolio'
    THROW 51000, 'ERROR: este script solo puede ejecutarse en CargoPortafolio.', 1;

DECLARE @columnas TABLE (Tabla SYSNAME, Columna SYSNAME);
INSERT INTO @columnas (Tabla, Columna) VALUES
 (N'Cotizaciones', N'TipoCarga'), (N'Cotizaciones', N'Origen'), (N'Cotizaciones', N'Destino'),
 (N'ExtracostosOperacion', N'Moneda'),
 (N'finanzasoperacion', N'CostoGateManual'),
 (N'operaciones', N'ModalidadCertificado'),
 (N'TarifasClientes', N'IdCliente'), (N'TarifasClientes', N'Concepto'),
 (N'TarifasClientes', N'Moneda'), (N'TarifasClientes', N'UsuarioCreador'),
 (N'TarifasGate', N'FechaCreacion');

DECLARE @cambios NVARCHAR(MAX);

-- Cada columna conserva su mismo tipo, largo y orden de texto; solo pasa a admitir vacio.
SELECT @cambios = STRING_AGG(CAST(
    N'ALTER TABLE dbo.' + QUOTENAME(t.name) + N' ALTER COLUMN ' + QUOTENAME(c.name) + N' '
    + QUOTENAME(ty.name)
    + CASE
        WHEN ty.name IN (N'nvarchar', N'nchar')
            THEN N'(' + CASE WHEN c.max_length = -1 THEN N'MAX' ELSE CAST(c.max_length / 2 AS NVARCHAR(10)) END + N')'
        WHEN ty.name IN (N'varchar', N'char')
            THEN N'(' + CASE WHEN c.max_length = -1 THEN N'MAX' ELSE CAST(c.max_length AS NVARCHAR(10)) END + N')'
        WHEN ty.name IN (N'decimal', N'numeric')
            THEN N'(' + CAST(c.precision AS NVARCHAR(10)) + N',' + CAST(c.scale AS NVARCHAR(10)) + N')'
        ELSE N''
      END
    + ISNULL(N' COLLATE ' + c.collation_name, N'')
    + N' NULL;' AS NVARCHAR(MAX)), NCHAR(10))
FROM @columnas AS x
JOIN sys.tables AS t ON t.name = x.Tabla AND SCHEMA_NAME(t.schema_id) = N'dbo'
JOIN sys.columns AS c ON c.object_id = t.object_id AND c.name = x.Columna
JOIN sys.types AS ty ON ty.user_type_id = c.user_type_id
WHERE c.is_nullable = 0;

IF @cambios IS NULL
BEGIN
    PRINT N'Las columnas ya estaban corregidas.';
END
ELSE
BEGIN
    BEGIN TRANSACTION;
    EXEC sys.sp_executesql @cambios;
    COMMIT TRANSACTION;
    PRINT N'Columnas corregidas.';
END;

/* Resultado: todas deben mostrar AceptaVacio = 1 */
SELECT OBJECT_NAME(object_id) AS Tabla, name AS Columna, is_nullable AS AceptaVacio
FROM sys.columns
WHERE (object_id = OBJECT_ID(N'dbo.Cotizaciones') AND name IN (N'TipoCarga', N'Origen', N'Destino'))
   OR (object_id = OBJECT_ID(N'dbo.operaciones') AND name = N'ModalidadCertificado')
ORDER BY Tabla, Columna;
