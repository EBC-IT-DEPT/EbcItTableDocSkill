---
name: mssql-table-doc
description: Generate or update HTML/Markdown documentation for Microsoft SQL Server table schemas in .NET projects using a bundled C#/.NET tool. Supports both .NET 8.0+ SDK-style projects (appsettings.json) and .NET Framework projects (web.config). Use when the user names a database/schema/table, wants MSSQL table column documentation, or needs a repeatable table schema report. Supports live metadata queries, snapshot comparison, and server-only/document-only column reporting.
---

# MSSQL Table Doc

## Requirements

- The machine must have .NET SDK 8.0 or later (the tool itself runs on .NET 8, regardless of the target project's framework).
- For **.NET 8.0+ SDK-style projects**: must have `appsettings.json` with a top-level `ConnectionStrings` object.
- For **.NET Framework projects**: must have a `web.config` file with a `<connectionStrings>` section.
- Network access to the target SQL Server is required for live mode.
- Never print full connection strings, passwords, API keys, or secrets.
- Never ask the user to paste a raw SQL Server connection string into chat. If no `appsettings*.json` or `web*.config` file with a usable connection string exists, do not run live mode.
- This skill supports one table per run only. If the user asks for all tables, every table, an entire database, or a wildcard table such as `*`, do not run the tool. Explain that bulk table documentation is not supported and ask the user to specify one schema/table.

## Workflow

1. Detect the target project type.
   - Locate the `.csproj` next to the selected config file, or use the `--project-file` argument.
   - Read `TargetFramework` or `TargetFrameworks` from the `.csproj`.
   - If every target is `net8.0` or higher (`net8.0`, `net9.0`, `net10.0`…) → **SDK mode** (use `appsettings.json`).
   - If any target is a .NET Framework moniker (`net48`, `net472`, etc.) or a `web.config` is present but no `.csproj` targets .NET 8+ → **Framework mode** (use `web.config`).
2. Identify the requested database, schema, table, output format, and output path.
   - Default schema to `dbo` when omitted.
   - Default output format to HTML when the user does not specify HTML or Markdown.
   - Default output path to `<database>.<schema>.<table>.html` in the repository root unless the user requests another path.
   - Require one explicit table name. Reject requests for all tables or wildcard table names.
3. Resolve the SQL Server connection string before querying live metadata.
   - If no suitable `appsettings*.json` or `web*.config` file exists, stop and explain that live mode cannot run without an existing project config file. Do not ask the user to paste a connection string. Suggest adding the connection string to the project's normal config file, or using offline metadata JSON if they already have exported metadata.

   **SDK mode (`appsettings.json`):**
   - First look for `appsettings.json` in the repository root. If missing, look for `appsettings.Development.json` or other `appsettings*.json` files.
   - Parse JSON and read the top-level `ConnectionStrings` object.
   - If more than one connection string exists, always stop and ask the user which connection string key to use before connecting. Show only key names and non-secret hints. Do not infer, default, or reuse example keys such as `DefaultConnection` unless the user explicitly named that key in the current request.
   - If exactly one exists, use it unless the user asked to choose.

   **Framework mode (`web.config`):**
   - Find all `web*.config` files in the project directory (e.g. `web.config`, `web.Test.config`, `web.Release.config`).
   - If more than one is found, ask the user which file to use (test or production).
   - Read the `<connectionStrings>` section from the selected file.
   - If more than one connection string key exists, always stop and ask the user which connection string key to use before connecting. Show only key names and non-secret hints. Do not infer, default, or reuse example keys such as `DefaultConnection` unless the user explicitly named that key in the current request.

4. Render with the bundled C#/.NET tool in `.github/skills/mssql-table-doc/scripts/MssqlTableDocTool`.
   - The agent must inspect the project and choose the correct arguments before invoking the tool; the tool validates explicit arguments but does not auto-discover config files or connection keys.
   - **SDK mode**: use `--appsettings`, `--connection`, `--query`, `--database`, `--schema`, `--table`, `--output`, `--format`.
     Omit `--project-file` when exactly one `.csproj` exists next to `appsettings.json`; pass it explicitly when there are zero or multiple `.csproj` files or when the user selected a specific project file.
   - **Framework mode**: use `--webconfig` instead of `--appsettings`. Do not pass `--project-file`.
   - Use `--metadata` only when rendering from previously collected metadata JSON; `--project-file` is then optional.
   - Use `--timeout-seconds` when live SQL metadata queries need more than the default 60 seconds.
   - The tool reads the existing output file automatically and reports whether it is a first run, unchanged, or changed.
5. Report the result to the user.
   - Include the output file path.
   - Include `server-only columns` and `document-only columns` if the tool reports either list.
   - If the tool reports `first-run`, explain that there was no existing snapshot to compare.

## Windows PowerShell Command — SDK mode (appsettings.json)

```powershell
dotnet run --project .\.github\skills\mssql-table-doc\scripts\MssqlTableDocTool `
  -p:BaseOutputPath="$env:TEMP\mssql-table-doc-tool\bin\" `
  -p:BaseIntermediateOutputPath="$env:TEMP\mssql-table-doc-tool\obj\" `
  -- `
  --appsettings .\appsettings.json `
  --connection DefaultConnection `
  --query .\.github\skills\mssql-table-doc\references\table_metadata_query.sql `
  --database MyDatabase `
  --schema dbo `
  --table MyTable `
  --output .\MyDatabase.dbo.MyTable.html `
  --format html
```

## Windows PowerShell Command — Framework mode (web.config)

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

For Markdown, set `--format markdown` and use a `.md` output path.

For offline rendering from metadata JSON:

```powershell
dotnet run --project .\.github\skills\mssql-table-doc\scripts\MssqlTableDocTool `
  -p:BaseOutputPath="$env:TEMP\mssql-table-doc-tool\bin\" `
  -p:BaseIntermediateOutputPath="$env:TEMP\mssql-table-doc-tool\obj\" `
  -- `
  --metadata .\metadata.json `
  --database MyDatabase `
  --schema dbo `
  --table MyTable `
  --output .\MyDatabase.dbo.MyTable.html `
  --format html
```

## Output Requirements

- Include a short summary listing database, schema, table, column count, and generation time.
- Include important notes: primary key, nullable columns, identity columns, defaults, and columns missing descriptions.
- Include a table with visible columns: column name, data type, nullable, default value, description, notes.
- Embed the source metadata snapshot in an HTML or Markdown comment so future runs can compare against it.
- Keep the visual layout readable in a browser for HTML output.

## Comparing Existing Docs

- If no existing file or no snapshot exists, treat as first run and generate a complete document.
- If a snapshot exists and matches live metadata, do not rewrite unless the user explicitly asks or `--force` is used.
- If live metadata differs, regenerate from live metadata and state the changed columns.
- If the server has columns missing from the document snapshot, list them as `server-only columns`.
- If the document snapshot has columns missing from the server, list them as `document-only columns`.
- Treat SQL Server as the source of truth.
