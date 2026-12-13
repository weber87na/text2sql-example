using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TextToSql.Api;
using TextToSql.Api.Services;
using Xunit;

namespace TextToSql.Tests;

/// <summary>
/// 用 stub LLM + stub 執行器驗證 POST /api/text-to-sql 全流程，
/// 不打真模型、不連真資料庫。
/// </summary>
public class ApiSmokeTests
{
    private sealed class StubLlmClient(string sql) : ILlmChatClient
    {
        public Task<string> CompleteAsync(
            string systemPrompt, string userPrompt, CancellationToken cancellationToken = default) =>
            Task.FromResult(sql);
    }

    private sealed class StubSqlExecutor : ISqlExecutor
    {
        public string? LastSql { get; private set; }

        public Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> ExecuteAsync(
            string sql, CancellationToken cancellationToken = default)
        {
            LastSql = sql;
            IReadOnlyList<IReadOnlyDictionary<string, object?>> rows =
            [
                new Dictionary<string, object?> { ["first_name"] = "Emp0", ["salary"] = 186519m },
            ];
            return Task.FromResult(rows);
        }
    }

    private static (HttpClient Client, StubSqlExecutor Executor) CreateClient(string llmSql)
    {
        var executor = new StubSqlExecutor();
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseSetting("TextToSql:SchemaProvider", "Static");
            host.ConfigureTestServices(services =>
            {
                services.RemoveAll<ILlmChatClient>();
                services.AddSingleton<ILlmChatClient>(new StubLlmClient(llmSql));
                services.RemoveAll<ISqlExecutor>();
                services.AddSingleton<ISqlExecutor>(executor);
            });
        });
        return (factory.CreateClient(), executor);
    }

    [Fact]
    public async Task PostQuestion_ReturnsSqlAndRows_WithLimitEnforced()
    {
        // stub LLM 故意不給 LIMIT，驗證 validator 會自動補上再執行
        var (client, executor) = CreateClient(
            "SELECT first_name, salary FROM employees WHERE status = 'ACTIVE'");

        var response = await client.PostAsJsonAsync(
            "/api/text-to-sql", new TextToSqlRequest("在職員工有哪些？"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<TextToSqlResponse>();
        Assert.NotNull(body);
        Assert.EndsWith("LIMIT 100", body.GeneratedSql);
        Assert.EndsWith("LIMIT 100", executor.LastSql);
        Assert.Single(body.Rows);
    }

    [Fact]
    public async Task PostQuestion_WhenLlmReturnsDelete_Returns400AndDoesNotExecute()
    {
        var (client, executor) = CreateClient("DELETE FROM employees");

        var response = await client.PostAsJsonAsync(
            "/api/text-to-sql", new TextToSqlRequest("把員工刪掉"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(executor.LastSql);
    }

    [Fact]
    public async Task PostEmptyQuestion_Returns400()
    {
        var (client, _) = CreateClient("SELECT id FROM employees LIMIT 1");

        var response = await client.PostAsJsonAsync(
            "/api/text-to-sql", new TextToSqlRequest("  "));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
