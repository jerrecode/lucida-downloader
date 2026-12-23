namespace LucidaDownloader;

static partial class Checks
{
    static async Task Flat(string root, string host)
    {
        Check(
            Path.IsPathFullyQualified(Profile.StateDirectory()),
            "profile independent of launch directory"
        );
        var previous = Path.Combine(root, "Cadenza");
        var current = Path.Combine(root, "lucida-downloader");
        Check(Profile.ResolveProfile(root) == current, "fresh profile uses lucida-downloader");
        Directory.CreateDirectory(previous);
        File.WriteAllText(Path.Combine(previous, "settings.json"), "{}");
        Check(Profile.ResolveProfile(root) == previous, "existing Cadenza profile reused");
        Directory.CreateDirectory(current);
        File.WriteAllText(Path.Combine(current, "settings.json"), "{}");
        Check(Profile.ResolveProfile(root) == current, "current settings take precedence");
        var home = Path.Combine(root, "simple");
        var store = new Store(home);
        var engine = new Engine(store, home);
        var dest = Path.Combine(root, "flat-output");
        var initial = engine.Config;
        Check(initial.Theme == "Dark", "default dark theme");
        store.WritePreferences(initial with { Theme = "System" });
        Check(new Store(home).Preferences().Theme == "System", "system preference survives restart");
        Check(
            !initial.Advanced
                && !initial.Albums
                && initial.Output == "Original"
                && initial.Destination == Profile.Downloads(),
            "simple default and system downloads"
        );
        store.WritePreferences(initial with { Downloads = dest, Output = "FLAC", Theme = "Light" });
        engine = new Engine(new Store(home), home);
        Check(
            engine.Config.Theme == "Light"
                && engine.Config.Output == "FLAC"
                && engine.Config.Destination == dest,
            "persisted settings in a profile without SQLite"
        );
        var outputs = new[] { "Original", "MP3", "FLAC", "M4A", "WAV" };
        var collection = outputs
            .Select(
                (fmt, i) =>
                    new Song
                    {
                        Title = "Note " + i,
                        Artist = "Local",
                        Album = "Tones",
                        Url = host + "note" + i + ".wav",
                        Format = "wav",
                    }
            )
            .ToList();
        engine.Add(
            collection,
            false,
            false,
            null,
            collection
                .Where((s, i) => i != 2)
                .ToDictionary(s => s.Url, s => outputs[collection.IndexOf(s)])
        );
        engine.RememberList("Skip", collection);
        engine = new Engine(new Store(home), home);
        Check(
            engine.Snapshot().Select(j => j.Output).SequenceEqual(outputs),
            "per-track output survives restart"
        );
        var start = DateTime.UtcNow;
        do
        {
            engine.Tick();
            await Task.Delay(25);
            if (DateTime.UtcNow - start > TimeSpan.FromSeconds(40))
                throw new Exception("Flat mode timed out");
        } while (engine.Running != 0 || engine.Snapshot().Any(j => j.State == "Queued"));
        foreach (var j in engine.Snapshot())
        {
            if (j.State != "Completed")
                Console.WriteLine(j.Output + " " + j.State + " " + j.Info);
            Check(
                j.Result != null
                    && j.State == "Completed"
                    && Rules.Ext(j.Result.PathName) == AudioOutput.Extension(j.Output, "wav")
                    && Math.Abs(Media.Read(j.Result.PathName).Ms - 2000) < 300,
                "verified flat " + j.Output
            );
        }
        Check(
            Directory.GetFiles(dest).Length == 5
                && Directory.GetDirectories(dest).Length == 0
                && !File.Exists(Path.Combine(home, "music.db")),
            "no index, subfolders, playlists or partials"
        );
        var original = engine.Snapshot()[0].Result!;
        Check(File.ReadAllBytes(original.PathName).AsSpan().IndexOf(Audio().AsSpan(44))>=0 && Media.Read(original.PathName).Album=="Tones", "original PCM retained and tagged");
        var moved = Path.Combine(root, "relocated.wav");
        File.Move(original.PathName, moved);
        Check(engine.RefreshPresence() && !engine.Visible(original), "external move hides entry");
        File.Move(moved, original.PathName);
        Check(engine.RefreshPresence() && engine.Visible(original), "restored file returns");
        File.Delete(original.PathName);
        engine = new Engine(new Store(home), home);
        engine.RefreshPresence();
        Check(
            !engine.Visible(original) && engine.Add([collection[0]], false, false, "Original") == 1,
            "external deletion and requeue after restart"
        );
        await engine.Stop();
    }
}
