# EbcTableDocSkill

[English](README.md)

一個 GitHub Copilot Agent Skill，可為 .NET 8.0+ 專案中的 Microsoft SQL Server 資料表結構，自動產生或更新 **HTML 或 Markdown 格式的欄位文件**。

## 功能說明

- 透過 `appsettings.json` 的連線字串，即時查詢 MSSQL 資料表的欄位 Metadata
- 產生包含欄位名稱、資料型別、可否為 NULL、預設值、主鍵、Identity、描述的結構文件
- 將 Snapshot 嵌入輸出檔案，支援**增量比對** — 結構沒變就不重新產生
- 回報 `server-only columns`（資料庫有但文件沒有的欄位）與 `document-only columns`（文件有但資料庫已移除的欄位）
- 支援從預先收集的 Metadata JSON 離線產生文件

## 安裝

```
npx skills add shenghua0001/EbcTableDocSkill@mssql-table-doc
```

> 需先將此 repo 設為 Public，且目標環境需安裝 `npx`。

## 系統需求

| 項目 | 說明 |
|---|---|
| .NET SDK | 8.0 以上（工具本身執行於 .NET 8） |
| .NET 8.0+ 專案 | SDK-style `.csproj` + `appsettings.json` 內含 `ConnectionStrings` |
| .NET Framework 專案 | `web.config` 內含 `<connectionStrings>` 區塊 |
| 網路 | 可連線至目標 SQL Server（即時模式需要） |

## Skill 檔案結構

```
.github/skills/mssql-table-doc/
├── SKILL.md                          # Skill 定義（Copilot 讀取）
├── references/
│   └── table_metadata_query.sql      # 查詢欄位 Metadata 的 SQL
└── scripts/
    └── MssqlTableDocTool/            # .NET 8 CLI 工具，負責產生文件
        ├── MssqlTableDocTool.csproj
        └── Program.cs
```

## 使用方式

### 即時模式 — .NET 8.0+ SDK 專案（appsettings.json）

從 repo 根目錄執行：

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

### 即時模式 — .NET Framework 專案（web.config）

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

`.\web.config` 可替換為 `.\web.Test.config` 或 `.\web.Release.config`。

若要輸出 Markdown，改為 `--format markdown` 並將 `--output` 副檔名改為 `.md`。

### 離線模式（從 Metadata JSON 產生）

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

## 輸出內容

每份產生的文件包含：

- **摘要**：資料庫、Schema、資料表名稱、欄位數、產生時間
- **重要提示**：主鍵、Identity 欄位、可為 NULL 的欄位、預設值、缺少描述的欄位
- **結構表格**：欄位名稱 · 資料型別 · 可否為 NULL · 預設值 · 描述 · 備註
- **嵌入式 Snapshot**（放在 HTML/Markdown 註解中），供下次執行比對用

## Snapshot 比對邏輯

| 情境 | 行為 |
|---|---|
| 輸出檔案不存在 | 首次執行，產生完整文件 |
| Snapshot 與資料庫相符 | 略過重新產生（可用 `--force` 強制覆寫） |
| 結構有變更 | 重新產生，並列出變更的欄位 |
| 資料庫有多餘欄位 | 回報為 `server-only columns` |
| 文件有多餘欄位 | 回報為 `document-only columns` |

## 搭配 GitHub Copilot 使用

安裝此 skill 後，在你的專案中對 Copilot 說：

> *「幫我產生 `MyDatabase` 資料庫中 `dbo.MyTable` 資料表的欄位文件」*

Copilot 會自動呼叫此 skill，從 `appsettings.json` 取得連線字串，並產生輸出檔案。

## 更新 Skill

```
npx skills check    # 檢查是否有新版本
npx skills update   # 更新所有已安裝的 skill
```
