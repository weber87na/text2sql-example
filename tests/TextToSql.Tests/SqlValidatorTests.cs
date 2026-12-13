using TextToSql.Api.Schema;
using TextToSql.Api.Validation;
using Xunit;

namespace TextToSql.Tests;

/// <summary>
/// SqlValidator 單元測試：用 StaticSchemaProvider 的兩張範例表，
/// 驗證放行正常 SELECT、擋下寫入/多語句/未知表欄位、強制 LIMIT 等行為。
/// </summary>
public class SqlValidatorTests
{
    private readonly SqlValidator _validator = new(new StaticSchemaProvider(), maxLimit: 100);
    private readonly SchemaSnapshot _schema;

    public SqlValidatorTests()
    {
        _schema = new StaticSchemaProvider().GetSchemaAsync().GetAwaiter().GetResult();
    }

    private ValidationResult Validate(string sql) => _validator.Validate(sql, _schema);

    [Fact]
    public void ValidSelect_Passes_AndKeepsLimit()
    {
        var result = Validate(
            "SELECT first_name, salary FROM employees WHERE status = 'ACTIVE' LIMIT 10");
        Assert.True(result.IsValid, result.Message);
        Assert.EndsWith("LIMIT 10", result.NormalizedSql);
    }

    [Fact]
    public void MissingLimit_GetsLimitAppended()
    {
        var result = Validate("SELECT first_name FROM employees");
        Assert.True(result.IsValid, result.Message);
        Assert.EndsWith("LIMIT 100", result.NormalizedSql);
    }

    [Fact]
    public void ExcessiveLimit_GetsCapped()
    {
        var result = Validate("SELECT first_name FROM employees LIMIT 9999");
        Assert.True(result.IsValid, result.Message);
        Assert.EndsWith("LIMIT 100", result.NormalizedSql);
    }

    [Fact]
    public void Delete_IsRejected()
    {
        var result = Validate("DELETE FROM employees WHERE id = 1");
        Assert.False(result.IsValid);
    }

    [Fact]
    public void DeleteHiddenInCte_IsRejected()
    {
        var result = Validate(
            "WITH gone AS (DELETE FROM employees RETURNING id) SELECT id FROM gone LIMIT 10");
        Assert.False(result.IsValid);
    }

    [Fact]
    public void MultipleStatements_AreRejected()
    {
        var result = Validate(
            "SELECT first_name FROM employees LIMIT 10; DROP TABLE employees");
        Assert.False(result.IsValid);
    }

    [Fact]
    public void UnknownTable_IsRejected()
    {
        var result = Validate("SELECT amount FROM invoices LIMIT 10");
        Assert.False(result.IsValid);
        Assert.Contains("invoices", result.Message);
    }

    [Fact]
    public void UnknownColumnInSelectList_IsRejected()
    {
        var result = Validate("SELECT nickname FROM employees LIMIT 10");
        Assert.False(result.IsValid);
        Assert.Contains("nickname", result.Message);
    }

    [Fact]
    public void UnknownQualifiedColumn_IsRejected()
    {
        var result = Validate(
            "SELECT e.nickname FROM employees e LIMIT 10");
        Assert.False(result.IsValid);
        Assert.Contains("nickname", result.Message);
    }

    [Fact]
    public void JoinWithAliases_Passes()
    {
        var result = Validate(
            "SELECT e.first_name, d.name AS department " +
            "FROM employees e JOIN departments d ON e.department_id = d.id " +
            "WHERE e.status = 'ACTIVE' ORDER BY e.salary DESC LIMIT 5");
        Assert.True(result.IsValid, result.Message);
    }

    [Fact]
    public void KeywordInsideStringLiteral_IsNotRejected()
    {
        var result = Validate(
            "SELECT first_name FROM employees WHERE role = 'DELETE squad' LIMIT 10");
        Assert.True(result.IsValid, result.Message);
    }

    [Fact]
    public void AggregateWithImplicitAlias_Passes()
    {
        var result = Validate(
            "SELECT department_id, COUNT(*) cnt FROM employees GROUP BY department_id LIMIT 10");
        Assert.True(result.IsValid, result.Message);
    }

    [Fact]
    public void CteSelect_Passes()
    {
        var result = Validate(
            "WITH active AS (SELECT id, salary FROM employees WHERE status = 'ACTIVE') " +
            "SELECT COUNT(*) FROM active LIMIT 10");
        Assert.True(result.IsValid, result.Message);
    }

    [Fact]
    public void Comment_IsRejected()
    {
        var result = Validate("SELECT first_name FROM employees -- sneaky\nLIMIT 10");
        Assert.False(result.IsValid);
    }

    [Fact]
    public void TrailingSemicolon_IsAllowed()
    {
        var result = Validate("SELECT first_name FROM employees LIMIT 10;");
        Assert.True(result.IsValid, result.Message);
        Assert.DoesNotContain(";", result.NormalizedSql);
    }
}
