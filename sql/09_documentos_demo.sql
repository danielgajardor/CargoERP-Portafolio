/*
 CargoERP-Portafolio | 09 | Documentos FICTICIOS para probar el Portal de Clientes

 La sincronizacion no trae archivos reales (correcto). Este script asocia a las
 operaciones de la base ficticia los PDF de demostracion incluidos en
 wwwroot/uploads/documentos/demo, para poder verlos y descargarlos.

 - Solo funciona en CargoPortafolio.
 - Solo completa campos VACIOS: no pisa archivos que tu hayas subido.
 - Se puede ejecutar varias veces.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'CargoPortafolio'
    THROW 51000, 'ERROR: este script solo puede ejecutarse en CargoPortafolio.', 1;

DECLARE @base NVARCHAR(100) = N'/uploads/documentos/demo/';

BEGIN TRANSACTION;

UPDATE d SET
    EvidenciaMatriz      = COALESCE(NULLIF(d.EvidenciaMatriz, ''),      @base + N'matriz.pdf'),
    EvidenciaOrigen1     = COALESCE(NULLIF(d.EvidenciaOrigen1, ''),     @base + N'certificado-origen.pdf'),
    EvidenciaSanitario1  = COALESCE(NULLIF(d.EvidenciaSanitario1, ''),  @base + N'certificado-sanitario.pdf'),
    EvidenciaFito1       = CASE WHEN d.AplicaSag = 1
                                THEN COALESCE(NULLIF(d.EvidenciaFito1, ''), @base + N'certificado-fitosanitario.pdf')
                                ELSE d.EvidenciaFito1 END,
    EvidenciaCap1        = CASE WHEN d.AplicaSernapesca = 1
                                THEN COALESCE(NULLIF(d.EvidenciaCap1, ''), @base + N'certificado-captura.pdf')
                                ELSE d.EvidenciaCap1 END,
    RutaFactura          = COALESCE(NULLIF(d.RutaFactura, ''),          @base + N'factura.pdf'),
    RutaGuia             = COALESCE(NULLIF(d.RutaGuia, ''),             @base + N'guia-despacho.pdf'),
    RutaPacking          = COALESCE(NULLIF(d.RutaPacking, ''),          @base + N'packing-list.pdf'),
    RutaBL               = CASE WHEN d.EstadoDocumental IN (N'BORRADOR ENVIADO', N'B/L APROBADO')
                                THEN COALESCE(NULLIF(d.RutaBL, ''), @base + N'bl.pdf')
                                ELSE d.RutaBL END,
    RutaFullSet          = CASE WHEN d.EstadoDocumental = N'B/L APROBADO'
                                THEN COALESCE(NULLIF(d.RutaFullSet, ''), @base + N'full-set.zip')
                                ELSE d.RutaFullSet END
FROM dbo.OperacionesDocumentales AS d
JOIN dbo.operaciones AS o ON o.Id = d.IdOperacion
WHERE o.IsDeleted = 0;

PRINT CONCAT(N'Registros documentales revisados: ', @@ROWCOUNT);
COMMIT TRANSACTION;

/* Rutas antiguas que no son de demostracion: si ese archivo no existe en tu equipo,
   el portal lo mostrara como "aun no disponible". */
SELECT d.IdOperacion, o.NumeroBooking, d.EvidenciaOrigen1, d.EvidenciaSanitario1, d.EvidenciaMatriz
FROM dbo.OperacionesDocumentales d
JOIN dbo.operaciones o ON o.Id = d.IdOperacion
WHERE o.IsDeleted = 0
  AND (d.EvidenciaOrigen1 NOT LIKE N'/uploads/documentos/demo/%'
    OR d.EvidenciaSanitario1 NOT LIKE N'/uploads/documentos/demo/%'
    OR d.EvidenciaMatriz NOT LIKE N'/uploads/documentos/demo/%');
GO
