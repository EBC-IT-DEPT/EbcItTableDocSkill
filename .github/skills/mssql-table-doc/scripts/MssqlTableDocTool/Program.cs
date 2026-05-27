using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Data.SqlClient;

const string SnapshotPrefix = "mssql-table-doc snapshot:";

try
{
    var options = ParseArgs(args);
    if (options.ContainsKey("help") || args.Length == 0)
    {
        PrintUsage();
        return;
    }

    var schema = Get(options, "schema", "dbo");
    var table = Require(options, "table");
    var format = Get(options, "format", "html").ToLowerInvariant();
    var outputPath = Require(options, "output");
    var database = Get(options, "database", "");
    var force = options.ContainsKey("force");
    var timeoutSeconds = GetInt(options, "timeout-seconds", 60);

    if (format is not ("html" or "markdown"))
    {
        throw new ArgumentException("--format must be html or markdown");
    }
    if (IsAllTablesRequest(table))
    {
        throw new ArgumentException(
            "Generating documentation for all tables is not supported. "
            + "Run the tool once per table and pass a specific --table value.");
    }
    if (timeoutSeconds <= 0)
    {
        throw new ArgumentException("--timeout-seconds must be greater than 0");
    }

    List<ColumnInfo> rows;
    if (options.TryGetValue("metadata", out var metadataPath))
    {
        // --project-file is optional: validate only when explicitly provided
        if (options.TryGetValue("project-file", out var pf) && !string.IsNullOrWhiteSpace(pf))
        {
            ValidateDotNet8Project("", pf);
        }
        rows = LoadMetadata(metadataPath);
    }
    else if (options.TryGetValue("webconfig", out var webconfigPath))
    {
        // .NET Framework path — reads connection string from web.config XML
        var connectionKey = Require(options, "connection");
        var queryPath = Require(options, "query");
        var connectionString = ReadConnectionStringFromWebConfig(webconfigPath, connectionKey);
        if (string.IsNullOrWhiteSpace(database))
        {
            database = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        }
        if (string.IsNullOrWhiteSpace(database))
        {
            throw new ArgumentException("--database is required when the connection string has no Initial Catalog/Database");
        }
        rows = await QueryMetadata(connectionString, queryPath, database, schema, table, timeoutSeconds);
    }
    else
    {
        var appsettingsPath = Require(options, "appsettings");
        var connectionKey = Require(options, "connection");
        var queryPath = Require(options, "query");
        ValidateDotNet8Project(appsettingsPath, Get(options, "project-file", ""));
        var connectionString = ReadConnectionString(appsettingsPath, connectionKey);
        if (string.IsNullOrWhiteSpace(database))
        {
            database = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        }
        if (string.IsNullOrWhiteSpace(database))
        {
            throw new ArgumentException("--database is required when the connection string has no Initial Catalog/Database");
        }
        rows = await QueryMetadata(connectionString, queryPath, database, schema, table, timeoutSeconds);
    }

    rows = rows.OrderBy(row => row.Ordinal).ToList();
    if (rows.Count == 0)
    {
        throw new InvalidOperationException(
            $"No columns found for {database}.{schema}.{table}. "
            + "Verify the database, schema, table name, connection string, and SQL Server permissions.");
    }

    if (string.IsNullOrWhiteSpace(database))
    {
        database = Get(options, "database", "UNKNOWN");
    }

    var oldSnapshot = ExtractSnapshot(outputPath);
    var newSnapshot = new Snapshot(database, schema, table, rows);
    var (status, changes) = CompareSnapshots(oldSnapshot, newSnapshot);
    var (serverOnly, documentOnly) = ColumnPresenceDiff(oldSnapshot, newSnapshot);

    if (status == "unchanged" && !force)
    {
        Console.WriteLine("unchanged: existing document snapshot matches server metadata");
        return;
    }

    var rendered = format == "markdown"
        ? RenderMarkdown(newSnapshot)
        : RenderHtml(newSnapshot);

    EnsureOutputDirectory(outputPath);
    File.WriteAllText(outputPath, rendered, Encoding.UTF8);
    Console.WriteLine($"{status}: wrote {outputPath}");
    PrintList("server-only columns:", serverOnly);
    PrintList("document-only columns:", documentOnly);

    var otherChanges = changes
        .Where(change => !change.StartsWith("added column: ", StringComparison.Ordinal)
                      && !change.StartsWith("removed column: ", StringComparison.Ordinal))
        .ToList();
    PrintList("changed column attributes:", otherChanges.Take(50).ToList());
    if (otherChanges.Count > 50)
    {
        Console.WriteLine($"- ... {otherChanges.Count - 50} more changes");
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine($"error: {ex.Message}");
    Environment.ExitCode = 1;
}

static Dictionary<string, string> ParseArgs(string[] args)
{
    var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i < args.Length; i++)
    {
        var arg = args[i];
        if (!arg.StartsWith("--", StringComparison.Ordinal))
        {
            throw new ArgumentException($"Unexpected argument: {arg}");
        }
        var name = arg[2..];
        if (name is "force" or "help")
        {
            result[name] = "true";
            continue;
        }
        if (i + 1 >= args.Length)
        {
            throw new ArgumentException($"Missing value for {arg}");
        }
        result[name] = args[++i];
    }
    return result;
}

static string Require(Dictionary<string, string> options, string name)
{
    if (!options.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value))
    {
        throw new ArgumentException($"--{name} is required");
    }
    return value;
}

static string Get(Dictionary<string, string> options, string name, string fallback)
{
    return options.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value)
        ? value
        : fallback;
}

static int GetInt(Dictionary<string, string> options, string name, int fallback)
{
    if (!options.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value))
    {
        return fallback;
    }
    if (!int.TryParse(value, out var parsed))
    {
        throw new ArgumentException($"--{name} must be an integer");
    }
    return parsed;
}

static bool IsAllTablesRequest(string table)
{
    var normalized = table.Trim().ToLowerInvariant();
    return normalized is "*" or "all" or "all-tables" or "all_tables" or "所有資料表" or "全部資料表";
}

static string ReadConnectionString(string appsettingsPath, string connectionKey)
{
    using var doc = JsonDocument.Parse(File.ReadAllText(appsettingsPath));
    if (!doc.RootElement.TryGetProperty("ConnectionStrings", out var connectionStrings)
        || !connectionStrings.TryGetProperty(connectionKey, out var value))
    {
        throw new ArgumentException($"ConnectionStrings key not found: {connectionKey}");
    }
    return value.GetString() ?? "";
}

static string ReadConnectionStringFromWebConfig(string webConfigPath, string connectionKey)
{
    var doc = XDocument.Load(webConfigPath);
    var entry = doc
        .Descendants("connectionStrings")
        .FirstOrDefault()
        ?.Elements("add")
        .FirstOrDefault(el =>
            string.Equals(el.Attribute("name")?.Value, connectionKey, StringComparison.OrdinalIgnoreCase));
    if (entry == null)
    {
        throw new ArgumentException($"connectionStrings key not found in web.config: {connectionKey}");
    }
    return entry.Attribute("connectionString")?.Value
        ?? throw new ArgumentException($"connectionString attribute is empty for key: {connectionKey}");
}

static void ValidateDotNet8Project(string appsettingsPath, string projectFile)
{
    var csprojPath = ResolveProjectFile(appsettingsPath, projectFile);
    var doc = XDocument.Load(csprojPath);
    var frameworks = doc
        .Descendants()
        .Where(element => element.Name.LocalName is "TargetFramework" or "TargetFrameworks")
        .SelectMany(element => (element.Value ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        .Where(value => !string.IsNullOrWhiteSpace(value))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    if (frameworks.Count == 0)
    {
        throw new InvalidOperationException($"Project file has no TargetFramework/TargetFrameworks: {csprojPath}");
    }

    var invalid = frameworks.Where(framework => !IsNet8OrHigher(framework)).ToList();
    if (invalid.Count > 0)
    {
        throw new InvalidOperationException(
            "mssql-table-doc requires a .NET 8.0+ SDK-style project. "
            + $"Unsupported target framework(s) in {csprojPath}: {string.Join(", ", invalid)}");
    }
}

static string ResolveProjectFile(string appsettingsPath, string projectFile)
{
    if (!string.IsNullOrWhiteSpace(projectFile))
    {
        if (!File.Exists(projectFile))
        {
            throw new FileNotFoundException("Project file not found", projectFile);
        }
        return Path.GetFullPath(projectFile);
    }

    var appsettingsDirectory = Path.GetDirectoryName(Path.GetFullPath(appsettingsPath));
    if (string.IsNullOrWhiteSpace(appsettingsDirectory) || !Directory.Exists(appsettingsDirectory))
    {
        throw new DirectoryNotFoundException($"Cannot resolve appsettings directory: {appsettingsPath}");
    }

    var projectFiles = Directory.GetFiles(appsettingsDirectory, "*.csproj", SearchOption.TopDirectoryOnly);
    return projectFiles.Length switch
    {
        1 => projectFiles[0],
        0 => throw new InvalidOperationException(
            $"No .csproj file found next to appsettings.json: {appsettingsDirectory}. "
            + "mssql-table-doc requires a .NET 8.0+ project."),
        _ => throw new InvalidOperationException(
            $"Multiple .csproj files found next to appsettings.json: {appsettingsDirectory}. "
            + "Pass --project-file to select the .NET 8.0+ project file.")
    };
}

static bool IsNet8OrHigher(string framework)
{
    var match = Regex.Match(framework, @"^net(?<major>\d+)\.(?<minor>\d+)(?:-|$)", RegexOptions.IgnoreCase);
    return match.Success && int.Parse(match.Groups["major"].Value) >= 8;
}

static async Task<List<ColumnInfo>> QueryMetadata(
    string connectionString,
    string queryPath,
    string database,
    string schema,
    string table,
    int timeoutSeconds)
{
    var sql = File.ReadAllText(queryPath)
        .Replace("$(DATABASE_NAME)", database.Replace("]", "]]"), StringComparison.Ordinal)
        .Replace("$(SCHEMA_NAME)", schema.Replace("'", "''"), StringComparison.Ordinal)
        .Replace("$(TABLE_NAME)", table.Replace("'", "''"), StringComparison.Ordinal);

    var rows = new List<ColumnInfo>();
    await using var conn = new SqlConnection(connectionString);
    await conn.OpenAsync();
    await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = timeoutSeconds };
    await using var reader = await cmd.ExecuteReaderAsync();
    while (await reader.ReadAsync())
    {
        rows.Add(new ColumnInfo(
            Ordinal: Convert.ToInt32(reader["ordinal"]),
            ColumnName: Convert.ToString(reader["column_name"]) ?? "",
            DataType: BuildDataType(
                Convert.ToString(reader["data_type"]) ?? "",
                ReadBool(reader["is_identity"]),
                reader["identity_seed"],
                reader["identity_increment"]),
            Nullable: ReadBool(reader["nullable"]),
            DefaultValue: Clean(reader["default_value"]),
            Description: Clean(reader["description"]),
            Notes: BuildNotes(
                ReadBool(reader["is_primary_key"]),
                Clean(reader["computed_definition"]))));
    }
    return rows;
}

static List<ColumnInfo> LoadMetadata(string metadataPath)
{
    using var doc = JsonDocument.Parse(File.ReadAllText(metadataPath));
    var root = doc.RootElement;
    if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("rows", out var rows))
    {
        root = rows;
    }
    if (root.ValueKind != JsonValueKind.Array)
    {
        throw new ArgumentException("metadata JSON must be an array, or an object with a rows array");
    }

    var result = new List<ColumnInfo>();
    var fallbackOrdinal = 1;
    foreach (var row in root.EnumerateArray())
    {
        var columnName = GetJsonString(row, "column_name", "COLUMN_NAME", "name");
        if (string.IsNullOrWhiteSpace(columnName))
        {
            throw new ArgumentException($"metadata row {fallbackOrdinal} is missing column_name");
        }
        var isIdentity = GetJsonBool(row, "is_identity");
        var dataType = BuildDataType(
            GetJsonString(row, "data_type", "DATA_TYPE", "type"),
            isIdentity,
            GetJsonValue(row, "identity_seed"),
            GetJsonValue(row, "identity_increment"));
        result.Add(new ColumnInfo(
            Ordinal: GetJsonInt(row, fallbackOrdinal, "ordinal", "ORDINAL_POSITION"),
            ColumnName: columnName,
            DataType: dataType,
            Nullable: GetJsonBool(row, "nullable", "IS_NULLABLE"),
            DefaultValue: GetJsonString(row, "default_value", "COLUMN_DEFAULT"),
            Description: GetJsonString(row, "description", "DESCRIPTION"),
            Notes: AppendNote(
                GetJsonString(row, "notes"),
                GetJsonBool(row, "is_primary_key") ? "Primary Key" : "")));
        fallbackOrdinal++;
    }
    return result;
}

static string BuildDataType(string dataType, bool isIdentity, object? seed, object? increment)
{
    if (!isIdentity || dataType.Contains("identity", StringComparison.OrdinalIgnoreCase))
    {
        return dataType;
    }
    return $"{dataType} identity({Clean(seed) switch { "" => "1", var value => value }},{Clean(increment) switch { "" => "1", var value => value }})".Trim();
}

static string BuildNotes(bool isPrimaryKey, string computedDefinition)
{
    var notes = "";
    if (isPrimaryKey)
    {
        notes = AppendNote(notes, "Primary Key");
    }
    if (!string.IsNullOrWhiteSpace(computedDefinition))
    {
        notes = AppendNote(notes, $"Computed: {computedDefinition}");
    }
    return notes;
}

static string AppendNote(string notes, string note)
{
    if (string.IsNullOrWhiteSpace(note))
    {
        return notes;
    }
    return string.IsNullOrWhiteSpace(notes) ? note : $"{notes}; {note}";
}

static Snapshot? ExtractSnapshot(string path)
{
    if (!File.Exists(path))
    {
        return null;
    }
    var text = File.ReadAllText(path);
    var match = Regex.Match(text, @"mssql-table-doc snapshot:([A-Za-z0-9+/=]+)");
    if (!match.Success)
    {
        return null;
    }
    try
    {
        var json = Encoding.UTF8.GetString(Convert.FromBase64String(match.Groups[1].Value));
        return JsonSerializer.Deserialize<Snapshot>(json, JsonOptions());
    }
    catch
    {
        return null;
    }
}

static string SnapshotPayload(Snapshot snapshot)
{
    var json = JsonSerializer.Serialize(snapshot, JsonOptions());
    return Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
}

static void EnsureOutputDirectory(string outputPath)
{
    var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
    if (!string.IsNullOrWhiteSpace(directory))
    {
        Directory.CreateDirectory(directory);
    }
}

static (string Status, List<string> Changes) CompareSnapshots(Snapshot? oldSnapshot, Snapshot newSnapshot)
{
    if (oldSnapshot is null)
    {
        return ("first-run", []);
    }
    var oldColumns = oldSnapshot.Columns.ToDictionary(col => col.ColumnName, StringComparer.Ordinal);
    var newColumns = newSnapshot.Columns.ToDictionary(col => col.ColumnName, StringComparer.Ordinal);
    var changes = new List<string>();
    foreach (var name in oldColumns.Keys)
    {
        if (!newColumns.ContainsKey(name))
        {
            changes.Add($"removed column: {name}");
        }
    }
    foreach (var (name, column) in newColumns)
    {
        if (!oldColumns.TryGetValue(name, out var oldColumn))
        {
            changes.Add($"added column: {name}");
            continue;
        }
        AddChange(changes, name, "ordinal", oldColumn.Ordinal, column.Ordinal);
        AddChange(changes, name, "data_type", oldColumn.DataType, column.DataType);
        AddChange(changes, name, "nullable", oldColumn.Nullable, column.Nullable);
        AddChange(changes, name, "default_value", oldColumn.DefaultValue, column.DefaultValue);
        AddChange(changes, name, "description", oldColumn.Description, column.Description);
        AddChange(changes, name, "notes", oldColumn.Notes, column.Notes);
    }
    return changes.Count == 0 ? ("unchanged", changes) : ("changed", changes);
}

static void AddChange<T>(List<string> changes, string column, string key, T oldValue, T newValue)
{
    if (!EqualityComparer<T>.Default.Equals(oldValue, newValue))
    {
        var opts = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        changes.Add($"changed {column}.{key}: {JsonSerializer.Serialize(oldValue, opts)} -> {JsonSerializer.Serialize(newValue, opts)}");
    }
}

static (List<string> ServerOnly, List<string> DocumentOnly) ColumnPresenceDiff(Snapshot? oldSnapshot, Snapshot newSnapshot)
{
    if (oldSnapshot is null)
    {
        return ([], []);
    }
    var oldNames = oldSnapshot.Columns.Select(col => col.ColumnName).ToList();
    var newNames = newSnapshot.Columns.Select(col => col.ColumnName).ToList();
    var oldSet = oldNames.ToHashSet(StringComparer.Ordinal);
    var newSet = newNames.ToHashSet(StringComparer.Ordinal);
    return (
        newNames.Where(name => !oldSet.Contains(name)).ToList(),
        oldNames.Where(name => !newSet.Contains(name)).ToList());
}

static string RenderHtml(Snapshot snapshot)
{
    var generated = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
    var encodedSnapshot = SnapshotPayload(snapshot);
    var rows = string.Join("", snapshot.Columns.Select(row =>
        "<tr>"
        + $"<td>{row.Ordinal}</td>"
        + $"<td><code>{H(row.ColumnName)}</code></td>"
        + $"<td>{H(row.DataType)}</td>"
        + $"<td>{(row.Nullable ? "是" : "否")}</td>"
        + $"<td>{H(string.IsNullOrWhiteSpace(row.DefaultValue) ? "-" : row.DefaultValue)}</td>"
        + $"<td>{H(string.IsNullOrWhiteSpace(row.Description) ? "-" : row.Description)}</td>"
        + $"<td>{H(string.IsNullOrWhiteSpace(row.Notes) ? "-" : row.Notes)}</td>"
        + "</tr>"));
    var notes = string.Join("\n", ImportantNotes(snapshot.Columns).Select(note => $"<li>{H(note)}</li>"));
    return $$"""
<!doctype html>
<html lang="zh-Hant">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>{{H(snapshot.Database)}}.{{H(snapshot.Schema)}}.{{H(snapshot.Table)}} 欄位文件</title>
  <style>
    body { margin: 0; background: #f6f7f9; color: #1f2933; font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", "Microsoft JhengHei", "Noto Sans TC", Arial, sans-serif; line-height: 1.55; }
    header { background: #243447; color: white; padding: 28px 36px; }
    main { max-width: 1280px; margin: 0 auto; padding: 24px; }
    section { background: white; border: 1px solid #d8dee8; border-radius: 8px; padding: 20px; margin-bottom: 18px; }
    h1 { margin: 0 0 8px; font-size: 28px; }
    h2 { margin: 0 0 12px; font-size: 20px; }
    .summary { display: grid; grid-template-columns: repeat(4, minmax(150px, 1fr)); gap: 12px; }
    .item { border: 1px solid #d8dee8; border-radius: 6px; padding: 12px; background: #fbfcfd; }
    .item strong { display: block; color: #637083; font-size: 13px; }
    .item span { font-size: 17px; font-weight: 700; }
    .table-wrap { overflow-x: auto; border: 1px solid #d8dee8; border-radius: 8px; }
    table { width: 100%; min-width: 980px; border-collapse: collapse; }
    th, td { border-bottom: 1px solid #d8dee8; padding: 10px 12px; text-align: left; vertical-align: top; font-size: 14px; }
    th { background: #eef2f7; position: sticky; top: 0; }
    tr:nth-child(even) td { background: #fbfcfd; }
    code { background: #eef2f7; border-radius: 4px; padding: 2px 5px; }
    @media (max-width: 760px) { header { padding: 22px 18px; } main { padding: 14px; } .summary { grid-template-columns: 1fr; } }
  </style>
</head>
<body>
  <!-- {{SnapshotPrefix}}{{encodedSnapshot}} -->
  <header>
    <h1>{{H(snapshot.Database)}}.{{H(snapshot.Schema)}}.{{H(snapshot.Table)}}</h1>
    <p>MSSQL Table 欄位文件，產生時間：{{generated}}</p>
  </header>
  <main>
    <section>
      <h2>資料表摘要</h2>
      <div class="summary">
        <div class="item"><strong>Database</strong><span>{{H(snapshot.Database)}}</span></div>
        <div class="item"><strong>Schema</strong><span>{{H(snapshot.Schema)}}</span></div>
        <div class="item"><strong>Table</strong><span>{{H(snapshot.Table)}}</span></div>
        <div class="item"><strong>Columns</strong><span>{{snapshot.Columns.Count}}</span></div>
      </div>
    </section>
    <section>
      <h2>重點列表</h2>
      <ul>{{notes}}</ul>
    </section>
    <section>
      <h2>欄位明細</h2>
      <div class="table-wrap">
        <table>
          <thead><tr><th>#</th><th>欄位名稱</th><th>資料型別</th><th>允許 NULL</th><th>預設值</th><th>描述</th><th>備註</th></tr></thead>
          <tbody>
            {{rows}}
          </tbody>
        </table>
      </div>
    </section>
  </main>
</body>
</html>
""";
}

static string RenderMarkdown(Snapshot snapshot)
{
    var lines = new List<string>
    {
        $"<!-- {SnapshotPrefix}{SnapshotPayload(snapshot)} -->",
        $"# {snapshot.Database}.{snapshot.Schema}.{snapshot.Table}",
        "",
        $"- Database: `{snapshot.Database}`",
        $"- Schema: `{snapshot.Schema}`",
        $"- Table: `{snapshot.Table}`",
        $"- Columns: `{snapshot.Columns.Count}`",
        $"- Generated: `{DateTime.Now:yyyy-MM-dd HH:mm:ss}`",
        "",
        "## 重點列表",
        ""
    };
    lines.AddRange(ImportantNotes(snapshot.Columns).Select(note => $"- {note}"));
    lines.AddRange([
        "",
        "## 欄位明細",
        "",
        "| # | 欄位名稱 | 資料型別 | 允許 NULL | 預設值 | 描述 | 備註 |",
        "|---:|---|---|---|---|---|---|"
    ]);
    lines.AddRange(snapshot.Columns.Select(row =>
        $"| {row.Ordinal} | `{Md(row.ColumnName)}` | {Md(row.DataType)} | {(row.Nullable ? "是" : "否")} | {Md(Blank(row.DefaultValue))} | {Md(Blank(row.Description))} | {Md(Blank(row.Notes))} |"));
    return string.Join("\n", lines) + "\n";
}

static List<string> ImportantNotes(IReadOnlyList<ColumnInfo> rows)
{
    var notes = new List<string>();
    var primaryKeys = rows.Where(row => row.Notes.Contains("primary key", StringComparison.OrdinalIgnoreCase)).Select(row => row.ColumnName).ToList();
    if (primaryKeys.Count > 0) notes.Add("Primary key: " + string.Join(", ", primaryKeys));
    var identities = rows.Where(row => row.DataType.Contains("identity", StringComparison.OrdinalIgnoreCase)).Select(row => row.ColumnName).ToList();
    if (identities.Count > 0) notes.Add("Identity columns: " + string.Join(", ", identities));
    var nullable = rows.Where(row => row.Nullable).Select(row => row.ColumnName).ToList();
    if (nullable.Count > 0) notes.Add("Nullable columns: " + string.Join(", ", nullable));
    var defaults = rows.Where(row => !string.IsNullOrWhiteSpace(row.DefaultValue)).Select(row => row.ColumnName).ToList();
    if (defaults.Count > 0) notes.Add("Columns with defaults: " + string.Join(", ", defaults));
    var missingDescriptions = rows.Where(row => string.IsNullOrWhiteSpace(row.Description)).Select(row => row.ColumnName).ToList();
    if (missingDescriptions.Count > 0) notes.Add("Missing descriptions: " + string.Join(", ", missingDescriptions));
    return notes.Count == 0 ? ["No special notes detected."] : notes;
}

static JsonSerializerOptions JsonOptions() => new()
{
    PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    WriteIndented = false
};

static bool ReadBool(object value)
{
    return value switch
    {
        bool b => b,
        byte b => b != 0,
        short s => s != 0,
        int i => i != 0,
        long l => l != 0,
        _ => string.Equals(Convert.ToString(value), "true", StringComparison.OrdinalIgnoreCase)
             || Convert.ToString(value) == "1"
    };
}

static string Clean(object? value)
{
    return value is null || value is DBNull ? "" : Convert.ToString(value)?.Trim() ?? "";
}

static string H(string value) => WebUtility.HtmlEncode(value);
static string Md(string value) => value.Replace("|", "\\|").Replace("\n", "<br>", StringComparison.Ordinal);
static string Blank(string value) => string.IsNullOrWhiteSpace(value) ? "-" : value;

static string GetJsonString(JsonElement element, params string[] names)
{
    foreach (var name in names)
    {
        if (element.TryGetProperty(name, out var value))
        {
            return value.ValueKind == JsonValueKind.Null ? "" : value.ToString().Trim();
        }
    }
    return "";
}

static int GetJsonInt(JsonElement element, int fallback, params string[] names)
{
    foreach (var name in names)
    {
        if (element.TryGetProperty(name, out var value))
        {
            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
            {
                return number;
            }
            if (int.TryParse(value.ToString(), out number))
            {
                return number;
            }
        }
    }
    return fallback;
}

static bool GetJsonBool(JsonElement element, params string[] names)
{
    foreach (var name in names)
    {
        if (element.TryGetProperty(name, out var value))
        {
            return value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number => value.TryGetInt32(out var number) && number != 0,
                JsonValueKind.String => value.GetString()?.Trim().ToLowerInvariant() is "1" or "true" or "yes" or "y" or "是",
                _ => false
            };
        }
    }
    return false;
}

static object? GetJsonValue(JsonElement element, string name)
{
    if (!element.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
    {
        return null;
    }
    return value.ToString();
}

static void PrintList(string heading, IReadOnlyList<string> values)
{
    if (values.Count == 0)
    {
        return;
    }
    Console.WriteLine(heading);
    foreach (var value in values)
    {
        Console.WriteLine($"- {value}");
    }
}

static void PrintUsage()
{
    Console.WriteLine("""
Usage (appsettings.json — .NET 8.0+ SDK-style projects):
  dotnet run --project scripts/MssqlTableDocTool -- \
    --appsettings appsettings.json \
    --connection DefaultConnection \
    --query references/table_metadata_query.sql \
    --database MyDatabase \
    --schema dbo \
    --table MyTable \
    --output MyDatabase.dbo.MyTable.html \
    --format html

Usage (web.config — .NET Framework projects):
  dotnet run --project scripts/MssqlTableDocTool -- \
    --webconfig web.config \
    --connection DefaultConnection \
    --query references/table_metadata_query.sql \
    --database MyDatabase \
    --schema dbo \
    --table MyTable \
    --output MyDatabase.dbo.MyTable.html \
    --format html

Usage (offline metadata JSON):
  dotnet run --project scripts/MssqlTableDocTool -- \
    --metadata metadata.json \
    --database MyDatabase \
    --schema dbo \
    --table MyTable \
    --output MyDatabase.dbo.MyTable.html \
    --format html

Options:
  --appsettings <path>  appsettings.json for .NET 8.0+ SDK-style projects.
  --webconfig <path>    web.config (or web.Test.config etc.) for .NET Framework projects.
  --connection <key>    ConnectionStrings key name to use.
  --query <path>        Path to table_metadata_query.sql.
  --metadata <path>     Render from a pre-collected metadata JSON instead of querying SQL Server.
  --database <name>     Database name (inferred from connection string when possible).
  --schema <name>       Schema name (default: dbo).
  --table <name>        Table name.
  --output <path>       Output file path (.html or .md).
  --format <fmt>        Output format: html (default) or markdown.
  --timeout-seconds <n> SQL command timeout in seconds for live metadata queries (default: 60).
  --project-file <path> Optional .NET 8.0+ .csproj file. With --appsettings, the tool auto-detects
                        a single .csproj next to appsettings.json when omitted.
  --force               Rewrite even when the embedded snapshot is unchanged.
""");
}

public sealed record Snapshot(
    [property: JsonPropertyName("database")] string Database,
    [property: JsonPropertyName("schema")] string Schema,
    [property: JsonPropertyName("table")] string Table,
    [property: JsonPropertyName("columns")] List<ColumnInfo> Columns);

public sealed record ColumnInfo(
    [property: JsonPropertyName("ordinal")] int Ordinal,
    [property: JsonPropertyName("column_name")] string ColumnName,
    [property: JsonPropertyName("data_type")] string DataType,
    [property: JsonPropertyName("nullable")] bool Nullable,
    [property: JsonPropertyName("default_value")] string DefaultValue,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("notes")] string Notes);
