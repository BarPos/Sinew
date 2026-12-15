using System.Collections.Immutable;
using System.Data.Common;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Data.Sqlite;
using Npgsql;
using Sinew.Syntax;

namespace Sinew.Engine.Tables;

/// <summary>
/// <c>read sql db "select …"</c>: runs a query on PostgreSQL (Npgsql) or SQLite (the SQLite library that
/// comes with the operating system) and turns the rows into a table. Other databases (SQL Server, MySQL,
/// Oracle, DuckDB) come from plugins, which register connection schemes in <see cref="Interpreter.SqlProviders"/>.
/// </summary>
public static class SqlSource
{
    /// <summary>Plugins in the registry for connection schemes Sinew does not have built in: scheme → package name.</summary>
    public static readonly IReadOnlyDictionary<string, string> KnownPlugins = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["sqlserver"] = "sqlserver",
        ["mssql"] = "sqlserver",
        ["mysql"] = "mysql",
        ["mariadb"] = "mysql",
        ["oracle"] = "oracle",
        ["duckdb"] = "duckdb",
    };

    /// <summary>The scheme a connection starts with, lower case (<c>sqlserver</c> in <c>sqlserver://host/db</c>), or null.</summary>
    public static string? Scheme(string text)
    {
        string trimmed = text.Trim();
        int colon = trimmed.IndexOf(':', StringComparison.Ordinal);
        if (colon < 2)
        {
            return null; // also keeps C:\ paths out
        }

        string scheme = trimmed[..colon];
        return scheme.All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '.') && char.IsAsciiLetter(scheme[0])
            ? scheme.ToLowerInvariant()
            : null;
    }

    private static readonly object InitLock = new();
    private static bool _sqliteReady;

    public enum Provider
    {
        PostgreSql,
        Sqlite,
    }

    /// <summary>A connection: the provider and the connection string in the form its library expects.</summary>
    public sealed record Connection(Provider Provider, string ConnectionString);

    /// <summary>
    /// Works out the database from a connection string: <c>postgres://user:pw@host/db</c>,
    /// <c>Host=…;Database=…</c>, <c>sqlite:data/app.db</c>, a path ending in .db, .sqlite or .sqlite3,
    /// or <c>Data Source=app.db</c>.
    /// </summary>
    public static Connection Parse(string text, string baseDirectory, TextSpan span) => Parse(text, baseDirectory, span, []);

    /// <summary>As <see cref="Parse(string, string, TextSpan)"/>; <paramref name="pluginSchemes"/> are the schemes loaded plugins handle, for messages.</summary>
    public static Connection Parse(string text, string baseDirectory, TextSpan span, IEnumerable<string> pluginSchemes)
        => Parse(text, baseDirectory, span, pluginSchemes, write: false);

    /// <summary>
    /// As <see cref="Parse(string, string, TextSpan, IEnumerable{string})"/>. With <paramref name="write"/>, a SQLite
    /// file is opened for writing and created when it does not exist yet.
    /// </summary>
    public static Connection Parse(string text, string baseDirectory, TextSpan span, IEnumerable<string> pluginSchemes, bool write)
    {
        string trimmed = text.Trim();
        if (Scheme(trimmed) is { } scheme && KnownPlugins.TryGetValue(scheme, out string? plugin))
        {
            throw SinewException.Runtime(
                $"{scheme}: connections need the {plugin} plugin",
                span,
                $"add it with: sinew add {plugin}, then write: use {plugin}");
        }

        if (trimmed.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            return new Connection(Provider.PostgreSql, FromPostgresUrl(trimmed, span));
        }

        if (trimmed.StartsWith("sqlite:", StringComparison.OrdinalIgnoreCase))
        {
            return SqliteFile(trimmed["sqlite:".Length..].TrimStart('/').Length == 0 ? "" : StripSqliteScheme(trimmed), baseDirectory, span, write);
        }

        string lower = trimmed.ToLowerInvariant();
        if (!lower.Contains('=', StringComparison.Ordinal) && (lower.EndsWith(".db", StringComparison.Ordinal) || lower.EndsWith(".sqlite", StringComparison.Ordinal) || lower.EndsWith(".sqlite3", StringComparison.Ordinal) || lower.EndsWith(".db3", StringComparison.Ordinal)))
        {
            return SqliteFile(trimmed, baseDirectory, span, write);
        }

        if (Has(lower, "host") || Has(lower, "server") && Has(lower, "database") && Has(lower, "port"))
        {
            return new Connection(Provider.PostgreSql, trimmed);
        }

        if (Has(lower, "server") || Has(lower, "initial catalog") || Has(lower, "user id") || lower.StartsWith("sqlserver://", StringComparison.Ordinal) || lower.StartsWith("oracle://", StringComparison.Ordinal))
        {
            throw SinewException.Runtime(
                "this looks like a SQL Server connection, and Sinew has PostgreSQL and SQLite built in",
                span,
                "add the sqlserver plugin (sinew add sqlserver, then use sqlserver) and start the connection with sqlserver:, as in sqlserver:Server=…;Database=…");
        }

        if (Has(lower, "data source"))
        {
            var builder = new SqliteConnectionStringBuilder(trimmed);
            return SqliteFile(builder.DataSource, baseDirectory, span, write);
        }

        var loaded = pluginSchemes.ToList();
        throw SinewException.Runtime(
            "Sinew cannot tell which database this connection is for",
            span,
            "use postgres://user:password@host/database, Host=…;Database=…, or sqlite:path/to/file.db" +
            (loaded.Count > 0 ? "; plugins handle: " + string.Join(", ", loaded.Select(l => l + ":")) : "; other databases come from plugins, such as sinew add sqlserver"));
    }

    private static string StripSqliteScheme(string text)
    {
        string rest = text["sqlite:".Length..];
        return rest.StartsWith("///", StringComparison.Ordinal) ? rest[2..] : rest.StartsWith("//", StringComparison.Ordinal) ? rest[2..] : rest;
    }

    private static bool Has(string lower, string key)
        => lower.StartsWith(key + "=", StringComparison.Ordinal) || lower.Contains(";" + key + "=", StringComparison.Ordinal) || lower.Contains("; " + key + "=", StringComparison.Ordinal);

    private static Connection SqliteFile(string path, string baseDirectory, TextSpan span, bool write)
    {
        if (path.Length == 0)
        {
            throw SinewException.Runtime("sqlite: needs a file path", span, "write: sqlite:data/clinic.db");
        }

        if (path == ":memory:")
        {
            return new Connection(Provider.Sqlite, "Data Source=:memory:");
        }

        string full = Path.GetFullPath(Path.Combine(baseDirectory, path));
        if (write)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            return new Connection(Provider.Sqlite, new SqliteConnectionStringBuilder { DataSource = full, Mode = SqliteOpenMode.ReadWriteCreate }.ToString());
        }

        if (!File.Exists(full))
        {
            throw SinewException.Runtime($"database file not found: {path}", span, "relative paths start from the folder sinew runs in");
        }

        var builder = new SqliteConnectionStringBuilder { DataSource = full, Mode = SqliteOpenMode.ReadOnly };
        return new Connection(Provider.Sqlite, builder.ToString());
    }

    /// <summary>postgres://user:password@host:5432/database?sslmode=require → Npgsql's key=value form.</summary>
    public static string FromPostgresUrl(string url, TextSpan span)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
        {
            throw SinewException.Runtime("this PostgreSQL address is not a valid URL", span, "write: postgres://user:password@host:5432/database");
        }

        var builder = new NpgsqlConnectionStringBuilder { Host = uri.Host };
        if (uri.Port > 0)
        {
            builder.Port = uri.Port;
        }

        if (uri.UserInfo.Length > 0)
        {
            string[] user = uri.UserInfo.Split(':', 2);
            builder.Username = Uri.UnescapeDataString(user[0]);
            if (user.Length == 2)
            {
                builder.Password = Uri.UnescapeDataString(user[1]);
            }
        }

        string database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
        if (database.Length > 0)
        {
            builder.Database = database;
        }

        foreach (string pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] kv = pair.Split('=', 2);
            string key = Uri.UnescapeDataString(kv[0]);
            string value = kv.Length == 2 ? Uri.UnescapeDataString(kv[1]) : "";
            try
            {
                builder[key switch { "sslmode" => "SSL Mode", "application_name" => "Application Name", "connect_timeout" => "Timeout", _ => key }] = value;
            }
            catch (ArgumentException)
            {
                throw SinewException.Runtime($"PostgreSQL does not know the option '{key}'", span);
            }
        }

        return builder.ToString();
    }

    /// <summary>True when connection text written in a script holds a password, which belongs in .env.</summary>
    public static bool HoldsPassword(string text)
    {
        string lower = text.ToLowerInvariant();
        if (Has(lower, "password") || Has(lower, "pwd"))
        {
            return true;
        }

        return Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) && uri.UserInfo.Contains(':', StringComparison.Ordinal);
    }

    /// <summary>Runs the query and returns the rows. <paramref name="label"/> names the database in provenance.</summary>
    public static DataNode Read(Connection connection, string label, string query, RecordValue? parameters, DateTime readAt, TextSpan span)
    {
        using DbConnection db = Open(connection, span);
        using var command = db.CreateCommand();
        command.CommandText = query;
        foreach (var (name, value) in parameters?.Fields ?? [])
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = Parameter(value, name, span);
            command.Parameters.Add(parameter);
        }

        var names = new List<string>();
        var raw = new List<List<object?>>();
        var typeNames = new List<string>();
        try
        {
            using var reader = command.ExecuteReader();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < reader.FieldCount; i++)
            {
                string name = reader.GetName(i);
                if (string.IsNullOrWhiteSpace(name))
                {
                    name = $"column{i + 1}";
                }

                string unique = name;
                for (int n = 2; !seen.Add(unique); n++)
                {
                    unique = $"{name}_{n}";
                }

                names.Add(unique);
                typeNames.Add(SafeTypeName(reader, i));
                raw.Add([]);
            }

            while (reader.Read())
            {
                for (int i = 0; i < reader.FieldCount; i++)
                {
                    raw[i].Add(reader.IsDBNull(i) ? null : reader.GetValue(i));
                }
            }
        }
        catch (DbException ex)
        {
            throw SinewException.Runtime($"the database refused the query: {ex.Message}", span);
        }

        var columns = new List<Value[]>(names.Count);
        for (int c = 0; c < names.Count; c++)
        {
            columns.Add(Convert(raw[c], typeNames[c], connection.Provider));
        }

        var data = TableData.FromColumns(names, columns, ImmutableArray.Create(label), rowCount: raw.Count == 0 ? 0 : raw[0].Count);
        return WithProvenance(data, columns, label, query, readAt, span);
    }

    /// <summary>Wraps query results in a node that records where they came from: the database label, the query and a hash of the rows.</summary>
    public static DataNode WithProvenance(TableData data, string label, string query, DateTime readAt, TextSpan span)
        => WithProvenance(data, [.. Enumerable.Range(0, data.Schema.Count).Select(data.Column)], label, query, readAt, span);

    private static DataNode WithProvenance(TableData data, List<Value[]> columns, string label, string query, DateTime readAt, TextSpan span)
    {
        var hash = new StringBuilder(query).Append('\n');
        for (int r = 0; r < data.RowCount; r++)
        {
            for (int c = 0; c < columns.Count; c++)
            {
                hash.Append(ValueText.Repr(columns[c][r])).Append('\t');
            }

            hash.Append('\n');
        }

        var info = new SourceInfo(label, SourceInfo.Hash(hash.ToString()), readAt, data.RowCount, query);
        return new DataNode(span, data) { Origins = [info] };
    }

    private static string SafeTypeName(DbDataReader reader, int i)
    {
        try
        {
            return reader.GetDataTypeName(i) ?? "";
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or IndexOutOfRangeException)
        {
            return "";
        }
    }

    internal static DbConnection Open(Connection connection, TextSpan span)
    {
        DbConnection db;
        if (connection.Provider == Provider.Sqlite)
        {
            EnsureSqlite(span);
            db = new SqliteConnection(connection.ConnectionString);
        }
        else
        {
            var source = new NpgsqlSlimDataSourceBuilder(connection.ConnectionString).Build();
            db = source.CreateConnection();
        }

        try
        {
            db.Open();
        }
        catch (Exception ex) when (ex is DbException or InvalidOperationException or System.Net.Sockets.SocketException or TimeoutException)
        {
            db.Dispose();
            throw SinewException.Runtime($"cannot connect to the database: {ex.Message}", span);
        }

        return db;
    }

    /// <summary>Uses the SQLite library of the operating system (winsqlite3 on Windows), so sinew stays one file.</summary>
    private static void EnsureSqlite(TextSpan span)
    {
        lock (InitLock)
        {
            if (_sqliteReady)
            {
                return;
            }

            try
            {
                if (OperatingSystem.IsWindows())
                {
                    SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
                }
                else
                {
                    NativeLibrary.SetDllImportResolver(typeof(SQLitePCL.SQLite3Provider_sqlite3).Assembly, (name, assembly, path) =>
                    {
                        if (name != "sqlite3")
                        {
                            return IntPtr.Zero;
                        }

                        string[] candidates = OperatingSystem.IsMacOS()
                            ? ["libsqlite3.dylib", "/usr/lib/libsqlite3.dylib"]
                            : ["libsqlite3.so.0", "libsqlite3.so"];
                        foreach (string candidate in candidates)
                        {
                            if (NativeLibrary.TryLoad(candidate, out var handle))
                            {
                                return handle;
                            }
                        }

                        return IntPtr.Zero;
                    });
                    SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_sqlite3());
                }

                _sqliteReady = true;
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or TypeInitializationException)
            {
                throw SinewException.Runtime(
                    "this computer has no SQLite library",
                    span,
                    OperatingSystem.IsLinux() ? "install it, for example: sudo apt install libsqlite3-0" : null);
            }
        }
    }

    private static object Parameter(Value value, string name, TextSpan span) => value switch
    {
        NumberValue n => n.Value,
        FloatValue f => f.Value,
        TextValue t => t.Value,
        BoolValue b => b.Value,
        DateValue d => d.Value,
        DateTimeValue d => d.Value,
        SecretValue s => s.Secret,
        MissingValue => DBNull.Value,
        _ => throw SinewException.Runtime($"query parameter '{name}' cannot be a {value.TypeName}", span, "parameters are numbers, text, bools and dates"),
    };

    private static Value[] Convert(List<object?> values, string typeName, Provider provider)
    {
        string type = typeName.ToLowerInvariant();
        bool declaredFloat = type is "real" or "float4" or "float8" or "double precision" or "float" or "double" ||
                             (provider == Provider.Sqlite && (type.Contains("real", StringComparison.Ordinal) || type.Contains("floa", StringComparison.Ordinal) || type.Contains("doub", StringComparison.Ordinal)));
        // SQLite types each value, so a REAL column can hold integers too; then it is read as exact numbers
        declaredFloat &= values.All(v => v is null or double or float);
        bool declaredDate = type == "date";
        // SQLite stores a boolean column as 0 and 1
        bool sqliteBool = provider == Provider.Sqlite && type.Contains("bool", StringComparison.Ordinal) && values.All(v => v is null or 0L or 1L);
        bool sqliteTime = provider == Provider.Sqlite && (type.Contains("date", StringComparison.Ordinal) || type.Contains("time", StringComparison.Ordinal));
        var result = new Value[values.Count];
        for (int i = 0; i < values.Count; i++)
        {
            result[i] = values[i] switch
            {
                null => MissingValue.Instance,
                bool b => new BoolValue(b),
                long l when sqliteBool => BoolValue.Of(l == 1),
                byte or sbyte or short or ushort or int or uint or long => new NumberValue(System.Convert.ToDecimal(values[i], CultureInfo.InvariantCulture)),
                ulong u => new NumberValue(u),
                decimal d => new NumberValue(d),
                double d when declaredFloat => new FloatValue(d),
                float f when declaredFloat => new FloatValue(f),
                double d => Exact(d),
                float f => Exact(f),
                DateOnly d => new DateValue(d),
                DateTime d when declaredDate || (provider == Provider.Sqlite && d.TimeOfDay == TimeSpan.Zero && type == "date") => new DateValue(DateOnly.FromDateTime(d)),
                DateTime d => new DateTimeValue(d),
                DateTimeOffset d => new DateTimeValue(d.UtcDateTime),
                string s when sqliteTime && CsvSource.TryParseDate(s, out var date) => new DateValue(date),
                string s when sqliteTime && CsvSource.TryParseDateTime(s, out var moment) => new DateTimeValue(moment),
                string s => s.Length == 0 ? MissingValue.Instance : new TextValue(s),
                byte[] bytes => new TextValue(System.Convert.ToBase64String(bytes)),
                var other => new TextValue(System.Convert.ToString(other, CultureInfo.InvariantCulture) ?? ""),
            };
        }

        return result;
    }

    /// <summary>A binary double as the shortest exact decimal that prints the same: 0.1 stays 0.1.</summary>
    private static Value Exact(double value)
        => double.IsFinite(value) && decimal.TryParse(value.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal d)
            ? new NumberValue(d)
            : new FloatValue(value);
}

/// <summary>
/// A database added by a plugin for <c>read sql</c>. <see cref="Query"/> gets the whole connection text, the query,
/// the parameters after <c>with</c> and the place in the script for errors, and returns the rows.
/// </summary>
public sealed record SqlProvider(string Name, Func<string, string, RecordValue?, TextSpan, TableData> Query);
