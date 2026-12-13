namespace TextToSql.Api.Schema;

/// <summary>
/// 對應 Java 版 SchemaProvider 介面。
/// 差異：Java 版是同步方法（JdbcTemplate），C# 版改 async，
/// 三個方法合併成一次抓完整 snapshot，避免呼叫端分三次查 DB。
/// </summary>
public interface ISchemaProvider
{
    /// <summary>取得目前的 schema 快照（表、關係、業務規則一次拿齊）。</summary>
    Task<SchemaSnapshot> GetSchemaAsync(CancellationToken cancellationToken = default);
}

/// <summary>某個時間點的完整 schema 快照，PromptBuilder 與 SqlValidator 共用同一份。</summary>
public sealed record SchemaSnapshot(
    IReadOnlyList<TableSchema> Tables,
    IReadOnlyList<Relationship> Relationships,
    IReadOnlyList<BusinessRule> BusinessRules);
