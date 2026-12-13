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
                "Organizational departments within NexaCorp",
                [
                    new ColumnSchema("id", "Unique identifier for the department"),
                    new ColumnSchema("name", "Department name"),
                    new ColumnSchema("location", "Primary physical location of the department"),
                ]),
            new TableSchema(
                "employees",
                "Employees working at NexaCorp",
                [
                    new ColumnSchema("id", "Unique identifier for the employee"),
                    new ColumnSchema("department_id", "Department the employee belongs to"),
                    new ColumnSchema("first_name", "Employee first name"),
                    new ColumnSchema("last_name", "Employee last name"),
                    new ColumnSchema("role", "Job title or role of the employee"),
                    new ColumnSchema("salary", "Annual salary of the employee"),
                    new ColumnSchema("status", "Employment status. Valid values include ACTIVE and EXITED"),
                ]),
        ],
        Relationships:
        [
            new Relationship("employees", "department_id", "departments", "id"),
        ],
        BusinessRules: BusinessRules.Default);

    public Task<SchemaSnapshot> GetSchemaAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Snapshot);
}
