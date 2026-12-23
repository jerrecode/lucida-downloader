using System.Diagnostics;
using System.Text.Json;

namespace LucidaDownloader;

public class Discovery(string home)
{
    DateTime nextArchive;
    readonly SemaphoreSlim serial = new(1);

    public async Task Reset()
    {
        await serial.WaitAsync();
        try
        {
            cache.Clear();
        }
        finally
        {
            serial.Release();
        }
    }

    readonly Dictionary<string, (DateTime When, byte[] Payload)> cache = new();
    static readonly string[] known =
    [
        "deezer.com",
        "deezer.page.link",
        "tidal.com",
        "soundcloud.com",
        "qobuz.com",
        "open.spotify.com", "spotify.link", "youtube.com", "youtu.be", "music.apple.com",
    ];

    public static bool Provider(string host) =>
        known.Any(x => host == x || host.EndsWith("." + x, StringComparison.Ordinal));

    public async Task<List<Song>> Resolve(
        string raw,
        bool force = false,
        CancellationToken ct = default
    )
    {
        string url = Rules.Url(raw);
        var u = new Uri(url);
        if (Archive.IsItem(u))
            return await Query("item", url, ct);
        var direct = !Provider(u.Host) && Rules.Formats.Contains(Rules.Ext(u.AbsolutePath));
        return await Query(direct && !force ? "direct" : "resolve", url, ct);
    }

    string catalogSignature = "";
    DateTime publicWait;
    public long CachedBytes => cache.Values.Sum(x => (long)x.Payload.Length);
    static List<Song> Decode(byte[] payload) =>
        JsonSerializer.Deserialize<List<Song>>(payload) ?? throw new InvalidDataException("Empty metadata response.");

    public async Task<List<Song>> Query(string op, string value, CancellationToken ct = default)
    {
        await serial.WaitAsync(ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            var catalog = new FileInfo(Path.Combine(home,"catalog.json"));
            var signature = catalog.Exists ? $"{catalog.Length}:{catalog.LastWriteTimeUtc.Ticks}" : "";
            if (catalogSignature != signature) { cache.Clear(); catalogSignature = signature; }
            var key = op + "|" + value;
            if (cache.TryGetValue(key, out var item) && item.When > DateTime.UtcNow.AddMinutes(-10))
                return Decode(item.Payload);
            if (op is not ("archive" or "item" or "direct"))
            {
                var delay = publicWait - DateTime.UtcNow;
                if (delay.TotalSeconds > 5) throw new InvalidDataException("Service cooling down. Try later.");
                if (delay > TimeSpan.Zero) await Task.Delay(delay,ct);
                publicWait = DateTime.UtcNow.AddMilliseconds(op=="search:Apple Music" ? 3200 : 650);
            }
            if (op is "item" or "archive")
            {
                var wait = nextArchive - DateTime.UtcNow;
                if (wait.TotalSeconds > 2)
                    throw new InvalidDataException(
                        $"Archive is rate-limited until {nextArchive.ToLocalTime():T}"
                    );
                if (wait > TimeSpan.Zero)
                    await Task.Delay(wait, ct);
                nextArchive = DateTime.UtcNow.AddSeconds(1);
            }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(60000);
            using var mem = new MemoryStream();
            await Run(
                op,
                value,
                async stream =>
                {
                    byte[] buf = new byte[32768];
                    int n;
                    while ((n = await stream.ReadAsync(buf, timeout.Token)) != 0)
                    {
                        if (mem.Length + n > 16000000)
                            throw new InvalidDataException("Collection too large");
                        mem.Write(buf, 0, n);
                    }
                },
                timeout.Token
            );
            var payload = mem.ToArray();
            var list = Decode(payload);
            if (list.Count > 10000) throw new InvalidDataException("Collection exceeds 10,000 rows.");
            bool normalized = false;
            foreach (var s in list)
            {
                var url = Rules.Url(s.Url);
                if (s.Url != url) { s.Url = url; normalized = true; }
                if (s.Title.Length > 1000 || s.Bytes < 0 || s.Bytes > 1000000000000L || s.Ms < 0)
                    throw new InvalidDataException();
            }
            if (normalized) payload = JsonSerializer.SerializeToUtf8Bytes(list);
            cache.Remove(key);
            while (cache.Count > 0 && (cache.Count >= 25 || CachedBytes + payload.Length > 8388608))
                cache.Remove(cache.Keys.First());
            if (payload.Length <= 2097152) cache[key] = (DateTime.UtcNow, payload);
            return list;
        }
        finally
        {
            serial.Release();
        }
    }

    public async Task Run(string op, string value, Func<Stream, Task> consume, CancellationToken ct)
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Bridge");
        var exe = Path.Combine(root, OperatingSystem.IsWindows() ? "node.exe" : "node");
        var pi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new System.Text.UTF8Encoding(false),
        };
        pi.ArgumentList.Add("--max-old-space-size=160");
        pi.ArgumentList.Add("--use-system-ca");
        pi.ArgumentList.Add("--use-env-proxy");
        pi.ArgumentList.Add(Path.Combine(root, "client.mjs"));
        pi.ArgumentList.Add(home);
        using var p = Process.Start(pi)!;
        using var reg = ct.Register(() =>
        {
            try
            {
                p.Kill(true);
            }
            catch { }
        });
        try
        {
            int retry = 60;
            p.ErrorDataReceived += (_, a) =>
            {
                if (
                    a.Data is string line
                    && line.StartsWith("COOLDOWN ")
                    && int.TryParse(line[9..], out int sec)
                )
                    retry = Math.Clamp(sec, 1, 31536000);
            };
            p.BeginErrorReadLine();
            await p.StandardInput.WriteAsync(JsonSerializer.Serialize(new { op, value }));
            p.StandardInput.Close();
            await consume(p.StandardOutput.BaseStream);
            await p.WaitForExitAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (p.ExitCode == 42)
                throw new InvalidDataException(
                    "This item is restricted or lacks a CC0 audio label."
                );
            if (p.ExitCode == 43)
            {
                if (op is "item" or "archive") nextArchive = DateTime.UtcNow.AddSeconds(retry);
                else publicWait = DateTime.UtcNow.AddSeconds(retry);
                throw new InvalidDataException($"Service requested a {retry} second pause.");
            }
            if (p.ExitCode == 44)
                throw new InvalidDataException("No supported public audio files in this item.");
            if (p.ExitCode == 41)
                throw new InvalidDataException(
                    "No Lucida modules configured. See the catalog and provider setup in README."
                );
            if (p.ExitCode != 0)
                throw new InvalidDataException(
                    "Lucida module refused the request or returned an error. Verify permissions and configuration."
                );
        }
        finally
        {
            if (!p.HasExited)
                p.Kill(true);
        }
    }
}
