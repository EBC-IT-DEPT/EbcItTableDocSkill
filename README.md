# EbcItTableDocSkill

[繁體中文說明](README.zh-TW.md)

A GitHub Copilot agent skill that generates and updates **HTML or Markdown documentation** for Microsoft SQL Server table schemas in .NET 8.0+ and .NET Framework projects.

## What It Does

- Queries live MSSQL table metadata via `appsettings.json` or `web.config` connection strings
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

## Installation

This repository uses the GitHub Copilot Skills `.github/skills/...` structure. To install it as a GitHub Copilot Skill:

```bash
npx skills add EBC-IT-DEPT/EbcItTableDocSkill@mssql-table-doc
```

> The repository must be public, and the target environment must have `npx` installed.

## Security Notes

This skill uses the target project's existing `appsettings*.json` or `web*.config` files to locate a named SQL Server connection string. The connection string is used only to open a database connection and query table schema metadata.

The skill does not print, copy, persist, or include connection strings in generated documentation. Do not paste raw connection strings into Copilot chat; store them in the project's normal configuration files or secret-management flow.

The bundled query reads SQL Server system metadata for one explicitly requested table. It does not read table data rows and does not support bulk documentation for an entire database.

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

## Using with GitHub Copilot

When this skill is installed, ask Copilot in your project:

> *"Generate documentation for the `dbo.MyTable` table in the `MyDatabase` database"*

Copilot will invoke this skill automatically, select the appropriate connection string from `appsettings.json` or `web.config`, and produce the output file.

This skill supports one table per request. It does not support generating documentation for all tables in a database; specify one schema and table name each time.

## Output Preview

Generated HTML documentation includes summary cards, important notes, and a column detail table:

![Output preview](docs/output-preview.svg)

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

## Updating the Skill

```bash
npx skills update mssql-table-doc
```
