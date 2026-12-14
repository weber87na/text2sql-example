using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TextToSql.Api;
using TextToSql.Api.Services;
using Xunit;

namespace TextToSql.Tests;

public class LlmRequestTests
{
    [Theory]
    [InlineData("none")]
    [InlineData(null)]
    public async Task CompleteAsync_SendsReasoningEffortOnlyWhenConfigured(string? effort)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Model"] = effort is null ? "gpt-4o-mini" : "gpt-6-sol",
            ["Temperature"] = "0",
            ["ReasoningEffort"] = effort,
        }).Build();
        using var httpClient = new HttpClient(new ChatHandler(effort));
        var client = new OpenAiCompatibleChatClient(
            httpClient, Options.Create(config.Get<LlmOptions>()!), NullLogger<OpenAiCompatibleChatClient>.Instance);

        Assert.Equal("SELECT 1", await client.CompleteAsync("Generate SQL only.", "Generate SELECT 1."));
    }

    private sealed class ChatHandler(string? effort) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var payload = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
            Assert.Equal(0, payload.GetProperty("temperature").GetDouble());
            Assert.Equal(effort is not null, payload.TryGetProperty("reasoning_effort", out var reasoningEffort));
            if (effort is not null)
            {
                Assert.Equal(effort, reasoningEffort.GetString());
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"choices":[{"message":{"content":"SELECT 1"}}]}""")
            };
        }
    }
}
