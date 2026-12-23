using System.Diagnostics;
using System.Text;
using Avalonia.Input.Platform;

namespace LucidaDownloader;

partial class Shell
{
    async Task Pick()
    {
        var files = await StorageProvider.OpenFilePickerAsync(
            new()
            {
                Title = "Import URL lists",
                AllowMultiple = true,
                FileTypeFilter =
                [
                    new("URL playlists") { Patterns = ["*.m3u8", "*.m3u", "*.txt", "*.pls"] },
                ],
            }
        );
        if (files.Count > 0)
            await Import(files);
    }

    async Task Import(IEnumerable<IStorageFile> files)
    {
        var text = new StringBuilder();
        foreach (var f in files)
        {
            await using var stream = await f.OpenReadAsync();
            if (stream.Length > 4000000)
                throw new InvalidDataException("Playlist exceeds 4 MB");
            using var reader = new StreamReader(stream);
            while (await reader.ReadLineAsync() is string line)
            {
                line = line.Trim();
                if (line == "" || line.StartsWith('#'))
                    continue;
                if (f.Name.EndsWith(".pls", StringComparison.OrdinalIgnoreCase))
                {
                    if (
                        !line.StartsWith("File", StringComparison.OrdinalIgnoreCase)
                        || !line.Contains('=')
                    )
                        continue;
                    line = line[(line.IndexOf('=') + 1)..];
                }
                if (text.Length + line.Length > 4000000) throw new InvalidDataException("Combined import exceeds 4 MB.");
                text.AppendLine(line);
            }
        }
        await ResolveLinks(text.ToString());
    }

    async Task AddDialog(string input = "")
    {
        var links = Box(input, "Paste track, album or playlist links here, one per line");
        links.AcceptsReturn = true;
        links.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => links.Focus());
        links.TextWrapping = TextWrapping.Wrap;

        var paste = Btn("Paste clipboard", async () =>
            links.Text = await Clipboard!.TryGetTextAsync() ?? ""
        );
        if (
            !await Dialog(
                "Add links",
                Layout(
                    "Auto,*,Auto",
                    Row(paste, Label("Spotify · TIDAL · YouTube Music · Apple Music · SoundCloud", 12)),
                    links,
                    Label(
                        "Only add music you have permission to download. URLs are stored locally.",
                        12
                    )
                ),
                "Preview"
            )
        )
            return;
        await ResolveLinks(links.Text ?? "");
    }

    async Task Preview(List<Song> list, bool compare = false)
    {
        if (list.Count == 0)
        {
            notice.Text = "No matching tracks";
            return;
        }
        var archive = list.Any(t => t.ArchiveHash != "");
        var table = archive
            ? Table(
                ("Track", "#", 85),
                ("Title", "Recording", 0),
                ("Quality", "Audio", 155),
                ("FileSize", "Size", 108),
                ("Duration", "Time", 85),
                ("Artist", "Artist", 140),
                ("Origin", "Source", 360),
                ("License", "License", 320)
            )
            : Songs();
        var mode = Choice(
            Archive.Presets,
            engine.Config.Lossless ? "Lossless only" : "Best available"
        );
        var visible = archive ? Archive.Choose(list, (string)mode.SelectedItem!) : list;
        table.ItemsSource = visible;
        var count = Label("", 13);
        void Count() =>
            count.Text =
                $"{visible.Count} files  ·  {visible.Sum(t => t.Bytes) / 1048576d:N1} MiB   ·   CC0 label";
        Count();
        if (compare)
        {
            table.SelectionMode = DataGridSelectionMode.Single;
            table.SelectedIndex = 0;
        }
        var format = Choice(AudioOutput.Choices, engine.Config.Output);
        var all = Check("Include all rows");
        all.IsVisible = list.Count > 1;
        var overrides = new Dictionary<string, string>();
        var status = Label("Original preserves source encoding.", 12);
        var collection = Box("", "New playlist name (optional)");
        collection.IsVisible = engine.Config.Advanced;
        collection.Width = 245;
        var loss = Check("Lossless only", engine.Config.Lossless);
        var repeat = Check("Allow repeated downloads");
        var variants = Row(mode, count);
        variants.IsVisible = archive;
        mode.SelectionChanged += (_, _) =>
        {
            visible = Archive.Choose(list, (string)mode.SelectedItem!);
            table.ItemsSource = visible;
            loss.IsChecked = (string)mode.SelectedItem! == "Lossless only";
            Count();
        };
        var assign = B("Apply to selected", () =>
        {
            var rows = table.SelectedItems.OfType<Song>().ToArray();
            if (rows.Length == 0)
            {
                status.Text = "Select one or more tracks first.";
                return;
            }
            foreach (var t in rows)
                overrides[t.Url] = (string)format.SelectedItem!;
            status.Text = $"{overrides.Count} custom · select rows to review";
            format.SelectedItem = engine.Config.Output;
        });
        assign.IsVisible = list.Count > 1;
        var sample = Label(
            compare
                ? "Review the proposed source. Confirm one recording."
                : "Select rows to limit the import. Leave unselected to queue all.",
            12
        );
        table.SelectionChanged += (_, _) =>
        {
            if (table.SelectedItem is Song s)
                try
                {
                    var requested = overrides.GetValueOrDefault(
                        s.Url,
                        (string)format.SelectedItem!
                    );
                    status.Text = overrides.ContainsKey(s.Url)
                        ? "Override · " + requested
                        : "Output · " + requested;
                    sample.Text = AudioOutput.FilePath(
                        engine.Config,
                        s with
                        {
                            Format = AudioOutput.Extension(
                                requested,
                                Rules.Formats.Contains(s.Format) ? s.Format : "flac"
                            ),
                        }
                    );
                }
                catch
                {
                    sample.Text = "Check path template";
                }
        };
        if (
            !await Dialog(
                list.Count == 1 ? "Review 1 track" : $"Review {list.Count} tracks   ·   Ctrl / Shift to select",
                Layout(
                    "Auto,Auto,*,Auto,Auto",
                    variants,
                    Row(Label("Output"), format, assign, all, status),
                    table,
                    sample,
                    Row(loss, repeat, collection)
                ),
                compare ? "Queue chosen source" : "Queue downloads",
                true
            )
        )
            return;
        var selected = table.SelectedItems.OfType<Song>().ToHashSet();
        if (compare && selected.Count != 1)
            throw new InvalidDataException("Choose one source");
        var tracks =
            selected.Count == 0 || all.IsChecked == true
                ? visible
                : visible.Where(selected.Contains).ToList();
        if (tracks.Count == 0)
            throw new InvalidDataException("No files match the selected preset.");
        if (
            (tracks.Count > 10 || tracks.Sum(t => t.Bytes) > 268435456)
            && !await Dialog(
                "Confirm collection",
                Label(
                    $"Queue {tracks.Count} files? Known size {tracks.Sum(t => t.Bytes) / 1048576d:N1} MiB."
                ),
                "Download"
            )
        )
            return;
        bool l = loss.IsChecked == true,
            r = repeat.IsChecked == true;
        string output = (string)format.SelectedItem!;
        if (l && tracks.Any(t => overrides.GetValueOrDefault(t.Url, output) is "MP3" or "M4A"))
            throw new InvalidDataException("Choose FLAC, WAV or Original with lossless-only mode.");
        if (archive && (string)mode.SelectedItem! == "Best available")
        {
            var native = list.Where(t => t.ArchiveHash != "")
                .ToLookup(t => (t.VariantGroup, t.Format));
            tracks = tracks
                .Select(t =>
                {
                    var requested = overrides.GetValueOrDefault(t.Url, output);
                    if (
                        t.VariantGroup == ""
                        || requested == "Original"
                        || t.Format == requested.ToLowerInvariant()
                    )
                        return t;
                    var same = native[(t.VariantGroup, requested.ToLowerInvariant())]
                        .FirstOrDefault();
                    if (same == null)
                        return t;
                    overrides[same.Url] = requested;
                    return same;
                })
                .ToList();
        }
        string group = engine.Config.Advanced ? collection.Text!.Trim() : "";
        if (group != "")
        {
            group = Rules.Clean(group);
            if (
                (db.Get<string[]>("lists") ?? [])
                    .Concat(db.Get<string[]>("pending") ?? [])
                    .Contains(group)
                || File.Exists(Path.Combine(engine.Config.Root, "Playlists", group + ".m3u8"))
            )
                throw new InvalidDataException("Choose a new playlist name");
        }
        int n = await Task.Run(() =>
        {
            var count = engine.Add(tracks, l, r, output, overrides);
            if (group != "")
                engine.RememberList(group, tracks);
            return count;
        });
        Navigate("Downloads");
        notice.Text = $"Queued {n}   ·   Skipped {tracks.Count - n} duplicate URLs";
    }

    Control Search()
    {
        var query = Box("", "Artist or release, e.g. Open Goldberg");
        query.Width = 300;
        var provider = Choice(
            [Providers.ArchiveName, Providers.Modules, ..Providers.SearchUrls.Keys],
            lastService
        );
        var table = Table(
            ("Title", "Release or track", 410),
            ("Artist", "Artist", 190),
            ("Year", "Year", 86),
            ("Host", "Source", 145),
            ("Quality", "Audio", 120),
            ("License", "License", 320)
        );
        grid = table;
        var help = Label(
            "Search sends the terms to Internet Archive. Review the uploader’s CC0 label and your rights before downloading.",
            12
        );
        help.TextWrapping = TextWrapping.Wrap;
        var review = Btn(
            "Review files",
            async () =>
            {
                var selected = table.SelectedItems.OfType<Song>().ToList();
                if (selected.Count == 0)
                    throw new InvalidDataException("Select a release or track first.");
                if (selected.Any(x=>x.MetadataOnly))
                {
                    await Metadata(selected.Where(x=>x.MetadataOnly).ToList());
                    return;
                }
                if (selected[0].Origin != "")
                {
                    if (selected.Count != 1)
                        throw new InvalidDataException("Review one release at a time.");
                    notice.Text = "Reading file list…";
                    var files = await engine.Api.Resolve(selected[0].Url, false, life.Token);
                    notice.Text = selected[0].Origin;
                    await Preview(files);
                }
                else
                    await Preview(selected);
            },
            true
        );
        var compare = Btn("Compare sources", async () =>
        {
            if (table.SelectedItem is not Song seed || seed.Isrc == "")
                throw new InvalidDataException("Select a track with an ISRC.");
            var results = await engine.Api.Query("isrc", seed.Isrc, life.Token);
            await Preview(
                results
                    .Where(x => Rules.Match(seed, x))
                    .Append(seed)
                    .DistinctBy(x => x.Url)
                    .OrderByDescending(x => Rules.Rank(x, engine.Config.Preferred))
                    .ToList(),
                true
            );
        });
        compare.IsVisible = false;
        var source = B("View source", () =>
        {
            if (
                table.SelectedItem is Song t
                && Uri.TryCreate(t.Origin, UriKind.Absolute, out var u)
                && Archive.IsItem(u)
            )
                Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
        });
        var search = Btn(
            "Search",
            async () =>
            {
                if (string.IsNullOrWhiteSpace(query.Text))
                    throw new InvalidDataException("Enter an artist or release.");
                var remote = provider.SelectedIndex == 0;
                var term=query.Text.Trim();
                if (term.Length>512) throw new InvalidDataException("Use a shorter search.");
                var selectedProvider=(string)provider.SelectedItem!;
                var op = remote ? "archive" : provider.SelectedIndex==1 ? "search" : "search:"+selectedProvider;
                if(provider.SelectedIndex>1 && selectedProvider!="Apple Music" &&
                    !File.Exists(Path.Combine(Program.Home,"catalog.json")) &&
                    string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LUCIDA_DOWNLOADER_MODULES")) &&
                    string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CADENZA_MODULES")))
                {
                    Providers.Open(Providers.SearchUrls[selectedProvider]+Uri.EscapeDataString(term));
                    help.Text="Search opened on "+selectedProvider+". Drop the public share link here to review.";
                    return;
                }
                provider.IsEnabled = false;
                help.Text = "Searching…";
                notice.Text = "";
                table.ItemsSource = null;
                try
                {
                    var results = await engine.Api.Query(
                        op,
                        term,
                        life.Token
                    );
                    table.ItemsSource = results;
                    help.Text =
                        $"{results.Count} results   ·   Select a row and choose Review files."
                        + (remote ? "   Check the CC0 label at the source." : "");
                }
                finally
                {
                    provider.IsEnabled = true;
                    if (help.Text == "Searching…")
                        help.Text = "Search failed. See the status below.";
                }
            },
            true
        );
        var web=B("Search on service",()=>{
            if(string.IsNullOrWhiteSpace(query.Text)) throw new InvalidDataException("Enter a search term.");
            Providers.Open(Providers.SearchUrls[lastService]+Uri.EscapeDataString(query.Text.Trim()));
        });
        void SelectService()
        {
            table.ItemsSource=null;
            lastService=(string)provider.SelectedItem!;
            compare.IsVisible=provider.SelectedIndex==1;
            source.IsVisible=provider.SelectedIndex==0;
            web.IsVisible=provider.SelectedIndex>1;
            bool configured=File.Exists(Path.Combine(Program.Home,"catalog.json")) ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("LUCIDA_DOWNLOADER_MODULES")) ||
                !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CADENZA_MODULES"));
            bool external=web.IsVisible && !configured && lastService!="Apple Music";
            web.IsVisible &= !external;
            search.Content=external ? "Search on service ↗" : "Search";
            help.Text=external ? "Opens the selected provider in your browser. Drop a share link to review it."
              : compare.IsVisible ? "Search owned recordings and configured Lucida modules."
              : source.IsVisible ? "Search Internet Archive for CC0 releases. Check permissions before downloading."
              : "Search "+lastService+". Public catalog details do not grant audio export.";
        }
        provider.SelectionChanged += (_,_)=>SelectService();
        SelectService();
        query.KeyDown += (_, k) =>
        {
            if (k.Key == Key.Enter && search.IsEnabled)
                search.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        };
        table.DoubleTapped += (_, _) =>
        {
            if (review.IsEnabled)
                review.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        };
        return Layout(
            "Auto,*,Auto,Auto",
            Row(provider, query, search),
            table,
            Row(review, source, compare, web),
            help
        );
    }

    void Open(Song? s, bool folder = false)
    {
        try
        {
            if (s == null)
                return;
            if (!File.Exists(s.PathName) || !Rules.Formats.Contains(Rules.Ext(s.PathName)))
                throw new IOException("Track missing or unsupported");
            Process.Start(
                new ProcessStartInfo(folder ? Path.GetDirectoryName(s.PathName)! : s.PathName)
                {
                    UseShellExecute = true,
                }
            );
        }
        catch (Exception e)
        {
            Error(e);
        }
    }

    int version;

    Control Library()
    {
        grid = Songs();
        var table = grid;
        var field = filter;
        var sort = Choice(
            ["artist", "album", "genre", "year", "format", "recent", "directory", "quality"],
            "artist"
        );
        var dup = Check("Identical files");
        var summary = Label("Scan the library folder to find music.", 13);
        var info = Label("", 13);
        async Task Load()
        {
            int current = ++version;
            await Task.Delay(180);
            if (version != current || grid != table)
                return;
            string key = field.Text ?? "",
                order = (string)sort.SelectedItem!;
            bool d = dup.IsChecked == true;
            var result = await Task.Run(() =>
                db.Browse(key, order, d).Where(engine.Visible).ToList()
            );
            if (version != current || grid != table)
                return;
            table.ItemsSource = result;
            summary.Text =
                $"{result.Count:N0} tracks    ·    {result.Select(s => s.Artist).Distinct().Count():N0} artists    ·    {result.Select(s => s.Album).Distinct().Count():N0} releases    ·    {result.Sum(s => (long)s.Ms) / 3600000d:N1} hours";
        }
        async void Refresh()
        {
            try
            {
                await Load();
            }
            catch (Exception e)
            {
                Error(e);
            }
        }
        refreshPresence = Refresh;
        field.TextChanged += (_, _) => Refresh();
        sort.SelectionChanged += (_, _) => Refresh();
        dup.IsCheckedChanged += (_, _) => Refresh();
        table.DoubleTapped += (_, _) => Open(table.SelectedItem as Song);
        table.SelectionChanged += (_, _) =>
        {
            if (table.SelectedItem is Song s)
            {
                info.Text =
                    $"{s.AlbumArtist}    {s.Quality}    {s.Channels} ch    {s.Isrc}    {s.PathName}";
                ToolTip.SetTip(info, info.Text);
            }
        };
        Refresh();
        return Layout(
            "Auto,*,Auto,Auto",
            Stack(
                Row(
                    field,
                    sort,
                    dup,
                    Btn(
                        "Scan folder",
                        async () =>
                        {
                            var root = engine.Config.Root;
                            notice.Text = "Scanning…";
                            notice.Text = await Task.Run(() => engine.Media.Scan(root, life.Token));
                            await Load();
                        },
                        true
                    ),
                    B("Refresh", Refresh),
                    Btn("Organized copy", OrganizedCopy)
                ),
                Row(
                    B("Play", () => Open(table.SelectedItem as Song)),
                    B("Show folder", () => Open(table.SelectedItem as Song, true)),
                    Btn("Set cover", async () =>
                    {
                        await EmbedArt();
                        await Load();
                    }),
                    Btn("Edit tags", async () =>
                    {
                        await Edit();
                        await Load();
                    }),
                    B("Add to playlist", () =>
                    {
                        playlist.AddRange(Selected<Song>());
                        notice.Text = $"Playlist now contains {playlist.Count} entries";
                    }),
                    Btn("Details", async () =>
                    {
                        if (table.SelectedItem is not Song s)
                            return;
                        var src = engine
                            .Snapshot()
                            .FirstOrDefault(j => j.Result?.PathName == s.PathName)
                            ?.Source;
                        var box = Box(
                            JsonSerializer.Serialize(
                                new { Library = s, Original = src },
                                new JsonSerializerOptions { WriteIndented = true }
                            )
                        );
                        box.IsReadOnly = true;
                        box.AcceptsReturn = true;
                        box.TextWrapping = TextWrapping.Wrap;
                        await Dialog("Embedded values and source provenance", box, "Done", true);
                    })
                )
            ),
            table,
            info,
            summary
        );
    }

    async Task Edit()
    {
        var sel = Selected<Song>();
        if (sel.Length == 0)
            return;
        var s = sel[0];
        var items = new Dictionary<string, string>
        {
            { "Title", s.Title },
            { "Artist", s.Artist },
            { "Album", s.Album },
            { "Album artist", s.AlbumArtist },
            { "Genre", s.Genre },
            { "Year", s.Year.ToString() },
            { "Track", s.Track.ToString() },
            { "ISRC", s.Isrc },
            { "BPM", s.Bpm.ToString() },
            { "Key", s.Key },
            { "Publisher", s.Publisher },
            { "Composer", s.Composer },
            { "Disc", s.Disc.ToString() },
        };
        var form = Stack(
            Label(
                "Only changed, nonempty fields are applied. A .bak copy stays beside each file.",
                12
            )
        );
        var fields = new Dictionary<string, TextBox>();
        foreach (var (name, value) in items)
        {
            var field = Box(sel.Length == 1 ? value : "", name);
            field.Width = 430;
            fields[name] = field;
            var title = Label(name);
            title.Width = 125;
            form.Children.Add(Row(title, field));
        }
        if (
            !await Dialog(
                $"Edit {sel.Length} recordings",
                new ScrollViewer { Content = form },
                "Save tags",
                true
            )
        )
            return;
        var changes = fields
            .Where(x =>
                !string.IsNullOrWhiteSpace(x.Value.Text)
                && (sel.Length > 1 || x.Value.Text != items[x.Key])
            )
            .ToDictionary(x => x.Key, x => x.Value.Text!);
        if (changes.Count == 0)
            return;
        await Task.Run(() =>
        {
            foreach (var track in sel)
                engine.Media.Edit(track, changes);
        });
        notice.Text = "Tags saved";
    }

    Control Lists()
    {
        grid = Songs();
        var table = grid;
        table.CanUserSortColumns = false;
        void Refresh(int i = -1)
        {
            table.ItemsSource = playlist.ToArray();
            if (i >= 0 && i < playlist.Count)
                table.SelectedIndex = i;
        }
        void Move(int delta)
        {
            int i = table.SelectedIndex,
                k = i + delta;
            if (i < 0 || k < 0 || k >= playlist.Count)
                return;
            (playlist[i], playlist[k]) = (playlist[k], playlist[i]);
            Refresh(k);
        }
        Refresh();
        refreshPresence = () => Refresh();
        var name = Box("Favorites", "Name");
        var saved = Choice(db.Get<string[]>("lists") ?? [], "");
        saved.PlaceholderText = "Saved lists";
        return Layout(
            "Auto,*,Auto",
            Stack(
                Row(
                    name,
                    B("Save list", () =>
                    {
                        var title = Rules.Clean(name.Text!);
                        var names = (db.Get<string[]>("lists") ?? [])
                            .Append(title)
                            .Distinct()
                            .ToArray();
                        db.Put("playlist:" + title, playlist);
                        db.Put("lists", names);
                        saved.ItemsSource = names;
                        saved.SelectedItem = title;
                        notice.Text = "Saved " + title;
                    }),
                    saved,
                    B("Load", () =>
                    {
                        if (saved.SelectedItem is string key)
                        {
                            playlist.Clear();
                            playlist.AddRange(
                                (db.Get<Song[]>("playlist:" + key) ?? []).Where(t =>
                                    File.Exists(t.PathName)
                                )
                            );
                            name.Text = key;
                            Refresh();
                        }
                    }),
                    Btn(
                        "Export M3U8",
                        async () =>
                        {
                            var target = await StorageProvider.SaveFilePickerAsync(
                                new()
                                {
                                    DefaultExtension = "m3u8",
                                    SuggestedFileName = Rules.Clean(name.Text!) + ".m3u8",
                                    Title = "Export a new playlist",
                                }
                            );
                            if (target?.TryGetLocalPath() is string path)
                            {
                                if (Rules.Ext(path) is not ("m3u8" or "m3u"))
                                    throw new InvalidDataException("Choose .m3u8 or .m3u");
                                var copy = playlist.ToArray();
                                await Task.Run(() => Media.Playlist(path, copy));
                                notice.Text = "Playlist exported";
                            }
                        },
                        true
                    )
                ),
                Row(Btn("Import local M3U", async () =>
                    {
                        var path = (
                            await StorageProvider.OpenFilePickerAsync(
                                new()
                                {
                                    Title = "Import indexed playlist",
                                    FileTypeFilter =
                                    [
                                        new("Playlist") { Patterns = ["*.m3u", "*.m3u8"] },
                                    ],
                                }
                            )
                        )
                            .FirstOrDefault()
                            ?.TryGetLocalPath();
                        if (path == null)
                            return;
                        var tracks = await Task.Run(() => Organize.ReadList(path, db.Browse()));
                        playlist.AddRange(tracks);
                        Refresh();
                        notice.Text = $"Appended {tracks.Count} entries";
                    }), B("Move up", () => Move(-1)), B("Move down", () => Move(1)), B("Repeat", () =>
                    {
                        if (table.SelectedItem is Song s)
                        {
                            playlist.Insert(table.SelectedIndex + 1, s);
                            Refresh();
                        }
                    }), B("Remove", () =>
                    {
                        if (table.SelectedIndex >= 0)
                        {
                            playlist.RemoveAt(table.SelectedIndex);
                            Refresh();
                        }
                    }), B("Clear draft", () =>
                    {
                        playlist.Clear();
                        Refresh();
                    }))
            ),
            table,
            Label("Add selections from Library. Repeating an entry reuses the same audio file.", 13)
        );
    }
}
