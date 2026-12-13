using System.Text;
using TextToSql.Api.Schema;

namespace TextToSql.Api.Services;

/// <summary>組好的兩則訊息：System 放 schema/規則/指示，User 放使用者問題。</summary>
public sealed record PromptMessages(string System, string User);

/// <summary>
/// 對應 Java 版 PromptBuilder。
/// 差異：Java 版把全部內容塞成單一 prompt 字串交給 Spring AI；
/// 這裡拆成 system / user 兩則訊息（chat completions 的慣用分工），
/// schema、關係、業務規則放 system，問題放 user。
/// 另外在 instructions 補上 PostgreSQL 方言與 LIMIT 要求
/// （Java 版靠 validator 擋沒 LIMIT 的 SQL，這裡先在 prompt 講清楚、validator 再兜底）。
/// </summary>
public sealed class PromptBuilder(ISchemaProvider schemaProvider)
{
    /// <summary>
    /// 依目前 schema 組出 system / user 兩則訊息。
    /// prompt 全文用繁體中文，方便對照課程理解，也讓模型用中文理解業務規則；
    /// SQL 關鍵字、表名、欄位名維持原文，不翻譯。
    /// </summary>
    public async Task<PromptMessages> BuildAsync(
        string question, CancellationToken cancellationToken = default)
    {
        var schema = await schemaProvider.GetSchemaAsync(cancellationToken);

        var system = new StringBuilder();
        system.AppendLine("你是一個為 PostgreSQL 資料庫產生 SQL 查詢的助理。");
        system.AppendLine();
        system.AppendLine("資料庫結構（schema）：");
        foreach (var table in schema.Tables)
        {
            system.AppendLine(RenderTable(table));
            system.AppendLine();
        }

        system.AppendLine("資料表關係：");
        foreach (var relationship in schema.Relationships)
        {
            system.AppendLine(
                $"- {relationship.FromTable}.{relationship.FromColumn} " +
                $"參照 {relationship.ToTable}.{relationship.ToColumn}");
        }
        system.AppendLine();

        system.AppendLine("業務規則：");
        foreach (var rule in schema.BusinessRules)
        {
            system.AppendLine($"- {rule.Rule}");
        }
        system.AppendLine();

        // 指示段：把輸出格式講死，減少模型多話或包 markdown 的機會；
        // 就算模型不聽，後面的 SqlValidator 與 NormalizeSql 還會再兜底。
        system.AppendLine("指示：");
        system.AppendLine("- 只回傳 SQL 查詢本身。");
        system.AppendLine("- 不要包含任何說明文字。");
        system.AppendLine("- 不要包含 markdown。");
        system.AppendLine("- 不要包含程式碼區塊（code fence）。");
        system.AppendLine("- 輸出必須是單一 SQL 語句。");
        system.AppendLine("- 使用 PostgreSQL 語法。");
        system.AppendLine("- 只允許 SELECT 語句。");
        system.AppendLine("- 務必加上 LIMIT 子句，最多回傳 100 列。");

        return new PromptMessages(
            system.ToString().TrimEnd(),
            $"請為以下問題產生 SQL 查詢：\n{question}");
    }

    /// <summary>把一張表渲染成 prompt 裡的一段文字：表名、說明、欄位清單。</summary>
    private static string RenderTable(TableSchema table)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"資料表：{table.TableName}");
        sb.AppendLine($"說明：{table.Description ?? "（無）"}");
        sb.AppendLine("欄位：");
        foreach (var column in table.Columns)
        {
            sb.AppendLine($"- {column.Name}: {column.Description ?? "（無說明）"}");
        }
        return sb.ToString().TrimEnd();
    }
}
