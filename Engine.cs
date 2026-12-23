using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;

namespace LucidaDownloader;

public sealed partial class Engine
{
    static readonly HttpClient http = new(
        new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        }
    )
    {
        Timeout = TimeSpan.FromSeconds(40),
    };
    readonly Store db;
    public readonly Media Media;
    public readonly Discovery Api;
    public Options Config;
    readonly List<Job> jobs;
    readonly object gate = new();
    readonly Dictionary<Job, CancellationTokenSource> active = new();
    readonly Dictionary<string, DateTime> cooldown = new();
    long nextByte;
    bool stopping;
    Job[]? ordered;
    public long Revision;
    long idleRevision = -1;
    void Changed() { ordered = null; Interlocked.Increment(ref Revision); }

    internal void Recover(Job j)
    {
        if (j.Publishing is not Song pending) return;
        var path = pending.PathName;
        var rel = Path.GetRelativePath(j.Root,path);
        if (Path.IsPathRooted(rel) || rel.Split(Path.DirectorySeparatorChar).Contains(".."))
            throw new InvalidDataException("Invalid recovery target");
        if (File.Exists(path) && new FileInfo(path).LinkTarget == null && Media.Digest(path) == pending.Hash)
        {
            j.Result = pending with { Stamp = File.GetLastWriteTimeUtc(path).Ticks };
            j.State = "Completed";
            j.Info = "Recovered completed file.";
            if (j.Advanced == true) try { db.Index(j.Result); } catch (Exception e) { Diagnostics.Record("recover-index",e); }
            try { Clean(j); } catch(Exception e) { Diagnostics.Record("recover-cleanup",e); }
        }
        j.Publishing = null;
        db.Save(j);
    }

    public Engine(Store store, string home)
    {
        db = store;
        Media = new(db);
        Api = new(home);
        Config = db.Preferences();
        jobs = db.LoadQueue();
        long position = 0;
        foreach (var j in jobs)
        {
            try
            {
                Recover(j);
                if (j.State == "Stopping" && j.Info == "Cancel")
                {
                    Clean(j);
                    j.State = "Cancelled";
                    db.Save(j);
                }
            }
            catch (Exception ex) { Diagnostics.Record("recover",ex); j.State = "Paused"; j.Info="Check destination before resuming."; }
            if (j.QueueOrder == 0)
                j.QueueOrder = ++position;
            if (j.State is "Downloading" or "Resolving" or "Finalizing" or "Stopping")
            {
                j.State = "Paused";
                j.Info = "Interrupted. Resume to check saved data.";
                db.Save(j);
            }
            if (j.State is not ("Cancelled" or "Completed"))
                j.Done = new FileInfo(j.Part) is { Exists: true } f ? f.Length : 0;
        }
    }

    internal Job[] Snapshot()
    {
        lock (gate)
            return ordered ??= jobs.OrderByDescending(j => j.Priority).ThenBy(j => j.QueueOrder).ToArray();
    }

    public int Add(
        IEnumerable<Song> tracks,
        bool lossless,
        bool repeat = false,
        string? output = null,
        IReadOnlyDictionary<string, string>? overrides = null
    )
    {
        lock (gate)
        {
            var urls = jobs.Where(j =>
                    j.State != "Cancelled" && (j.Result == null || File.Exists(j.Result.PathName))
                )
                .Select(j => (j.Source.Url, j.Output, j.Root))
                .ToHashSet();
            var added = new List<Job>();
            long order = jobs.Count == 0 ? 0 : jobs.Max(j => j.QueueOrder);
            foreach (var s in tracks)
            {
                if (s.MetadataOnly) throw new InvalidDataException("This source provides metadata only.");
                var chosen = overrides?.GetValueOrDefault(s.Url) ?? output ?? Config.Output;
                if (!repeat && !urls.Add((s.Url, chosen, Config.Destination)))
                    continue;
                var j = new Job
                {
                    QueueOrder = ++order,
                    Source = s,
                    Root = Config.Destination,
                    Advanced = Config.Advanced,
                    Output = chosen,
                    Lossless = lossless,
                };
                added.Add(j);
            }
            db.Batch(added);
            jobs.AddRange(added);
            Changed();
            return added.Count;
        }
    }

    public void SetFormat(IEnumerable<Job> jobs, string format)
    {
        if (!AudioOutput.Choices.Contains(format))
            throw new InvalidDataException("Invalid format");
        lock (gate)
        {
            foreach (var job in jobs.Where(j => !active.ContainsKey(j) && j.State != "Completed"))
            {
                job.Output = format;
                db.Save(job);
                Changed();
            }
        }
    }

    public void Move(IEnumerable<Job> selected, int direction)
    {
        lock (gate)
        {
            var chosen = selected.ToHashSet();
            var changed = new HashSet<Job>();
            foreach (
                var group in Snapshot()
                    .Where(j => j.State is "Queued" or "Paused" or "Retrying")
                    .GroupBy(j => j.Priority)
            )
            {
                var arr = group.ToArray();
                if (direction > 0)
                    Array.Reverse(arr);
                for (int i = 1; i < arr.Length; i++)
                {
                    var a = arr[i];
                    var b = arr[i - 1];
                    if (!chosen.Contains(a) || chosen.Contains(b))
                        continue;
                    (a.QueueOrder, b.QueueOrder) = (b.QueueOrder, a.QueueOrder);
                    (arr[i], arr[i - 1]) = (b, a);
                    changed.Add(a);
                    changed.Add(b);
                }
            }
            if (changed.Count > 0)
                db.Batch(changed, true);
            Changed();
        }
    }

    public void RememberList(string name, IEnumerable<Song> tracks)
    {
        if (!Config.Advanced)
            return;
        lock (gate)
        {
            var map = jobs.Where(j => j.State != "Cancelled")
                .GroupBy(j => j.Source.Url)
                .ToDictionary(g => g.Key, g => g.Last().Id);
            var ids = tracks.Select(t => map[t.Url]).ToArray();
            db.Put("pending:" + name, ids);
            db.Put(
                "pending",
                (db.Get<string[]>("pending") ?? []).Append(name).Distinct().ToArray()
            );
            PublishLists();
        }
    }

    public void PublishLists()
    {
        lock (gate)
        {
            var names = db.Get<string[]>("pending") ?? [];
            if (names.Length == 0)
                return;
            var lookup = jobs.ToDictionary(x => x.Id);
            var keep = new List<string>();
            foreach (var name in names)
            {
                var ids = db.Get<string[]>("pending:" + name);
                if (ids == null || ids.Length == 0 || ids.Any(id=>!lookup.ContainsKey(id)))
                {
                    keep.Add(name);
                    Diagnostics.Record("unresolved-playlist");
                    continue;
                }
                var items = ids.Select(id => lookup[id]).ToList();
                if (items.Any(j => j.State != "Completed"))
                {
                    keep.Add(name);
                    continue;
                }
                var songs = items.Select(j => j.Result!).ToList();
                var root = items[0].Root;
                var folder = Path.Combine(root, "Playlists");
                Rules.SafeDir(root, folder);
                var path = Path.Combine(folder, Rules.Clean(name) + ".m3u8");
                if (!File.Exists(path))
                    LucidaDownloader.Media.Playlist(path, songs);
                db.Put("playlist:" + name, songs);
                db.Put(
                    "lists",
                    (db.Get<string[]>("lists") ?? []).Append(name).Distinct().ToArray()
                );
            }
            db.Put("pending", keep);
        }
    }

    public void Action(IEnumerable<Job> selection, string op, int amount = 0, DateTime? due = null)
    {
        lock (gate)
            foreach (var j in selection)
            {
                if (j.State is "Completed" or "Finalizing" or "Stopping")
                    continue;
                if (op == "Priority")
                    j.Priority = amount;
                else if (op == "Limit")
                    j.Limit = amount;
                else if (op == "Schedule" && !active.ContainsKey(j))
                {
                    j.Due = due!.Value;
                    j.State = "Queued";
                }
                else if (op is "Cancel" or "Pause")
                {
                    if (j.State == "Cancelled" || op == "Pause" && j.State == "Failed")
                        continue;
                    if (active.TryGetValue(j, out var c))
                    {
                        j.Info = op;
                        j.State = "Stopping";
                        c.Cancel();
                    }
                    else
                    {
                        if (op == "Cancel")
                            Clean(j);
                        j.State = op == "Cancel" ? "Cancelled" : "Paused";
                    }
                }
                else if (
                    op == "Resume"
                    && !active.ContainsKey(j)
                    && j.State is "Failed" or "Paused" or "Cancelled"
                )
                {
                    j.State = "Queued";
                    if (j.Due < DateTime.UtcNow) j.Due = default;
                    j.Info = "";
                    j.Tries = 0;
                }
                db.Save(j);
                Changed();
            }
    }

    static void Clean(Job j)
    {
        File.Delete(j.Part);
        foreach (var ext in Rules.Formats)
            File.Delete(j.Part + "." + ext);
    }

    public int Running
    {
        get
        {
            lock (gate)
                return active.Count;
        }
    }

    public async Task Stop()
    {
        lock (gate)
        {
            stopping = true;
            Action(active.Keys.ToArray(), "Pause");
        }
        while (Running > 0)
            await Task.Delay(50);
    }

    public void Tick()
    {
        lock (gate)
        {
            if (stopping || active.Count >= Config.Parallel || (idleRevision==Revision && active.Count==0))
                return;
            bool waiting=false;
            foreach (var j in Snapshot())
            {
                if (j.State is "Queued" or "Retrying") waiting=true;
                if (
                    j.State is not ("Queued" or "Retrying")
                    || j.Due > DateTime.UtcNow
                    || cooldown.GetValueOrDefault(j.Host) > DateTime.UtcNow
                    || active.Keys.Count(x => x.Host == j.Host) >= Config.PerHost
                )
                    continue;
                var c = new CancellationTokenSource();

                j.State = "Resolving";
                j.Info = "";
                try { db.Save(j); }
                catch { c.Dispose(); j.State = "Paused"; Changed(); throw; }
                active.Add(j,c);
                Changed();
                var o = Config with
                {
                    Root = j.Root,
                    Downloads = j.Root,
                    Advanced = Config.Advanced && j.Advanced != false,
                };
                _ = Task.Run(() => Execute(j, o, c));
                if (active.Count >= Config.Parallel)
                    break;
            }
            if (!waiting && active.Count==0) idleRevision=Revision;
        }
    }

    class Temporary(string msg, TimeSpan? delay = null) : Exception(msg)
    {
        public TimeSpan? Retry = delay;
    }

    async Task Execute(Job j, Options o, CancellationTokenSource c)
    {
        var ct = c.Token;
        try
        {
            Rules.SafeDir(o.Root, o.Root);
            if (j.Publishing != null)
            {
                Recover(j);
                if (j.State == "Completed") return;
            }
            foreach (var ext in Rules.Formats)
                File.Delete(j.Part + "." + ext);
            if (new FileInfo(j.Part).LinkTarget != null)
                throw new IOException("Linked partial refused");
            CheckSpace(o);
            if (j.Source.Lucida && j.Source.ArchiveHash == "")
            {
                j.ActiveMs = 0;
                j.Size = 0;
                j.Validator = "";
                j.Done = 0;
                using var time = CancellationTokenSource.CreateLinkedTokenSource(ct);
                time.CancelAfter(TimeSpan.FromHours(2));
                await Api.Run(
                    "stream",
                    j.Source.Url,
                    s => Copy(j, o, s, false, time.Token),
                    time.Token
                );
            }
            else
                await Direct(j, o, ct);
            lock (gate)
            {
                ct.ThrowIfCancellationRequested();
                j.State = "Finalizing";
                j.Speed = 0;
                db.Save(j);
            }
            await Archive.Verify(j, ct);
            var cover = await CoverFetch.For(j,ct);
            ct.ThrowIfCancellationRequested();
            j.Result = Media.Finish(j, o,cover);
            j.State = "Completed";
            j.Publishing = null;
            db.Save(j);
            try
            {
                if (o.Advanced)
                    PublishLists();
            }
            catch
            {
                j.Info = "Playlist export failed. Check destination.";
            }
            try
            {
                Clean(j);
            }
            catch (IOException)
            {
                j.Info = "Completed. Could not clear temporary file.";
            }
        }
        catch (Exception e)
        {
            Diagnostics.Record("transfer", e, job:j);
            if (j.Result != null && j.State == "Completed") { j.Info = "File saved. Check profile storage."; return; }
            lock (gate)
            {
                if (ct.IsCancellationRequested)
                {
                    var cancel = j.Info == "Cancel";
                    j.State = cancel ? "Cancelled" : "Paused";
                    j.Info =
                        cancel ? ""
                        : j.Source.Lucida && j.Source.ArchiveHash == "" || j.Validator == ""
                            ? "Resume restarts the stream. No strong validator."
                        : "Partial retained. Resume will verify ETag.";
                    if (cancel)
                        try
                        {
                            Clean(j);
                        }
                        catch
                        {
                            j.Info = "Could not remove partial";
                        }
                }
                else
                {
                    var transient =
                        e is Temporary or OperationCanceledException
                        || e is HttpRequestException hre
                            && hre.HttpRequestError
                                is HttpRequestError.ConnectionError
                                    or HttpRequestError.NameResolutionError
                                    or HttpRequestError.ResponseEnded;
                    j.Info = e switch
                    {
                        Temporary or InvalidDataException => e.Message,
                        OperationCanceledException => "Timed out",
                        UnauthorizedAccessException => "Access denied",
                        HttpRequestException h => h.HttpRequestError.ToString(),
                        IOException => "Storage or file I/O failure",
                        _ => e.GetType().Name,
                    };
                    j.State = "Failed";
                    if (transient)
                    {
                        var delay = TimeSpan.FromSeconds(
                            Math.Pow(2, Math.Min(8, ++j.Tries)) + Random.Shared.NextDouble()
                        );
                        if (e is Temporary { Retry: TimeSpan after } && after > delay)
                            delay = after;
                        j.Due =
                            delay.TotalDays > 3650 ? DateTime.MaxValue : DateTime.UtcNow + delay;
                        if (j.Due > cooldown.GetValueOrDefault(j.Host))
                            cooldown[j.Host] = j.Due;
                        if (j.Tries <= o.Retries)
                            j.State = "Retrying";
                    }
                }
            }
        }
        finally
        {
            lock (gate)
            {
                j.Speed = 0;
                active.Remove(j);
                c.Dispose();
                j.Checkpoint(true);
                Changed();
                try { db.Save(j); }
                catch (Exception e) { Diagnostics.Record("queue-save", e); j.Info = "Could not save queue. Check disk space."; }
                Diagnostics.Record("transfer-end",job:j);
            }
        }
    }

    internal static DriveInfo? Disk(string root)
    {
        var comparison=OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;
        var path=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root))+Path.DirectorySeparatorChar;
        return DriveInfo.GetDrives().Where(d=>path.StartsWith(
            Path.EndsInDirectorySeparator(d.Name)?d.Name:d.Name+Path.DirectorySeparatorChar,comparison))
            .MaxBy(d=>d.Name.Length);
    }

    static void CheckSpace(Options o)
    {
        var disk = Disk(o.Root);
        if (disk != null && disk.AvailableFreeSpace < (long)o.Reserve * 1048576)
            throw new InvalidDataException("Free space below reserve");
    }

    async Task Direct(Job j, Options o, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, j.Source.Url);
        req.Headers.UserAgent.ParseAdd("lucida-downloader/1.0.0");
        var part = new FileInfo(j.Part);
        long start = part.Exists ? part.Length : 0;
        var resume = start > 0 && j.Validator != "";
        if (resume)
        {
            req.Headers.Range = new RangeHeaderValue(start, null);
            req.Headers.IfRange = new RangeConditionHeaderValue(
                EntityTagHeaderValue.Parse(j.Validator)
            );
        }
        using var r = await Archive.Send(http, req, j.Source.ArchiveHash != "", ct);
        int status = (int)r.StatusCode;
        if (status is 429 or 408 or 500 or 502 or 503 or 504)
        {
            var retry = r.Headers.RetryAfter;
            throw new Temporary(
                $"HTTP {status}",
                retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow)
            );
        }
        if (status == 416 && resume)
        {
            j.Validator = "";
            throw new Temporary("Range unavailable. Restart pending.");
        }
        if (status is not (200 or 206))
            throw new InvalidDataException(
                $"HTTP {status}. Check permissions or use the final direct link."
            );
        if (r.Content.Headers.ContentEncoding.Count != 0)
            throw new InvalidDataException("Encoded transfer unsupported");
        var tag = r.Headers.ETag is { IsWeak: false } t ? t.ToString() : "";
        var range = r.Content.Headers.ContentRange;
        if (status == 206)
        {
            if (
                !resume
                || tag != j.Validator
                || range?.Unit != "bytes"
                || range.From != start
                || range.Length == null
                || range.To != range.Length - 1
                || j.Size > 0 && range.Length != j.Size
            )
                throw new InvalidDataException("Unsafe partial response refused");
            j.Size = range.Length.Value;
        }
        else
        {
            if (start > 0)
                j.Info = "Restarted from zero. Range unavailable or source changed.";
            j.Size = r.Content.Headers.ContentLength ?? 0;
            j.ActiveMs = 0;
            j.Done = 0;
            using (var file = new FileStream(j.Part, FileMode.Create, FileAccess.Write)) { }
            j.Validator = tag;
        }
        await using var stream = await r.Content.ReadAsStreamAsync(ct);
        await Copy(j, o, stream, status == 206, ct);
    }

    async Task Copy(Job j, Options o, Stream input, bool resume, CancellationToken ct)
    {
        await using var output = new FileStream(
            j.Part,
            resume ? FileMode.Append : FileMode.Create,
            FileAccess.Write,
            FileShare.Read,
            65536,
            true
        );
        lock (gate)
        {
            ct.ThrowIfCancellationRequested();
            j.State = "Downloading";
            j.StartedAt = Environment.TickCount64;
            j.Done = output.Length;
            db.Save(j);
        }
        try
        {
        var checkpoint = Stopwatch.StartNew();
        byte[] buf = new byte[32768];
        long bytes = 0,
            last = j.Done;
        var watch = Stopwatch.StartNew();
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        while (true)
        {
            int n;
            try
            {
                idle.CancelAfter(30000);
                n = await input.ReadAsync(
                    buf.AsMemory(0, j.Limit > 0 || Config.Limit > 0 ? 4096 : buf.Length),
                    idle.Token
                );
                idle.CancelAfter(Timeout.Infinite);
            }
            catch (IOException)
            {
                throw new Temporary("Connection interrupted");
            }
            if (n == 0)
                break;
            int wait = 0;
            lock (gate)
            {
                if (Config.Limit > 0)
                {
                    long now = Environment.TickCount64;
                    nextByte =
                        Math.Max(nextByte, now) + Math.Max(1, 1000L * n / (1024L * Config.Limit));
                    wait = (int)(nextByte - now);
                }
                if (j.Limit > 0)
                    wait = Math.Max(wait, (int)(1000L * n / (1024L * j.Limit)));
            }
            if (wait > 0)
                await Task.Delay(wait, ct);
            await output.WriteAsync(buf.AsMemory(0, n), ct);
            j.Done += n;
            bytes += n;
            if (watch.ElapsedMilliseconds >= 400)
            {
                var sample = bytes / watch.Elapsed.TotalSeconds;
                j.Speed = (long)(j.Speed > 0 ? 0.65 * j.Speed + 0.35 * sample : sample);
                bytes = 0;
                watch.Restart();
            }
            if (checkpoint.ElapsedMilliseconds >= 5000)
            {
                await output.FlushAsync(ct);
                lock (gate) { j.Checkpoint(false); db.Save(j); }
                checkpoint.Restart();
            }
            if (j.Done - last >= 4194304)
            {
                CheckSpace(o);
                last = j.Done;
            }
        }
        if (j.Size > 0 && j.Done != j.Size)
            throw new Temporary("Incomplete transfer");
        await output.FlushAsync(ct);
        }
        finally { j.Checkpoint(true); }
    }
}
