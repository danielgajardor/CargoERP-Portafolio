/*
 CargoERP-Portafolio | 10 | Naves y salidas FICTICIAS

 Carga naves de demostracion y sus salidas de las proximas 4 semanas, para que
 el cliente las vea en "Itinerarios" y pueda elegirlas en "Solicitar reserva".

 - Solo funciona en CargoPortafolio. Requiere los scripts 05, 06 y 08.
 - Usa las navieras y puertos que ya existen en tu base.
 - Solo AGREGA datos: no borra ni modifica salidas que hayas creado tu.
 - Se puede ejecutar varias veces. Antes de una presentacion ejecutalo de nuevo
   para completar las fechas futuras (las salidas pasadas dejan de mostrarse).
 - Al final muestra una revision (solo lectura) de las cuentas de cliente.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'CargoPortafolio'
    THROW 51000, 'ERROR: este script solo puede ejecutarse en CargoPortafolio.', 1;
IF COL_LENGTH(N'dbo.ItinerariosNaves', N'FechaExtraLate') IS NULL
    THROW 51001, 'ERROR: ejecuta primero los scripts 05, 06 y 08.', 1;

DECLARE @hoy DATE = CAST(GETDATE() AS DATE);
DECLARE @marca NVARCHAR(50) = N'DEMO_10';

BEGIN TRANSACTION;

/* ---------- 1. Navieras existentes (las mas usadas) ---------- */
DECLARE @navieras TABLE (n INT IDENTITY(1,1) PRIMARY KEY, Id INT NOT NULL);
INSERT INTO @navieras (Id)
SELECT TOP (4) n.Id
FROM dbo.navieras AS n
LEFT JOIN dbo.operaciones AS o ON o.IdNaviera = n.Id AND o.IsDeleted = 0
WHERE n.IsDeleted = 0 AND ISNULL(n.Activo, 1) = 1
GROUP BY n.Id
ORDER BY COUNT(o.Id) DESC, n.Id;

DECLARE @totalNavieras INT = (SELECT COUNT(*) FROM @navieras);
IF @totalNavieras = 0
    THROW 51002, 'ERROR: no hay navieras activas en la base.', 1;

/* ---------- 2. Naves ficticias ---------- */
DECLARE @naves TABLE (n INT PRIMARY KEY, Nombre NVARCHAR(100) NOT NULL, IdNaviera INT NULL);
INSERT INTO @naves (n, Nombre) VALUES
 (1, N'DEMO AURORA'), (2, N'DEMO PATAGONIA'), (3, N'DEMO ANDES'),    (4, N'DEMO PACIFICO'),
 (5, N'DEMO AUSTRAL'), (6, N'DEMO ATACAMA'),  (7, N'DEMO FIORDOS'),  (8, N'DEMO HORIZONTE');

UPDATE v SET IdNaviera = nv.Id
FROM @naves AS v
JOIN @navieras AS nv ON nv.n = ((v.n - 1) % @totalNavieras) + 1;

INSERT INTO dbo.naves (Nombre, IdNaviera, IsDeleted, FechaCreacion, UsuarioCreador, FechaModificacion, UsuarioModificador)
SELECT v.Nombre, v.IdNaviera, 0, GETDATE(), @marca, GETDATE(), @marca
FROM @naves AS v
WHERE NOT EXISTS (SELECT 1 FROM dbo.naves AS x WHERE x.Nombre = v.Nombre AND x.IsDeleted = 0);

-- Si la nave ya existia, la salida respeta la naviera que tiene en el catalogo.
UPDATE v SET IdNaviera = COALESCE(
    (SELECT TOP (1) x.IdNaviera FROM dbo.naves AS x
      WHERE x.Nombre = v.Nombre AND x.IsDeleted = 0 AND x.IdNaviera IS NOT NULL ORDER BY x.Id),
    v.IdNaviera)
FROM @naves AS v;

/* ---------- 3. Puertos (uno por nombre y pais, igual que la aplicacion) ---------- */
DECLARE @puertos TABLE (Id INT PRIMARY KEY, Nombre NVARCHAR(100), Pais NVARCHAR(50), Uso INT NOT NULL DEFAULT (0));
INSERT INTO @puertos (Id, Nombre, Pais)
SELECT MIN(p.Id), UPPER(LTRIM(RTRIM(p.NombrePuerto))), UPPER(LTRIM(RTRIM(p.Pais)))
FROM dbo.puertos AS p
WHERE p.Activo = 1 AND ISNULL(LTRIM(RTRIM(p.Pais)), N'') NOT IN (N'', N'OTROS')
GROUP BY UPPER(LTRIM(RTRIM(p.NombrePuerto))), UPPER(LTRIM(RTRIM(p.Pais)));

UPDATE u SET Uso = (
    SELECT COUNT(*)
    FROM dbo.operaciones AS o
    JOIN dbo.puertos AS p ON p.Id = o.IdPuertoOrigen OR p.Id = o.IdPuertoDestino
    WHERE o.IsDeleted = 0
      AND UPPER(LTRIM(RTRIM(p.NombrePuerto))) = u.Nombre
      AND UPPER(LTRIM(RTRIM(p.Pais))) = u.Pais)
FROM @puertos AS u;

/* ---------- 4. Rutas ---------- */
DECLARE @rutas TABLE (r INT IDENTITY(1,1) PRIMARY KEY, Pol INT NOT NULL, Pod INT NOT NULL);

-- Exportacion: principales puertos de Chile hacia principales destinos.
;WITH chile AS (
    SELECT TOP (3) Id FROM @puertos
    WHERE Pais = N'CHILE'
    ORDER BY Uso DESC,
        CASE WHEN Nombre COLLATE Latin1_General_CI_AI IN (N'SAN ANTONIO', N'VALPARAISO', N'CORONEL') THEN 0 ELSE 1 END, Id
), extranjeros AS (
    SELECT TOP (12) Id FROM @puertos
    WHERE Pais <> N'CHILE'
    ORDER BY Uso DESC,
        CASE WHEN Nombre COLLATE Latin1_General_CI_AI IN
            (N'CALLAO', N'SHANGHAI', N'HONG KONG', N'ROTTERDAM', N'LOS ANGELES', N'PHILADELPHIA',
             N'YOKOHAMA', N'BUSAN', N'SANTOS', N'CARTAGENA', N'HAMBURG', N'MANZANILLO') THEN 0 ELSE 1 END, Id
)
INSERT INTO @rutas (Pol, Pod)
SELECT c.Id, e.Id FROM chile AS c CROSS JOIN extranjeros AS e;

-- Rutas que ya usan las operaciones de la base (en cualquier sentido).
INSERT INTO @rutas (Pol, Pod)
SELECT TOP (20) a.Id, b.Id
FROM dbo.operaciones AS o
JOIN dbo.puertos AS po ON po.Id = o.IdPuertoOrigen
JOIN dbo.puertos AS pd ON pd.Id = o.IdPuertoDestino
JOIN @puertos AS a ON a.Nombre = UPPER(LTRIM(RTRIM(po.NombrePuerto))) AND a.Pais = UPPER(LTRIM(RTRIM(po.Pais)))
JOIN @puertos AS b ON b.Nombre = UPPER(LTRIM(RTRIM(pd.NombrePuerto))) AND b.Pais = UPPER(LTRIM(RTRIM(pd.Pais)))
WHERE o.IsDeleted = 0 AND a.Pais <> b.Pais
  AND NOT EXISTS (SELECT 1 FROM @rutas AS x WHERE x.Pol = a.Id AND x.Pod = b.Id)
GROUP BY a.Id, b.Id
ORDER BY COUNT(*) DESC, a.Id, b.Id;

-- Importacion: algunos origenes hacia el principal puerto de Chile.
;WITH chile AS (
    SELECT TOP (1) Id FROM @puertos
    WHERE Pais = N'CHILE'
    ORDER BY Uso DESC,
        CASE WHEN Nombre COLLATE Latin1_General_CI_AI = N'SAN ANTONIO' THEN 0 ELSE 1 END, Id
), extranjeros AS (
    SELECT TOP (6) Id FROM @puertos WHERE Pais <> N'CHILE' ORDER BY Uso DESC, Id
)
INSERT INTO @rutas (Pol, Pod)
SELECT e.Id, c.Id FROM extranjeros AS e CROSS JOIN chile AS c
WHERE NOT EXISTS (SELECT 1 FROM @rutas AS x WHERE x.Pol = e.Id AND x.Pod = c.Id);

IF NOT EXISTS (SELECT 1 FROM @rutas)
    THROW 51003, 'ERROR: faltan puertos activos de Chile y del extranjero (con pais).', 1;

/* ---------- 5. Una salida semanal por ruta durante 4 semanas ---------- */
;WITH semanas AS (
    SELECT s FROM (VALUES (0), (1), (2), (3)) AS v(s)
), salidas AS (
    SELECT r.Pol, r.Pod,
        DATEADD(DAY, 3 + (r.r % 5) + 7 * s.s, @hoy) AS Etd,
        ((r.r + s.s) % 8) + 1 AS nave,
        -- Dias de transito segun el pais del extremo que no es Chile.
        CASE
            WHEN x.Pais COLLATE Latin1_General_CI_AI IN (N'PERU', N'ECUADOR', N'COLOMBIA') THEN 8
            WHEN x.Pais COLLATE Latin1_General_CI_AI IN (N'BRASIL', N'ARGENTINA', N'URUGUAY') THEN 12
            WHEN x.Pais COLLATE Latin1_General_CI_AI IN (N'ESTADOS UNIDOS', N'EEUU', N'USA', N'CANADA', N'MEXICO') THEN 19
            WHEN x.Pais COLLATE Latin1_General_CI_AI IN
                (N'HOLANDA', N'PAISES BAJOS', N'ALEMANIA', N'BELGICA', N'ESPANA', N'ITALIA', N'FRANCIA', N'REINO UNIDO', N'INGLATERRA') THEN 29
            ELSE 32
        END AS dias
    FROM @rutas AS r
    CROSS JOIN semanas AS s
    JOIN @puertos AS a ON a.Id = r.Pol
    JOIN @puertos AS b ON b.Id = r.Pod
    CROSS APPLY (SELECT CASE WHEN a.Pais = N'CHILE' THEN b.Pais ELSE a.Pais END AS Pais) AS x
)
INSERT INTO dbo.ItinerariosNaves
    (IdNaviera, Nave, NumeroViaje, IdPuertoOrigen, IdPuertoDestino, Etd, Eta, HoraEtd, HoraEta,
     CorteDocumental, StackingInicioDry, StackingFinDry, StackingInicioReefer, StackingFinReefer,
     Observaciones, Activo, FechaCreacion, UsuarioCreador)
SELECT v.IdNaviera, v.Nombre, NULL, p.Pol, p.Pod, p.Etd, DATEADD(DAY, p.dias, p.Etd), '20:00', '08:00',
    DATEADD(HOUR, 18, CAST(DATEADD(DAY, -2, p.Etd) AS DATETIME)),
    DATEADD(HOUR, 8,  CAST(DATEADD(DAY, -5, p.Etd) AS DATETIME)),
    DATEADD(HOUR, 18, CAST(DATEADD(DAY, -1, p.Etd) AS DATETIME)),
    DATEADD(HOUR, 8,  CAST(DATEADD(DAY, -5, p.Etd) AS DATETIME)),
    DATEADD(HOUR, 18, CAST(DATEADD(DAY, -1, p.Etd) AS DATETIME)),
    N'Salida ficticia de demostracion', 1, GETDATE(), @marca
FROM salidas AS p
JOIN @naves AS v ON v.n = p.nave
WHERE NOT EXISTS (
    SELECT 1 FROM dbo.ItinerariosNaves AS i
    WHERE i.UsuarioCreador = @marca
      AND i.IdPuertoOrigen = p.Pol AND i.IdPuertoDestino = p.Pod
      AND i.Etd BETWEEN DATEADD(DAY, -3, p.Etd) AND DATEADD(DAY, 3, p.Etd));

DECLARE @nuevas INT = @@ROWCOUNT;

UPDATE dbo.ItinerariosNaves
SET NumeroViaje = CONCAT(N'D', Id, N'W')
WHERE UsuarioCreador = @marca AND NumeroViaje IS NULL;

COMMIT TRANSACTION;

PRINT CONCAT(N'Salidas nuevas: ', @nuevas);

/* ---------- 6. Resultado ---------- */
SELECT COUNT(*) AS SalidasDemoDisponibles, MIN(Etd) AS PrimeraSalida, MAX(Etd) AS UltimaSalida
FROM dbo.ItinerariosNaves
WHERE UsuarioCreador = @marca AND Activo = 1 AND Etd >= @hoy;

/* ---------- 7. Revision de cuentas de cliente (solo lectura) ---------- */
SELECT u.NombreCompleto AS Usuario, u.IdCliente, c.RazonSocial AS Empresa,
    (SELECT COUNT(*) FROM dbo.operaciones AS o WHERE o.IdCliente = u.IdCliente AND o.IsDeleted = 0) AS Operaciones
FROM dbo.Usuarios AS u
LEFT JOIN dbo.clientes AS c ON c.Id = u.IdCliente
WHERE u.Rol = 'Cliente'
ORDER BY u.NombreCompleto;
