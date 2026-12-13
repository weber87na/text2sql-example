namespace TextToSql.Api;

/// <summary>對應 Java 版 TextToSqlRequest。</summary>
public sealed record TextToSqlRequest(string Question);

/// <summary>
/// 對應 Java 版 TextToSqlResponse（generatedSql + rows）。
/// 差異：GeneratedSql 是「驗證後、已強制 LIMIT」的最終 SQL，
/// Java 版回傳的是 LLM 原始輸出（且沒有 LIMIT 會直接被擋下）。
/// </summary>
public sealed record TextToSqlResponse(
    string GeneratedSql,
    IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows);

/// <summary>錯誤回應格式：{ "error": "..." }，前端 UI 直接顯示。</summary>
public sealed record ErrorResponse(string Error);
