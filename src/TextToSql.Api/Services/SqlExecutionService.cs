using Microsoft.Extensions.Options;
using Npgsql;

namespace TextToSql.Api.Services;

public interface ISqlExecutor
{
    Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> ExecuteAsync(
        string sql, CancellationToken cancellationToken = default);
}

/// <summary>
/// 對應 Java 版 SqlExecutionService（JdbcTemplate.queryForList）。
/// Java 版直接執行、沒有任何防護；這裡補上三道：
///   1. 交易設為 READ ONLY（就算 validator 被繞過，寫入也會被 DB 擋下）
///   2. statement timeout
///   3. 結果列數上限
/// 建議另外再用唯讀 DB 帳號連線，見 README。
/// </summary>
public sealed class SqlExecutionService(
    IOptions<DatabaseOptions> databaseOptions,
    IOptions<TextToSqlOptions> textToSqlOptions) : ISqlExecutor
{
    private readonly string _connectionString = databaseOptions.Value.ConnectionString;
    private readonly TextToSqlOptions _options = textToSqlOptions.Value;

    public async Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> ExecuteAsync(
        string sql, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var setup = new NpgsqlCommand(
            $"SET TRANSACTION READ ONLY; SET LOCAL statement_timeout = {_options.QueryTimeoutSeconds * 1000};",
            connection, transaction))
        {
            await setup.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var command = new NpgsqlCommand(sql, connection, transaction)
        {
            CommandTimeout = _options.QueryTimeoutSeconds + 5,
        };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        var rows = new List<IReadOnlyDictionary<string, object?>>();
        while (rows.Count < _options.MaxRows && await reader.ReadAsync(cancellationToken))
        {
            var row = new Dictionary<string, object?>();
            for (var i = 0; i < reader.FieldCount; i++)
            {
                row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            }
            rows.Add(row);
        }

        await transaction.RollbackAsync(cancellationToken);
        return rows;
    }
}
