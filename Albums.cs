using Avalonia.Media.Imaging;
using SkiaSharp;

namespace LucidaDownloader;

static class Artwork
{
    internal static byte[] Check(byte[] bytes)
    {
        if (bytes.Length > 8 * 1024 * 1024)
            throw new InvalidDataException("Cover exceeds 8 MiB");
        using var codec = SKCodec.Create(new MemoryStream(bytes));
        if (
            codec == null
            || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png)
            || codec.Info.Width > 5000
            || codec.Info.Height > 5000
            || codec.Info.Width < 1
            || codec.Info.Height < 1
        )
            throw new InvalidDataException("Use JPEG or PNG up to 5000 × 5000.");
        return bytes;
    }

    internal static byte[]? Read(string file)
    {
        foreach (var name in new[] { "cover.jpg", "cover.png", "folder.jpg" })
        {
            var path = Path.Combine(Path.GetDirectoryName(file)!, name);
            if (new FileInfo(path) is { Exists: true, LinkTarget: null, Length: < 8388608 })
            {
                try
                {
                    return Check(File.ReadAllBytes(path));
                }
                catch { }
            }
        }
        using var audio = TagLib.File.Create(file);
        var pic = audio.Tag.Pictures.FirstOrDefault(p => p.Type == TagLib.PictureType.FrontCover)
            ?? audio.Tag.Pictures.FirstOrDefault();
        return pic == null ? null : Check(pic.Data.Data);
    }
}

partial class Shell
{
    readonly Dictionary<string, Bitmap> artCache = new();
    int artPage;
    readonly HashSet<string> pinned = new();
    readonly SemaphoreSlim thumbnails = new(2);

    async Task Cover(Image image, Song s)
    {
        var generation = artPage;
        var key = s.PathName + "|" + s.Stamp;
        pinned.Add(key);
        if (artCache.TryGetValue(key, out var hit))
        {
            image.Source = hit;
            return;
        }
        await thumbnails.WaitAsync();
        try
        {
            if (generation != artPage || page != "Albums" || life.IsCancellationRequested)
                return;
            var bitmap = await Task.Run(() =>
            {
                var bytes = Artwork.Read(s.PathName);
                if (bytes == null)
                    return null;
                using var input = new MemoryStream(bytes);
                return Bitmap.DecodeToWidth(input, 176);
            });
            if (bitmap == null)
                return;
            if(generation!=artPage || page!="Albums" || closing) { bitmap.Dispose(); return; }
            if(artCache.TryGetValue(key,out var existing)) { bitmap.Dispose(); image.Source=existing; return; }
            if (artCache.Count >= 72)
            {
                var old=artCache.Keys.FirstOrDefault(k=>!pinned.Contains(k));
                if(old!=null && artCache.Remove(old,out var stale)) stale.Dispose();
            }
            image.Source = bitmap;
            artCache[key] = bitmap;
        }
        catch (Exception e)
        { Diagnostics.Record("artwork",e);
        }
        finally
        {
            thumbnails.Release();
        }
    }

    Control Albums()
    {
        var field = filter;
        var panel = new WrapPanel();
        var caption = Label("", 13);
        var scroll = new ScrollViewer
        {
            Content = panel,
            HorizontalScrollBarVisibility = Avalonia
                .Controls
                .Primitives
                .ScrollBarVisibility
                .Disabled,
        };
        int index = 0,
            revision = 0;
        List<Song[]> groups = [];
        void Draw()
        {
            artPage++; pinned.Clear();
            panel.Children.Clear();
            scroll.Offset = default;
            caption.Text =
                $"{groups.Count:N0} releases    ·    Page {index + 1} of {Math.Max(1, (groups.Count + 19) / 20)}";
            foreach (var tracks in groups.Skip(index * 20).Take(20))
            {
                var s = tracks[0];
                var image = new Image
                {
                    Width = 150,
                    Height = 138,
                    Stretch = Stretch.UniformToFill,
                };
                var artist = s.AlbumArtist == "" ? s.Artist : s.AlbumArtist;
                var album = s.Album == "" ? "Singles" : s.Album;
                var tile = new Grid
                {
                    Width = 150,
                    Height = 138,
                    Background = navy,
                };
                var glyph = Label(
                    System.Globalization.StringInfo.GetNextTextElement(album).ToUpperInvariant(),
                    48,
                    mint
                );
                glyph.HorizontalAlignment = HorizontalAlignment.Center;
                tile.Children.Add(glyph);
                tile.Children.Add(image);
                var card = Btn("", async () =>
                {
                    var list = Songs();
                    list.ItemsSource = tracks;
                    list.DoubleTapped += (_, _) => Open(list.SelectedItem as Song);
                    if (
                        await Dialog(
                            album + " · " + artist,
                            Layout(
                                "*,Auto",
                                list,
                                Label("Double-click to play. Select rows to add a subset.", 12)
                            ),
                            "Add to playlist",
                            true
                        )
                    )
                    {
                        var selected = list.SelectedItems.OfType<Song>().ToHashSet();
                        playlist.AddRange(
                            tracks.Where(t => selected.Count == 0 || selected.Contains(t))
                        );
                        notice.Text = $"Playlist draft · {playlist.Count} entries";
                    }
                });
                card.Content = Stack(
                    tile,
                    Label(album, 14),
                    Label(artist, 12),
                    Label(
                        $"{tracks.Length} tracks   ·   {s.Year}   ·   {s.Format.ToUpperInvariant()}",
                        11
                    )
                );
                card.Width = 168;
                card.Padding = new Thickness(8);
                card.Margin = new Thickness(0, 0, 9, 10);
                ToolTip.SetTip(card, artist + " — " + album);
                panel.Children.Add(card);
                _ = Cover(image, s);
            }
        }
        async void Reload()
        {
            int id = ++revision;
            try
            {
                await Task.Delay(180);
                if (id != revision || page != "Albums")
                    return;
                var query = field.Text ?? "";
                var result = await Task.Run(() =>
                    db.Browse(query, "album")
                        .Where(engine.Visible)
                        .GroupBy(t =>
                            (
                                t.Album,
                                t.Year,
                                Artist: t.AlbumArtist == "" ? t.Artist : t.AlbumArtist
                            )
                        )
                        .Select(g => g.OrderBy(x => x.Disc).ThenBy(x => x.Track).ToArray())
                        .ToList()
                );
                if (id != revision || page != "Albums")
                    return;
                groups = result;
                index = 0;
                Draw();
            }
            catch (Exception ex)
            {
                Error(ex);
            }
        }
        refreshPresence = Reload;
        field.TextChanged += (_, _) => Reload();
        Reload();
        return Layout("Auto,*,Auto", Row(field, B("Previous", () =>
                {
                    if (index > 0)
                    {
                        index--;
                        Draw();
                    }
                }), B("Next", () =>
                {
                    if ((index + 1) * 20 < groups.Count)
                    {
                        index++;
                        Draw();
                    }
                }), caption), scroll, Label("Select a release to browse its tracks. Scan your music folder from Library.", 12));
    }

    async Task EmbedArt()
    {
        var sel = Selected<Song>();
        if (sel.Length == 0)
            throw new InvalidDataException("Select one or more tracks.");
        var file = (
            await StorageProvider.OpenFilePickerAsync(
                new()
                {
                    Title = "Select a cover",
                    FileTypeFilter =
                    [
                        new("Cover image") { Patterns = ["*.jpg", "*.jpeg", "*.png"] },
                    ],
                }
            )
        ).FirstOrDefault();
        if (file?.TryGetLocalPath() is not string path)
            return;
        if (new FileInfo(path).Length > 8388608)
            throw new InvalidDataException("Cover exceeds 8 MiB");
        var data = Artwork.Check(await File.ReadAllBytesAsync(path));
        using var preview = Bitmap.DecodeToWidth(new MemoryStream(data), 250);
        if (
            !await Dialog(
                "Replace front cover on " + sel.Length + " tracks",
                Layout(
                    "*,Auto",
                    new Image { Source = preview, Stretch = Stretch.Uniform },
                    Label("A backup stays beside each file.")
                ),
                "Embed cover"
            )
        )
            return;
        await Task.Run(() =>
        {
            foreach (var s in sel)
                engine.Media.Edit(s, new(), data);
        });
        notice.Text = $"Cover embedded in {sel.Length} recordings";
    }
}
