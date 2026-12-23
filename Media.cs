using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LucidaDownloader;

public class Media(Store db)
{
    readonly object gate = new();

    internal static string Digest(string f)
    {
        using var stream = File.OpenRead(f);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    static string Text(string? a, string b) => string.IsNullOrWhiteSpace(a) ? b : a;

    static uint Number(uint a, uint b) => a == 0 ? b : a;

    public static Song Read(string file, Song? seed = null, bool fill = false, byte[]? cover = null)
    {
        var s = seed ?? new Song();
        using var a = TagLib.File.Create(file);
        var p = a.Properties;
        var t = a.Tag;
        if (p.AudioSampleRate <= 0 || p.Duration.TotalMilliseconds < 1 || a.PossiblyCorrupt)
            throw new InvalidDataException("Invalid audio header or duration");
        var title = Text(t.Title, Text(s.Title, Path.GetFileNameWithoutExtension(file)));
        var r = s with
        {
            PathName = file,
            Title = title,
            Isrc = Text(t.ISRC, s.Isrc),
            Publisher = Text(t.Publisher, s.Publisher),
            Bpm = Number(t.BeatsPerMinute, s.Bpm),
            Key = Text(t.InitialKey, s.Key),
            Artist = string.Join("; ", Embedded.Values(t.JoinedPerformers??"", s.Artist)),
            Album = Text(t.Album, s.Album),
            AlbumArtist = Text(t.JoinedAlbumArtists, s.AlbumArtist),
            Genre = string.Join("; ", Embedded.Values(t.JoinedGenres??"", s.Genre,s.Subgenre)),
            Year = Number(t.Year, s.Year),
            Disc = Number(t.Disc, s.Disc),
            Track = Number(t.Track, s.Track),
            Composer = Text(t.JoinedComposers, s.Composer),
            Copyright = Text(t.Copyright, s.Copyright),
            Ms = (int)p.Duration.TotalMilliseconds,
            Hz = p.AudioSampleRate,
            Kbps = p.AudioBitrate,
            Channels = p.AudioChannels,
            Bits = p.BitsPerSample,
            Format = Rules.Ext(file),
            Notes = p.Description,
        };
        if (fill)
        {
            if (
                s.Isrc != ""
                && r.Isrc != ""
                && !s.Isrc.Equals(r.Isrc, StringComparison.OrdinalIgnoreCase)
            )
                throw new InvalidDataException(
                    "Embedded ISRC differs from the requested recording."
                );
            if (s.Ms > 0 && Math.Abs(r.Ms - s.Ms) > 5000)
                throw new InvalidDataException("Duration mismatch. Review the source.");

            {
                if (string.IsNullOrWhiteSpace(t.Title))
                    t.Title = r.Title;
                if (r.Artist != "")
                    t.Performers = Embedded.Values(r.Artist);
                if (string.IsNullOrWhiteSpace(t.JoinedAlbumArtists) && r.AlbumArtist != "")
                    t.AlbumArtists = Embedded.Values(r.AlbumArtist);
                if (r.Genre != "")
                    t.Genres = Embedded.Values(r.Genre);
                if (string.IsNullOrWhiteSpace(t.JoinedComposers) && r.Composer != "")
                    t.Composers = Embedded.Values(r.Composer);
                if (string.IsNullOrWhiteSpace(t.Album) && r.Album != "")
                    t.Album = r.Album;
                if (string.IsNullOrWhiteSpace(t.Copyright) && r.Copyright != "")
                    t.Copyright = r.Copyright;
                if (string.IsNullOrWhiteSpace(t.ISRC) && r.Isrc != "")
                    t.ISRC = r.Isrc;
                if (string.IsNullOrWhiteSpace(t.Publisher) && r.Publisher != "")
                    t.Publisher = r.Publisher;
                if (string.IsNullOrWhiteSpace(t.InitialKey) && r.Key != "")
                    t.InitialKey = r.Key;
                if (r.Bpm > 0)
                    t.BeatsPerMinute = r.Bpm;
                t.Year = r.Year;
                t.Track = r.Track;
                t.Disc = r.Disc;
                Embedded.Write(a,r,cover);
                a.Save();
            }
        }
        return r with { Stamp = File.GetLastWriteTimeUtc(file).Ticks, Hash = Digest(file) };
    }

    public static string Detect(string part)
    {
        Span<byte> h = stackalloc byte[64];
        using var f = File.OpenRead(part);
        f.ReadExactly(h);
        if (h.StartsWith("fLaC"u8))
            return "flac";
        if (h.StartsWith("RIFF"u8) && h[8..].StartsWith("WAVE"u8))
            return "wav";
        if (h.StartsWith("OggS"u8))
            return h.IndexOf("OpusHead"u8) >= 0 ? "opus" : "ogg";
        if (h[4..].StartsWith("ftyp"u8))
            return "m4a";
        if (h.StartsWith("FORM"u8))
            return "aiff";
        if (h.StartsWith("ID3"u8) || h[0] == 255 && (h[1] & 224) == 224)
            return "mp3";
        if (h[0] == 48 && h[1] == 38 && h[2] == 178 && h[3] == 117)
            return "wma";
        throw new InvalidDataException(
            "Unrecognized audio. HTML and protected responses are refused."
        );
    }

    public Song Finish(Job j, Options o, byte[]? cover = null)
    {
        string sourceFormat = Detect(j.Part);
        string tmp = j.Part + "." + sourceFormat;
        string ext = AudioOutput.Extension(j.Output, sourceFormat);
        string converted = j.Part + "." + ext;
        File.Copy(j.Part, tmp, false);
        try
        {
            var s = Read(tmp, j.Source, ext == sourceFormat, cover);
            if ((j.Lossless && !Rules.Lossless(s)) || s.Kbps < o.MinKbps)
                throw new InvalidDataException("Quality below preset");
            if (j.Lossless && ext is "mp3" or "m4a" && ext != sourceFormat)
                throw new InvalidDataException("Lossless-only conflicts with the selected output.");
            if (ext != sourceFormat)
            {
                AudioOutput.ConvertFile(tmp, converted, s, ext);
                var result = Read(converted, s with { Lucida = true }, true, cover);
                if (Math.Abs(result.Ms - s.Ms) > 2000)
                    throw new InvalidDataException("Conversion changed the duration.");
                s = result with
                {
                    Lucida = j.Source.Lucida,
                    Notes = result.Notes + " · converted from " + sourceFormat,
                };
                j.Info = "Converted from " + sourceFormat.ToUpperInvariant();
            }
            lock (gate)
            {
                if (o.Advanced && o.SkipHash)
                    foreach (
                        var old in db.Query<Song>("SELECT data FROM songs WHERE hash=@p0", s.Hash)
                    )
                        if (File.Exists(old.PathName) && Digest(old.PathName) == s.Hash)
                            return old;
                var dest = AudioOutput.FilePath(o, s);
                var dir = Path.GetDirectoryName(dest)!;
                Rules.SafeDir(o.Root, dir);
                var names = Directory
                    .EnumerateFileSystemEntries(dir)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var target = dest;
                for (int n = 2; names.Contains(target); n++)
                    target = Path.ChangeExtension(dest, null) + $" ({n})." + s.Format;
                using (var pending = new FileStream(converted, FileMode.Open, FileAccess.Write, FileShare.None))
                    pending.Flush(true);
                j.Publishing = s with { PathName = target };
                db.Save(j);
                File.Move(converted, target, false);
                s = s with { PathName = target, Stamp = File.GetLastWriteTimeUtc(target).Ticks };
                if (o.Advanced)
                    try { db.Index(s); }
                    catch (Exception ex) { Diagnostics.Record("index",ex); j.Info = "Audio saved. Rescan the library."; }
                if (o.Advanced && o.Albums && s.Album != "" && o.Template.Contains("{album}"))
                {
                    try
                    {
                        var folder =
                            o.Template.EndsWith("/{track} - {title}")
                            && o.Template.Contains("/Disc {disc}/")
                                ? Directory.GetParent(dir)!.FullName
                                : dir;
                        var tracks = db.Query<Song>(
                                "SELECT data FROM songs WHERE album=@p0 ORDER BY json_extract(data,'$.Disc'),json_extract(data,'$.Track')",
                                s.Album
                            )
                            .Where(x =>
                                x.PathName.StartsWith(
                                    folder + Path.DirectorySeparatorChar,
                                    StringComparison.Ordinal
                                ) && File.Exists(x.PathName)
                            );
                        var legacy = Path.Combine(folder, "Album.cadenza.m3u8");
                        var name = Path.Combine(folder, "Album.lucida-downloader.m3u8");
                        Playlist(!File.Exists(name) && File.Exists(legacy) ? legacy : name, tracks, true);
                    }
                    catch (Exception)
                    {
                        j.Info = "Audio saved. Album playlist unavailable.";
                    }
                }
                return s;
            }
        }
        finally
        {
            try
            {
                File.Delete(tmp);
                if (converted != tmp) File.Delete(converted);
            }
            catch (Exception e) { Diagnostics.Record("staging-cleanup",e); }
        }
    }

    public static void Playlist(string file, IEnumerable<Song> tracks, bool managed = false)
    {
        var folder = Path.GetDirectoryName(file)!;
        var temp = file + "." + Guid.NewGuid().ToString("N");
        const string header = "#EXTM3U\n#CADENZA-ALBUM-1";
        if (
            managed
            && File.Exists(file)
            && (
                new FileInfo(file).LinkTarget != null
                || !File.ReadLines(file).Take(2).SequenceEqual(header.Split('\n'))
            )
        )
            throw new IOException("Unmanaged playlist");
        try
        {
            using (var w = new StreamWriter(temp, false, new UTF8Encoding(false)))
            {
                w.WriteLine(managed ? header : "#EXTM3U");
                foreach (var s in tracks)
                {
                    var path = Path.GetRelativePath(folder, s.PathName);
                    if (
                        path.Any(char.IsControl)
                        || Path.IsPathRooted(path)
                        || (!OperatingSystem.IsWindows() && path.Contains('\\'))
                    )
                        throw new InvalidDataException("Unsafe playlist path");
                    w.WriteLine("./" + path.Replace('\\', '/'));
                }
            }
            File.Move(temp, file, managed && File.Exists(file));
        }
        finally
        {
            File.Delete(temp);
        }
    }

    public void Edit(Song s, Dictionary<string, string> values, byte[]? cover = null)
    {
        lock (gate)
        {
            var path = s.PathName;
            if (new FileInfo(path).LinkTarget != null || Digest(path) != s.Hash)
                throw new IOException("File changed. Rescan first.");
            var tmp = path + ".edit-" + Guid.NewGuid() + "." + s.Format;
            File.Copy(path, tmp);
            try
            {
                using (var f = TagLib.File.Create(tmp))
                {
                    var t = f.Tag;
                    foreach (var (k, v) in values)
                        switch (k)
                        {
                            case "Title":
                                t.Title = v;
                                break;
                            case "Artist":
                                t.Performers = [v];
                                break;
                            case "Album":
                                t.Album = v;
                                break;
                            case "Album artist":
                                t.AlbumArtists = [v];
                                break;
                            case "BPM":
                                t.BeatsPerMinute = uint.Parse(v);
                                break;
                            case "Key":
                                t.InitialKey = v;
                                break;
                            case "ISRC":
                                t.ISRC = v;
                                break;
                            case "Publisher":
                                t.Publisher = v;
                                break;
                            case "Composer":
                                t.Composers = [v];
                                break;
                            case "Genre":
                                t.Genres = [v];
                                break;
                            case "Year":
                                t.Year = uint.Parse(v);
                                break;
                            case "Disc":
                                t.Disc = uint.Parse(v);
                                break;
                            case "Track":
                                t.Track = uint.Parse(v);
                                break;
                        }
                    if (cover != null)
                    {
                        var pic = new TagLib.Picture(new TagLib.ByteVector(Artwork.Check(cover)))
                        {
                            Type = TagLib.PictureType.FrontCover,
                            Description = "Cover",
                        };
                        t.Pictures =
                        [
                            pic,
                            .. t.Pictures.Where(x => x.Type != TagLib.PictureType.FrontCover),
                        ];
                    }
                    f.Save();
                }
                var updated = Read(tmp, s);
                if (cover != null)
                {
                    using var check = TagLib.File.Create(tmp);
                    if (!check.Tag.Pictures.Any(p => p.Data.Data.SequenceEqual(cover)))
                        throw new InvalidDataException("This format did not retain the picture.");
                }
                if (Digest(path) != s.Hash)
                    throw new IOException("Track changed during edit");
                File.Replace(tmp, path, path + "." + Guid.NewGuid() + ".bak");
                db.Index(
                    updated with
                    {
                        PathName = path,
                        Stamp = File.GetLastWriteTimeUtc(path).Ticks,
                    }
                );
            }
            finally
            {
                File.Delete(tmp);
            }
        }
    }

    public string Scan(string root, CancellationToken token)
    {
        int added = 0,
            errors = 0,
            missing = 0;
        var old = db.Browse().ToDictionary(x => x.PathName);
        var opt = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden,
            IgnoreInaccessible = true,
        };
        foreach (var f in Directory.EnumerateFiles(root, "*", opt))
        {
            token.ThrowIfCancellationRequested();
            if (
                !Rules.Formats.Contains(Rules.Ext(f))
                || Path.GetFileName(f).StartsWith(".cadenza-")
                || Path.GetFileName(f).StartsWith(".lucida-downloader-")
                || f.Contains(".edit-")
            )
                continue;
            try
            {
                old.TryGetValue(f, out var prior);
                if (prior?.Stamp == File.GetLastWriteTimeUtc(f).Ticks)
                    continue;
                db.Index(Read(f, prior));
                added++;
            }
            catch
            {
                errors++;
            }
        }
        foreach (var s in old.Values)
            if (!File.Exists(s.PathName))
                missing++;
        return $"{added} indexed or updated   ·   {errors} unreadable   ·   {missing} missing (hidden)";
    }
}
