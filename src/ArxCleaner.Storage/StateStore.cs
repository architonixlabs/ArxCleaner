using System.Globalization;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArxCleaner.Core;
using Microsoft.Data.Sqlite;

namespace ArxCleaner.Storage;

public sealed class StorageException(string message, Exception? inner = null) : Exception(message, inner);

public sealed record ScanListEntry(string Id, DateTimeOffset StartedAt, ScanSource Source, string Roots, long Files, long LogicalBytes);

public enum FindingSort { LogicalSize, Path, LastActivity }

public sealed record FindingQuery
{
    public FindingCategory? Category { get; init; }
    public FindingTags Tag { get; init; }
    public string? PathContains { get; init; }
    public FindingSort Sort { get; init; }
    public bool Ascending { get; init; }
    public int Offset { get; init; }
    public int Limit { get; init; } = 200;
}

/// <summary>
/// Local, owner-only history in one SQLite file. Contains paths, so nothing here is ever exported directly.
/// </summary>
public sealed class StateStore : IDisposable
{
    public const string DatabaseName = "state.db";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Applied in order. Never edit a released entry; append a new one.</summary>
    private static readonly string[] Migrations =
    [
        """
        CREATE TABLE scans(id TEXT PRIMARY KEY, started INTEGER NOT NULL, status TEXT NOT NULL, json TEXT) WITHOUT ROWID;
        CREATE TABLE directories(scan_id TEXT NOT NULL REFERENCES scans(id) ON DELETE CASCADE, id INTEGER NOT NULL, parent_id INTEGER NOT NULL,
            name TEXT NOT NULL, depth INTEGER NOT NULL, logical INTEGER NOT NULL, allocated INTEGER NOT NULL, files INTEGER NOT NULL, directories INTEGER NOT NULL,
            newest INTEGER, incomplete INTEGER NOT NULL, PRIMARY KEY(scan_id, id)) WITHOUT ROWID;
        CREATE INDEX directories_parent ON directories(scan_id, parent_id, logical DESC);
        CREATE TABLE findings(scan_id TEXT NOT NULL REFERENCES scans(id) ON DELETE CASCADE, id TEXT NOT NULL, category INTEGER NOT NULL, tags INTEGER NOT NULL,
            path TEXT NOT NULL, logical INTEGER NOT NULL, activity INTEGER, json TEXT NOT NULL, PRIMARY KEY(scan_id, id)) WITHOUT ROWID;
        CREATE INDEX findings_size ON findings(scan_id, logical DESC);
        CREATE TABLE issues(scan_id TEXT NOT NULL REFERENCES scans(id) ON DELETE CASCADE, seq INTEGER NOT NULL, code INTEGER NOT NULL, path TEXT NOT NULL,
            PRIMARY KEY(scan_id, seq)) WITHOUT ROWID;
        CREATE TABLE pins(volume_key TEXT NOT NULL, path TEXT NOT NULL, created INTEGER NOT NULL, PRIMARY KEY(volume_key, path)) WITHOUT ROWID;
        CREATE TABLE settings(key TEXT PRIMARY KEY, value TEXT NOT NULL) WITHOUT ROWID;
        """,
    ];

    private readonly string _connectionString;

    public StateStore(string directory)
    {
        Folder = Path.GetFullPath(directory);
        try
        {
            CreatePrivateFolder(Folder);
            var file = Path.Combine(Folder, DatabaseName);
            if (!OperatingSystem.IsWindows())
            {
                // Create the file ourselves so it is never briefly readable by others. SQLite copies this mode to its side files.
                using (new FileStream(file, new FileStreamOptions { Mode = FileMode.OpenOrCreate, Access = FileAccess.ReadWrite, Share = FileShare.ReadWrite, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite })) { }
                File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            _connectionString = new SqliteConnectionStringBuilder { DataSource = file, ForeignKeys = true, DefaultTimeout = 15 }.ToString();
            try { Guard(() => { Migrate(); return 0; }); }
            catch
            {
                // Release the file, so the user can move a damaged one out of the way.
                Dispose();
                throw;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new StorageException("ArxCleaner's data folder cannot be created or opened.", e);
        }
    }

    public string Folder { get; }

    private static void CreatePrivateFolder(string folder)
    {
        if (OperatingSystem.IsWindows())
        {
            if (Directory.Exists(folder)) return;
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            Directory.CreateDirectory(Path.GetDirectoryName(folder) ?? folder);
            security.CreateDirectory(folder);
            return;
        }

        const UnixFileMode owner = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        if (!Directory.Exists(folder)) { Directory.CreateDirectory(folder, owner); return; }
        if ((File.GetUnixFileMode(folder) & ~owner) == 0) return;
        // Do not change permissions on a shared folder someone pointed us at by mistake.
        if (Directory.EnumerateFileSystemEntries(folder).Any(e => Path.GetFileName(e) != DatabaseName))
            throw new StorageException("The chosen data folder is readable by other users and already contains other files. Choose an empty or private folder.");
        File.SetUnixFileMode(folder, owner);
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            connection.Open();
            // WAL lets the window read while a scan writes. secure_delete clears paths from freed pages.
            Execute(connection, "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA secure_delete=ON;");
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private void Migrate()
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: false);
        var version = Convert.ToInt32(Scalar(connection, "PRAGMA user_version"), CultureInfo.InvariantCulture);
        if (version > Migrations.Length)
            throw new StorageException("This data was written by a newer version of ArxCleaner. Update ArxCleaner, or choose another data folder.");
        for (var i = version; i < Migrations.Length; i++) Execute(connection, Migrations[i]);
        if (version < Migrations.Length) Execute(connection, $"PRAGMA user_version={Migrations.Length}");
        // A scan is only visible once it finishes. Anything older than a day was interrupted.
        Execute(connection, "DELETE FROM scans WHERE status='running' AND started<$t", ("$t", DateTimeOffset.UtcNow.AddDays(-1).UtcTicks));
        transaction.Commit();
    }

    /// <summary>Turns SQLite failures into messages that say what to do and contain no paths.</summary>
    private static T Guard<T>(Func<T> action)
    {
        try { return action(); }
        catch (SqliteException e)
        {
            throw new StorageException(e.SqliteErrorCode switch
            {
                5 or 6 => "ArxCleaner's data is in use by another window or command. Try again in a moment.",
                8 or 14 => "ArxCleaner's data folder cannot be written to.",
                11 or 26 => "ArxCleaner's data file is damaged. Close ArxCleaner, rename state.db in its data folder, and start again. Pins are kept in that file, so they will need to be set again.",
                13 => "There is not enough disk space to save this scan. Set ARXCLEANER_STATE to a folder on another drive and try again.",
                _ => $"ArxCleaner's data could not be read or written (code {e.SqliteErrorCode}).",
            }, e);
        }
    }

    // Scans

    public ScanWriter BeginScan(string id, DateTimeOffset started) => Guard(() =>
    {
        var connection = Open();
        try
        {
            Execute(connection, "INSERT INTO scans(id,started,status) VALUES($id,$t,'running')", ("$id", id), ("$t", started.UtcTicks));
            return new ScanWriter(connection, id);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    });

    public IReadOnlyList<ScanListEntry> ListScans() => Query("SELECT json FROM scans WHERE status='complete' ORDER BY started DESC, id",
        r => Deserialize<ScanSession>(r.GetString(0)))
        .Select(s => new ScanListEntry(s.Id, s.StartedAt, s.Source, string.Join(", ", s.Roots), s.Files, s.LogicalBytes)).ToList();

    public ScanSession? GetScan(string id) =>
        Query("SELECT json FROM scans WHERE id=$id AND status='complete'", r => Deserialize<ScanSession>(r.GetString(0)), ("$id", id)).SingleOrDefault();

    public IReadOnlyList<Finding> GetFindings(string scanId) =>
        Query("SELECT json FROM findings WHERE scan_id=$s ORDER BY id", r => Deserialize<Finding>(r.GetString(0)), ("$s", scanId));

    public Finding? GetFinding(string scanId, string findingId) =>
        Query("SELECT json FROM findings WHERE scan_id=$s AND id=$f", r => Deserialize<Finding>(r.GetString(0)), ("$s", scanId), ("$f", findingId)).SingleOrDefault();

    public (IReadOnlyList<Finding> Items, long Total) QueryFindings(string scanId, FindingQuery query)
    {
        var where = "scan_id=$s";
        var parameters = new List<(string, object)> { ("$s", scanId) };
        if (query.Category is { } category) { where += " AND category=$c"; parameters.Add(("$c", (int)category)); }
        if (query.Tag != FindingTags.None) { where += " AND (tags & $t)<>0"; parameters.Add(("$t", (int)query.Tag)); }
        if (!string.IsNullOrWhiteSpace(query.PathContains))
        {
            where += @" AND path LIKE $p ESCAPE '\'";
            var escaped = query.PathContains.Trim().Replace(@"\", @"\\", StringComparison.Ordinal).Replace("%", @"\%", StringComparison.Ordinal).Replace("_", @"\_", StringComparison.Ordinal);
            parameters.Add(("$p", $"%{escaped}%"));
        }

        var column = query.Sort switch { FindingSort.Path => "path", FindingSort.LastActivity => "activity", _ => "logical" };
        var total = Query($"SELECT COUNT(*) FROM findings WHERE {where}", r => r.GetInt64(0), [.. parameters]).Single();
        parameters.Add(("$limit", Math.Clamp(query.Limit, 1, 1000)));
        parameters.Add(("$offset", Math.Max(0, query.Offset)));
        var items = Query($"SELECT json FROM findings WHERE {where} ORDER BY {column} {(query.Ascending ? "ASC" : "DESC")}, path, id LIMIT $limit OFFSET $offset",
            r => Deserialize<Finding>(r.GetString(0)), [.. parameters]);
        return (items, total);
    }

    /// <summary>Folders directly inside <paramref name="parentId"/>, largest first. Parent 0 lists the scanned roots.</summary>
    public IReadOnlyList<DirectoryRow> GetFolders(string scanId, long parentId, string parentPath, int limit = 500) => Query(
        "SELECT id,parent_id,name,depth,logical,allocated,files,directories,newest,incomplete FROM directories WHERE scan_id=$s AND parent_id=$p ORDER BY logical DESC, name LIMIT $l",
        r => new DirectoryRow(r.GetInt64(0), r.GetInt64(1), r.GetString(2), parentId == 0 ? r.GetString(2) : PathScope.Join(parentPath, r.GetString(2)), r.GetInt32(3),
            r.GetInt64(4), r.GetInt64(5), r.GetInt64(6), r.GetInt64(7), r.IsDBNull(8) ? null : new DateTimeOffset(r.GetInt64(8), TimeSpan.Zero), r.GetBoolean(9)),
        ("$s", scanId), ("$p", parentId), ("$l", limit));

    public IReadOnlyList<ScanIssue> GetIssues(string scanId, int limit = 1000) => Query(
        "SELECT code,path FROM issues WHERE scan_id=$s ORDER BY code DESC, seq LIMIT $l",
        r => new ScanIssue((ScanIssueCode)r.GetInt32(0), r.GetString(1)), ("$s", scanId), ("$l", limit));

    public void ApplyRetention(int keepScans, int keepDays) => Guard(() =>
    {
        using var connection = Open();
        return Execute(connection, """
            DELETE FROM scans WHERE status='complete' AND
              (started<$t OR id NOT IN (SELECT id FROM scans WHERE status='complete' ORDER BY started DESC, id LIMIT $n))
            """, ("$t", DateTimeOffset.UtcNow.AddDays(-keepDays).UtcTicks), ("$n", Math.Max(1, keepScans)));
    });

    /// <summary>Removes every scan. Pins and settings are kept, because losing a pin would weaken protection.</summary>
    public void ClearHistory() => Guard(() =>
    {
        using var connection = Open();
        Execute(connection, "DELETE FROM scans");
        Execute(connection, "VACUUM");
        Execute(connection, "PRAGMA wal_checkpoint(TRUNCATE)");
        return 0;
    });

    // Pins

    public IReadOnlyList<Pin> GetPins() => Query("SELECT volume_key,path,created FROM pins ORDER BY volume_key,path",
        r => new Pin(r.GetString(0), r.GetString(1), new DateTimeOffset(r.GetInt64(2), TimeSpan.Zero)));

    public void AddPin(Pin pin) => Guard(() =>
    {
        using var connection = Open();
        return Execute(connection, "INSERT INTO pins(volume_key,path,created) VALUES($v,$p,$t) ON CONFLICT DO NOTHING",
            ("$v", pin.VolumeKey), ("$p", pin.Path), ("$t", pin.CreatedAt.UtcTicks));
    });

    public bool RemovePin(string volumeKey, string path) => Guard(() =>
    {
        using var connection = Open();
        return Execute(connection, "DELETE FROM pins WHERE volume_key=$v AND path=$p", ("$v", volumeKey), ("$p", path)) > 0;
    });

    // Settings

    public T? GetSetting<T>(string key) where T : class =>
        Query("SELECT value FROM settings WHERE key=$k", r => Deserialize<T>(r.GetString(0)), ("$k", key)).SingleOrDefault();

    public void SetSetting<T>(string key, T value) where T : class => Guard(() =>
    {
        using var connection = Open();
        return Execute(connection, "INSERT INTO settings(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value",
            ("$k", key), ("$v", JsonSerializer.Serialize(value, Json)));
    });

    public void Dispose()
    {
        using var connection = new SqliteConnection(_connectionString);
        SqliteConnection.ClearPool(connection);
    }

    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params (string Name, object Value)[] parameters) => Guard(() =>
    {
        using var connection = Open();
        using var command = Command(connection, sql, parameters);
        using var reader = command.ExecuteReader();
        var results = new List<T>();
        while (reader.Read()) results.Add(map(reader));
        return results;
    });

    private static T Deserialize<T>(string json)
    {
        try { return JsonSerializer.Deserialize<T>(json, Json) ?? throw new StorageException("A stored record is empty."); }
        catch (JsonException e) { throw new StorageException("A stored record cannot be read by this version. Run “arxcleaner history clear” to start again.", e); }
    }

    private static SqliteCommand Command(SqliteConnection connection, string sql, (string Name, object Value)[] parameters)
    {
        var command = connection.CreateCommand();
#pragma warning disable CA2100 // Every statement is a constant or is assembled from constants above. Values are always parameters.
        command.CommandText = sql;
#pragma warning restore CA2100
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        return command;
    }

    private static int Execute(SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = Command(connection, sql, parameters);
        return command.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection connection, string sql)
    {
        using var command = Command(connection, sql, []);
        return command.ExecuteScalar();
    }

    /// <summary>
    /// Writes one scan in batches. The scan stays hidden until <see cref="Complete"/>; disposing before that removes it.
    /// </summary>
    public sealed class ScanWriter : IDisposable
    {
        private const int BatchSize = 2000;
        private readonly SqliteConnection _connection;
        private readonly string _scanId;
        private readonly SqliteCommand _directory, _finding, _issue;
        private SqliteTransaction? _transaction;
        private int _pending, _issueSequence;
        private bool _completed;

        internal ScanWriter(SqliteConnection connection, string scanId)
        {
            (_connection, _scanId) = (connection, scanId);
            _directory = Prepare("INSERT INTO directories VALUES($s,$a,$b,$c,$d,$e,$f,$g,$h,$i,$j)", 10);
            _finding = Prepare("INSERT INTO findings VALUES($s,$a,$b,$c,$d,$e,$f,$g) ON CONFLICT DO NOTHING", 7);
            _issue = Prepare("INSERT INTO issues VALUES($s,$a,$b,$c)", 3);
        }

        private SqliteCommand Prepare(string sql, int count)
        {
            var command = Command(_connection, sql, [("$s", _scanId)]);
            for (var i = 0; i < count; i++) command.Parameters.Add(new SqliteParameter("$" + (char)('a' + i), null));
            return command;
        }

        public void Write(DirectoryRow row) => Run(_directory, row.Id, row.ParentId, row.Name, row.Depth, row.LogicalBytes, row.AllocatedBytes,
            row.Files, row.Directories, row.Newest?.UtcTicks, row.Incomplete);

        public void Write(Finding finding) => Run(_finding, finding.Id, (int)finding.Category, (int)finding.Tags, finding.Path, finding.LogicalBytes,
            finding.LastActivity?.UtcTicks, JsonSerializer.Serialize(finding, Json));

        public void Write(ScanIssue issue) => Run(_issue, _issueSequence++, (int)issue.Code, issue.Path);

        private void Run(SqliteCommand command, params object?[] values) => Guard(() =>
        {
            _transaction ??= _connection.BeginTransaction();
            command.Transaction = _transaction;
            for (var i = 0; i < values.Length; i++) command.Parameters[i + 1].Value = values[i] ?? DBNull.Value;
            command.ExecuteNonQuery();
            if (++_pending >= BatchSize) Flush();
            return 0;
        });

        private void Flush()
        {
            _transaction?.Commit();
            _transaction?.Dispose();
            _transaction = null;
            _pending = 0;
        }

        public void Complete(ScanSession session) => Guard(() =>
        {
            Flush();
            Execute(_connection, "UPDATE scans SET status='complete', json=$j WHERE id=$id", ("$j", JsonSerializer.Serialize(session, Json)), ("$id", _scanId));
            _completed = true;
            return 0;
        });

        public void Dispose()
        {
            try
            {
                _transaction?.Rollback();
                _transaction?.Dispose();
                if (!_completed) Execute(_connection, "DELETE FROM scans WHERE id=$id", ("$id", _scanId));
            }
            catch (SqliteException)
            {
                // The original failure is already on its way to the user. Start-up removes the hidden remainder.
            }

            _directory.Dispose();
            _finding.Dispose();
            _issue.Dispose();
            _connection.Dispose();
        }
    }
}
