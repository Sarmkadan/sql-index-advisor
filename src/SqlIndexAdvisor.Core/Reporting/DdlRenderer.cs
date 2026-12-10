using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace SqlIndexAdvisor.Core.Model;

/// <summary>
/// Provides dialect-specific DDL generation for index recommendations.
/// Generates ready-to-run, copy-pasteable CREATE INDEX statements with safe options.
/// </summary>
public static class DdlRenderer
{
    private const int SqlServerMaxIndexNameLength = 128;
    private const int PostgresMaxIndexNameLength = 63;
    private const string SqlServerIndexNamePrefix = "IX_";
    private const string PostgresIndexNamePrefix = "ix_";
    private const string SqlServerQuoteOpeners = "[\"";
    private const string PostgresQuoteOpeners = "\"";

    private static readonly HashSet<string> SqlServerKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "ADD", "ALL", "ALTER", "AND", "ANY", "AS", "ASC", "BACKUP", "BEGIN", "BETWEEN",
        "BREAK", "BROWSE", "BULK", "BY", "CASCADE", "CASE", "CHECK", "CHECKPOINT", "CLOSE",
        "CLUSTERED", "COALESCE", "COLLATE", "COLUMN", "COMMIT", "COMPUTE", "CONSTRAINT",
        "CONTAINS", "CONTAINSTABLE", "CONTINUE", "CONVERT", "CREATE", "CROSS", "CURRENT",
        "CURRENT_DATE", "CURRENT_TIME", "CURRENT_TIMESTAMP", "CURRENT_USER", "CURSOR",
        "DATABASE", "DBCC", "DEALLOCATE", "DECLARE", "DEFAULT", "DELETE", "DENY", "DESC",
        "DISK", "DISTINCT", "DISTRIBUTED", "DOUBLE", "DROP", "DUMP", "ELSE", "END",
        "ERRLVL", "ESCAPE", "EXCEPT", "EXEC", "EXECUTE", "EXISTS", "EXIT", "EXTERNAL", "FETCH",
        "FILE", "FILLFACTOR", "FOR", "FOREIGN", "FREETEXT", "FREETEXTTABLE", "FROM", "FULL",
        "FUNCTION", "GOTO", "GRANT", "GROUP", "HAVING", "HOLDLOCK", "IDENTITY", "IDENTITY_INSERT",
        "IDENTITYCOL", "IF", "IN", "INDEX", "INNER", "INSERT", "INTERSECT", "INTO", "IS", "JOIN",
        "KEY", "KILL", "LEFT", "LIKE", "LINENO", "LOAD", "MERGE", "NATIONAL", "NOCHECK", "NONCLUSTERED",
        "NOT", "NULL", "NULLIF", "OF", "OFFSETS", "ON", "OPEN", "OPEND", "OPTION", "OR", "ORDER",
        "OUTER", "OVER", "PERCENT", "PIVOT", "PLAN", "PRECISION", "PRIMARY", "PRINT", "PROC", "PROCEDURE",
        "PUBLIC", "RAISERROR", "READ", "READTEXT", "RECONFIGURE", "REFERENCES", "REPLICATION", "RESTORE",
        "RESTRICT", "RETURN", "REVOKE", "RIGHT", "ROLLBACK", "ROWCOUNT", "ROWGUIDCOL", "RULE", "SAVE",
        "SCHEMA", "SECURITYAUDIT", "SELECT", "SEMANTICKEYPHRASETABLE", "SEMANTICTABLEKEYPHRASETABLE",
        "SESSION_USER", "SET", "SETUSER", "SHUTDOWN", "SOME", "STATISTICS", "SYSTEM_USER", "TABLE",
        "TABLESAMPLE", "TEXTSIZE", "THEN", "TO", "TOP", "TRAN", "TRANSACTION", "TRIGGER", "TRUNCATE",
        "TRY_CONVERT", "TSEQUAL", "UNION", "UNIQUE", "UNPIVOT", "UPDATE", "UPDATETEXT", "USE", "USER",
        "VALUES", "VARYING", "VIEW", "WAITFOR", "WHEN", "WHERE", "WHILE", "WITH", "WRITETEXT"
    };

    // PostgreSQL reserved and type/function-name keywords (SQL Key Words appendix). Quoting a non-keyword is harmless,
    // so this list errs toward including every keyword that cannot appear unquoted as a table or column name.
    private static readonly HashSet<string> PostgresReservedWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "ALL", "ANALYSE", "ANALYZE", "AND", "ANY", "ARRAY", "AS", "ASC", "ASYMMETRIC", "AUTHORIZATION",
        "BINARY", "BOTH", "CASE", "CAST", "CHECK", "COLLATE", "COLLATION", "COLUMN", "CONCURRENTLY",
        "CONSTRAINT", "CREATE", "CROSS", "CURRENT_CATALOG", "CURRENT_DATE", "CURRENT_ROLE", "CURRENT_SCHEMA",
        "CURRENT_TIME", "CURRENT_TIMESTAMP", "CURRENT_USER", "DEFAULT", "DEFERRABLE", "DESC", "DISTINCT", "DO",
        "ELSE", "END", "EXCEPT", "FALSE", "FETCH", "FOR", "FOREIGN", "FREEZE", "FROM", "FULL", "GRANT", "GROUP",
        "HAVING", "ILIKE", "IN", "INITIALLY", "INNER", "INTERSECT", "INTO", "IS", "ISNULL", "JOIN", "LATERAL",
        "LEADING", "LEFT", "LIKE", "LIMIT", "LOCALTIME", "LOCALTIMESTAMP", "NATURAL", "NOT", "NOTNULL", "NULL",
        "OFFSET", "ON", "ONLY", "OR", "ORDER", "OUTER", "OVERLAPS", "PLACING", "PRIMARY", "REFERENCES",
        "RETURNING", "RIGHT", "SELECT", "SESSION_USER", "SIMILAR", "SOME", "SYMMETRIC", "SYSTEM_USER", "TABLE",
        "TABLESAMPLE", "THEN", "TO", "TRAILING", "TRUE", "UNION", "UNIQUE", "USER", "USING", "VARIADIC",
        "VERBOSE", "WHEN", "WHERE", "WINDOW", "WITH"
    };

    /// <summary>
    /// Generates a dialect-specific CREATE INDEX statement from an index recommendation.
    /// </summary>
    /// <param name="recommendation">The index recommendation to render as DDL.</param>
    /// <param name="dialect">The target SQL dialect (SQL Server or Postgres).</param>
    /// <returns>
    /// A ready-to-run CREATE INDEX statement string, or for <see cref="RecommendationKind.SchemaFix"/>
    /// the same non-DDL comment that <see cref="IndexRecommendation.ToCreateStatement"/> returns.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when recommendation is null.</exception>
    /// <exception cref="ArgumentNullException">Thrown when dialect is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when dialect is not a supported SQL dialect.</exception>
    public static string RenderCreateIndex(IndexRecommendation recommendation, PlanDialect dialect)
    {
        ArgumentNullException.ThrowIfNull(recommendation);
        ArgumentNullException.ThrowIfNull(dialect);

        if (recommendation.Kind == RecommendationKind.SchemaFix)
        {
            return recommendation.ToCreateStatement(dialect);
        }

        return dialect switch
        {
            PlanDialect.SqlServer => RenderSqlServerCreateIndex(recommendation),
            PlanDialect.Postgres => RenderPostgresCreateIndex(recommendation),
            _ => throw new ArgumentOutOfRangeException(nameof(dialect), dialect, "Unsupported SQL dialect")
        };
    }

    /// <summary>
    /// Generates a SQL Server-specific CREATE INDEX statement.
    /// </summary>
    private static string RenderSqlServerCreateIndex(IndexRecommendation recommendation)
    {
        var sb = new StringBuilder();

        // Use existing index name if provided, otherwise generate one
        var indexName = GetSqlServerIndexName(recommendation);

        sb.Append("CREATE NONCLUSTERED INDEX ")
           .Append(QuoteSqlServerIdentifier(indexName))
           .Append(" ON ")
           .Append(QuoteSqlServerIdentifier(recommendation.Table))
           .Append(" (");

        // Key columns
        AppendQuotedColumnList(sb, recommendation.KeyColumns, QuoteSqlServerIdentifier);
        sb.Append(")");

        // INCLUDE clause
        if (recommendation.IncludeColumns.Count > 0)
        {
            sb.Append(" INCLUDE (");
            AppendQuotedColumnList(sb, recommendation.IncludeColumns, QuoteSqlServerIdentifier);
            sb.Append(")");
        }

        // WITH options for safe online creation
        sb.Append(" WITH (ONLINE = ON)");

        sb.Append(';');
        return sb.ToString();
    }

    /// <summary>
    /// Generates a PostgreSQL-specific CREATE INDEX statement.
    /// </summary>
    private static string RenderPostgresCreateIndex(IndexRecommendation recommendation)
    {
        var sb = new StringBuilder();

        // Use CONCURRENTLY for safe online creation
        sb.Append("CREATE INDEX CONCURRENTLY ");

        var indexName = GetPostgresIndexName(recommendation);
        sb.Append(QuotePostgresIdentifier(indexName))
           .Append(" ON ")
           .Append(QuotePostgresIdentifier(recommendation.Table))
           .Append(" (");

        // Key columns
        AppendQuotedColumnList(sb, recommendation.KeyColumns, QuotePostgresIdentifier);
        sb.Append(")");

        // INCLUDE clause (PostgreSQL 11+)
        if (recommendation.IncludeColumns.Count > 0)
        {
            sb.Append(" INCLUDE (");
            AppendQuotedColumnList(sb, recommendation.IncludeColumns, QuotePostgresIdentifier);
            sb.Append(")");
        }

        sb.Append(';');
        return sb.ToString();
    }

    /// <summary>
    /// Generates a SQL Server-compatible index name with length limit and hash suffix.
    /// </summary>
    private static string GetSqlServerIndexName(IndexRecommendation recommendation)
    {
        var baseName = recommendation.SuggestedName();
        return TruncateIndexName(baseName, SqlServerMaxIndexNameLength, SqlServerIndexNamePrefix);
    }

    /// <summary>
    /// Generates a PostgreSQL-compatible index name with length limit and hash suffix.
    /// </summary>
    private static string GetPostgresIndexName(IndexRecommendation recommendation)
    {
        // PostgreSQL prefers lowercase index names
        var baseName = recommendation.SuggestedName()?.ToLowerInvariant();
        return TruncateIndexName(baseName, PostgresMaxIndexNameLength, PostgresIndexNamePrefix);
    }

    /// <summary>
    /// Truncates an index name to fit dialect-specific limits, adding a hash suffix if truncated.
    /// </summary>
    /// <param name="baseName">The base index name.</param>
    /// <param name="maxLength">Maximum allowed length for the dialect.</param>
    /// <param name="prefix">The required prefix for the dialect.</param>
    /// <returns>A truncated index name with hash suffix if needed.</returns>
    private static string TruncateIndexName(string? baseName, int maxLength, string prefix)
    {
        if (string.IsNullOrEmpty(baseName))
        {
            return prefix + "_generated";
        }

        // Ensure the name starts with the required prefix
        var name = baseName.StartsWith(prefix, StringComparison.Ordinal) ? baseName : prefix + baseName;

        if (name.Length <= maxLength)
        {
            return name;
        }

        // Truncate to max length minus hash suffix length (7 chars for "_XXXXXX")
        var availableLength = maxLength - 7;
        if (availableLength <= 0)
        {
            availableLength = maxLength - 1;
        }

        var truncated = name[..availableLength];
        var hashSuffix = GenerateShortHash(name);
        return $"{truncated}_{hashSuffix}";
    }

    /// <summary>
    /// Generates a short hash suffix for index names that were truncated.
    /// </summary>
    private static string GenerateShortHash(string input)
    {
        using var sha256 = SHA256.Create();
        var hashBytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(input));
        var hashString = Convert.ToBase64String(hashBytes)
            .Replace("+", "", StringComparison.Ordinal)
            .Replace("/", "", StringComparison.Ordinal)
            .Replace("=", "", StringComparison.Ordinal);

        // Take first 6 characters for a short, unique suffix
        return hashString[..Math.Min(6, hashString.Length)];
    }

    /// <summary>
    /// Appends a list of column names to a StringBuilder with proper quoting.
    /// </summary>
    private static void AppendQuotedColumnList(StringBuilder sb, IReadOnlyList<string> columns, Func<string, string> quoteFunc)
    {
        for (var i = 0; i < columns.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }
            sb.Append(quoteFunc(columns[i]));
        }
    }

    /// <summary>
    /// Quotes a SQL Server identifier using square brackets. Dot-separated parts that are already
    /// bracketed or double-quoted are emitted unchanged; other parts are bracketed only when needed,
    /// with any ']' inside them doubled. Empty parts are dropped.
    /// </summary>
    private static string QuoteSqlServerIdentifier(string identifier)
    {
        if (string.IsNullOrEmpty(identifier))
        {
            return identifier;
        }

        var quotedParts = SplitIdentifierParts(identifier, SqlServerQuoteOpeners)
            .Where(part => part.Length > 0)
            .Select(part =>
            {
                if (IsDelimited(part, '[', ']') || IsDelimited(part, '"', '"'))
                {
                    return part;
                }

                return NeedsQuoting(part) ? $"[{EscapeBrackets(part)}]" : part;
            });

        return string.Join(".", quotedParts);
    }

    /// <summary>
    /// Quotes a PostgreSQL identifier using double quotes. Dot-separated parts that are already
    /// double-quoted are emitted unchanged; other parts are quoted when they contain uppercase letters,
    /// characters outside the plain identifier set, or a reserved word. Empty parts are dropped.
    /// </summary>
    private static string QuotePostgresIdentifier(string identifier)
    {
        if (string.IsNullOrEmpty(identifier))
        {
            return identifier;
        }

        var quotedParts = SplitIdentifierParts(identifier, PostgresQuoteOpeners)
            .Where(part => part.Length > 0)
            .Select(part =>
            {
                if (IsDelimited(part, '"', '"'))
                {
                    return part;
                }

                return NeedsPostgresQuoting(part) ? $"\"{EscapeDoubleQuotes(part)}\"" : part;
            });

        return string.Join(".", quotedParts);
    }

    /// <summary>
    /// Splits a possibly multi-part identifier on dots that lie outside delimited sections.
    /// A delimited section is recognised only at the start of a part and only for the opener characters
    /// in <paramref name="openers"/>; doubled closing delimiters are treated as escapes.
    /// </summary>
    /// <param name="identifier">The identifier to split.</param>
    /// <param name="openers">Characters that open a delimited section for the dialect.</param>
    /// <returns>The raw parts, with delimiters still in place and empty parts not removed.</returns>
    private static List<string> SplitIdentifierParts(string identifier, string openers)
    {
        var parts = new List<string>();
        var partStart = 0;
        var i = 0;

        while (i < identifier.Length)
        {
            var c = identifier[i];
            if (c == '.')
            {
                parts.Add(identifier[partStart..i]);
                i++;
                partStart = i;
            }
            else if (i == partStart && openers.Contains(c))
            {
                i = SkipDelimitedSection(identifier, i);
            }
            else
            {
                i++;
            }
        }

        parts.Add(identifier[partStart..]);
        return parts;
    }

    /// <summary>
    /// Returns the index just past the delimited section that opens at <paramref name="openIndex"/>.
    /// An unterminated section extends to the end of the identifier.
    /// </summary>
    private static int SkipDelimitedSection(string identifier, int openIndex)
    {
        var closer = identifier[openIndex] == '[' ? ']' : '"';
        var i = openIndex + 1;

        while (i < identifier.Length)
        {
            if (identifier[i] == closer)
            {
                if (i + 1 < identifier.Length && identifier[i + 1] == closer)
                {
                    i += 2;
                    continue;
                }

                return i + 1;
            }

            i++;
        }

        return identifier.Length;
    }

    /// <summary>
    /// Determines whether a part is wrapped in the given open and close delimiters.
    /// </summary>
    private static bool IsDelimited(string part, char open, char close)
    {
        return part.Length >= 2 && part[0] == open && part[^1] == close;
    }

    /// <summary>
    /// Determines if a SQL Server identifier part needs bracket quoting.
    /// </summary>
    private static bool NeedsQuoting(string identifier)
    {
        if (string.IsNullOrEmpty(identifier))
        {
            return false;
        }

        return !IsPlainIdentifier(identifier) || SqlServerKeywords.Contains(identifier);
    }

    /// <summary>
    /// Determines if a PostgreSQL identifier part needs double-quote quoting. Unquoted Postgres names are
    /// folded to lowercase, so any uppercase letter requires quoting to keep the name as written.
    /// </summary>
    private static bool NeedsPostgresQuoting(string identifier)
    {
        if (string.IsNullOrEmpty(identifier))
        {
            return false;
        }

        return !IsPlainIdentifier(identifier)
            || identifier.Any(char.IsUpper)
            || PostgresReservedWords.Contains(identifier);
    }

    /// <summary>
    /// Checks whether an identifier consists only of letters, digits and underscores, and does not start with a digit.
    /// </summary>
    private static bool IsPlainIdentifier(string identifier)
    {
        if (!char.IsLetter(identifier[0]) && identifier[0] != '_')
        {
            return false;
        }

        foreach (var c in identifier)
        {
            if (!char.IsLetterOrDigit(c) && c != '_')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Escapes square brackets in an identifier for SQL Server.
    /// </summary>
    private static string EscapeBrackets(string identifier)
    {
        return identifier.Replace("]", "]]", StringComparison.Ordinal);
    }

    /// <summary>
    /// Escapes double quotes in an identifier for PostgreSQL.
    /// </summary>
    private static string EscapeDoubleQuotes(string identifier)
    {
        return identifier.Replace("\"", "\"\"", StringComparison.Ordinal);
    }
}
