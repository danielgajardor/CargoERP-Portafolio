/*
 CargoERP-Portafolio | 11 | Corregir la empresa con numero 0

 En los datos de demostracion una empresa quedo con Id = 0. La aplicacion usa
 0 como "sin empresa", por eso esa cuenta ve sus operaciones pero no puede
 abrir documentos (ni usar Soporte o las notificaciones).

 Este script le asigna un numero nuevo y actualiza todo lo que apunta a ella.
 No se pierde informacion.

 - Solo funciona en CargoPortafolio.
 - Todo se hace en una transaccion: si algo falla, no cambia nada.
 - Se puede ejecutar varias veces.
 - Despues de ejecutarlo hay que cerrar sesion y volver a entrar.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF DB_NAME() <> N'CargoPortafolio'
    THROW 51000, 'ERROR: este script solo puede ejecutarse en CargoPortafolio.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.clientes WHERE Id = 0)
BEGIN
    PRINT N'No hay ninguna empresa con numero 0: no hay nada que corregir.';
END
ELSE
BEGIN
    BEGIN TRANSACTION;

    DECLARE @columnas NVARCHAR(MAX), @copiar NVARCHAR(MAX), @actualizar NVARCHAR(MAX), @nuevo INT;

    /* 1. Copia de la empresa con un numero nuevo */
    SELECT @columnas = STRING_AGG(CAST(QUOTENAME(name) AS NVARCHAR(MAX)), N', ')
    FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.clientes') AND is_identity = 0 AND is_computed = 0
      AND TYPE_NAME(system_type_id) <> N'timestamp';

    SET @copiar = N'INSERT INTO dbo.clientes (' + @columnas + N') SELECT ' + @columnas
        + N' FROM dbo.clientes WHERE Id = 0; SET @id = SCOPE_IDENTITY();';
    EXEC sys.sp_executesql @copiar, N'@id INT OUTPUT', @id = @nuevo OUTPUT;

    IF @nuevo IS NULL OR @nuevo <= 0
        THROW 51001, 'ERROR: no se pudo generar un numero nuevo para la empresa. No se cambio nada.', 1;

    /* 2. Todo lo que apunta a la empresa 0 pasa al numero nuevo */
    SELECT @actualizar = STRING_AGG(CAST(
            N'UPDATE ' + QUOTENAME(SCHEMA_NAME(t.schema_id)) + N'.' + QUOTENAME(t.name)
            + N' SET ' + QUOTENAME(c.name) + N' = @id WHERE ' + QUOTENAME(c.name) + N' = 0;'
        AS NVARCHAR(MAX)), NCHAR(10))
    FROM sys.columns AS c
    JOIN sys.tables AS t ON t.object_id = c.object_id
    WHERE t.object_id <> OBJECT_ID(N'dbo.clientes')
      AND c.is_computed = 0 AND TYPE_NAME(c.system_type_id) = N'int'
      AND (c.name IN (N'IdCliente', N'IdClienteCreado')
           OR EXISTS (SELECT 1 FROM sys.foreign_key_columns AS f
                      WHERE f.parent_object_id = c.object_id AND f.parent_column_id = c.column_id
                        AND f.referenced_object_id = OBJECT_ID(N'dbo.clientes')));

    EXEC sys.sp_executesql @actualizar, N'@id INT', @id = @nuevo;

    /* 3. Se elimina el registro antiguo (ya nada apunta a el) */
    DELETE FROM dbo.clientes WHERE Id = 0;

    COMMIT TRANSACTION;
    PRINT CONCAT(N'Corregido: la empresa ahora tiene el numero ', @nuevo, N'.');
END;

/* ---------- Resultado: cuentas de cliente ---------- */
SELECT u.NombreCompleto AS Usuario, u.IdCliente, c.RazonSocial AS Empresa,
    (SELECT COUNT(*) FROM dbo.operaciones AS o WHERE o.IdCliente = u.IdCliente AND o.IsDeleted = 0) AS Operaciones
FROM dbo.Usuarios AS u
LEFT JOIN dbo.clientes AS c ON c.Id = u.IdCliente
WHERE u.Rol = 'Cliente'
ORDER BY u.NombreCompleto;

/* ---------- Revision (solo lectura): otras tablas que tengan un registro numero 0 ---------- */
DECLARE @revision NVARCHAR(MAX);
SELECT @revision = STRING_AGG(CAST(
        N'SELECT N''' + REPLACE(t.name, N'''', N'''''') + N''' AS TablaConNumeroCero WHERE EXISTS (SELECT 1 FROM '
        + QUOTENAME(SCHEMA_NAME(t.schema_id)) + N'.' + QUOTENAME(t.name) + N' WHERE Id = 0)'
    AS NVARCHAR(MAX)), N' UNION ALL ')
FROM sys.identity_columns AS c
JOIN sys.tables AS t ON t.object_id = c.object_id
WHERE c.name = N'Id' AND TYPE_NAME(c.system_type_id) = N'int';

EXEC sys.sp_executesql @revision;
