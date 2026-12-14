namespace TextToSql.Api;

/// <summary>
/// LLM 設定。走 OpenAI 相容的 chat completions API，
/// 所以 OpenAI、Ollama（http://localhost:11434/v1）、NKUST iAI 等都能接，
/// 只要改 BaseUrl / ApiKey / Model。
/// ApiKey 不要寫死在檔案裡，請用環境變數 Llm__ApiKey 或 user-secrets 注入；
/// 若未設定，會再 fallback 讀 OPENAI_API_KEY 環境變數。
/// </summary>
public sealed class LlmOptions
{
    public const string SectionName = "Llm";

    public string BaseUrl { get; set; } = "https://api.openai.com/v1";
    public string ApiKey { get; set; } = "";
    public string Model { get; set; } = "gpt-6-sol";
    public double Temperature { get; set; } = 0;
    public string? ReasoningEffort { get; set; }
}

/// <summary>資料庫連線設定。建議用唯讀帳號，見 README。</summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>PostgreSQL 連線字串。不要寫死在檔案裡，用環境變數 Database__ConnectionString 注入。</summary>
    public string ConnectionString { get; set; } = "";
}

/// <summary>Text-to-SQL 行為設定：schema 來源、LIMIT 上限、逾時與列數上限。</summary>
public sealed class TextToSqlOptions
{
    public const string SectionName = "TextToSql";

    /// <summary>"Dynamic"（從 information_schema 探索，預設）或 "Static"（寫死範例 schema，不需連 DB 就能組 prompt）。</summary>
    public string SchemaProvider { get; set; } = "Dynamic";

    /// <summary>SQL 強制 LIMIT 上限，對應 Java 版 SqlValidator.MAX_ALLOWED_LIMIT。</summary>
    public int MaxLimit { get; set; } = 100;

    /// <summary>Dynamic schema 快取分鐘數。Java 版在建構子抓一次、永不失效；這裡改成有 TTL。</summary>
    public int SchemaCacheMinutes { get; set; } = 10;

    /// <summary>單次查詢逾時秒數（statement timeout），避免慢查詢拖垮資料庫。</summary>
    public int QueryTimeoutSeconds { get; set; } = 15;

    /// <summary>執行結果最多回傳幾列（第二道防線，LIMIT 之外再截一次）。</summary>
    public int MaxRows { get; set; } = 100;
}
