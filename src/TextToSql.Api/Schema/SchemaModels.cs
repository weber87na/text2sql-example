namespace TextToSql.Api.Schema;

// 對應 Java 版 schema 套件的四個模型類別，改用 C# record 表達不可變資料。

/// <summary>一個欄位：名稱 + 說明（說明會進 prompt，幫模型理解欄位用途）。</summary>
public sealed record ColumnSchema(string Name, string? Description);

/// <summary>一張資料表：表名、說明與欄位清單。</summary>
public sealed record TableSchema(
    string TableName,
    string? Description,
    IReadOnlyList<ColumnSchema> Columns);

/// <summary>外鍵關係：FromTable.FromColumn 參照 ToTable.ToColumn，模型靠它寫 JOIN。</summary>
public sealed record Relationship(
    string FromTable,
    string FromColumn,
    string ToTable,
    string ToColumn);

/// <summary>一條業務規則，會原樣寫進 prompt（例如「預設只看在職員工」）。</summary>
public sealed record BusinessRule(string Rule);

/// <summary>
/// Java 版在 Static / Dynamic 兩個 provider 裡各寫了一份相同的業務規則，
/// 這裡抽成共用常數，避免兩邊改到不一致。
/// </summary>
public static class BusinessRules
{
    public static IReadOnlyList<BusinessRule> Default { get; } =
    [
        new("除非問題明確要求，否則只考慮 status = 'ACTIVE'（在職）的員工。"),
        new("如果一個部門沒有任何 ACTIVE（在職）員工，視為非營運中的部門。"),
        new("不要假設 schema 裡不存在的資料。"),
    ];
}
