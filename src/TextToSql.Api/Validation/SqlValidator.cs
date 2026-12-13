using TextToSql.Api.Schema;

namespace TextToSql.Api.Validation;

/// <summary>對應 Java 版 ValidationResult，多帶一個驗證後（已強制 LIMIT）的 SQL。</summary>
public sealed record ValidationResult(bool IsValid, string? Message, string? NormalizedSql)
{
    public static ValidationResult Success(string normalizedSql) => new(true, null, normalizedSql);
    public static ValidationResult Failure(string message) => new(false, message, null);
}

/// <summary>對應 Java 版 SqlValidationException。</summary>
public sealed class SqlValidationException(string message) : Exception(message);

/// <summary>
/// 對應 Java 版 SqlValidator + SqlAstUtils（課程 Module 5）。
///
/// Java 版用 JSqlParser 把 SQL parse 成 AST 再檢查；C# 沒有等價的成熟套件，
/// 這裡改用「tokenizer + 規則」實作，規則如下：
///   1. 只准單一 SELECT（或 WITH ... SELECT），多語句（分號）直接擋
///   2. 寫入/DDL 關鍵字（INSERT/UPDATE/DELETE/DROP/...）出現在任何位置都擋，
///      連 CTE 裡藏 DELETE（WITH x AS (DELETE ...)）也擋得住
///   3. FROM/JOIN 參照的表必須在 schema allowlist 內（CTE 名稱除外）
///   4. 欄位檢查：alias.column 形式逐一核對所屬表；
///      SELECT 清單裡的未限定欄位核對所有參照表的欄位聯集
///   5. LIMIT：沒寫自動補上上限、超過上限改成上限（Java 版是直接擋下要求重問）
///
/// 已知限制（這不是完整 SQL parser）：
///   - 不驗證 SQL 語法正確性，語法錯的 SQL 會送到 DB 才報錯
///   - WHERE/GROUP BY 等子句裡的「未限定」欄位不檢查（只查 SELECT 清單與限定欄位），
///     Java 版其實也只查 SELECT 清單，這點兩邊一致
///   - 有 CTE 時跳過未限定欄位檢查（CTE 輸出欄位無法靜態得知）
///   - 關鍵字黑名單可能誤擋同名欄位/別名（例如把欄位取名叫 "comment" 請加雙引號）
/// 真正的安全底線是執行層的 READ ONLY 交易 + 唯讀 DB 帳號，validator 是第一道牆、不是唯一一道。
/// </summary>
public sealed class SqlValidator(ISchemaProvider schemaProvider, int maxLimit = 100)
{
    // 禁止關鍵字：寫入、DDL、權限、連線操作等，出現在任何位置都擋（含 CTE 裡藏的 DELETE）
    private static readonly HashSet<string> ForbiddenKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "insert", "update", "delete", "merge", "replace", "upsert",
        "drop", "alter", "create", "truncate", "rename",
        "grant", "revoke", "copy", "call", "do", "vacuum", "reindex", "cluster",
        "into", "lock", "set", "reset", "listen", "notify", "prepare", "execute", "deallocate",
        "pg_sleep", "dblink",
    };

    // 一般 SQL 關鍵字：欄位檢查時用來分辨「這是關鍵字、不是欄位名」
    private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "select", "from", "where", "group", "by", "order", "having", "limit", "offset",
        "join", "left", "right", "inner", "outer", "full", "cross", "on", "using",
        "union", "intersect", "except", "all", "distinct", "as", "and", "or", "not",
        "in", "is", "null", "like", "ilike", "between", "exists", "case", "when",
        "then", "else", "end", "asc", "desc", "nulls", "first", "last", "with",
        "recursive", "materialized", "window", "over", "partition", "filter",
        "fetch", "rows", "row", "only", "true", "false", "interval", "cast",
        "current_date", "current_timestamp", "now",
    };

    /// <summary>先抓目前 schema，再做同步驗證。</summary>
    public async Task<ValidationResult> ValidateAsync(
        string sql, CancellationToken cancellationToken = default)
    {
        var schema = await schemaProvider.GetSchemaAsync(cancellationToken);
        return Validate(sql, schema);
    }

    /// <summary>
    /// 驗證主流程：單一語句 → SELECT 開頭 → 禁止關鍵字 → 表 allowlist →
    /// 欄位核對 → 強制 LIMIT。全部通過才回傳可執行的 SQL。
    /// </summary>
    public ValidationResult Validate(string sql, SchemaSnapshot schema)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            return ValidationResult.Failure("SQL 為空。");
        }

        var (tokens, hasComment) = SqlTokenizer.Tokenize(sql);
        if (hasComment)
        {
            return ValidationResult.Failure("不允許 SQL 註解。");
        }
        if (tokens.Count == 0)
        {
            return ValidationResult.Failure("SQL 為空。");
        }

        // 單一語句：分號只能出現在最後一個 token
        var trimmedSql = sql.TrimEnd();
        if (tokens[^1].Text == ";")
        {
            tokens.RemoveAt(tokens.Count - 1);
            trimmedSql = trimmedSql[..^1].TrimEnd();
        }
        if (tokens.Any(t => t.Text == ";"))
        {
            return ValidationResult.Failure("只允許單一 SQL 語句，偵測到多語句。");
        }
        if (tokens.Count == 0)
        {
            return ValidationResult.Failure("SQL 為空。");
        }

        // 只准 SELECT / WITH 開頭
        var first = tokens[0];
        if (first.Kind != TokenKind.Word ||
            !(first.Text.Equals("select", StringComparison.OrdinalIgnoreCase) ||
              first.Text.Equals("with", StringComparison.OrdinalIgnoreCase)))
        {
            return ValidationResult.Failure("只允許 SELECT 查詢。");
        }

        // 寫入/DDL 關鍵字全域封鎖（字串常值與雙引號識別字不算）
        foreach (var token in tokens)
        {
            if (token.Kind == TokenKind.Word && ForbiddenKeywords.Contains(token.Text))
            {
                return ValidationResult.Failure($"偵測到不允許的關鍵字：{token.Text.ToUpperInvariant()}。只允許唯讀 SELECT。");
            }
        }

        var allowedTables = schema.Tables.ToDictionary(
            t => t.TableName.ToLowerInvariant(),
            t => t.Columns.Select(c => c.Name.ToLowerInvariant()).ToHashSet());

        var cteNames = ExtractCteNames(tokens);
        var (tables, aliasToTable, tableRefTokenIndexes) = ExtractTablesAndAliases(tokens);

        if (tables.Count == 0 && cteNames.Count == 0)
        {
            return ValidationResult.Failure("查詢未參照任何資料表。");
        }
        foreach (var table in tables)
        {
            if (!cteNames.Contains(table) && !allowedTables.ContainsKey(table))
            {
                return ValidationResult.Failure($"查詢參照了未知或未授權的資料表：{table}");
            }
        }

        var columnCheck = ValidateColumns(
            tokens, tables, aliasToTable, cteNames, allowedTables, tableRefTokenIndexes);
        if (!columnCheck.IsValid)
        {
            return columnCheck;
        }

        return EnforceLimit(trimmedSql, tokens);
    }

    /// <summary>對應 Java 版 validateOrThrow：驗證不過就丟 SqlValidationException，通過回傳最終 SQL。</summary>
    public async Task<string> ValidateOrThrowAsync(
        string sql, CancellationToken cancellationToken = default)
    {
        var result = await ValidateAsync(sql, cancellationToken);
        if (!result.IsValid)
        {
            throw new SqlValidationException($"{result.Message} SQL: {sql}");
        }
        return result.NormalizedSql!;
    }

    /// <summary>
    /// 強制 LIMIT：只看最外層（depth = 0）的 LIMIT，
    /// 沒寫自動補上限、寫太大改成上限、LIMIT ALL 也改成上限。
    /// 目的：避免模型一句 SELECT * 把整張表撈回來。
    /// </summary>
    private ValidationResult EnforceLimit(string sql, List<Token> tokens)
    {
        var depth = 0;
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Text == "(") depth++;
            else if (token.Text == ")") depth--;
            else if (depth == 0 && token.Kind == TokenKind.Word &&
                     token.Text.Equals("limit", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= tokens.Count)
                {
                    return ValidationResult.Failure("LIMIT 後缺少數值。");
                }
                var value = tokens[i + 1];
                if (value.Kind == TokenKind.Word &&
                    value.Text.Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    return ValidationResult.Success(ReplaceToken(sql, value, maxLimit.ToString()));
                }
                if (value.Kind != TokenKind.Number || !long.TryParse(value.Text, out var limit))
                {
                    return ValidationResult.Failure("LIMIT 必須是整數。");
                }
                return ValidationResult.Success(limit > maxLimit
                    ? ReplaceToken(sql, value, maxLimit.ToString())
                    : sql);
            }
        }

        // 沒寫 LIMIT：自動補上限（Java 版在這裡是直接擋下）
        return ValidationResult.Success($"{sql} LIMIT {maxLimit}");
    }

    /// <summary>把 SQL 中某個 token 的文字換掉（用來改寫 LIMIT 數值，不動其他部分）。</summary>
    private static string ReplaceToken(string sql, Token token, string replacement) =>
        sql[..token.Start] + replacement + sql[(token.Start + token.Length)..];

    /// <summary>取出 WITH ... 定義的 CTE 名稱，表 allowlist 檢查時要放行這些名字。</summary>
    private static HashSet<string> ExtractCteNames(List<Token> tokens)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!tokens[0].Text.Equals("with", StringComparison.OrdinalIgnoreCase))
        {
            return names;
        }

        var i = 1;
        if (i < tokens.Count && tokens[i].Text.Equals("recursive", StringComparison.OrdinalIgnoreCase))
        {
            i++;
        }

        while (i < tokens.Count)
        {
            if (tokens[i].Kind is not (TokenKind.Word or TokenKind.QuotedIdentifier))
            {
                break;
            }
            names.Add(tokens[i].Text.ToLowerInvariant());
            i++;

            // 跳過可選的欄位清單 (a, b)
            if (i < tokens.Count && tokens[i].Text == "(")
            {
                i = SkipParenthesized(tokens, i);
            }
            // AS [NOT] [MATERIALIZED]
            while (i < tokens.Count && tokens[i].Kind == TokenKind.Word &&
                   tokens[i].Text is var w &&
                   (w.Equals("as", StringComparison.OrdinalIgnoreCase) ||
                    w.Equals("not", StringComparison.OrdinalIgnoreCase) ||
                    w.Equals("materialized", StringComparison.OrdinalIgnoreCase)))
            {
                i++;
            }
            // CTE 本體 (...)
            if (i < tokens.Count && tokens[i].Text == "(")
            {
                i = SkipParenthesized(tokens, i);
            }
            if (i < tokens.Count && tokens[i].Text == ",")
            {
                i++;
                continue;
            }
            break;
        }

        return names;
    }

    /// <summary>
    /// 掃描 FROM/JOIN 後的表名與別名。
    /// 回傳：參照到的表名集合、別名→表名對照（子查詢別名對應 null）、
    /// 屬於「表參照」的 token 索引（欄位檢查時要跳過，例如 public.employees）。
    /// </summary>
    private static (HashSet<string> Tables, Dictionary<string, string?> AliasToTable, HashSet<int> TableRefIndexes)
        ExtractTablesAndAliases(List<Token> tokens)
    {
        var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var aliasToTable = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var tableRefIndexes = new HashSet<int>();

        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Kind != TokenKind.Word ||
                !(tokens[i].Text.Equals("from", StringComparison.OrdinalIgnoreCase) ||
                  tokens[i].Text.Equals("join", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var j = i + 1;
            // FROM a, b, c 逗號連接也要逐一檢查
            while (j < tokens.Count)
            {
                if (tokens[j].Text == "(")
                {
                    // 子查詢：內層 FROM 會被外層掃描抓到，這裡只登記別名
                    j = SkipParenthesized(tokens, j);
                    j = ReadAlias(tokens, j, null, aliasToTable);
                }
                else if (tokens[j].Kind is TokenKind.Word or TokenKind.QuotedIdentifier)
                {
                    tableRefIndexes.Add(j);
                    var tableName = tokens[j].Text.ToLowerInvariant();
                    j++;
                    // schema.table 形式：取最後一段
                    if (j + 1 < tokens.Count && tokens[j].Text == "." &&
                        tokens[j + 1].Kind is TokenKind.Word or TokenKind.QuotedIdentifier)
                    {
                        tableRefIndexes.Add(j);
                        tableRefIndexes.Add(j + 1);
                        tableName = tokens[j + 1].Text.ToLowerInvariant();
                        j += 2;
                    }
                    tables.Add(tableName);
                    aliasToTable[tableName] = tableName;
                    j = ReadAlias(tokens, j, tableName, aliasToTable);
                }
                else
                {
                    break;
                }

                if (j < tokens.Count && tokens[j].Text == "," &&
                    tokens[i].Text.Equals("from", StringComparison.OrdinalIgnoreCase))
                {
                    j++;
                    continue;
                }
                break;
            }
        }

        return (tables, aliasToTable, tableRefIndexes);
    }

    /// <summary>讀取表名後面的可選別名（AS xxx 或直接接 xxx），回傳下一個要處理的 token 索引。</summary>
    private static int ReadAlias(
        List<Token> tokens, int index, string? tableName,
        Dictionary<string, string?> aliasToTable)
    {
        var j = index;
        if (j < tokens.Count && tokens[j].Kind == TokenKind.Word &&
            tokens[j].Text.Equals("as", StringComparison.OrdinalIgnoreCase))
        {
            j++;
        }
        if (j < tokens.Count &&
            tokens[j].Kind is TokenKind.Word or TokenKind.QuotedIdentifier &&
            !Keywords.Contains(tokens[j].Text))
        {
            aliasToTable[tokens[j].Text.ToLowerInvariant()] = tableName;
            return j + 1;
        }
        return index;
    }

    /// <summary>
    /// 欄位檢查：alias.column 逐一核對所屬表；
    /// SELECT 清單裡的未限定欄位核對所有參照表的欄位聯集。
    /// </summary>
    private static ValidationResult ValidateColumns(
        List<Token> tokens,
        HashSet<string> tables,
        Dictionary<string, string?> aliasToTable,
        HashSet<string> cteNames,
        Dictionary<string, HashSet<string>> allowedTables,
        HashSet<int> tableRefIndexes)
    {
        // 1) 限定欄位 alias.column：能解析到真實表就逐一核對
        for (var i = 0; i + 2 < tokens.Count; i++)
        {
            if (tableRefIndexes.Contains(i) || tokens[i + 1].Text != ".")
            {
                continue;
            }
            if (tokens[i].Kind is not (TokenKind.Word or TokenKind.QuotedIdentifier) ||
                tokens[i + 2].Kind is not (TokenKind.Word or TokenKind.QuotedIdentifier))
            {
                continue;
            }

            var qualifier = tokens[i].Text.ToLowerInvariant();
            var column = tokens[i + 2].Text.ToLowerInvariant();
            if (!aliasToTable.TryGetValue(qualifier, out var tableName))
            {
                return ValidationResult.Failure($"查詢參照了未知的表別名：{qualifier}");
            }
            if (tableName is not null &&
                allowedTables.TryGetValue(tableName, out var columns) &&
                !columns.Contains(column))
            {
                return ValidationResult.Failure($"查詢參照了未知欄位：{qualifier}.{column}");
            }
            // tableName 為 null（子查詢別名）或 CTE：無法靜態核對，跳過
        }

        // 2) SELECT 清單裡的未限定欄位
        if (cteNames.Count > 0)
        {
            return ValidationResult.Success("");
        }

        var knownColumns = tables
            .Where(allowedTables.ContainsKey)
            .SelectMany(t => allowedTables[t])
            .ToHashSet();

        var depth = 0;
        var inSelectList = false;
        var selectDepth = 0;
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Text == "(") depth++;
            else if (token.Text == ")")
            {
                depth--;
                if (depth < selectDepth) inSelectList = false;
            }

            if (token.Kind == TokenKind.Word &&
                token.Text.Equals("select", StringComparison.OrdinalIgnoreCase))
            {
                inSelectList = true;
                selectDepth = depth;
                continue;
            }
            if (!inSelectList || depth != selectDepth)
            {
                continue;
            }
            if (token.Kind == TokenKind.Word &&
                (token.Text.Equals("from", StringComparison.OrdinalIgnoreCase) ||
                 token.Text.Equals("union", StringComparison.OrdinalIgnoreCase)))
            {
                inSelectList = false;
                continue;
            }
            if (token.Kind is not (TokenKind.Word or TokenKind.QuotedIdentifier))
            {
                continue;
            }
            if (Keywords.Contains(token.Text) || tableRefIndexes.Contains(i))
            {
                continue;
            }
            // 函數名、限定欄位的兩半、別名定義都跳過
            var prev = i > 0 ? tokens[i - 1] : null;
            var next = i + 1 < tokens.Count ? tokens[i + 1] : null;
            if (next?.Text is "(" or ".") continue;
            if (prev?.Text == ".") continue;
            if (prev is { Kind: TokenKind.Word } &&
                prev.Text.Equals("as", StringComparison.OrdinalIgnoreCase)) continue;
            if (prev is not null &&
                (prev.Kind is TokenKind.Word or TokenKind.QuotedIdentifier or TokenKind.Number
                     or TokenKind.StringLiteral || prev.Text is ")" or "*") &&
                !Keywords.Contains(prev.Text))
            {
                continue; // 隱含別名，例如 COUNT(*) cnt、first_name name
            }

            if (!knownColumns.Contains(token.Text.ToLowerInvariant()))
            {
                return ValidationResult.Failure($"查詢參照了未知欄位：{token.Text}");
            }
        }

        return ValidationResult.Success("");
    }

    /// <summary>跳過一組括號（子查詢、函數參數），回傳右括號後一個 token 的索引。</summary>
    private static int SkipParenthesized(List<Token> tokens, int openIndex)
    {
        var depth = 0;
        var i = openIndex;
        while (i < tokens.Count)
        {
            if (tokens[i].Text == "(") depth++;
            else if (tokens[i].Text == ")")
            {
                depth--;
                if (depth == 0) return i + 1;
            }
            i++;
        }
        return i;
    }
}

/// <summary>token 分類：驗證時靠它分辨關鍵字、字串常值與識別字。</summary>
internal enum TokenKind
{
    Word,
    Number,
    StringLiteral,
    QuotedIdentifier,
    Symbol,
}

/// <summary>一個 token：種類、原文、以及在原 SQL 中的位置（改寫 LIMIT 時要用）。</summary>
internal sealed record Token(TokenKind Kind, string Text, int Start, int Length);

/// <summary>
/// 極簡 SQL tokenizer：只切出驗證需要的 token，
/// 正確處理字串常值（'' 跳脫、E'...'、$$...$$）與雙引號識別字，
/// 避免把字串裡的 DELETE 之類誤判成關鍵字。
/// </summary>
internal static class SqlTokenizer
{
    /// <summary>把 SQL 切成 token 清單，並回報是否含註解（註解一律不允許，防繞過檢查）。</summary>
    public static (List<Token> Tokens, bool HasComment) Tokenize(string sql)
    {
        var tokens = new List<Token>();
        var hasComment = false;
        var i = 0;

        while (i < sql.Length)
        {
            var c = sql[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }
            if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
            {
                hasComment = true;
                while (i < sql.Length && sql[i] != '\n') i++;
                continue;
            }
            if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                hasComment = true;
                var end = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? sql.Length : end + 2;
                continue;
            }
            if (c == '\'')
            {
                var start = i;
                i = ConsumeQuoted(sql, i, '\'');
                tokens.Add(new Token(TokenKind.StringLiteral, sql[start..i], start, i - start));
                continue;
            }
            if (c == '"')
            {
                var start = i;
                i = ConsumeQuoted(sql, i, '"');
                var inner = sql[(start + 1)..Math.Max(start + 1, i - 1)].Replace("\"\"", "\"");
                tokens.Add(new Token(TokenKind.QuotedIdentifier, inner, start, i - start));
                continue;
            }
            if (c == '$')
            {
                // dollar-quoted 字串 $tag$...$tag$
                var tagEnd = sql.IndexOf('$', i + 1);
                if (tagEnd > i)
                {
                    var tag = sql[i..(tagEnd + 1)];
                    var close = sql.IndexOf(tag, tagEnd + 1, StringComparison.Ordinal);
                    if (close >= 0)
                    {
                        var end = close + tag.Length;
                        tokens.Add(new Token(TokenKind.StringLiteral, sql[i..end], i, end - i));
                        i = end;
                        continue;
                    }
                }
                tokens.Add(new Token(TokenKind.Symbol, "$", i, 1));
                i++;
                continue;
            }
            if (char.IsDigit(c))
            {
                var start = i;
                while (i < sql.Length && (char.IsDigit(sql[i]) || sql[i] == '.')) i++;
                tokens.Add(new Token(TokenKind.Number, sql[start..i], start, i - start));
                continue;
            }
            if (char.IsLetter(c) || c == '_')
            {
                var start = i;
                while (i < sql.Length && (char.IsLetterOrDigit(sql[i]) || sql[i] is '_' or '$')) i++;
                var word = sql[start..i];
                // E'...' / B'...' / X'...' 字串前綴
                if (word.Length == 1 && "eEbBxX".Contains(word) &&
                    i < sql.Length && sql[i] == '\'')
                {
                    i = ConsumeQuoted(sql, i, '\'');
                    tokens.Add(new Token(TokenKind.StringLiteral, sql[start..i], start, i - start));
                    continue;
                }
                tokens.Add(new Token(TokenKind.Word, word, start, i - start));
                continue;
            }

            tokens.Add(new Token(TokenKind.Symbol, c.ToString(), i, 1));
            i++;
        }

        return (tokens, hasComment);
    }

    /// <summary>從 start 開始吃完一段引號內容（含 '' 跳脫），回傳結束位置的下一個索引。</summary>
    private static int ConsumeQuoted(string sql, int start, char quote)
    {
        var i = start + 1;
        while (i < sql.Length)
        {
            if (sql[i] == quote)
            {
                if (i + 1 < sql.Length && sql[i + 1] == quote)
                {
                    i += 2; // 跳脫的引號 ''
                    continue;
                }
                return i + 1;
            }
            i++;
        }
        return i;
    }
}
