using Microsoft.Extensions.Options;
using TextToSql.Api;
using TextToSql.Api.Schema;
using TextToSql.Api.Services;
using TextToSql.Api.Validation;

var builder = WebApplication.CreateBuilder(args);

// 綁定 appsettings.json / 環境變數的 Llm、Database、TextToSql 三個設定區段

builder.Services.Configure<LlmOptions>(builder.Configuration.GetSection(LlmOptions.SectionName));
builder.Services.Configure<DatabaseOptions>(builder.Configuration.GetSection(DatabaseOptions.SectionName));
builder.Services.Configure<TextToSqlOptions>(builder.Configuration.GetSection(TextToSqlOptions.SectionName));

// Schema 來源：Dynamic（information_schema 探索 + 快取）或 Static（寫死範例），由設定切換。
// Java 版靠 @Qualifier 選 bean，這裡在註冊時決定，呼叫端只認 ISchemaProvider。
builder.Services.AddSingleton<StaticSchemaProvider>();
builder.Services.AddSingleton<DynamicSchemaProvider>();
builder.Services.AddSingleton<ISchemaProvider>(sp =>
{
    var options = sp.GetRequiredService<IOptions<TextToSqlOptions>>().Value;
    if (options.SchemaProvider.Equals("Static", StringComparison.OrdinalIgnoreCase))
    {
        return sp.GetRequiredService<StaticSchemaProvider>();
    }
    return new CachedSchemaProvider(
        sp.GetRequiredService<DynamicSchemaProvider>(),
        TimeSpan.FromMinutes(options.SchemaCacheMinutes));
});

// LLM 用 HttpClient 直打 OpenAI 相容 API（逾時 120 秒，模型生成可能比較慢）
builder.Services.AddHttpClient<ILlmChatClient, OpenAiCompatibleChatClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(120);
});
builder.Services.AddSingleton<PromptBuilder>();
builder.Services.AddSingleton(sp => new SqlValidator(
    sp.GetRequiredService<ISchemaProvider>(),
    sp.GetRequiredService<IOptions<TextToSqlOptions>>().Value.MaxLimit));
builder.Services.AddSingleton<ISqlExecutor, SqlExecutionService>();
builder.Services.AddSingleton<TextToSqlService>();

var app = builder.Build();

// wwwroot/index.html 當首頁，靜態檔案直接供應
app.UseDefaultFiles();
app.UseStaticFiles();

// 對應 Java 版 TextToSqlController 的 POST /api/text-to-sql
app.MapPost("/api/text-to-sql", async (
    TextToSqlRequest request,
    TextToSqlService service,
    ILogger<Program> logger,
    CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.Question))
    {
        return Results.BadRequest(new ErrorResponse("question 不可為空。"));
    }

    try
    {
        var response = await service.HandleAsync(request, cancellationToken);
        return Results.Ok(response);
    }
    // 驗證沒過（例如模型產生 DELETE）：回 400，訊息直接給前端顯示
    catch (SqlValidationException ex)
    {
        logger.LogWarning("SQL 驗證未通過: {Message}", ex.Message);
        return Results.BadRequest(new ErrorResponse(ex.Message));
    }
    // LLM 或 DB 出問題：回 502，代表上游服務失敗
    catch (Exception ex) when (ex is InvalidOperationException or Npgsql.NpgsqlException)
    {
        logger.LogError(ex, "Text-to-SQL 執行失敗");
        return Results.Json(
            new ErrorResponse($"執行失敗：{ex.Message}"),
            statusCode: StatusCodes.Status502BadGateway);
    }
});

app.Run();

// 讓測試專案的 WebApplicationFactory<Program> 能存取進入點
public partial class Program;
