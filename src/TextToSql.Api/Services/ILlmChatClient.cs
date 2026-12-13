namespace TextToSql.Api.Services;

/// <summary>
/// 對應 Java 版 Spring AI 的 ChatClient（ChatClientConfig 建立的那顆）。
/// 抽成介面是為了測試時能換 stub，不必真的打 LLM。
/// 若之後想改用 Microsoft.Extensions.AI 的 IChatClient，
/// 只要再寫一個 adapter 實作這個介面即可，上層不用動。
/// </summary>
public interface ILlmChatClient
{
    /// <summary>送出 system / user 兩則訊息，回傳模型產生的文字（預期是一句 SQL）。</summary>
    Task<string> CompleteAsync(
        string systemPrompt, string userPrompt, CancellationToken cancellationToken = default);
}
