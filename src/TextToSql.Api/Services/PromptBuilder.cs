using System.Text;
using TextToSql.Api.Schema;

namespace TextToSql.Api.Services;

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
    public async Task<PromptMessages> BuildAsync(
        string question, CancellationToken cancellationToken = default)
    {
        var schema = await schemaProvider.GetSchemaAsync(cancellationToken);

        var system = new StringBuilder();
        system.AppendLine("You are an assistant that generates SQL queries for a PostgreSQL database.");
        system.AppendLine();
        system.AppendLine("Database schema:");
        foreach (var table in schema.Tables)
        {
            system.AppendLine(RenderTable(table));
            system.AppendLine();
        }

        system.AppendLine("Relationships:");
        foreach (var relationship in schema.Relationships)
        {
            system.AppendLine(
                $"- {relationship.FromTable}.{relationship.FromColumn} " +
                $"references {relationship.ToTable}.{relationship.ToColumn}");
        }
        system.AppendLine();

        system.AppendLine("Business rules:");
        foreach (var rule in schema.BusinessRules)
        {
            system.AppendLine($"- {rule.Rule}");
        }
        system.AppendLine();

        system.AppendLine("Instructions:");
        system.AppendLine("- Return ONLY the SQL query.");
        system.AppendLine("- Do NOT include explanations.");
        system.AppendLine("- Do NOT include markdown.");
        system.AppendLine("- Do NOT include code fences.");
        system.AppendLine("- The output must be a single SQL statement.");
        system.AppendLine("- Use PostgreSQL syntax.");
        system.AppendLine("- Only SELECT statements are allowed.");
        system.AppendLine("- Always include a LIMIT clause with at most 100 rows.");

        return new PromptMessages(
            system.ToString().TrimEnd(),
            $"Generate a SQL query for the following question:\n{question}");
    }

    private static string RenderTable(TableSchema table)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Table: {table.TableName}");
        sb.AppendLine($"Description: {table.Description ?? "(none)"}");
        sb.AppendLine("Columns:");
        foreach (var column in table.Columns)
        {
            sb.AppendLine($"- {column.Name}: {column.Description ?? "(no description)"}");
        }
        return sb.ToString().TrimEnd();
    }
}
