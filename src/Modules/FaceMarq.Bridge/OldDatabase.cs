using System.Data;
using System.Data.Common;
using Microsoft.Data.SqlClient;

namespace FaceMarq.Bridge;

/// <summary>How to reach the old system's SQL Server. Kept encrypted with the settings, never written to a log.</summary>
internal sealed record OldLogin(string Server, string Database, string User, string Password, bool CheckCertificate)
{
    public sealed override string ToString() => $"{Server}/{Database}";
}

/// <summary>One row, read by column name.</summary>
internal readonly struct OldRow(DbDataReader r)
{
    private T? Get<T>(string name, Func<int, T> read) where T : struct { var i = r.GetOrdinal(name); return r.IsDBNull(i) ? null : read(i); }
    /// <summary>Trimmed. Empty text is the same as none.</summary>
    public string? Text(string name) { var i = r.GetOrdinal(name); return r.IsDBNull(i) ? null : r.GetString(i).Trim() is { Length: > 0 } s ? s : null; }
    /// <summary>With its blanks, for codes in which the position means something.</summary>
    public string? Raw(string name) { var i = r.GetOrdinal(name); return r.IsDBNull(i) ? null : r.GetString(i); }
    // The old system keeps numbers in columns of every size
    public long? Long(string name) { var reader = r; return Get(name, i => Convert.ToInt64(reader.GetValue(i))); }
    public int? Int(string name) => (int?)Long(name);
    public bool Yes(string name) => Long(name) is not (null or 0);
    public decimal? Decimal(string name) { var reader = r; return Get(name, reader.GetDecimal); }
    public Guid? Guid(string name) => Get(name, r.GetGuid);
    public DateTime? Time(string name) => Get(name, r.GetDateTime);
    public DateOnly? Date(string name) => Time(name) is { } t ? DateOnly.FromDateTime(t) : null;
    public TimeSpan? Clock(string name) => Get(name, r.GetFieldValue<TimeSpan>);
}

/// <summary>Where the import gets its rows from. Tests put a made-up company behind it.</summary>
internal interface IOldSource : IAsyncDisposable
{
    Task<List<T>> Read<T>(OldQuery query, Func<OldRow, T> map, CancellationToken cancel, params (string Name, object Value)[] values);
}

internal delegate IOldSource OpenOld(OldLogin login);

internal static class OldSources
{
    /// <summary>Looks rows up by key, a fixed number at a time.</summary>
    public static async Task<List<T>> Lookup<TKey, T>(this IOldSource source, OldQuery query, IReadOnlyCollection<TKey> keys, TKey none, Func<OldRow, T> map, CancellationToken cancel) where TKey : notnull
    {
        List<T> all = [];
        foreach (var part in keys.Chunk(OldQuery.Keys))
            all.AddRange(await source.Read(query, map, cancel, [.. Enumerable.Range(0, OldQuery.Keys).Select(i => ($"@k{i}", (object)(i < part.Length ? part[i] : none)))]));
        return all;
    }
}

/// <summary>
/// The only way to the old system's database, and it can only look. It takes nothing but the queries listed in <see cref="OldQuery"/>,
/// uses one connection, asks for a read-only one, and takes no locks.
/// </summary>
internal sealed class OldDatabase(OldLogin login) : IOldSource
{
    private const int Tries = 3;
    private SqlConnection? _connection;
    // a server that never answered is reported at once; one that was lost in the middle of the work gets another chance
    private bool _answered;
    private readonly SemaphoreSlim _one = new(1, 1);

    public static readonly Guid First = Guid.Empty;

    private async Task<SqlConnection> Open(CancellationToken cancel)
    {
        if (_connection is { State: ConnectionState.Open } open) return open;
        await Close();
        _connection = new SqlConnection(new SqlConnectionStringBuilder
        {
            DataSource = login.Server, InitialCatalog = login.Database, UserID = login.User, Password = login.Password,
            ApplicationIntent = ApplicationIntent.ReadOnly, ApplicationName = "FaceMarq (reads only)", ConnectTimeout = 15, ConnectRetryCount = 0, Pooling = false,
            // the network between the two servers can be a public one, so the traffic is always encrypted
            Encrypt = SqlConnectionEncryptOption.Mandatory, TrustServerCertificate = !login.CheckCertificate, PersistSecurityInfo = false,
        }.ConnectionString);
        await _connection.OpenAsync(cancel);
        _answered = true;
        return _connection;
    }

    /// <summary>Reads all rows of one query. A lost connection is opened again and the query repeated.</summary>
    public async Task<List<T>> Read<T>(OldQuery query, Func<OldRow, T> map, CancellationToken cancel, params (string Name, object Value)[] values)
    {
        await _one.WaitAsync(cancel);
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    await using var command = new SqlCommand(OldQuery.Check(query.Sql), await Open(cancel)) { CommandTimeout = 90 };
                    foreach (var (name, value) in values)
                        command.Parameters.Add(value switch
                        {
                            // SQL Server would read a date written as text in the language of the login
                            DateOnly d => new SqlParameter(name, SqlDbType.Date) { Value = d.ToDateTime(TimeOnly.MinValue) },
                            DateTime t => new SqlParameter(name, SqlDbType.DateTime) { Value = t },
                            Guid g => new SqlParameter(name, SqlDbType.UniqueIdentifier) { Value = g },
                            long n => new SqlParameter(name, SqlDbType.BigInt) { Value = n },
                            int n => new SqlParameter(name, SqlDbType.Int) { Value = n },
                            _ => throw new ArgumentException($"{name} has a type that is not used here."),
                        });
                    List<T> rows = [];
                    await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SingleResult, cancel);
                    var row = new OldRow(reader);
                    while (await reader.ReadAsync(cancel)) rows.Add(map(row));
                    return rows;
                }
                catch (Exception e) when (e is SqlException or InvalidOperationException && !cancel.IsCancellationRequested && attempt < Tries && _answered && !Hopeless(e))
                {
                    await Close();
                    await Task.Delay(TimeSpan.FromSeconds(2 * attempt), cancel);
                }
            }
        }
        catch (SqlException e) when (!cancel.IsCancellationRequested) { throw Explain(e); }
        finally { _one.Release(); }
    }

    // a wrong password would lock the login if it was tried again and again
    private static bool Hopeless(Exception e) => e is not SqlException s || s.Number is 18456 or 4060 or 18452 or 18470 or 18486 or 18487 or 18488 or 229 or 208 or 207;

    private static Problem Explain(SqlException e) => e.Number switch
    {
        18456 or 18452 or 18470 or 18486 or 18487 or 18488 => new("SQL Server does not accept this user and password.", "password"),
        4060 => new("This user cannot open a database with this name.", "database"),
        208 or 207 => new("This database does not look like the old system. Check the name of the database.", "database"),
        229 => new("This user may not read the old system's tables. Ask for a login with the role db_datareader.", "user"),
        -2 => new("SQL Server took too long to answer. Try again when it is less busy.", "server"),
        -2146893019 => new("The certificate of the server is not trusted by this computer. Untick the certificate check, or install the certificate.", "checkCertificate"),
        _ => new($"SQL Server cannot be reached. Check the address, the port and the firewall. (Code {e.Number})", "server"),
    };

    private async Task Close()
    {
        if (_connection is null) return;
        await _connection.DisposeAsync();
        _connection = null;
    }

    public async ValueTask DisposeAsync() { await Close(); _one.Dispose(); }
}
