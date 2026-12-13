namespace TextToSql.Api.Schema;

/// <summary>
/// 對應 Java 版 SchemaProvider 介面。
/// 差異：Java 版是同步方法（JdbcTemplate），C# 版改 async，
/// 三個方法合併成一次抓完整 snapshot，避免呼叫端分三次查 DB。
/// </summary>
public interface ISchemaProvider
{
    Task<SchemaSnapshot> GetSchemaAsync(CancellationToken cancellationToken = default);
}

public sealed record SchemaSnapshot(
    IReadOnlyList<TableSchema> Tables,
    IReadOnlyList<Relationship> Relationships,
    IReadOnlyList<BusinessRule> BusinessRules);
