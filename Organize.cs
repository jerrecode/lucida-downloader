using System.Security.Cryptography;

namespace LucidaDownloader;

record CopyPlan(Song Track, string Destination)
{
    public string Original => Track.PathName;
}

static class Organize
{
    public static List<CopyPlan> Plan(Options settings, IEnumerable<Song> tracks)
    {
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var plan = new List<CopyPlan>();
        foreach (var track in tracks.DistinctBy(x => x.PathName))
        {
            var proposed = Rules.Target(settings, track);
            var target = proposed;
            for (int i = 2; !targets.Add(target); i++)
                target = Path.ChangeExtension(proposed, null) + $" ({i})." + track.Format;
            plan.Add(new(track, target));
        }
        return plan;
    }

    public static async Task Export(string destination, List<CopyPlan> plan, CancellationToken ct)
    {
        if (plan.Count == 0 || Directory.Exists(destination) || File.Exists(destination))
            throw new IOException("Choose a new export folder.");
        var temp = destination + ".partial-" + Guid.NewGuid().ToString("N");
        Rules.SafeDir(temp, temp);
        var album = new List<Song>();
        foreach (var row in plan)
        {
            ct.ThrowIfCancellationRequested();
            var source = new FileInfo(row.Original);
            if (!source.Exists || source.LinkTarget != null)
                throw new IOException("Rescan missing or linked files.");
            var dest = Path.Combine(temp, Path.GetRelativePath(destination, row.Destination));
            Rules.SafeDir(temp, Path.GetDirectoryName(dest)!);
            await using (var input = source.OpenRead())
            await using (
                var output = new FileStream(
                    dest,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    65536,
                    true
                )
            )
                await input.CopyToAsync(output, ct);
            await using var saved = File.OpenRead(dest);
            if (Convert.ToHexString(await SHA256.HashDataAsync(saved, ct)) != row.Track.Hash)
                throw new IOException("Source changed. Rescan before copying.");
            album.Add(row.Track with { PathName = dest });
        }
        Media.Playlist(Path.Combine(temp, "Library.m3u8"), album);
        ct.ThrowIfCancellationRequested();
        Directory.Move(temp, destination);
    }

    public static List<Song> ReadList(string path, IEnumerable<Song> indexed)
    {
        if (new FileInfo(path).Length > 4000000)
            throw new InvalidDataException("Playlist exceeds 4 MB");
        var paths = indexed.ToDictionary(t => t.PathName);
        List<Song> result = [];
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line == "" || line.StartsWith('#'))
                continue;
            if (Path.IsPathRooted(line) || line.Contains(':'))
                throw new InvalidDataException(
                    "Only relative paths to indexed music are accepted."
                );
            var full = Path.GetFullPath(line.Replace('\\', '/'), Path.GetDirectoryName(path)!);
            if (!paths.TryGetValue(full, out var s))
                throw new InvalidDataException(
                    "Playlist references music outside the index. Scan it first."
                );
            result.Add(s);
        }
        return result;
    }
}

partial class Shell
{
    async Task OrganizedCopy()
    {
        var tracks = Selected<Song>();
        if (tracks.Length == 0)
            throw new InvalidDataException(
                "Select tracks to organize. Ctrl+A selects the current view."
            );
        var folder = (
            await StorageProvider.OpenFolderPickerAsync(
                new() { Title = "Create a new organized folder here" }
            )
        )
            .FirstOrDefault()
            ?.TryGetLocalPath();
        if (folder == null)
            return;
        var target = Path.Combine(
            folder,
            "lucida-downloader export " + DateTime.Now.ToString("yyyyMMdd-HHmmss")
        );
        var opt = engine.Config with { Root = target };
        var plan = await Task.Run(() => Organize.Plan(opt, tracks));
        var table = Table(("Original", "Existing file", 340), ("Destination", "New copy", 590));
        table.ItemsSource = plan;
        if (
            !await Dialog(
                "Copy " + plan.Count + " tracks",
                Layout(
                    "Auto,*,Auto",
                    Label("Originals stay in place. Each copy is verified before publication."),
                    table,
                    Label(target, 12)
                ),
                "Create organized copy",
                true
            )
        )
            return;
        notice.Text = "Copying and verifying…";
        await Task.Run(() => Organize.Export(target, plan, life.Token));
        notice.Text = "Created " + target;
    }
}
