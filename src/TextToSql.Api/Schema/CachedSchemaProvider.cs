namespace TextToSql.Api.Schema;

/// <summary>
/// 對應 Java 版 CachedSchemaProvider（課程 Module 4.4）。
/// 差異：Java 版在建構子就抓 schema（DB 沒起來 app 就起不來）且永不失效；
/// 這裡改成第一次用到才抓（lazy）、TTL 到期後自動重抓，
/// 並用 SemaphoreSlim 避免同時多個請求重複查 DB。
/// </summary>
public sealed class CachedSchemaProvider(ISchemaProvider inner, TimeSpan ttl) : ISchemaProvider
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private SchemaSnapshot? _cached;
    private DateTimeOffset _expiresAt = DateTimeOffset.MinValue;

    /// <summary>
    /// 快取未過期就直接回傳；過期才進鎖重抓。
    /// 鎖內再檢查一次（double-checked），避免多個請求同時重查 DB。
    /// </summary>
    public async Task<SchemaSnapshot> GetSchemaAsync(CancellationToken cancellationToken = default)
    {
        if (_cached is not null && DateTimeOffset.UtcNow < _expiresAt)
        {
            return _cached;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_cached is not null && DateTimeOffset.UtcNow < _expiresAt)
            {
                return _cached;
            }

            _cached = await inner.GetSchemaAsync(cancellationToken);
            _expiresAt = DateTimeOffset.UtcNow + ttl;
            return _cached;
        }
        finally
        {
            _gate.Release();
        }
    }
}
