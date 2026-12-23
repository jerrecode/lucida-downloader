using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace LucidaDownloader;

public record Options
{
    public bool Advanced { get; set; }
    public string Downloads { get; set; } = Profile.Downloads();
    public string Output { get; set; } = "Original";

    [JsonIgnore]
    public string Destination => Advanced ? Root : Downloads;

    public string Root { get; set; } =
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Music",
            "lucida-downloader"
        );
    public string Template { get; set; } =
        "{albumartist}/{year} - {album}/Disc {disc}/{track} - {title}";
    public int Parallel { get; set; } = 2;
    public int PerHost { get; set; } = 1;
    public int Limit { get; set; }
    public int Retries { get; set; } = 3;
    public int Reserve { get; set; } = 128;
    public int MinKbps { get; set; }
    public bool Lossless { get; set; }
    public bool Albums { get; set; }
    public bool SkipHash { get; set; } = true;
    public string Theme { get; set; } = "Dark";
    public string Preferred { get; set; } = "";
}

public record Song
{
    public bool MetadataOnly { get; set; }
    public string Origin { get; set; } = "";
    public string License { get; set; } = "";
    public string ArchiveHash { get; set; } = "";
    public string VariantGroup { get; set; } = "";
    public bool Original { get; set; }
    public long Bytes { get; set; }

    [JsonIgnore]
    public string FileSize => Bytes > 0 ? $"{Bytes / 1048576d:N1} MiB" : "";

    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Album { get; set; } = "";
    public string AlbumArtist { get; set; } = "";
    public string Genre { get; set; } = "";
    public string Subgenre { get; set; } = "";
    public string ReleaseDate { get; set; } = "";
    public string Producer { get; set; } = "";
    public string[] TrackArt { get; set; } = [];
    public string[] AlbumArt { get; set; } = [];
    public string[] ArtistArt { get; set; } = [];
    public string Isrc { get; set; } = "";
    public string Composer { get; set; } = "";
    public string Copyright { get; set; } = "";
    public uint Bpm { get; set; }
    public string Key { get; set; } = "";
    public string Publisher { get; set; } = "";
    public string Label { get; set; } = "";
    public string Upc { get; set; } = "";
    public string Explicit { get; set; } = "";
    public string ServiceId { get; set; } = "";
    public uint Year { get; set; }
    public uint Track { get; set; }
    public uint Disc { get; set; }
    public int Ms { get; set; }
    public int Kbps { get; set; }
    public int Hz { get; set; }
    public int Bits { get; set; }
    public int Channels { get; set; }
    public string Format { get; set; } = "";
    public bool Lucida { get; set; }
    public string PathName { get; set; } = "";
    public string Hash { get; set; } = "";
    public long Stamp { get; set; }
    public string Notes { get; set; } = "";

    [JsonIgnore]
    public string Host => Uri.TryCreate(Url, UriKind.Absolute, out var u) ? u.Host : "Local";

    [JsonIgnore]
    public string Quality =>
        $"{Format.ToUpperInvariant()} {(Kbps > 0 ? Kbps + " kb/s" : "")} {(Hz > 0 ? Hz + " Hz" : "")} {(Bits > 0 ? Bits + " bit" : "")}".Trim();

    [JsonIgnore]
    public string Duration => Ms > 0 ? TimeSpan.FromMilliseconds(Ms).ToString(@"mm\:ss") : "";
}

public class Job : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    (string?, long, long, long, long, string?, int, string?,DateTime) prior;
    public void Update()
    {
        var current = (State,Done,Size,Speed,ElapsedMs/1000,Output,Priority,Info,Due);
        if (prior == current) return;
        prior=current;
        PropertyChanged?.Invoke(this,new(null));
    }
    [JsonIgnore] public string LiveStatus => State + "   " + Progress;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Output { get; set; } = "Original";
    public bool? Advanced { get; set; }
    public Song Source { get; set; } = new();
    public Song? Result { get; set; }
    public string State { get; set; } = "Queued";
    public string Info { get; set; } = "";
    public string Root { get; set; } = "";
    public string Validator { get; set; } = "";
    public int Tries { get; set; }
    public long QueueOrder { get; set; }
    public int Priority { get; set; }
    public int Limit { get; set; }
    public DateTime Due { get; set; }
    public bool Lossless { get; set; }
    public long Size { get; set; }
    public long Done { get; set; }
    public Song? Publishing { get; set; }
    public long ActiveMs { get; set; }
    [JsonIgnore] public long StartedAt;
    [JsonIgnore] public long ElapsedMs => ActiveMs + (StartedAt == 0 ? 0 : Math.Max(0, Environment.TickCount64 - StartedAt));
    static string Clock(long seconds) => $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}";
    [JsonIgnore] public string ActiveTime => Clock(ElapsedMs / 1000);
    [JsonIgnore] public long Average => ElapsedMs < 1 ? 0 : (long)(1000d * Done / ElapsedMs);
    internal void Checkpoint(bool stop)
    {
        if (StartedAt == 0) return;
        long now = Environment.TickCount64;
        ActiveMs += Math.Max(0, now - StartedAt);
        StartedAt = stop ? 0 : now;
    }

    [JsonIgnore]
    public long Speed { get; set; }

    [JsonIgnore]
    public string Part
    {
        get
        {
            var current = Path.Combine(Root, ".lucida-downloader-" + Id + ".part");
            var previous = Path.Combine(Root, ".cadenza-" + Id + ".part");
            return !File.Exists(current) && File.Exists(previous) ? previous : current;
        }
    }

    [JsonIgnore]
    public string Title => (Result ?? Source).Title;

    [JsonIgnore]
    public string Artist => (Result ?? Source).Artist;

    [JsonIgnore]
    public string Host => Source.Host;

    [JsonIgnore]
    public string Quality => (Result ?? Source).Quality;

    [JsonIgnore]
    public string Progress =>
        State == "Completed" ? "100%"
        : Size > 0 ? $"{100.0 * Done / Size:F1}%"
        : "—";

    [JsonIgnore]
    public string Transfer =>
        $"{Done / 1048576d:N1} / {(Size > 0 ? (Size / 1048576d).ToString("N1") : "?")} MiB";

    [JsonIgnore]
    public string Rate => Speed > 0 ? $"{Speed / 1024:N0} KiB/s" : "";

    [JsonIgnore]
    public string Eta
    {
        get
        {
            if (State != "Downloading" || Size <= Done || Speed <= 0) return "";
            double rate = Average > 0 ? 0.7 * Speed + 0.3 * Average : Speed;
            return Clock((long)Math.Ceiling((Size - Done) / rate));
        }
    }

    [JsonIgnore]
    public string Schedule => Due > DateTime.UtcNow ? Due.ToLocalTime().ToString("g") : "";
}

public static class Rules
{
    public static readonly string[] Formats =
    [
        "mp3",
        "flac",
        "m4a",
        "ogg",
        "opus",
        "wav",
        "aiff",
        "wma",
        "aac",
    ];

    public static string Ext(string p) => Path.GetExtension(p).TrimStart('.').ToLowerInvariant();

    public static string Normalize(string s) =>
        Regex.Replace(s.Normalize().ToLowerInvariant(), @"[^\p{L}\p{Nd}]", "");

    public static string Url(string input)
    {
        if (
            input.Length > 8192
            || !Uri.TryCreate(input.Trim(), UriKind.Absolute, out var u)
            || u.UserInfo != ""
            || u.Host == ""
            || !(u.Scheme == "https" || u.Scheme == "http" && u.IsLoopback)
        )
            throw new InvalidDataException("Use HTTPS without embedded credentials.");
        var b = new UriBuilder(u) { Fragment = "" };
        if (
            u.Query.Length > 0
            && !Regex.IsMatch(
                u.Query,
                "token|signature|credential|password|api.key|auth|[?&]key=",
                RegexOptions.IgnoreCase
            )
        )
            b.Query = string.Join(
                '&',
                u.Query[1..]
                    .Split('&')
                    .Where(x =>
                        !Regex.IsMatch(x, "^(utm_.*?|fbclid|gclid)=", RegexOptions.IgnoreCase)
                    )
            );
        else if (u.Query.Length > 0)
            throw new InvalidDataException(
                "Secret-bearing links are not supported. Queue URLs persist locally."
            );
        return b.Uri.AbsoluteUri;
    }

    public static string Clean(string s)
    {
        s = Regex.Replace(s.Normalize(), @"[\p{C}<>:""/\\|?*]", "_").Trim().TrimEnd('.', ' ');
        if (s.Length > 70)
            s = s[..70].TrimEnd('.', ' ');
        if (s.Length > 0 && char.IsHighSurrogate(s[^1]))
            s = s[..^1];
        if (
            Regex.IsMatch(
                s,
                @"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])($|\.)",
                RegexOptions.IgnoreCase
            )
        )
            s = "_" + s;
        return s.Length == 0 ? "Unknown" : s;
    }

    public static string Target(Options o, Song s)
    {
        var fields = new Dictionary<string, string>
        {
            { "title", s.Title },
            { "artist", s.Artist },
            { "albumartist", s.AlbumArtist == "" ? s.Artist : s.AlbumArtist },
            { "album", s.Album == "" ? "Singles" : s.Album },
            { "genre", s.Genre },
            { "year", s.Year > 0 ? s.Year.ToString() : "Undated" },
            { "track", s.Track.ToString("00") },
            { "disc", Math.Max(1, s.Disc).ToString("00") },
            { "quality", s.Quality },
            { "format", s.Format },
        };
        if (!Formats.Contains(s.Format) || !Path.IsPathFullyQualified(o.Root))
            throw new InvalidDataException("Invalid extension or root");
        var parts = o.Template.Split('/');
        if (parts.Length > 10 || parts.Any(x => x.Trim() is "" or "." or ".."))
            throw new InvalidDataException("Invalid template");
        var path = Path.Combine(
            o.Root,
            Path.Combine(
                parts
                    .Select(x =>
                        Clean(Regex.Replace(x, @"\{(\w+)\}", m => Clean(fields[m.Groups[1].Value])))
                    )
                    .ToArray()
            )
                + "."
                + s.Format
        );
        if (OperatingSystem.IsWindows() && path.Length > 240)
            throw new IOException("Shorten library root or template");
        return path;
    }

    public static void SafeDir(string root, string dir)
    {
        var rel = Path.GetRelativePath(root, dir);
        if (Path.IsPathRooted(rel) || rel.Split(Path.DirectorySeparatorChar).Contains(".."))
            throw new IOException("Outside library");
        var d = root;
        foreach (var x in new[] { "." }.Concat(rel.Split(Path.DirectorySeparatorChar)))
        {
            d = Path.Combine(d, x);
            if (new DirectoryInfo(Path.GetFullPath(d)).LinkTarget != null)
                throw new IOException("Linked directory refused");
            Directory.CreateDirectory(d);
        }
    }

    public static bool Match(Song a, Song b) =>
        a.Isrc.Length >= 10
        && a.Isrc.Equals(b.Isrc, StringComparison.OrdinalIgnoreCase)
        && Normalize(a.Title) == Normalize(b.Title)
        && Normalize(a.Artist) == Normalize(b.Artist)
        && a.Explicit == b.Explicit
        && a.Ms > 0
        && Math.Abs(a.Ms - b.Ms) <= 2000;

    public static bool Lossless(Song s) =>
        s.Format is "flac" or "wav" or "aiff"
        || s.Format == "m4a" && s.Bits > 0 && s.Notes.Contains("Apple Lossless");

    public static int Rank(Song s, string preferred) =>
        (s.Host == preferred ? 1000000 : 0)
        + (Lossless(s) ? 100000 : 0)
        + s.Bits * 1000
        + s.Hz / 100
        + s.Kbps;
}

public sealed partial class Store
{
    readonly string cs;

    public Store(string dir)
    {
        Directory.CreateDirectory(dir);
        cs = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(dir, "music.db"),
        }.ToString();
        stateHome = dir;
        if (File.Exists(DbPath))
            EnsureLibrary();
    }

    void Initialize(string dir)
    {
        using var c = Connect();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA user_version";
        var version = (long)cmd.ExecuteScalar()!;
        if (version > 2)
            throw new Exception("Newer database");
        if (version == 2)
            return;
        if (version == 1)
        {
            var path = Path.Combine(dir, "before-v2-" + DateTime.UtcNow.Ticks + ".db");
            using var backup = new SqliteConnection(
                new SqliteConnectionStringBuilder { DataSource = path }.ToString()
            );
            backup.Open();
            c.BackupDatabase(backup);
        }
        Schema(
            "PRAGMA journal_mode=WAL; CREATE TABLE IF NOT EXISTS jobs(id TEXT PRIMARY KEY,data TEXT); CREATE TABLE IF NOT EXISTS songs(path TEXT PRIMARY KEY,stamp INTEGER,hash TEXT,artist TEXT,album TEXT,title TEXT,genre TEXT,year INTEGER,format TEXT,data TEXT); CREATE INDEX IF NOT EXISTS hashes ON songs(hash); CREATE INDEX IF NOT EXISTS artists ON songs(artist,album); CREATE TABLE IF NOT EXISTS prefs(id TEXT PRIMARY KEY,data TEXT); PRAGMA user_version=1;"
        );
        Schema(
            """
            BEGIN IMMEDIATE;
            CREATE VIRTUAL TABLE IF NOT EXISTS song_search USING fts5(body, tokenize='trigram');
            INSERT INTO song_search(rowid,body) SELECT rowid,artist||' '||title||' '||album||' '||genre||' '||year||' '||path FROM songs;
            CREATE TRIGGER search_insert AFTER INSERT ON songs BEGIN
              INSERT INTO song_search(rowid,body) VALUES(new.rowid,new.artist||' '||new.title||' '||new.album||' '||new.genre||' '||new.year||' '||new.path);
            END;
            CREATE TRIGGER search_update AFTER UPDATE ON songs BEGIN
              UPDATE song_search SET body=new.artist||' '||new.title||' '||new.album||' '||new.genre||' '||new.year||' '||new.path WHERE rowid=new.rowid;
            END;
            CREATE TRIGGER search_remove AFTER DELETE ON songs BEGIN
              DELETE FROM song_search WHERE rowid=old.rowid;
            END;
            PRAGMA user_version=2;
            COMMIT;
            """
        );
    }

    void Schema(string sql)
    {
        using var c = Connect();
        using var cmd = Cmd(c, sql);
        cmd.ExecuteNonQuery();
    }

    SqliteConnection Open()
    {
        EnsureLibrary();
        return Connect();
    }

    SqliteConnection Connect()
    {
        var c = new SqliteConnection(cs);
        c.Open();
        return c;
    }

    SqliteCommand Cmd(SqliteConnection c, string sql, params object[] args)
    {
        var m = c.CreateCommand();
        m.CommandText = sql;
        for (int i = 0; i < args.Length; i++)
            m.Parameters.AddWithValue("@p" + i, args[i]);
        return m;
    }

    public void Exec(string sql, params object[] args)
    {
        using var c = Open();
        using var m = Cmd(c, sql, args);
        m.ExecuteNonQuery();
    }

    public List<T> Query<T>(string sql, params object[] args)
    {
        using var c = Open();
        using var m = Cmd(c, sql, args);
        using var r = m.ExecuteReader();
        var list = new List<T>();
        while (r.Read())
            list.Add(JsonSerializer.Deserialize<T>(r.GetString(0))!);
        return list;
    }

    public void Put(string key, object v)
    {
        if (key == "settings")
        {
            WritePreferences((Options)v);
            return;
        }
        Exec("INSERT OR REPLACE INTO prefs VALUES(@p0,@p1)", key, JsonSerializer.Serialize(v));
    }

    public T? Get<T>(string key) =>
        key == "settings"
            ? (T)(object)Preferences()
            : Query<T>("SELECT data FROM prefs WHERE id=@p0", key).FirstOrDefault();

    public void Index(Song s) =>
        Exec(
            "INSERT INTO songs VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9) ON CONFLICT(path) DO UPDATE SET stamp=excluded.stamp,hash=excluded.hash,artist=excluded.artist,album=excluded.album,title=excluded.title,genre=excluded.genre,year=excluded.year,format=excluded.format,data=excluded.data",
            s.PathName,
            s.Stamp,
            s.Hash,
            s.Artist,
            s.Album,
            s.Title,
            s.Genre,
            s.Year,
            s.Format,
            JsonSerializer.Serialize(s)
        );

    public List<Song> Browse(string filter = "", string order = "artist", bool duplicates = false)
    {
        var col = order switch
        {
            "album" => "album",
            "genre" => "genre",
            "year" => "year DESC",
            "format" => "format",
            "recent" => "rowid DESC",
            "directory" => "path",
            "quality" => "json_extract(data,'$.Kbps') DESC",
            _ => "artist",
        };
        return Query<Song>(
            "SELECT data FROM songs WHERE "
                + (
                    filter.Length >= 3
                        ? "rowid IN (SELECT rowid FROM song_search WHERE song_search MATCH @p0) "
                        : "instr(lower(artist||' '||title||' '||album||' '||genre||' '||year||' '||path),lower(@p0))>0 "
                )
                + (
                    duplicates
                        ? "AND hash IN (SELECT hash FROM songs GROUP BY hash HAVING count(*)>1) "
                        : ""
                )
                + "ORDER BY "
                + col
                + ",album,json_extract(data,'$.Disc'),json_extract(data,'$.Track')",
            filter.Length >= 3 ? "\"" + filter.Replace("\"", "\"\"") + "\"" : filter
        );
    }
}
