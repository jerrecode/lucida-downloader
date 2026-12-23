namespace LucidaDownloader;

partial class Shell
{
    async Task Catalog()
    {
        var file = Path.Combine(Program.Home, "catalog.json");
        var text = Box(File.Exists(file) ? await File.ReadAllTextAsync(file) : "[]");
        text.AcceptsReturn = true;
        text.TextWrapping = TextWrapping.Wrap;
        var sample = B("Insert example into empty catalog", () =>
        {
            if (text.Text!.Trim() != "[]")
                return;
            text.Text = """
[
  {
    "url": "https://music.example.org/track/1",
    "audioUrl": "https://files.example.org/authorized.flac",
    "artists": [{"name": "Example artist"}],
    "title": "First light",
    "album": {"title": "Horizon"},
    "trackNumber": 1,
    "format": "flac"
  },
  {
    "url": "https://music.example.org/album/1",
    "type": "album",
    "tracks": ["https://music.example.org/track/1"]
  }
]
""";
        });
        if (
            !await Dialog(
                "Owned catalog   /   Replace example URLs before saving",
                Layout(
                    "Auto,*,Auto",
                    sample,
                    text,
                    Label(
                        "Use trusted links without secrets. Changes apply to new requests. A backup is retained.",
                        12
                    )
                ),
                "Validate and save",
                true
            )
        )
            return;
        if (text.Text!.Length > 4000000)
            throw new InvalidDataException("Catalog exceeds 4 million characters");
        using var json = JsonDocument.Parse(text.Text!);
        var urls = new HashSet<string>();
        foreach (var t in json.RootElement.EnumerateArray())
        {
            string raw = t.GetProperty("url").GetString()!;
            if (raw != Rules.Url(raw) || !urls.Add(raw))
                throw new InvalidDataException("Use unique canonical track and collection URLs");
            if (t.TryGetProperty("type", out var type) && type.GetString() is "album" or "playlist")
                continue;
            if (
                t.GetProperty("artists").GetArrayLength() < 1
                || string.IsNullOrWhiteSpace(t.GetProperty("title").GetString())
            )
                throw new InvalidDataException("Title and artists required");
            if (t.TryGetProperty("audioUrl", out var u))
                Rules.Url(u.GetString()!);
        }
        foreach (var t in json.RootElement.EnumerateArray())
            if (t.TryGetProperty("tracks", out var refs))
                foreach (var id in refs.EnumerateArray())
                    if (!urls.Contains(id.GetString()!))
                        throw new InvalidDataException("Unknown track in collection");
        string tmp = file + "." + Guid.NewGuid();
        await File.WriteAllTextAsync(tmp, text.Text);
        if (File.Exists(file))
            File.Replace(tmp, file, file + "." + DateTime.UtcNow.Ticks + ".bak");
        else
            File.Move(tmp, file);
        await engine.Api.Reset();
        notice.Text = $"Saved {urls.Count} catalog entries";
    }
}
