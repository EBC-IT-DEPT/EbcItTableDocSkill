USE [$(DATABASE_NAME)];

DECLARE @schema_name sysname = N'$(SCHEMA_NAME)';
DECLARE @table_name sysname = N'$(TABLE_NAME)';

SELECT
    c.column_id AS ordinal,
    s.name AS schema_name,
    t.name AS table_name,
    c.name AS column_name,
    ty.name AS base_type,
    CASE
        WHEN ty.name IN (N'nvarchar', N'nchar') AND c.max_length > 0 THEN CONCAT(ty.name, N'(', c.max_length / 2, N')')
        WHEN ty.name IN (N'varchar', N'char', N'varbinary', N'binary') AND c.max_length > 0 THEN CONCAT(ty.name, N'(', c.max_length, N')')
        WHEN ty.name IN (N'varchar', N'nvarchar', N'varbinary') AND c.max_length = -1 THEN CONCAT(ty.name, N'(max)')
        WHEN ty.name IN (N'decimal', N'numeric') THEN CONCAT(ty.name, N'(', c.precision, N',', c.scale, N')')
        WHEN ty.name IN (N'datetime2', N'datetimeoffset', N'time') THEN CONCAT(ty.name, N'(', c.scale, N')')
        ELSE ty.name
    END AS data_type,
    c.max_length,
    c.precision,
    c.scale,
    CAST(c.is_nullable AS bit) AS nullable,
    CAST(c.is_identity AS bit) AS is_identity,
    ic.seed_value AS identity_seed,
    ic.increment_value AS identity_increment,
    dc.definition AS default_value,
    cc.definition AS computed_definition,
    CAST(CASE WHEN pk.column_id IS NULL THEN 0 ELSE 1 END AS bit) AS is_primary_key,
    CAST(ep.value AS nvarchar(4000)) AS description
FROM sys.tables AS t
JOIN sys.schemas AS s
    ON s.schema_id = t.schema_id
JOIN sys.columns AS c
    ON c.object_id = t.object_id
JOIN sys.types AS ty
    ON ty.user_type_id = c.user_type_id
LEFT JOIN sys.default_constraints AS dc
    ON dc.parent_object_id = c.object_id
   AND dc.parent_column_id = c.column_id
LEFT JOIN sys.identity_columns AS ic
    ON ic.object_id = c.object_id
   AND ic.column_id = c.column_id
LEFT JOIN sys.computed_columns AS cc
    ON cc.object_id = c.object_id
   AND cc.column_id = c.column_id
LEFT JOIN sys.extended_properties AS ep
    ON ep.major_id = c.object_id
   AND ep.minor_id = c.column_id
   AND ep.name = N'MS_Description'
OUTER APPLY (
    SELECT icu.column_id
    FROM sys.indexes AS i
    JOIN sys.index_columns AS icu
        ON icu.object_id = i.object_id
       AND icu.index_id = i.index_id
    WHERE i.object_id = t.object_id
      AND i.is_primary_key = 1
      AND icu.column_id = c.column_id
) AS pk
WHERE s.name = @schema_name
  AND t.name = @table_name
ORDER BY c.column_id;
