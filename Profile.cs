using System.Runtime.InteropServices;

namespace LucidaDownloader;

static class Profile
{
    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath(
        in Guid folder,
        uint flags,
        IntPtr token,
        out IntPtr path
    );

    public static string StateDirectory()
    {
        var root = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify
        );
        if (!OperatingSystem.IsWindows())
        {
            var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            root =
                !string.IsNullOrEmpty(xdg) && Path.IsPathFullyQualified(xdg)
                    ? xdg
                    : Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                        ".local",
                        "share"
                    );
        }
        if (!Path.IsPathFullyQualified(root))
            throw new IOException("Unable to locate the user data directory.");
        return ResolveProfile(root);
    }

    internal static string ResolveProfile(string root)
    {
        var current = Path.Combine(root, "lucida-downloader");
        var previous = Path.Combine(root, "Cadenza");
        static bool HasState(string path) =>
            File.Exists(Path.Combine(path, "settings.json")) || File.Exists(Path.Combine(path, "music.db"));
        return !HasState(current) && HasState(previous) ? previous : current;
    }

    public static string Downloads()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (OperatingSystem.IsWindows())
        {
            var key = new Guid("374DE290-123F-4565-9164-39C4925E467B");
            if (SHGetKnownFolderPath(in key, 0, IntPtr.Zero, out var ptr) == 0)
            {
                try
                {
                    if (Marshal.PtrToStringUni(ptr) is string s && Path.IsPathFullyQualified(s))
                        return s;
                }
                finally
                {
                    Marshal.FreeCoTaskMem(ptr);
                }
            }
        }
        else
        {
            var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            var file = Path.Combine(
                string.IsNullOrEmpty(config) ? Path.Combine(home, ".config") : config,
                "user-dirs.dirs"
            );
            try
            {
                if (File.Exists(file))
                    foreach (var line in File.ReadLines(file))
                    {
                        if (!line.StartsWith("XDG_DOWNLOAD_DIR="))
                            continue;
                        var value = line.Split('=', 2)[1].Trim().Trim('"').Replace("$HOME", home);
                        if (Path.IsPathFullyQualified(value))
                            return value;
                    }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return Path.Combine(home, "Downloads");
    }

    public static void Write(string file, object data)
    {
        string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (
                var output = new FileStream(
                    temp,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None
                )
            )
            {
                JsonSerializer.Serialize(output, data);
                output.Flush(true);
            }
            if (Path.GetFileName(file) == "settings.json" && File.Exists(file))
                File.Replace(temp, file, file + ".bak");
            else File.Move(temp, file, true);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}

public sealed partial class Store
{
    readonly string stateHome;
    string SettingsFile => Path.Combine(stateHome, "settings.json");
    string QueueFolder => Path.Combine(stateHome, "queue");
    string DbPath => Path.Combine(stateHome, "music.db");
    readonly object schemaGate = new();
    bool initialized;

    public void EnsureLibrary()
    {
        lock (schemaGate)
        {
            if (initialized)
                return;
            Initialize(stateHome);
            initialized = true;
        }
    }

    public Options Preferences()
    {
        if (File.Exists(SettingsFile) || File.Exists(SettingsFile + ".bak"))
        {
            foreach (var file in new[] { SettingsFile, SettingsFile + ".bak" })
            {
                if (!File.Exists(file)) continue;
                try
                {
                    if (new FileInfo(file).Length > 1048576) throw new InvalidDataException();
                    var o = JsonSerializer.Deserialize<Options>(File.ReadAllText(file)) ?? throw new InvalidDataException();
                    if (o.Parallel is < 1 or > 8 || o.PerHost is < 1 or > 4 ||
                        !AudioOutput.Choices.Contains(o.Output) || !Path.IsPathFullyQualified(o.Downloads) ||
                        !Path.IsPathFullyQualified(o.Root) || string.IsNullOrWhiteSpace(o.Template) ||
                        o.Theme is not ("System" or "Light" or "Dark") || o.Limit is <0 or >1000000 ||
                        o.Retries is <0 or >10 || o.Reserve<0 || o.MinKbps<0)
                        throw new InvalidDataException();
                    if (file != SettingsFile) WritePreferences(o);
                    return o;
                }
                catch (Exception e) when (e is JsonException or InvalidDataException or ArgumentException)
                {
                    Diagnostics.Record("invalid-settings",e);
                    File.Move(file,file+"."+Guid.NewGuid().ToString("N")+".invalid");
                }
            }
        }
        var config = File.Exists(DbPath)
            ? Query<Options>("SELECT data FROM prefs WHERE id='settings'").FirstOrDefault()
            : null;
        config ??= new();
        WritePreferences(config);
        return config;
    }

    public void WritePreferences(Options config)
    {
        if (config.Advanced)
            EnsureLibrary();
        Profile.Write(SettingsFile, config);
    }

    public List<Job> LoadQueue()
    {
        Directory.CreateDirectory(QueueFolder);
        string marker = Path.Combine(QueueFolder, "migrated");
        if (!File.Exists(marker))
        {
            if (File.Exists(DbPath))
            {
                foreach (var job in Query<Job>("SELECT data FROM jobs ORDER BY rowid"))
                {
                    if (!File.Exists(JobFile(job)))
                        Save(job);
                }
            }
            Profile.Write(marker, true);
        }
        var items = new List<Job>();
        foreach (var file in Directory.EnumerateFiles(QueueFolder, "*.json"))
        {
            try
            {
                if (new FileInfo(file) is { Length: > 4194304 } or { LinkTarget: not null })
                    throw new InvalidDataException();
                using var input = File.OpenRead(file);
                var j = JsonSerializer.Deserialize<Job>(input) ?? throw new InvalidDataException();
                if (JobFile(j) != file || !Path.IsPathFullyQualified(j.Root) || j.Source?.Url == null ||
                    j.Source.MetadataOnly || j.Source.Title == null || j.Source.Format == null || j.Source.ArchiveHash == null || j.Source.Artist == null || j.State==null || j.Validator==null || j.Limit<0 || j.ActiveMs>3153600000000L || j.Size < 0 || j.ActiveMs < 0 ||
                    !AudioOutput.Choices.Contains(j.Output)) throw new InvalidDataException();
                Rules.Url(j.Source.Url);
                items.Add(j);
            }
            catch (Exception e) when (e is JsonException or InvalidDataException or ArgumentException)
            {
                Diagnostics.Record("invalid-queue-entry", e);
                File.Move(file,file+"."+Guid.NewGuid().ToString("N")+".invalid");
            }
            catch (IOException e) { Diagnostics.Record("queue-read",e); }
            catch (UnauthorizedAccessException e) { Diagnostics.Record("queue-access",e); }
        }
        return items.OrderBy(j=>j.QueueOrder).ToList();
    }

    string JobFile(Job j)
    {
        if (!Guid.TryParseExact(j.Id, "N", out _))
            throw new InvalidDataException("Invalid queue ID");
        return Path.Combine(QueueFolder, j.Id + ".json");
    }

    public void Save(Job j)
    {
        Directory.CreateDirectory(QueueFolder);
        Profile.Write(JobFile(j), j);
    }

    public void Batch(IEnumerable<Job> jobs, bool update = false)
    {
        foreach (var j in jobs)
            Save(j);
    }

    public string[] IndexedPaths()
    {
        if (!File.Exists(DbPath))
            return [];
        using var c = Open();
        using var cmd = Cmd(c, "SELECT path FROM songs");
        using var r = cmd.ExecuteReader();
        var paths = new List<string>();
        while (r.Read())
            paths.Add(r.GetString(0));
        return paths.ToArray();
    }
}
