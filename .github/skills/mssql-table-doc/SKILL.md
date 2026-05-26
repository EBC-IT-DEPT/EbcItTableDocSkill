---
name: mssql-table-doc
description: Generate or update HTML/Markdown documentation for Microsoft SQL Server table schemas in .NET 8.0+ SDK-style projects using a bundled C#/.NET tool. Use when the user names a database/schema/table, wants MSSQL table column documentation, or needs a repeatable table schema report from appsettings.json ConnectionStrings. Supports live metadata queries, snapshot comparison, and server-only/document-only column reporting.
---

# MSSQL Table Doc

## Requirements

- Use this skill only in .NET 8.0+ SDK-style projects.
- Do not use this skill for .NET Framework, `netstandard*`, `netcoreapp*`, `net5.0`, `net6.0`, or `net7.0` projects.
- The repository must have an `appsettings.json` or another explicit appsettings file with a top-level `ConnectionStrings` object.
- The machine must have .NET SDK 8.0 or later and network access to the target SQL Server.
- Never print full connection strings, passwords, API keys, or secrets.

## Workflow

1. Verify the target project is a .NET 8.0+ SDK-style project.
   - Locate the `.csproj` next to the selected `appsettings.json`, unless the user provides a specific project file.
   - Read `TargetFramework` or `TargetFrameworks` with a structured XML parser.
   - Continue only when every target framework is `net8.0` or higher, such as `net8.0`, `net9.0`, or `net10.0`.
   - Stop and report the tool error for unsupported targets such as `.NET Framework` (`net48`, `net472`), `netstandard*`, `netcoreapp*`, `net5.0`, `net6.0`, or `net7.0`.
2. Identify the requested database, schema, table, output format, and output path.
   - Default schema to `dbo` when omitted.
   - Default output format to HTML when the user does not specify HTML or Markdown.
   - Default output path to `<database>.<schema>.<table>.html` in the repository root unless the user requests another path.
3. Resolve the SQL Server connection string before querying live metadata.
   - First look for `appsettings.json` in the repository root. If it is missing, look for obvious variants such as `appsettings.Development.json` or other `appsettings*.json` files.
   - Parse JSON with a structured parser and read the top-level `ConnectionStrings` object.
   - If more than one connection string exists, ask the user which connection string key to use before connecting. Show only key names and non-secret hints such as database/catalog or server host.
   - If exactly one connection string exists, use it unless the user explicitly asked to choose.
   - When the user names a connection key directly, use that key from `appsettings*.json` without asking again.
4. Render with the bundled C#/.NET tool in `.github/skills/mssql-table-doc/scripts/MssqlTableDocTool`.
   - Prefer live mode with `--appsettings`, `--project-file`, `--connection`, `--query`, `--database`, `--schema`, `--table`, `--output`, and `--format`.
   - Use `--metadata` only when rendering from previously collected metadata JSON instead of querying SQL Server; this mode must include `--project-file` so the .NET 8.0+ rule is still enforced.
   - The tool reads the existing output file automatically and reports whether it is a first run, unchanged, or changed.
5. Report the result to the user.
   - Include the output file path.
   - Include `server-only columns` and `document-only columns` if the tool reports either list.
   - If the tool reports `first-run`, explain that there was no existing snapshot to compare.

## Windows PowerShell Command

Run from the repository root. Replace values as needed:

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

For Markdown, set `--format markdown` and use a `.md` output path.

For offline rendering from metadata JSON:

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
