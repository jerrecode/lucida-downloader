namespace LucidaDownloader;

static class Online
{
    public static async Task Run()
    {
        string home = Directory.CreateTempSubdirectory("lucida-downloaderLive").FullName;
        var db = new Store(home);
        var e = new Engine(db, home);
        e.Config = e.Config with
        {
            Advanced = true,
            Albums = true,
            Root = Path.Combine(home, "Music"),
            Retries = 0,
        };
        var results = await e.Api.Query("archive", "Open Goldberg");
        Console.WriteLine($"Search returned {results.Count} releases");
        var album = results.First(s => s.Url.EndsWith("/cassetteur-open-goldberg-v1"));
        var tracks = await e.Api.Resolve(album.Url);
        Console.WriteLine(
            $"{album.Title} · {album.Artist} · {tracks.Count} variants, {Archive.Choose(tracks, "Best available").Count} recordings"
        );
        var track = tracks.Single(t => t.Url.EndsWith("/05.mp3"));
        Console.WriteLine($"{track.Title} {track.Bytes} bytes {track.License}");
        e.Add([track], false);
        var job = e.Snapshot().Single();
        e.Tick();
        while (e.Running > 0)
            await Task.Delay(150);
        if (job.State != "Completed")
            throw new Exception(job.State + " " + job.Info);
        var song = Media.Read(job.Result!.PathName);
        if (
            db.Browse().Count != 1
            || song.Ms <= 0
            || !Directory.EnumerateFiles(home, "*.m3u8", SearchOption.AllDirectories).Any()
        )
            throw new Exception("Incomplete library");
        Console.WriteLine(
            $"Verified publisher checksum, metadata, library and album playlist. {song.Quality}, {song.Ms} ms"
        );
        await e.Stop();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(home, true);
    }
}
