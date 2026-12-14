# Text-to-SQL（.NET 10 版）

用自然語言問 PostgreSQL 資料庫：問題 → LLM 產生 SQL → 安全驗證 → 唯讀執行 → 回傳 SQL 與結果列。

> **來源說明**：本專案為個人學習目的，架構參考 Udemy 課程專案
> [infiproton/text-to-sql-spring-ai](https://github.com/infiproton/text-to-sql-spring-ai)
> （Spring Boot + Spring AI）的最終狀態（branch `module-6-ui`），
> 以 C# / ASP.NET Core 慣用寫法重新實作，**非官方移植**，與原作者無關。
> `sql/` 下的 NexaCorp 範例 schema / seed data 沿用原課程資料結構，方便對照課程章節。

## 架構對照表（Java → C#）

| Java（Spring） | C#（.NET 10） | 說明 |
|---|---|---|
| `TextToSqlApplication` | `Program.cs` | Minimal API，DI 註冊與 endpoint 都在這 |
| `TextToSqlController` | `Program.cs` 的 `MapPost("/api/text-to-sql")` | 路徑與原版相同 |
| `TextToSqlRequest` / `TextToSqlResponse` | `Dtos.cs` 的 record | 回傳 `generatedSql` + `rows` |
| `ChatClientConfig` + Spring AI `ChatClient` | `ILlmChatClient` + `OpenAiCompatibleChatClient` | HttpClient 打 OpenAI 相容 API，不綁官方 SDK |
| `SchemaProvider` | `ISchemaProvider` | 改 async、一次回傳完整 snapshot |
| `StaticSchemaProvider` | `Schema/StaticSchemaProvider.cs` | 寫死的 departments/employees |
| `DynamicSchemaProvider` | `Schema/DynamicSchemaProvider.cs` | information_schema + pg_description 探索 |
| `CachedSchemaProvider` | `Schema/CachedSchemaProvider.cs` | 改 lazy 載入 + TTL 失效（原版建構子抓一次、永不失效） |
| `TableSchema`/`ColumnSchema`/`Relationship`/`BusinessRule` | `Schema/SchemaModels.cs` | record |
| `PromptBuilder` | `Services/PromptBuilder.cs` | 拆 system/user 兩則訊息 |
| `SqlValidator` + `SqlAstUtils`（JSqlParser） | `Validation/SqlValidator.cs` | tokenizer + 規則，見下方差異 |
| `SqlExecutionService`（JdbcTemplate） | `Services/SqlExecutionService.cs`（Npgsql） | 補 READ ONLY 交易、timeout、列數上限 |
| `TextToSqlService` | `Services/TextToSqlService.cs` | 流程相同，normalize 多剝 code fence |
| `application.properties` | `appsettings.json` + 環境變數 | |
| `static/index.html` | `wwwroot/index.html` | 功能對應，重新撰寫 |
| `sql/*.sql` | `sql/*.sql` | 沿用範例資料 |

## 快速開始

### 1. 建測試資料庫（PostgreSQL）

```bash
createdb text_to_sql
psql -d text_to_sql -f sql/nexacorp_schema.sql
psql -d text_to_sql -f sql/nexacorp_seed_data.sql
psql -d text_to_sql -f sql/schema_comments.sql   # 表/欄位說明，Dynamic 探索時會讀進 prompt
```

建議另外建唯讀帳號給 app 用（安全底線，不要用 postgres 超級使用者跑）：

```sql
CREATE USER text_to_sql_ro WITH PASSWORD '換成你的密碼';
GRANT CONNECT ON DATABASE text_to_sql TO text_to_sql_ro;
GRANT USAGE ON SCHEMA public TO text_to_sql_ro;
GRANT SELECT ON ALL TABLES IN SCHEMA public TO text_to_sql_ro;
```

### 2. 設定 LLM 與資料庫連線

編輯 `src/TextToSql.Api/appsettings.json`，或用環境變數覆寫（推薦，key 不要進版控）：

| 設定 | 環境變數 | 說明 |
|---|---|---|
| `Llm:BaseUrl` | `Llm__BaseUrl` | OpenAI 相容 API 位址 |
| `Llm:ApiKey` | `Llm__ApiKey`（或 `OPENAI_API_KEY`） | Ollama 本機可留空 |
| `Llm:Model` | `Llm__Model` | 模型名稱 |
| `Llm:Temperature` | `Llm__Temperature` | 取樣溫度，越低越偏向機率較高的輸出 |
| `Llm:ReasoningEffort` | `Llm__ReasoningEffort` | 選填。`gpt-6-sol` 搭配 `Temperature=0` 時設為 `none` |
| `Database:ConnectionString` | `Database__ConnectionString` | Npgsql 連線字串 |
| `TextToSql:SchemaProvider` | `TextToSql__SchemaProvider` | `Dynamic`（預設）或 `Static` |

三種常見接法：

- **OpenAI**：`BaseUrl=https://api.openai.com/v1`、`Model=gpt-4o-mini`、填 ApiKey
- **Ollama 本機**：`BaseUrl=http://localhost:11434/v1`、`Model=qwen3:8b`（依你拉的模型）、ApiKey 留空
- **NKUST iAI 或其他相容服務**：填該服務的 base URL、key 與模型名

### 3. 執行

```bash
dotnet run --project src/TextToSql.Api
```

開瀏覽器到主控台顯示的網址（預設 http://localhost:5xxx）即可用 UI 查詢，
或直接打 API：

```bash
curl -X POST http://localhost:5000/api/text-to-sql \
  -H "Content-Type: application/json" \
  -d '{"question": "薪水最高的前五位在職員工是誰？"}'
```

回傳：`{"generatedSql": "SELECT ... LIMIT 5", "rows": [ {...}, ... ]}`
SQL 驗證未通過回 400，LLM/DB 錯誤回 502。

### 4. 跑測試

```bash
dotnet test
```

測試涵蓋 SqlValidator（擋 DELETE / CTE 藏 DELETE / 多語句 / 未知表欄位 / 自動補與封頂 LIMIT）、
PromptBuilder，以及用 stub LLM + stub 執行器跑完整 API 流程（不打真模型、不連真 DB）。

## 與原專案的差異

1. **LLM 不綁 OpenAI**：原版用 Spring AI OpenAI starter；這裡用 OpenAI 相容 HTTP API，
   OpenAI / Ollama / iAI 改設定即可切換。
2. **SQL 驗證不用 AST**：C# 沒有 JSqlParser 等價物，改 tokenizer + 規則：
   只准單一 SELECT、寫入關鍵字全域封鎖（CTE 裡藏 DELETE 也擋）、
   表/欄位 allowlist、LIMIT 強制。已知限制寫在 `SqlValidator.cs` 的類別註解：
   不驗證語法正確性、WHERE 等子句的未限定欄位不檢查（原版也只查 SELECT 清單）、
   有 CTE 時跳過未限定欄位檢查。
3. **LIMIT 行為不同**：原版沒寫 LIMIT 或超過 100 直接擋下；這裡自動補上 / 封頂到 100，
   回傳的 `generatedSql` 是驗證後的最終 SQL。
4. **執行層防護**：原版 `JdbcTemplate.queryForList` 直接執行；
   這裡加 READ ONLY 交易、statement timeout、結果列數上限，並建議用唯讀帳號。
5. **Schema 快取**：原版建構子抓一次、永不失效（DB 沒起來 app 起不來）；
   這裡 lazy 載入 + TTL（預設 10 分鐘）自動重抓。
6. **Prompt 拆分**：原版單一 prompt 字串；這裡拆 system（schema/規則/指示）與 user（問題），
   並在指示中明寫 PostgreSQL 方言與 LIMIT 要求。
7. **normalize 更寬容**：多剝掉 LLM 常加的 ```` ```sql ```` code fence。
8. **錯誤回應**：原版驗證失敗直接拋例外變 500；這裡回 400 + 訊息，LLM/DB 錯誤回 502。

## 專案結構

```
src/TextToSql.Api/
  Program.cs              DI + POST /api/text-to-sql
  Dtos.cs / Options.cs
  Schema/                 ISchemaProvider、Static / Dynamic / Cached、模型
  Services/               PromptBuilder、ILlmChatClient、OpenAiCompatibleChatClient、
                          TextToSqlService、SqlExecutionService
  Validation/             SqlValidator（含 tokenizer）
  wwwroot/index.html      查詢 UI
tests/TextToSql.Tests/    xUnit 測試
sql/                      NexaCorp 範例 schema / seed / comments
```
