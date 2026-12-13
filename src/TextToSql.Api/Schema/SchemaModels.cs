namespace TextToSql.Api.Schema;

// 對應 Java 版 schema 套件的四個模型類別，改用 C# record 表達不可變資料。

public sealed record ColumnSchema(string Name, string? Description);

public sealed record TableSchema(
    string TableName,
    string? Description,
    IReadOnlyList<ColumnSchema> Columns);

public sealed record Relationship(
    string FromTable,
    string FromColumn,
    string ToTable,
    string ToColumn);

public sealed record BusinessRule(string Rule);

/// <summary>
/// Java 版在 Static / Dynamic 兩個 provider 裡各寫了一份相同的業務規則，
/// 這裡抽成共用常數，避免兩邊改到不一致。
/// </summary>
public static class BusinessRules
{
    public static IReadOnlyList<BusinessRule> Default { get; } =
    [
        new("Unless explicitly requested, consider only employees with status = 'ACTIVE'."),
        new("A department is considered inactive if it has no ACTIVE employees."),
        new("Do not assume data that is not present in the schema."),
    ];
}
