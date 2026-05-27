# EbcTableDocSkill

[繁體中文說明](README.zh-TW.md)

A GitHub Copilot agent skill that generates and updates **HTML or Markdown documentation** for Microsoft SQL Server table schemas in .NET 8.0+ projects.

## What It Does

- Queries live MSSQL table metadata via `appsettings.json` connection strings
- Renders a schema document with columns, data types, nullability, defaults, PK flags, identity info, and descriptions
- Embeds a snapshot in the output file for **incremental comparison** — only rewrites when the schema changes
- Reports `server-only columns` (new columns not yet documented) and `document-only columns` (removed columns still in the doc)
- Supports offline rendering from a pre-collected metadata JSON file

## Requirements

| Requirement | Details |
|---|---|
| .NET SDK | 8.0 or later (the tool itself runs on .NET 8) |
| .NET 8.0+ projects | SDK-style `.csproj` + `appsettings.json` with `ConnectionStrings` |
| .NET Framework projects | `web.config` with `<connectionStrings>` section |
| Network | Access to the target SQL Server (for live mode) |

## Skill Location

```
.github/skills/mssql-table-doc/
├── SKILL.md                          # Skill definition (read by Copilot)
├── references/
│   └── table_metadata_query.sql      # SQL query used to read column metadata
└── scripts/
    └── MssqlTableDocTool/            # .NET 8 CLI tool that renders the doc
        ├── MssqlTableDocTool.csproj
        └── Program.cs
```

## Usage

### Live mode — .NET 8.0+ SDK projects (appsettings.json)

Run from the repository root:

```powershell
dotnet run --project .\.github\skills\mssql-table-doc\scripts\MssqlTableDocTool `
  -p:BaseOutputPath="$env:TEMP\mssql-table-doc-tool\bin\" `
  -p:BaseIntermediateOutputPath="$env:TEMP\mssql-table-doc-tool\obj\" `
  -- `
  --appsettings .\appsettings.json `
  --project-file .\YourProject.csproj `
  --connection DefaultConnection `
  --query .\.github\skills\mssql-table-doc\references\table_metadata_query.sql `
  --database MyDatabase `
  --schema dbo `
  --table MyTable `
  --output .\MyDatabase.dbo.MyTable.html `
  --format html
```

### Live mode — .NET Framework projects (web.config)

```powershell
dotnet run --project .\.github\skills\mssql-table-doc\scripts\MssqlTableDocTool `
  -p:BaseOutputPath="$env:TEMP\mssql-table-doc-tool\bin\" `
  -p:BaseIntermediateOutputPath="$env:TEMP\mssql-table-doc-tool\obj\" `
  -- `
  --webconfig .\web.config `
  --connection DefaultConnection `
  --query .\.github\skills\mssql-table-doc\references\table_metadata_query.sql `
  --database MyDatabase `
  --schema dbo `
  --table MyTable `
  --output .\MyDatabase.dbo.MyTable.html `
  --format html
```

Replace `.\web.config` with `.\web.Test.config` or `.\web.Release.config` as needed.

For Markdown output, change `--format markdown` and use a `.md` extension for `--output`.

### Offline mode (render from metadata JSON)

```powershell
dotnet run --project .\.github\skills\mssql-table-doc\scripts\MssqlTableDocTool `
  -p:BaseOutputPath="$env:TEMP\mssql-table-doc-tool\bin\" `
  -p:BaseIntermediateOutputPath="$env:TEMP\mssql-table-doc-tool\obj\" `
  -- `
  --metadata .\metadata.json `
  --project-file .\YourProject.csproj `
  --database MyDatabase `
  --schema dbo `
  --table MyTable `
  --output .\MyDatabase.dbo.MyTable.html `
  --format html
```

## Output

Each generated document includes:

- **Summary**: database, schema, table, column count, generation timestamp
- **Notes**: primary keys, identity columns, nullable columns, defaults, columns missing descriptions
- **Schema table**: column name · data type · nullable · default · description · notes
- **Embedded snapshot** (in an HTML/Markdown comment) used for future diff comparisons

## Snapshot Comparison

| Scenario | Behaviour |
|---|---|
| No existing file | First run — generates the full document |
| Snapshot matches server | Skips rewrite (use `--force` to override) |
| Schema changed | Regenerates and reports changed columns |
| Server has extra columns | Reports as `server-only columns` |
| Doc has extra columns | Reports as `document-only columns` |

## Using with GitHub Copilot

When this skill is installed, ask Copilot in your project:

> *"Generate documentation for the `dbo.MyTable` table in the `MyDatabase` database"*

Copilot will invoke this skill automatically, pick the correct connection string from `appsettings.json`, and produce the output file.
