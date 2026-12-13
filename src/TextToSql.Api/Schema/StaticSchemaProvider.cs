namespace TextToSql.Api.Schema;

/// <summary>
/// 對應 Java 版 StaticSchemaProvider（課程 Module 3 的寫死版本）。
/// 只有 departments / employees 兩張表，跟 Java 版一致；
/// 適合還沒建好資料庫時先測 prompt 組裝與驗證流程。
/// </summary>
public sealed class StaticSchemaProvider : ISchemaProvider
{
    private static readonly SchemaSnapshot Snapshot = new(
        Tables:
        [
            new TableSchema(
                "departments",
                "NexaCorp 公司的組織部門",
                [
                    new ColumnSchema("id", "部門的唯一識別碼"),
                    new ColumnSchema("name", "部門名稱"),
                    new ColumnSchema("location", "部門的主要辦公地點"),
                ]),
            new TableSchema(
                "employees",
                "在 NexaCorp 工作的員工",
                [
                    new ColumnSchema("id", "員工的唯一識別碼"),
                    new ColumnSchema("department_id", "員工所屬的部門"),
                    new ColumnSchema("first_name", "員工的名字"),
                    new ColumnSchema("last_name", "員工的姓氏"),
                    new ColumnSchema("role", "員工的職稱或角色"),
                    new ColumnSchema("salary", "員工的年薪"),
                    new ColumnSchema("status", "在職狀態。可能的值包括 ACTIVE（在職）與 EXITED（已離職）"),
                ]),
        ],
        Relationships:
        [
            new Relationship("employees", "department_id", "departments", "id"),
        ],
        BusinessRules: BusinessRules.Default);

    /// <summary>直接回傳寫死的 snapshot，不連資料庫。</summary>
    public Task<SchemaSnapshot> GetSchemaAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Snapshot);
}
