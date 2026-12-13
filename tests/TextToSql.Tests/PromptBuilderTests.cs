using TextToSql.Api.Schema;
using TextToSql.Api.Services;
using Xunit;

namespace TextToSql.Tests;

public class PromptBuilderTests
{
    [Fact]
    public async Task Build_IncludesSchemaRelationshipsRulesAndQuestion()
    {
        var builder = new PromptBuilder(new StaticSchemaProvider());

        var prompt = await builder.BuildAsync("薪水最高的是誰？");

        // schema 與欄位說明
        Assert.Contains("Table: employees", prompt.System);
        Assert.Contains("salary", prompt.System);
        Assert.Contains("ACTIVE and EXITED", prompt.System);
        // 關係
        Assert.Contains("employees.department_id references departments.id", prompt.System);
        // 業務規則
        Assert.Contains("status = 'ACTIVE'", prompt.System);
        // 指示與方言
        Assert.Contains("PostgreSQL", prompt.System);
        Assert.Contains("LIMIT", prompt.System);
        // 問題放在 user 訊息
        Assert.Contains("薪水最高的是誰？", prompt.User);
    }

    [Fact]
    public void NormalizeSql_StripsCodeFenceAndCollapsesWhitespace()
    {
        var normalized = TextToSqlService.NormalizeSql(
            "```sql\nSELECT  first_name\nFROM employees\nLIMIT 10\n```");
        Assert.Equal("SELECT first_name FROM employees LIMIT 10", normalized);
    }
}
