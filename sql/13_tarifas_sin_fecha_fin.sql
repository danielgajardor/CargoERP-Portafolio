/*
 CargoERP-Portafolio | 13 | Tarifas de clientes sin fecha de termino

 La pantalla "Tarifas" (Comercial) se cae cuando una tarifa de cliente no tiene
 "fecha fin de vigencia", porque el programa siempre espera una fecha.

 Este script solo completa esa fecha en las tarifas que la tienen vacia
 (31 de diciembre del anio siguiente). No cambia precios ni otros datos.

 - Solo funciona en CargoPortafolio (se conecta sola a esa base).
 - Se puede ejecutar varias veces.
*/
USE CargoPortafolio;
GO
SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF DB_NAME() <> N'CargoPortafolio'
    THROW 51000, 'ERROR: este script solo puede ejecutarse en CargoPortafolio.', 1;

DECLARE @fin DATETIME = DATEFROMPARTS(YEAR(GETDATE()) + 1, 12, 31);
DECLARE @n INT;

UPDATE dbo.TarifasClientes SET FechaFinVigencia = @fin WHERE FechaFinVigencia IS NULL;
SET @n = @@ROWCOUNT;

PRINT CONCAT(N'Tarifas corregidas: ', @n);
SELECT COUNT(*) AS TarifasSinFechaFin FROM dbo.TarifasClientes WHERE FechaFinVigencia IS NULL;
