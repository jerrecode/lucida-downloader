using Avalonia.Input.Platform;
namespace LucidaDownloader;

partial class Shell
{
    Control Settings()
    {
        var o = engine.Config;
        var form = Stack();
        TextBox Field(string title, object value)
        {
            var b = Box(value.ToString()!);
            b.Width = title is "Library folder" or "Path template" or "Downloads folder"
                ? 360
                : 210;
            var a = Label(title, 13);
            a.Width = 200;
            form.Children.Add(Row(a, b));
            return b;
        }
        void Heading(string text)
        {
            var t = Label(text, 17);
            t.FontWeight = FontWeight.SemiBold;
            form.Children.Add(t);
        }
        Heading("Appearance and storage");
        var theme = Choice(["System", "Light", "Dark"], o.Theme);
        var themeLabel = Label("Theme", 13);
        themeLabel.Width = 200;
        form.Children.Add(Row(themeLabel, theme));
        var downloads = Field("Downloads folder", o.Downloads);
        form.Children.Add(Btn("Choose downloads folder…", async () =>
            {
                var selected = (
                    await StorageProvider.OpenFolderPickerAsync(
                        new() { Title = "Download audio here" }
                    )
                )
                    .FirstOrDefault()
                    ?.TryGetLocalPath();
                if (selected != null)
                    downloads.Text = selected;
            }));
        var format = Choice(AudioOutput.Choices, o.Output);
        var formatLabel = Label("Default output type", 13);
        formatLabel.Width = 200;
        form.Children.Add(Row(formatLabel, format));
        form.Children.Add(
            Label(
                "Original keeps the source format. Converting lossy audio to FLAC or WAV cannot restore detail.",
                12
            )
        );
        var advanced = Check("Advanced library mode", o.Advanced);
        form.Children.Add(advanced);
        var note = Label("", 13);
        form.Children.Add(note);
        var start = form.Children.Count;
        var root = Field("Library folder", o.Root);
        form.Children.Add(Btn("Choose folder…", async () =>
            {
                var path = (
                    await StorageProvider.OpenFolderPickerAsync(
                        new() { Title = "Choose library root" }
                    )
                )
                    .FirstOrDefault()
                    ?.TryGetLocalPath();
                if (path != null)
                    root.Text = path;
            }));
        var template = Field("Path template", o.Template);
        form.Children.Add(
            Label(
                "{albumartist}  {artist}  {album}  {year}  {disc}  {track}  {title}  {genre}  {quality}  {format}",
                12
            )
        );
        var preview = Label("", 13);
        form.Children.Add(preview);
        void Example()
        {
            try
            {
                preview.Text = Rules.Target(
                    o with
                    {
                        Root = root.Text!,
                        Template = template.Text!,
                    },
                    new Song
                    {
                        Title = "First light",
                        Artist = "Vela",
                        Album = "Horizon",
                        Year = 2026,
                        Track = 3,
                        Format = "flac",
                    }
                );
            }
            catch
            {
                preview.Text = "Invalid template or root";
            }
        }
        root.TextChanged += (_, _) => Example();
        template.TextChanged += (_, _) => Example();
        Example();
        var albums = Check("Maintain album M3U8 files", o.Albums);
        var exact = Check("Reuse byte-identical files", o.SkipHash);
        form.Children.Add(Row(albums, exact));
        var end = form.Children.Count;
        void Sync()
        {
            bool on = advanced.IsChecked == true;
            note.Text = on
                ? "Organize new files in the library folder and maintain a music index."
                : "Save tracks directly in Downloads. No library index, folders or playlists.";
            for (int i = start; i < end; i++)
                form.Children[i].IsVisible = on;
            downloads.IsEnabled = !on;
        }
        advanced.IsCheckedChanged += (_, _) => Sync();
        Sync();
        Heading("Transfers");
        var concurrent = Field("Parallel transfers  ·  1–8", o.Parallel);
        var host = Field("Per source  ·  1–4", o.PerHost);
        var limit = Field("KiB/s  ·  0 unlimited", o.Limit);
        var retry = Field("Retries  ·  0–10", o.Retries);
        var reserve = Field("Free space reserve  ·  MiB", o.Reserve);
        var min = Field("Minimum kb/s", o.MinKbps);
        var loss = Check("Default to lossless only", o.Lossless);
        form.Children.Add(loss);
        Heading("Lucida");
        form.Children.Add(Btn("Edit owned catalog…", Catalog, true));
        var pref = Field("Preferred source host", o.Preferred);
        var help = Label(
            "The local Lucida adapter reads catalog.json in your data folder. Optional provider modules require explicit setup. See README.md.",
            13
        );
        help.TextWrapping = TextWrapping.Wrap;
        form.Children.Add(help);
        form.Children.Add(
            B("Open data folder", () =>
                System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo(Program.Home) { UseShellExecute = true }
                )
            )
        );
        static int Value(TextBox t, int min, int max) =>
            int.TryParse(t.Text, out var n) && n >= min && n <= max
                ? n
                : throw new InvalidDataException($"Enter a number between {min} and {max}");
        void Apply(Options opt)
        {
            if (
                opt.Parallel is < 1 or > 8
                || opt.PerHost is < 1 or > 4
                || opt.Retries is < 0 or > 10
                || opt.MinKbps < 0
                || opt.Reserve < 0
                || opt.Limit < 0
            )
                throw new InvalidDataException("Invalid preference");
            if (
                !AudioOutput.Choices.Contains(opt.Output)
                || !Path.IsPathFullyQualified(opt.Downloads)
            )
                throw new InvalidDataException("Invalid output type or folder.");
            if (opt.Lossless && opt.Output is "MP3" or "M4A")
                throw new InvalidDataException("Lossless-only needs Original, FLAC or WAV.");
            AudioOutput.FilePath(opt, new Song { Format = "flac" });
            Rules.SafeDir(opt.Destination, opt.Destination);
            db.Put("settings", opt);
            engine.Config = opt;
            Program.Theme(opt.Theme);
            Navigate("Settings");
            notice.Text = "Preferences applied. Existing jobs retain their destination root.";
        }
        return Layout(
            "*,Auto",
            new ScrollViewer { Content = form },
            Row(
                B(
                    "Apply changes",
                    () =>
                        Apply(
                            new Options
                            {
                                Downloads = downloads.Text!,
                                Output = (string)format.SelectedItem!,
                                Advanced = advanced.IsChecked == true,
                                Root = root.Text!,
                                Template = template.Text!,
                                Theme = (string)theme.SelectedItem!,
                                Parallel = Value(concurrent, 1, 8),
                                PerHost = Value(host, 1, 4),
                                Limit = Value(limit, 0, 1000000),
                                Retries = Value(retry, 0, 10),
                                Reserve = Value(reserve, 0, 1000000),
                                MinKbps = Value(min, 0, 100000),
                                Preferred = pref.Text!,
                                Lossless = loss.IsChecked == true,
                                Albums = albums.IsChecked == true,
                                SkipHash = exact.IsChecked == true,
                            }
                        ),
                    true
                ),
                B("Defaults", () => Apply(new())),
                Btn("Export", async () =>
                {
                    var file = await StorageProvider.SaveFilePickerAsync(
                        new() { SuggestedFileName = "lucida-downloader.json" }
                    );
                    if (file?.TryGetLocalPath() is string path)
                        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(engine.Config));
                }),
                Btn("Import", async () =>
                {
                    var file = (
                        await StorageProvider.OpenFilePickerAsync(
                            new() { Title = "Import trusted settings" }
                        )
                    ).FirstOrDefault();
                    if (file?.TryGetLocalPath() is string path && new FileInfo(path).Length < 65536)
                    {
                        var opt = JsonSerializer.Deserialize<Options>(
                            await File.ReadAllTextAsync(path)
                        )!;
                        if (
                            await Dialog(
                                "Import settings",
                                Label("Save music to " + opt.Destination + "?"),
                                "Confirm"
                            )
                        )
                            Apply(opt);
                    }
                }),
                Btn("Diagnostics", async () =>
                {
                    var report = JsonSerializer.Serialize(
                        new
                        {
                            Version = "1.0.0",
                            Diagnostics.Interrupted,
                            SessionErrors = Diagnostics.Faults,
                            Logs = ".diagnostics in the data folder",
                            Platform = Environment.OSVersion.Platform.ToString(),
                            States = engine
                                .Snapshot()
                                .GroupBy(j => j.State)
                                .ToDictionary(x => x.Key, x => x.Count()),
                            engine.Config.Parallel,
                            engine.Config.Retries,
                        },
                        new JsonSerializerOptions { WriteIndented = true }
                    );
                    var text = Box(report);
                    text.IsReadOnly = true;
                    text.AcceptsReturn = true;
                    if (await Dialog("Support report", text, "Copy report"))
                        await Clipboard!.SetTextAsync(report);
                })
            )
        );
    }
}
