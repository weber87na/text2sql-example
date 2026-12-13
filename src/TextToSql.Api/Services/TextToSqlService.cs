using TextToSql.Api.Validation;

namespace TextToSql.Api.Services;

/// <summary>
/// 對應 Java 版 TextToSqlService：組 prompt → 呼叫 LLM → 正規化 →
/// 驗證 → 執行 → 回傳 SQL 與結果列。
/// 差異：normalize 除了壓空白，還會剝掉 LLM 常多加的 ```sql code fence
/// （Java 版只壓空白，模型一加 fence 就會在 validator 爆掉）。
/// </summary>
public sealed class TextToSqlService(
    PromptBuilder promptBuilder,
    ILlmChatClient llmClient,
    SqlValidator sqlValidator,
    ISqlExecutor sqlExecutor,
    ILogger<TextToSqlService> logger)
{
    public async Task<TextToSqlResponse> HandleAsync(
        TextToSqlRequest request, CancellationToken cancellationToken = default)
    {
        var prompt = await promptBuilder.BuildAsync(request.Question, cancellationToken);
        logger.LogInformation("Prompting text-to-sql request: {Question}", request.Question);
        logger.LogDebug("System prompt:\n{SystemPrompt}", prompt.System);

        var rawSql = await llmClient.CompleteAsync(prompt.System, prompt.User, cancellationToken);
        var generatedSql = NormalizeSql(rawSql);
        logger.LogInformation("Generated SQL: {Sql}", generatedSql);

        var validatedSql = await sqlValidator.ValidateOrThrowAsync(generatedSql, cancellationToken);

        var rows = await sqlExecutor.ExecuteAsync(validatedSql, cancellationToken);
        return new TextToSqlResponse(validatedSql, rows);
    }

    internal static string NormalizeSql(string sql)
    {
        var text = sql.Trim();

        // 剝掉 ```sql ... ``` code fence
        if (text.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewline = text.IndexOf('\n');
            if (firstNewline >= 0)
            {
                text = text[(firstNewline + 1)..];
            }
            if (text.EndsWith("```", StringComparison.Ordinal))
            {
                text = text[..^3];
            }
            text = text.Trim();
        }

        return string.Join(' ', text.Split(
            (char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
