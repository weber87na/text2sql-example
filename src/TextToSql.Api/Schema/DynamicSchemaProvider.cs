using Microsoft.Extensions.Options;
using Npgsql;

namespace TextToSql.Api.Schema;

/// <summary>
/// 對應 Java 版 DynamicSchemaProvider（課程 Module 4）：
/// 從 PostgreSQL information_schema 探索表/欄位/外鍵，
/// 再從 pg_description 讀 COMMENT ON TABLE/COLUMN 的說明文字
/// （就是 sql/schema_comments.sql 寫進去的那些）。
/// 差異：Java 版每個方法各查一次 DB；這裡一次連線把四組查詢做完。
/// </summary>
public sealed class DynamicSchemaProvider(IOptions<DatabaseOptions> options) : ISchemaProvider
{
    private readonly string _connectionString = options.Value.ConnectionString;

    /// <summary>連上資料庫，一次把表、欄位、說明與外鍵關係探索完，組成 snapshot。</summary>
    public async Task<SchemaSnapshot> GetSchemaAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        var tableDescriptions = await LoadTableDescriptionsAsync(connection, cancellationToken);
        var columnsByTable = await LoadColumnsAsync(connection, cancellationToken);
        var tableNames = await QueryAsync(
            connection,
            """
            SELECT table_name
            FROM information_schema.tables
            WHERE table_schema = 'public'
              AND table_type = 'BASE TABLE'
            ORDER BY table_name
            """,
            reader => reader.GetString(0),
            cancellationToken);

        var tables = tableNames
            .Select(name => new TableSchema(
                name,
                tableDescriptions.GetValueOrDefault(name),
                columnsByTable.GetValueOrDefault(name, [])))
            .ToList();

        var relationships = await QueryAsync(
            connection,
            """
            SELECT
              tc.table_name AS source_table,
              kcu.column_name AS source_column,
              ccu.table_name AS target_table,
              ccu.column_name AS target_column
            FROM information_schema.table_constraints tc
            JOIN information_schema.key_column_usage kcu
              ON tc.constraint_name = kcu.constraint_name
            JOIN information_schema.constraint_column_usage ccu
              ON ccu.constraint_name = tc.constraint_name
            WHERE tc.constraint_type = 'FOREIGN KEY'
              AND tc.table_schema = 'public'
            """,
            reader => new Relationship(
                reader.GetString(0), reader.GetString(1),
                reader.GetString(2), reader.GetString(3)),
            cancellationToken);

        return new SchemaSnapshot(tables, relationships, BusinessRules.Default);
    }

    /// <summary>從 pg_description 讀每張表的 COMMENT 說明（objsubid = 0 代表表本身）。</summary>
    private static async Task<Dictionary<string, string?>> LoadTableDescriptionsAsync(
        NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        var rows = await QueryAsync(
            connection,
            """
            SELECT c.relname AS table_name, d.description
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            LEFT JOIN pg_description d
              ON d.objoid = c.oid AND d.objsubid = 0
            WHERE n.nspname = 'public'
              AND c.relkind = 'r'
            """,
            reader => (Table: reader.GetString(0),
                       Description: reader.IsDBNull(1) ? null : reader.GetString(1)),
            cancellationToken);

        return rows.ToDictionary(r => r.Table, r => r.Description);
    }

    /// <summary>讀所有欄位（依定義順序），再把欄位 COMMENT 說明對應回去。</summary>
    private static async Task<Dictionary<string, List<ColumnSchema>>> LoadColumnsAsync(
        NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        var descriptions = await QueryAsync(
            connection,
            """
            SELECT c.relname AS table_name, a.attname AS column_name, d.description
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_attribute a
              ON a.attrelid = c.oid AND a.attnum > 0
            LEFT JOIN pg_description d
              ON d.objoid = c.oid AND d.objsubid = a.attnum
            WHERE n.nspname = 'public'
            """,
            reader => (Key: $"{reader.GetString(0)}.{reader.GetString(1)}",
                       Description: reader.IsDBNull(2) ? null : reader.GetString(2)),
            cancellationToken);
        var descriptionByKey = descriptions.ToDictionary(r => r.Key, r => r.Description);

        var columns = await QueryAsync(
            connection,
            """
            SELECT table_name, column_name
            FROM information_schema.columns
            WHERE table_schema = 'public'
            ORDER BY table_name, ordinal_position
            """,
            reader => (Table: reader.GetString(0), Column: reader.GetString(1)),
            cancellationToken);

        return columns
            .GroupBy(c => c.Table)
            .ToDictionary(
                g => g.Key,
                g => g.Select(c => new ColumnSchema(
                        c.Column,
                        descriptionByKey.GetValueOrDefault($"{c.Table}.{c.Column}")))
                    .ToList());
    }

    /// <summary>共用的查詢小工具：執行 SQL，把每一列用 map 函數轉成物件。</summary>
    private static async Task<List<T>> QueryAsync<T>(
        NpgsqlConnection connection,
        string sql,
        Func<NpgsqlDataReader, T> map,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var result = new List<T>();
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(map(reader));
        }
        return result;
    }
}
