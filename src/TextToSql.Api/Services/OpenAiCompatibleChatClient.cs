using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace TextToSql.Api.Services;

/// <summary>
/// 用 HttpClient 直接呼叫 OpenAI 相容的 POST {BaseUrl}/chat/completions。
/// 不綁 OpenAI 官方 SDK，BaseUrl 指到哪就接哪：
///   OpenAI   https://api.openai.com/v1
///   Ollama   http://localhost:11434/v1   （ApiKey 隨意填或留空）
///   NKUST iAI / 其他相容服務：填該服務的 base URL 與模型名
/// </summary>
public sealed class OpenAiCompatibleChatClient(
    HttpClient httpClient,
    IOptions<LlmOptions> options,
    ILogger<OpenAiCompatibleChatClient> logger) : ILlmChatClient
{
    private readonly LlmOptions _options = options.Value;

    /// <summary>
    /// 組 chat completions 請求並取出 choices[0].message.content。
    /// HTTP 非 2xx 時記錄回應內容並丟 InvalidOperationException，由 Program.cs 轉成 502。
    /// </summary>
    public async Task<string> CompleteAsync(
        string systemPrompt, string userPrompt, CancellationToken cancellationToken = default)
    {
        var apiKey = string.IsNullOrWhiteSpace(_options.ApiKey)
            ? Environment.GetEnvironmentVariable("OPENAI_API_KEY")
            : _options.ApiKey;

        var payload = new Dictionary<string, object>
        {
            ["model"] = _options.Model,
            ["temperature"] = _options.Temperature,
            ["messages"] = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt },
            },
        };
        if (!string.IsNullOrWhiteSpace(_options.ReasoningEffort))
        {
            payload["reasoning_effort"] = _options.ReasoningEffort;
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{_options.BaseUrl.TrimEnd('/')}/chat/completions");
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        }
        request.Content = JsonContent.Create(payload);

        using var response = await httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogError("LLM API 回應 {StatusCode}: {Body}", (int)response.StatusCode, body);
            throw new InvalidOperationException(
                $"LLM API 呼叫失敗（HTTP {(int)response.StatusCode}），請檢查 Llm:BaseUrl / ApiKey / Model 設定。");
        }

        using var document = JsonDocument.Parse(body);
        var content = document.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString();

        return content ?? throw new InvalidOperationException("LLM 回應沒有 content。");
    }
}
