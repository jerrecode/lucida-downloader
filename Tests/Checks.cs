using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace LucidaDownloader;

static partial class Checks
{
    static int count;

    static void Check(bool ok, string name)
    {
        if (!ok)
            throw new Exception(name);
        Console.WriteLine($"PASS {++count} {name}");
    }

    static byte[] Audio()
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        int n = 44100 * 4;
        w.Write("RIFF"u8);
        w.Write(n + 36);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(44100);
        w.Write(88200);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(n);
        for (int i = 0; i < n / 2; i++)
            w.Write((short)(Math.Sin(i * 440 * 2 * Math.PI / 44100) * 3000));
        return ms.ToArray();
    }

    public static async Task Run()
    {
        var root = Directory.CreateTempSubdirectory("lucida-downloaderTest").FullName;
        var wav = Audio();
        await Tagging(root);
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        string host = "http://127.0.0.1:" + ((IPEndPoint)server.LocalEndpoint).Port + "/";
        int ranges = 0,
            attempt = 0,
            drop = 0;
        async Task Respond(TcpClient client)
        {
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream);
            try
            {
                var path = (await reader.ReadLineAsync())!.Split(' ')[1];
                int pos = 0;
                string? line;
                while ((line = await reader.ReadLineAsync()) is { Length: > 0 })
                    if (line.StartsWith("Range: bytes="))
                        pos = int.Parse(line[13..^1]);
                if (pos > 0)
                    Interlocked.Increment(ref ranges);
                if (path.Contains("ignore"))
                    pos = 0;
                string status = pos == 0 ? "200 OK" : "206 Partial Content";
                if (path.Contains("denied"))
                    status = "403 Forbidden";
                if (path.Contains("busy") && Interlocked.Increment(ref attempt) == 1)
                    status = "429 Too Many Requests";
                var data = path.Contains("bad") ? new byte[200] : wav;
                string range =
                    pos == 0
                        ? ""
                        : $"Content-Range: bytes {pos}-{data.Length - 1}/{data.Length}\r\n";
                await stream.WriteAsync(
                    Encoding.ASCII.GetBytes(
                        $"HTTP/1.1 {status}\r\nConnection: close\r\nETag: \"test1\"\r\n{range}Retry-After: 3\r\nContent-Length: {data.Length - pos}\r\n\r\n"
                    )
                );
                if (path.Contains("drop") && Interlocked.Increment(ref drop) == 1)
                {
                    await stream.WriteAsync(data.AsMemory(0, 50000));
                    return;
                }
                await stream.WriteAsync(data.AsMemory(pos));
            }
            catch (IOException) { }
            finally
            {
                client.Dispose();
            }
        }
        _ = Task.Run(async () =>
        {
            while (true)
                _ = Respond(await server.AcceptTcpClientAsync());
        });
        foreach (var ext in new[] { "flac", "mp3", "m4a", "ogg" })
        {
            var file = Path.Combine(root, "fixture." + ext);
            File.Copy(
                Path.Combine(AppContext.BaseDirectory, "Tests", "Audio", "note." + ext),
                file
            );
            Media.Read(
                file,
                new Song
                {
                    Artist = "Test",
                    Title = "Note",
                    Track = 3,
                    Album = "Album",
                    Year = 2026,
                    Lucida = true,
                },
                true
            );
            var verify = Media.Read(file);
            Check(
                verify.Artist == "Test"
                    && verify.Track == 3
                    && verify.Title == "Note"
                    && verify.Ms >= 950,
                ext + " tags and duration"
            );
        }
        var db = new Store(root);
        var o = new Options
        {
            Advanced = true,
            Albums = true,
            Root = Path.Combine(root, "Library"),
            SkipHash = false,
        };
        db.Put("settings", o);
        var e = new Engine(db, root);
        Check(e.Config.Root == o.Root, "configuration roundtrip and schema");
        Check(
            Rules.Clean("CON") == "_CON" && !Rules.Clean("../../hi").Contains('/'),
            "unsafe paths"
        );
        Check(
            Rules.Url(host + "a.wav?utm_source=p&v=1#hi") == host + "a.wav?v=1",
            "URL normalization"
        );
        bool blocked = false;
        try
        {
            Rules.Url("file:///etc/passwd");
        }
        catch
        {
            blocked = true;
        }
        Check(blocked, "reject file URLs");
        Check(
            Discovery.Provider("open.spotify.com") && !Discovery.Provider("tidal.com.example.org"),
            "provider boundaries"
        );
        var s = new Song
        {
            Url = host + "a.wav",
            Title = "Note",
            Artist = "Local",
            Album = "Tones",
            Isrc = "TEST00000001",
            Ms = 2000,
            Format = "wav",
        };
        Check(
            !Rules.Match(s, s with { Title = "Note (Live)" })
                && Rules.Match(s, s with { Title = "NOTE" }),
            "identity guard"
        );
        Check(Rules.Rank(s, "") > Rules.Rank(s with { Format = "mp3" }, ""), "lossless ranking");
        Check(e.Add([s, s], false) == 1, "queue duplicates");
        e.RememberList("Ordered", [s, s]);
        var j = e.Snapshot().Single();
        async Task Until(Func<bool> ready, int ms = 12000)
        {
            var t = Stopwatch.StartNew();
            while (!ready())
            {
                e.Tick();
                await Task.Delay(20);
                if (t.ElapsedMilliseconds > ms)
                    throw new Exception(
                        "Timeout "
                            + string.Join(",", e.Snapshot().Select(x => x.State + " " + x.Info))
                    );
            }
        }
        async Task Finish(Job job)
        {
            await Until(() => e.Running == 0 && job.State is "Completed" or "Failed");
            Console.WriteLine(job.State + " " + job.Info);
        }
        e.Action([j], "Limit", 64);
        await Until(() => j.Done > 0);
        e.Action([j], "Pause");
        await Until(() => e.Running == 0);
        Check(j.State == "Paused" && File.Exists(j.Part), "pause preserves partial");
        e = new Engine(new Store(root), root);
        j = e.Snapshot().Single();
        Check(j.State == "Paused" && j.Done > 0, "restart retains progress");
        e.Action([j], "Limit", 0);
        e.Action([j], "Resume");
        await Finish(j);
        Check(
            j.State == "Completed" && ranges == 1 && File.Exists(j.Result!.PathName),
            "ETag range resume and finalization"
        );
        var path = j.Result!.PathName;
        Check(Media.Read(path).Album == "Tones", "embedded metadata");
        Check(
            File.ReadAllLines(Path.Combine(o.Root, "Playlists", "Ordered.m3u8")).Length == 3,
            "automatic collection playlist on completion"
        );
        Check(
            Directory.GetFiles(o.Root, "Album*.m3u8", SearchOption.AllDirectories).Length == 1,
            "album playlist"
        );
        Job Add(string name)
        {
            e.Add([s with { Url = host + name + ".wav" }], false);
            return e.Snapshot().Last();
        }
        var ignore = Add("ignore");
        e.Action([ignore], "Limit", 64);
        await Until(() => ignore.Done > 0);
        e.Action([ignore], "Pause");
        await Until(() => e.Running == 0);
        e.Action([ignore], "Limit", 0);
        e.Action([ignore], "Resume");
        await Finish(ignore);
        Check(
            ignore.State == "Completed"
                && ignore.Info.Contains("Restarted")
                && ignore.Result!.PathName != path,
            "restart disclosed and collision avoided"
        );
        var cancel = Add("cancel");
        e.Action([cancel], "Limit", 64);
        await Until(() => cancel.Done > 0);
        e.Action([cancel], "Cancel");
        await Until(() => e.Running == 0);
        Check(!File.Exists(cancel.Part) && File.Exists(path), "cancel cleanup");
        var denied = Add("denied");
        await Finish(denied);
        Check(denied.Tries == 0 && denied.State == "Failed", "permanent failure");
        var bad = Add("bad");
        await Finish(bad);
        Check(bad.State == "Failed", "corrupt response");
        var busy = Add("busy");
        var timer = Stopwatch.StartNew();
        await Finish(busy);
        Check(
            busy.State == "Completed" && attempt == 2 && timer.ElapsedMilliseconds >= 3000,
            "429 and Retry-After"
        );
        var dropped = Add("drop");
        await Finish(dropped);
        Check(dropped.State == "Completed" && drop == 2 && ranges >= 3, "network recovery");
        var cat = new[]
        {
            new
            {
                url = host + "owned.wav",
                title = "My catalog",
                artists = new[] { new { name = "Ada" } },
                isrc = s.Isrc,
                durationMs = 2000,
            },
        };
        File.WriteAllText(Path.Combine(root, "catalog.json"), JsonSerializer.Serialize(cat));
        var albumUrl = "https://open.spotify.com/playlist/test";
        File.WriteAllText(
            Path.Combine(root, "catalog.json"),
            JsonSerializer.Serialize(
                new object[]
                {
                    cat[0],
                    new
                    {
                        url = albumUrl,
                        type = "playlist",
                        tracks = new[] { cat[0].url, cat[0].url },
                    },
                }
            )
        );
        Check(
            (await e.Api.Resolve(albumUrl)).Count == 2,
            "Lucida provider URL mapped to authorized collection"
        );
        var result = await e.Api.Query("search", "Ada");
        Check(
            result.Single().Title == "My catalog" && (await e.Api.Query("isrc", s.Isrc)).Count == 1,
            "Lucida search and ISRC"
        );
        var owned = (await e.Api.Resolve(cat[0].url, true)).Single();
        e.Add([owned], true);
        var l = e.Snapshot().Last();
        await Finish(l);
        Check(
            l.State == "Completed" && Media.Read(l.Result!.PathName).Artist == "Ada",
            "Lucida getByUrl and getStream"
        );
        e.Media.Edit(l.Result!, new() { { "Genre", "Test" } });
        Check(Media.Read(l.Result!.PathName).Genre == "Test", "tag edit");
        Media.Playlist(Path.Combine(root, "test.m3u8"), [j.Result, j.Result]);
        Check(
            File.ReadAllLines(Path.Combine(root, "test.m3u8")).Length == 3,
            "playlist repetition"
        );
        File.Copy(path, Path.Combine(o.Root, "copy.wav"));
        Console.WriteLine(e.Media.Scan(o.Root, default));
        Check(db.Browse("", "artist", true).Count >= 2, "scan and duplicate review");
        var test = Add("scheduled");
        e.Action([test], "Schedule", 0, DateTime.UtcNow.AddHours(1));
        e.Tick();
        Check(e.Running == 0, "future schedule");
        e.Action([test], "Cancel");
        e.Config = e.Config with { Reserve = int.MaxValue };
        var space = Add("space");
        await Finish(space);
        Check(space.State == "Failed" && space.Info.Contains("reserve"), "disk reserve");
        db.Exec(
            "WITH RECURSIVE seq(i) AS (SELECT 1 UNION ALL SELECT i+1 FROM seq WHERE i<20000) INSERT INTO songs(path,artist,album,title,genre,year,data) SELECT 'test'||i,'artist','album','song','rock',2020,@p0 FROM seq",
            JsonSerializer.Serialize(s)
        );
        timer.Restart();
        var size = db.Browse("song").Count;
        Console.WriteLine($"20k SQL + deserialize: {timer.ElapsedMilliseconds} ms");
        Check(size >= 20000, "large library");
        await e.Stop();
        await Extended(root);
        await Flat(root, host);
        await Resilience(root,host);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(root, true);
    }
}
