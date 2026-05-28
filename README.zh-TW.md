# EbcItTableDocSkill

[English](README.md)

一個 GitHub Copilot Agent Skill，可為 .NET 8.0+ 或 .NET Framework 專案中的 Microsoft SQL Server 資料表結構，自動產生或更新 **HTML 或 Markdown 格式的欄位文件**。

## 功能說明

- 透過 `appsettings.json` 或 `web.config` 的連線字串，即時查詢 MSSQL 資料表的欄位 Metadata
- 產生包含欄位名稱、資料型別、可否為 NULL、預設值、主鍵、Identity、描述的結構文件
- 將 Snapshot 嵌入輸出檔案，支援**增量比對** — 結構沒變就不重新產生
- 回報 `server-only columns`（資料庫有但文件沒有的欄位）與 `document-only columns`（文件有但資料庫已移除的欄位）
- 支援從預先收集的 Metadata JSON 離線產生文件

## 安裝

此 repository 採用 GitHub Copilot Skills 的 `.github/skills/...` 結構。若要安裝到 GitHub Copilot Skills，可使用：

```
npx skills add EBC-IT-DEPT/EbcItTableDocSkill@mssql-table-doc
```

> 需先將此 repo 設為 Public，且目標環境需安裝 `npx`。

## 資安說明

此 skill 會使用目標專案既有的 `appsettings*.json` 或 `web*.config`，依指定的 connection key 找到 SQL Server 連線字串。連線字串只用於建立資料庫連線，並查詢資料表結構 metadata。

此 skill 不會印出、複製、保存連線字串，也不會把連線字串寫入產生的文件。請不要把 raw connection string 貼到 Copilot 對話中；請放在專案既有設定檔或既有 secrets 管理流程中。

內建查詢只讀取 SQL Server system metadata，且一次只針對明確指定的一張資料表。它不會讀取資料表內的資料列，也不支援整個資料庫的批次文件產生。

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

## 搭配 GitHub Copilot 使用

安裝此 skill 後，在你的專案中對 Copilot 說：

> *「幫我產生 `MyDatabase` 資料庫中 `dbo.MyTable` 資料表的欄位文件」*

Copilot 會自動呼叫此 skill，從 `appsettings.json` 或 `web.config` 選擇合適的連線字串，並產生輸出檔案。

此 skill 一次只支援一張資料表，不支援產生整個資料庫或所有資料表的文件；每次請明確指定一個 schema 與 table name。

## 輸出預覽

產出的 HTML 文件會包含資料表摘要、重點列表與欄位明細表：

![輸出預覽](docs/output-preview.svg)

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

## 更新 Skill

```
npx skills update mssql-table-doc
```
