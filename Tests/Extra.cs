namespace LucidaDownloader;

static partial class Checks
{
    static async Task Extended(string root)
    {
        string dir = Path.Combine(root, "upgrade");
        var db = new Store(dir);
        var song = new Song
        {
            Url = "https://example.org/a.flac",
            Title = "West wind",
            Artist = "Vela",
            Album = "Horizon",
            PathName = Path.Combine(root, "fixture.flac"),
            Format = "flac",
        };
        db.Index(song);
        db.Exec(
            "DROP TRIGGER search_insert;DROP TRIGGER search_update;DROP TRIGGER search_remove;DROP TABLE song_search;PRAGMA user_version=1;"
        );
        db = new Store(dir);
        Check(
            Directory.GetFiles(dir, "before-v2-*.db").Length == 1 && db.Browse("est wi").Count == 1,
            "v1 backup and trigram backfill"
        );
        db.Index(song with { Title = "L'été 100%" });
        Check(
            db.Browse("est wi").Count == 0
                && db.Browse("ÉTÉ").Count == 1
                && db.Browse("100%").Count == 1,
            "index update, literal symbols and Unicode"
        );
        var e = new Engine(db, dir);
        var song2 = song with { Url = "https://example.org/b.flac" };
        e.Add([song, song2], false);
        e.Move([e.Snapshot()[1]], -1);
        Check(
            new Engine(db, dir).Snapshot()[0].Source.Url == song2.Url,
            "persistent queue movement"
        );
        var master = song with { VariantGroup = "root", Original = true, Bytes = 100000 };
        var variant = song2 with { Format = "mp3", VariantGroup = "root", Bytes = 1000 };
        Check(
            Archive.Choose([master, variant], "Smallest files").Single() == variant
                && Archive.Choose([variant, master], "Best available").Single() == master,
            "variant selection"
        );
        Check(
            Archive.Choose([variant], "Lossless only").Count == 0
                && Archive.Choose([master, variant], "All variants").Count == 2,
            "quality exclusion and alternatives"
        );
        Check(
            Archive.SafeMirror(new Uri("https://ia.example.archive.org/file"))
                && !Archive.SafeMirror(new Uri("https://archive.org.other.com/file"))
                && !Archive.SafeMirror(new Uri("http://archive.org/file")),
            "mirror validation"
        );
        var job = new Job
        {
            Root = dir,
            Source = song with { ArchiveHash = new string('a', 40), Bytes = 3 },
            Validator = "old",
        };
        File.WriteAllBytes(job.Part, [1, 2, 3]);
        bool blocked = false;
        try
        {
            await Archive.Verify(job, default);
        }
        catch (InvalidDataException)
        {
            blocked = true;
        }
        Check(blocked && job.Validator == "", "checksum mismatch rejection");
        var art = File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Packaging", "icon.png")
        );
        var local = Media.Read(song.PathName);
        e.Media.Edit(local, new(), art);
        Check(Artwork.Read(local.PathName)!.SequenceEqual(art), "FLAC embedded artwork round trip");
        local = Media.Read(song.PathName);
        var export = Path.Combine(root, "organized");
        var plan = Organize.Plan(new Options { Root = export }, [local]);
        await Organize.Export(export, plan, default);
        Check(
            File.Exists(local.PathName) && Media.Read(plan.Single().Destination).Hash == local.Hash,
            "organized copy integrity"
        );
        var listPath = Path.Combine(export, "test.m3u8");
        Media.Playlist(listPath, [local, local]);
        Check(
            Organize.ReadList(listPath, [local]).Count == 2,
            "relative playlist import preserves repeats"
        );
        File.WriteAllText(listPath, "../../../private.mp3");
        blocked = false;
        try
        {
            Organize.ReadList(listPath, [local]);
        }
        catch (InvalidDataException)
        {
            blocked = true;
        }
        Check(blocked, "unindexed playlist target rejected");
        blocked = false;
        try
        {
            await Organize.Export(export, plan, default);
        }
        catch (IOException)
        {
            blocked = true;
        }
        Check(blocked, "organized copy refuses existing destination");
    }
}
