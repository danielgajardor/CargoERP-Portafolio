/*
 CargoERP-Portafolio | Migracion academica 08 | 2026-12-01
 Referencia: ATILSON real, commit 68effe900096754cfbad2279430759537817e0b9

 Solo cambia la ESTRUCTURA de la BD ficticia CargoPortafolio, sin sustituir
 sus usuarios, clientes, operaciones, pagos, documentos ni datos de demostracion.
 Incluye ajustes 17, 18, 19, 20 y 26 de noviembre de 2026 que faltaban en
 el esquema academico posterior al script 06.

 PRECONDICION: CargoPortafolio ya inicializada con los scripts 01 a 06.
 HACER RESPALDO antes de ejecutar. Se puede volver a ejecutar.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'CargoPortafolio'
    THROW 51000, 'ERROR: esta migracion solo puede ejecutarse en CargoPortafolio.', 1;
IF OBJECT_ID(N'dbo.operaciones', N'U') IS NULL
 OR OBJECT_ID(N'dbo.OperacionesDocumentales', N'U') IS NULL
 OR OBJECT_ID(N'dbo.Usuarios', N'U') IS NULL
 OR OBJECT_ID(N'dbo.ChatMensajes', N'U') IS NULL
 OR OBJECT_ID(N'dbo.ChatConversaciones', N'U') IS NULL
 OR OBJECT_ID(N'dbo.ItinerariosNaves', N'U') IS NULL
    THROW 51001, 'Faltan tablas base. Ejecutar primero scripts academicos 01 a 06.', 1;
GO
BEGIN TRY
 BEGIN TRANSACTION;

 /* 17-18 nov: itinerarios, transporte, tarifario y agencia */
 IF COL_LENGTH(N'dbo.ItinerariosNaves', N'FechaLate') IS NULL
    ALTER TABLE dbo.ItinerariosNaves ADD FechaLate DATETIME2 NULL;
 IF COL_LENGTH(N'dbo.ItinerariosNaves', N'FechaExtraLate') IS NULL
    ALTER TABLE dbo.ItinerariosNaves ADD FechaExtraLate DATETIME2 NULL;
 IF COL_LENGTH(N'dbo.AgenciasAduana', N'AgenteAduana') IS NULL
    ALTER TABLE dbo.AgenciasAduana ADD AgenteAduana NVARCHAR(150) NULL;
 IF COL_LENGTH(N'dbo.operaciones', N'Tara') IS NULL
    ALTER TABLE dbo.operaciones ADD Tara DECIMAL(10, 2) NULL;
 IF COL_LENGTH(N'dbo.TarifasMaritimas', N'TipoDiasLibresDestino') IS NULL
    ALTER TABLE dbo.TarifasMaritimas ADD TipoDiasLibresDestino NVARCHAR(20) NULL;
 IF COL_LENGTH(N'dbo.TarifasClientes', N'TipoDiasLibresDestino') IS NULL
    ALTER TABLE dbo.TarifasClientes ADD TipoDiasLibresDestino NVARCHAR(20) NULL;
 IF COL_LENGTH(N'dbo.operaciones', N'FotoTara') IS NULL
    ALTER TABLE dbo.operaciones ADD FotoTara NVARCHAR(500) NULL;
 IF COL_LENGTH(N'dbo.unidadestecnicas', N'FotoTara') IS NULL
    ALTER TABLE dbo.unidadestecnicas ADD FotoTara NVARCHAR(500) NULL;

 /* 19 nov: presencia del equipo */
 IF OBJECT_ID(N'dbo.PresenciaUsuarios', N'U') IS NULL
 BEGIN
    CREATE TABLE dbo.PresenciaUsuarios (
       IdUsuario INT NOT NULL CONSTRAINT PK_PresenciaUsuarios PRIMARY KEY,
       UltimaActividad DATETIME2 NOT NULL,
       CONSTRAINT FK_PresenciaUsuarios_Usuarios FOREIGN KEY (IdUsuario) REFERENCES dbo.Usuarios(Id)
    );
    CREATE INDEX IX_PresenciaUsuarios_UltimaActividad ON dbo.PresenciaUsuarios(UltimaActividad);
 END;

 /* 19 nov: chat avanzado */
 IF COL_LENGTH(N'dbo.ChatConversaciones', N'FotoGrupoArchivo') IS NULL
    ALTER TABLE dbo.ChatConversaciones ADD FotoGrupoArchivo NVARCHAR(100) NULL;
 IF COL_LENGTH(N'dbo.ChatMensajes', N'IdRespuesta') IS NULL
    ALTER TABLE dbo.ChatMensajes ADD IdRespuesta INT NULL;
 IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_ChatMensajes_Respuesta')
    ALTER TABLE dbo.ChatMensajes ADD CONSTRAINT FK_ChatMensajes_Respuesta
      FOREIGN KEY (IdRespuesta) REFERENCES dbo.ChatMensajes(Id) ON DELETE NO ACTION;
 IF OBJECT_ID(N'dbo.ChatArchivos', N'U') IS NULL
 BEGIN
    CREATE TABLE dbo.ChatArchivos (
      Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ChatArchivos PRIMARY KEY,
      IdMensaje INT NOT NULL,
      NombreOriginal NVARCHAR(240) NOT NULL,
      NombreInterno NVARCHAR(100) NOT NULL,
      Mime NVARCHAR(60) NOT NULL,
      TamanoBytes BIGINT NOT NULL,
      FechaSubida DATETIME2 NOT NULL DEFAULT SYSDATETIME(),
      CONSTRAINT FK_ChatArchivos_Mensaje FOREIGN KEY (IdMensaje) REFERENCES dbo.ChatMensajes(Id)
    );
    CREATE UNIQUE INDEX UX_ChatArchivos_Mensaje ON dbo.ChatArchivos(IdMensaje);
 END;
 IF OBJECT_ID(N'dbo.ChatReacciones', N'U') IS NULL
 BEGIN
    CREATE TABLE dbo.ChatReacciones (
      Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ChatReacciones PRIMARY KEY,
      IdMensaje INT NOT NULL,
      IdUsuario INT NOT NULL,
      Emoji NVARCHAR(16) NOT NULL,
      CONSTRAINT FK_ChatReacciones_Mensaje FOREIGN KEY (IdMensaje) REFERENCES dbo.ChatMensajes(Id),
      CONSTRAINT FK_ChatReacciones_Usuario FOREIGN KEY (IdUsuario) REFERENCES dbo.Usuarios(Id)
    );
    CREATE UNIQUE INDEX UX_ChatReacciones_Unica ON dbo.ChatReacciones(IdMensaje, IdUsuario, Emoji);
 END;

 /* 19 nov: aprobaciones y multiples respaldos documentales */
 IF COL_LENGTH(N'dbo.OperacionesDocumentales', N'OrigenAutovisativo') IS NULL
    ALTER TABLE dbo.OperacionesDocumentales ADD OrigenAutovisativo BIT NOT NULL
      CONSTRAINT DF_OperacionesDocumentales_OrigenAutovisativo DEFAULT (0) WITH VALUES;
 IF OBJECT_ID(N'dbo.DocumentosAdicionalesOperacion', N'U') IS NULL
 BEGIN
    CREATE TABLE dbo.DocumentosAdicionalesOperacion (
       Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_DocumentosAdicionalesOperacion PRIMARY KEY,
       IdOperacion INT NOT NULL,
       IdUnidadTecnica INT NULL,
       ClaveDocumento VARCHAR(30) NOT NULL,
       Numero NVARCHAR(100) NOT NULL,
       RutaArchivo NVARCHAR(400) NOT NULL,
       NombreOriginal NVARCHAR(240) NOT NULL,
       FechaRegistro DATETIME2 NOT NULL CONSTRAINT DF_DocumentosAdicionalesOperacion_Fecha DEFAULT(SYSDATETIME()),
       UsuarioRegistro NVARCHAR(150) NOT NULL,
       CONSTRAINT FK_DocumentosAdicionalesOperacion_Operacion FOREIGN KEY (IdOperacion) REFERENCES dbo.operaciones(Id)
    );
    CREATE INDEX IX_DocumentosAdicionalesOperacion_Busqueda
      ON dbo.DocumentosAdicionalesOperacion(IdOperacion, IdUnidadTecnica, ClaveDocumento);
 END;
 IF COL_LENGTH(N'dbo.DocumentosAdicionalesOperacion', N'SlotDocumento') IS NULL
    ALTER TABLE dbo.DocumentosAdicionalesOperacion ADD SlotDocumento INT NOT NULL
      CONSTRAINT DF_DocumentosAdicionalesOperacion_Slot DEFAULT(1) WITH VALUES;
 IF COL_LENGTH(N'dbo.OperacionesDocumentales', N'EstadoRevisionSanitario') IS NULL
    ALTER TABLE dbo.OperacionesDocumentales ADD EstadoRevisionSanitario VARCHAR(20) NULL;
 IF COL_LENGTH(N'dbo.OperacionesDocumentales', N'EstadoRevisionCaptura') IS NULL
    ALTER TABLE dbo.OperacionesDocumentales ADD EstadoRevisionCaptura VARCHAR(20) NULL;
 IF OBJECT_ID(N'dbo.RevisionesCertificadosCliente', N'U') IS NULL
 BEGIN
    CREATE TABLE dbo.RevisionesCertificadosCliente (
       Token UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
       IdOperacion INT NOT NULL,
       IdUnidadTecnica INT NULL,
       Tipo VARCHAR(10) NOT NULL,
       SlotDocumento INT NOT NULL,
       CorreoDestino NVARCHAR(260) NOT NULL,
       RutaArchivo NVARCHAR(400) NOT NULL,
       Estado VARCHAR(20) NOT NULL,
       FechaEnvio DATETIME2 NOT NULL,
       FechaExpiracion DATETIME2 NOT NULL,
       FechaRespuesta DATETIME2 NULL,
       Comentarios NVARCHAR(2000) NULL,
       CONSTRAINT FK_RevCert_Operacion FOREIGN KEY (IdOperacion) REFERENCES dbo.operaciones(Id)
    );
    CREATE INDEX IX_RevCert_Operacion ON dbo.RevisionesCertificadosCliente(IdOperacion, Tipo, FechaEnvio DESC);
 END;

 /* 20 nov: una nave puede asociarse con varias navieras */
 IF OBJECT_ID(N'dbo.NavesNavieras', N'U') IS NULL
 BEGIN
    CREATE TABLE dbo.NavesNavieras (
       Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_NavesNavieras PRIMARY KEY,
       IdNave INT NOT NULL,
       IdNaviera INT NOT NULL,
       FechaCreacion DATETIME2 NOT NULL CONSTRAINT DF_NavesNavieras_Fecha DEFAULT SYSDATETIME(),
       UsuarioCreador NVARCHAR(100) NULL,
       CONSTRAINT FK_NavesNavieras_Nave FOREIGN KEY (IdNave) REFERENCES dbo.naves(Id),
       CONSTRAINT FK_NavesNavieras_Naviera FOREIGN KEY (IdNaviera) REFERENCES dbo.navieras(Id)
    );
    CREATE UNIQUE INDEX UX_NavesNavieras ON dbo.NavesNavieras(IdNave, IdNaviera);
    CREATE INDEX IX_NavesNavieras_Naviera ON dbo.NavesNavieras(IdNaviera);
 END;

 /* 26 nov / 01 dic: panel de notas de Operaciones y Documental */
 IF OBJECT_ID(N'dbo.NotasInternasOperacion', N'U') IS NULL
 BEGIN
    CREATE TABLE dbo.NotasInternasOperacion (
       Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_NotasInternasOperacion PRIMARY KEY,
       IdOperacion INT NOT NULL,
       IdUnidadTecnica INT NULL,
       Categoria NVARCHAR(25) NOT NULL CONSTRAINT DF_Nota_Categoria DEFAULT(N'general'),
       Titulo NVARCHAR(90) NOT NULL CONSTRAINT DF_Nota_Titulo DEFAULT(N''),
       Texto NVARCHAR(1500) NOT NULL,
       Color NVARCHAR(20) NOT NULL CONSTRAINT DF_Nota_Color DEFAULT(N'amarillo'),
       Autor NVARCHAR(150) NOT NULL,
       Editor NVARCHAR(150) NULL,
       Fijada BIT NOT NULL CONSTRAINT DF_Nota_Fijada DEFAULT(0),
       Archivada BIT NOT NULL CONSTRAINT DF_Nota_Archivada DEFAULT(0),
       CreadaUtc DATETIME2(3) NOT NULL CONSTRAINT DF_Nota_CreadaUtc DEFAULT(SYSUTCDATETIME()),
       EditadaUtc DATETIME2(3) NULL
    );
    CREATE INDEX IX_NotasInternasOperacion_Operacion
      ON dbo.NotasInternasOperacion(IdOperacion, IdUnidadTecnica, Archivada, Fijada, CreadaUtc DESC);
 END;

 /* Actualizacion de etiquetas de finanzas usando exclusivamente datos demo */
 UPDATE dbo.TransaccionesFinancieras
    SET Concepto = N'Servicio de Embarque' + SUBSTRING(Concepto, LEN(N'Honorarios Agencia de Aduanas') + 1, 4000)
  WHERE Concepto LIKE N'Honorarios Agencia de Aduanas%';
 UPDATE dbo.TransaccionesFinancieras
    SET Concepto = N'Honorarios Agente de Aduana' + SUBSTRING(Concepto, LEN(N'Legalización / Emisión DUS') + 1, 4000)
  WHERE Concepto LIKE N'Legalización / Emisión DUS%';

 COMMIT TRANSACTION;
 PRINT N'OK: Migracion academica 08 aplicada a CargoPortafolio.';
END TRY
BEGIN CATCH
 IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
 THROW;
END CATCH;
GO

/* Verificacion: estas tablas y columnas deben existir, sin modificar datos */
SELECT t.name AS Tabla, c.name AS Columna
FROM sys.tables AS t
JOIN sys.columns AS c ON c.object_id=t.object_id
WHERE (t.name=N'OperacionesDocumentales' AND c.name IN (N'EstadoRevisionSanitario', N'EstadoRevisionCaptura', N'OrigenAutovisativo'))
   OR (t.name=N'operaciones' AND c.name IN (N'Tara',N'FotoTara'))
ORDER BY t.name, c.name;
SELECT name AS TablaNueva FROM sys.tables
WHERE name IN (N'NotasInternasOperacion',N'PresenciaUsuarios',N'ChatArchivos',N'ChatReacciones',
               N'DocumentosAdicionalesOperacion',N'RevisionesCertificadosCliente',N'NavesNavieras')
ORDER BY name;
GO
