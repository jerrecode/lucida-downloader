global using System.Text.Json;
global using Avalonia;
global using Avalonia.Controls;
global using Avalonia.Input;
global using Avalonia.Layout;
global using Avalonia.Media;
global using Avalonia.Platform.Storage;
global using Avalonia.Threading;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Data;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace LucidaDownloader;

class Program : Application
{
    public static string Home = "";
    public static bool Smoke;

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--self-test") || args.Contains("--online-check"))
        {
            try
            {
                (args.Contains("--online-check") ? Online.Run() : Checks.Run())
                    .GetAwaiter()
                    .GetResult();
                return 0;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e);
                return 1;
            }
        }
        Smoke = args.Contains("--smoke");
        Home = Smoke ? Directory.CreateTempSubdirectory().FullName : Profile.StateDirectory();
        Directory.CreateDirectory(Home);
        FileStream file;
        try
        {
            file = new FileStream(
                Path.Combine(Home, "session.lock"),
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None
            );
        }
        catch (IOException)
        {
            Console.Error.WriteLine("lucida-downloader data directory is busy.");
            return 2;
        }
        using (file)
        try
        {
            Diagnostics.Start(Home);
            var exitCode = AppBuilder
                .Configure<Program>()
                .UsePlatformDetect()
                .WithInterFont()
                .StartWithClassicDesktopLifetime(args);
            Diagnostics.Stop();
            return exitCode;
        }
        catch (Exception ex)
        {
            Diagnostics.Record("fatal", ex, true);
            Console.Error.WriteLine("Application stopped. See the profile diagnostics folder.");
            return 1;
        }
    }

    public override void Initialize()
    {
        var theme = new FluentTheme();
        theme.Palettes[ThemeVariant.Dark] = new ColorPaletteResources {
            Accent = Color.Parse("#08796D"),
            AltHigh = Color.Parse("#111A26"),
            ChromeBlackHigh = Color.Parse("#111A26")
        };
        theme.Palettes[ThemeVariant.Light] = new ColorPaletteResources { Accent = Color.Parse("#087565") };
        Styles.Add(theme);
        Styles.Add(
            new StyleInclude(new Uri("avares://lucida-downloader/"))
            {
                Source = new Uri("avares://Avalonia.Controls.DataGrid/Themes/Fluent.xaml"),
            }
        );
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime app)
            app.MainWindow = new Shell();
        base.OnFrameworkInitializationCompleted();
    }

    public static void Theme(string name) =>
        Current!.RequestedThemeVariant = name switch
        {
            "Light" => ThemeVariant.Light,
            "Dark" => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
}

partial class Shell : Window
{
    readonly Store db = new(Program.Home);
    readonly Engine engine;
    readonly ContentControl main = new();
    readonly StackPanel menu = new() { Spacing = 5 };
    readonly TextBlock status = Label("Ready", 12),
        notice = Label("", 13);
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    static readonly IBrush teal = Brush.Parse("#087565"),
        navy = Brush.Parse("#0C1320"),
        mint = Brush.Parse("#66E7C8");
    string page = "";
    DataGrid? grid;
    TextBox filter = new();
    TextBlock details = Label(""),
        empty = Label("");
    ProgressBar progress = new() { Height = 4, Foreground = teal };
    readonly List<Song> playlist = [];
    readonly CancellationTokenSource life = new();
    bool closing,
        finished;
    long lastStats;
    string disk = "";

    static TextBlock Label(string s, double size = 14, IBrush? color = null)
    {
        var t = new TextBlock
        {
            Text = s,
            FontSize = size,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        if (color != null)
            t.Foreground = color;
        return t;
    }

    static StackPanel Stack(params Control[] controls)
    {
        var s = new StackPanel { Spacing = 10 };
        foreach (var c in controls)
            s.Children.Add(c);
        return s;
    }

    static WrapPanel Row(params Control[] controls)
    {
        var w = new WrapPanel();
        foreach (var c in controls)
        {
            c.Margin = new Thickness(0, 0, 6, 5);
            w.Children.Add(c);
        }
        return w;
    }

    static Grid Layout(string rows, params Control[] controls)
    {
        var g = new Grid { RowDefinitions = new RowDefinitions(rows), RowSpacing = 10 };
        int i = 0;
        foreach (var c in controls)
        {
            Grid.SetRow(c, i++);
            g.Children.Add(c);
        }
        return g;
    }

    Button Btn(string name, Func<Task> run, bool accent = false)
    {
        var b = new Button
        {
            Content = name,
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(11, 7),
            FontSize = 13,
        };
        if (accent)
        {
            b.Background = teal;
            b.Foreground = Brushes.White;
        }
        b.Click += async (_, _) =>
        {
            b.IsEnabled = false;
            try
            {
                await run();
            }
            catch (Exception e)
            {
                Error(e);
            }
            finally
            {
                b.IsEnabled = true;
            }
        };
        return b;
    }

    Button B(string name, Action run, bool accent = false) =>
        Btn(
            name,
            () =>
            {
                run();
                return Task.CompletedTask;
            },
            accent
        );

    static ComboBox Choice(string[] values, string current) =>
        new()
        {
            ItemsSource = values,
            SelectedItem = current,
            MinWidth = 130,
        };

    static TextBox Box(string text = "", string hint = "") =>
        new()
        {
            Text = text,
            PlaceholderText = hint,
            MinWidth = 140,
        };

    static CheckBox Check(string text, bool value = false) =>
        new() { Content = text, IsChecked = value };

    void Error(Exception e)
    {
        Diagnostics.Record("interaction", e);
        notice.Text = e is OperationCanceledException ? "Cancelled" : e.Message;
    }

    static DataGrid Table(params (string property, string title, int width)[] cols)
    {
        var g = new DataGrid
        {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            SelectionMode = DataGridSelectionMode.Extended,
            CanUserResizeColumns = true,
            CanUserReorderColumns = true,
            CanUserSortColumns = true,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            RowHeight = 41,
            FontSize = 13,
        };
        foreach (var (property, title, width) in cols)
            g.Columns.Add(
                new DataGridTextColumn
                {
                    Header = title,
                    Binding = new Binding(property),
                    SortMemberPath = property,
                    Width =
                        width == 0
                            ? new DataGridLength(1, DataGridLengthUnitType.Star)
                            : new DataGridLength(width),
                    MinWidth = width == 0 ? 185 : Math.Max(width, 85),
                }
            );
        return g;
    }

    static DataGrid Songs() =>
        Table(
            ("Title", "Title", 0),
            ("Artist", "Artist", 158),
            ("Album", "Release", 155),
            ("Year", "Year", 70),
            ("Duration", "Time", 67),
            ("Quality", "Audio", 180),
            ("Genre", "Genre", 100),
            ("Track", "No.", 60),
            ("Disc", "Disc", 60),
            ("Host", "Source", 142),
            ("Isrc", "ISRC", 130),
            ("PathName", "Location", 440)
        );

    public Shell()
    {
        engine = new(db, Program.Home);
        Program.Theme(engine.Config.Theme);
        ActualThemeVariantChanged += (_, _) => Palette();
        Palette();
        status.Foreground = secondary;
        Title = "lucida-downloader   /   Music manager";
        Width = Program.Smoke ? 990 : 1190;
        Height = Program.Smoke ? 650 : 740;
        MinWidth = 850;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        string icon = Path.Combine(AppContext.BaseDirectory, "Packaging", "icon.png");
        Icon = new WindowIcon(icon);
        var brand = Row(
            new Image
            {
                Source = new Avalonia.Media.Imaging.Bitmap(icon),
                Width = 35,
                Height = 35,
            },
            Label("lucida-downloader", 13, Brushes.White)
        );
        var sidebar = Layout(
            "Auto,Auto,*,Auto",
            brand,
            Label("WORKSPACE", 11, Brush.Parse("#90A8BF")),
            menu,
            Label("Desktop   1.0.0", 12, Brush.Parse("#90A8BF"))
        );
        sidebar.RowSpacing = 24;
        var side = new Border
        {
            Background = navy,
            Padding = new Thickness(15, 24),
            Child = sidebar,
        };
        var footer = new Border { Child = status, Padding = new Thickness(0, 10, 0, 0),
            BorderBrush = stroke, BorderThickness = new Thickness(0, 1, 0, 0) };
        var right = Layout("*,Auto,Auto", main, notice, footer);
        right.RowSpacing = 6;
        right.Margin = new Thickness(20, 18, 20, 13);
        var shell = new Grid { ColumnDefinitions = new ColumnDefinitions("203,*") };
        Grid.SetColumn(right, 1);
        shell.Children.Add(side);
        shell.Children.Add(right);
        Content = shell;
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragOverHandler(this, (_, a) => a.DragEffects = DragDropEffects.Copy);
        DragDrop.AddDropHandler(this, async (_, a) =>
        {
            try
            {
                var files = a.DataTransfer.TryGetFiles()?.OfType<IStorageFile>().ToList();
                if (files?.Count > 0)
                    await Import(files);
                else
                    await ResolveLinks(a.DataTransfer.TryGetText() ?? "");
            }
            catch (Exception e)
            {
                Error(e);
            }
        });
        KeyDown += async (_, k) =>
        {
            try
            {
                if (k.Key==Key.Escape && activeImport!=null)
                { activeImport.Cancel(); k.Handled=true; }
                if (k.KeyModifiers == KeyModifiers.Control && k.Key == Key.N)
                    await AddDialog();
                if (k.KeyModifiers == KeyModifiers.Control && k.Key == Key.I)
                    await Pick();
                if (k.KeyModifiers == KeyModifiers.Control && k.Key == Key.F)
                    filter.Focus();
                if (
                    k.Key == Key.Space
                    && grid?.IsKeyboardFocusWithin == true
                    && page == "Downloads"
                )
                {
                    k.Handled=true;
                    Operate(Selected<Job>().Any(j => j.State is "Paused" or "Failed" or "Cancelled") ? "Resume" : "Pause");
                }
            }
            catch (Exception e)
            {
                Error(e);
            }
        };
        Closing += async (_, a) =>
        {
            if (finished)
                return;
            a.Cancel = true;
            if (closing)
                return;
            closing = true;
            timer.Stop();
            life.Cancel();
            activeImport?.Cancel();
            IsEnabled = false;
            try { await engine.Stop(); }
            catch (Exception e) { Diagnostics.Record("shutdown-error", e); }
            foreach (var image in artCache.Values) image.Dispose();
            artCache.Clear();
            finished = true;
            Dispatcher.UIThread.Post(Close);
        };
        timer.Tick += (_, _) => {
            try { Tick(); }
            catch (Exception e) { Error(e); }
        };
        timer.Start();
        Navigate("Downloads");
        if (Diagnostics.Interrupted || Diagnostics.Faults > 0)
            notice.Text = "Recovery check finished. Review paused transfers and Settings → Diagnostics.";
        if (Program.Smoke)
        {
            engine.Add(
                [
                    new Song
                    {
                        Title = "First light",
                        Artist = "Vela",
                        Album = "Horizon",
                        Url = "https://example.org/1.flac",
                        Format = "flac",
                    },
                ],
                true
            );
            engine.Action(engine.Snapshot(), "Pause");
        }
        if (Program.Smoke)
            Opened += async (_, _) =>
            {
                foreach (
                    var name in new[]
                    {
                        "Downloads",
                        "Search",
                        "Library",
                        "Albums",
                        "Playlists",
                        "History",
                        "Settings",
                        "Downloads",
                    }
                )
                {
                    if (name == "Library")
                        engine.Config = engine.Config with { Advanced = true };
                    Navigate(name);
                    await Task.Delay(name == "Downloads" ? 1500 : 350);
                }
                Close();
            };
    }

    void Navigate(string name)
    {
        refreshPresence = null;
        if (!engine.Config.Advanced && name is "Library" or "Albums" or "Playlists")
            name = "Downloads";
        page = name;
        grid = null;
        menu.Children.Clear();
        notice.Text = "";
        foreach (
            var item in new[]
            {
                "Downloads",
                "Search",
                "Library",
                "Albums",
                "Playlists",
                "History",
                "Settings",
            }
        )
        {
            if (!engine.Config.Advanced && item is "Library" or "Albums" or "Playlists")
                continue;
            var b = B(item, () => Navigate(item));
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            b.Background = item == name ? Brush.Parse("#153A3D") : Brushes.Transparent;
            b.Foreground = item == name ? mint : Brushes.White;
            b.Content = NavLabel(item, item == name);
            Avalonia.Automation.AutomationProperties.SetName(b, item);
            b.Height = 42;
            b.FontSize = 14;
            menu.Children.Add(b);
        }
        filter = Box("", "Filter   Ctrl+F");
        filter.Width = 190;
        main.Content = null;
        var head = Label(name, 26);
        head.FontWeight = FontWeight.SemiBold;
        var top = new Grid { ColumnDefinitions=new ColumnDefinitions("*,Auto") };
        top.Children.Add(head);
        var add = Btn("+  Add links", () => AddDialog(), true);
        add.HorizontalAlignment = HorizontalAlignment.Right;
        ToolTip.SetTip(add, "Add links   Ctrl+N");
        var import = Btn("Import list…", Pick);
        ToolTip.SetTip(import, "Import a URL or playlist file   Ctrl+I");
        import.IsVisible = name == "Downloads";
        var destination = Btn("Save to…", ChooseDestination);
        destination.IsVisible = name == "Downloads";
        ToolTip.SetTip(destination,engine.Config.Destination);
        var topButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right, Children = { destination, import, add } };
        Grid.SetColumn(topButtons,1); top.Children.Add(topButtons);
        var body = name switch
        {
            "Settings" => Settings(),
            "Search" => Search(),
            "Library" => Library(),
            "Albums" => Albums(),
            "Playlists" => Lists(),
            _ => Downloads(),
        };
        main.Content = Layout("Auto,*", top, body);
    }

    async Task ChooseDestination()
    {
        var folder=(await StorageProvider.OpenFolderPickerAsync(new() { Title="Save new downloads to", AllowMultiple=false }))
            .FirstOrDefault()?.TryGetLocalPath();
        if (folder==null)return;
        var opt=engine.Config.Advanced ? engine.Config with { Root=folder } : engine.Config with { Downloads=folder };
        await Task.Run(()=>{Rules.SafeDir(folder,folder); db.WritePreferences(opt);});
        engine.Config=opt;
        disk="";
        Navigate("Downloads");
        notice.Text="New downloads → "+folder+"   ·   Existing jobs keep their folder.";
    }
    long renderedRevision=-1;
    int runningBefore=-1;
    void Tick()
    {
        CheckFiles();
        engine.Tick();
        var revision = Interlocked.Read(ref engine.Revision);
        var running = engine.Running;
        if (running == 0 && runningBefore == 0 && renderedRevision == revision &&
            disk!="" && Environment.TickCount64-lastStats<=10000) return;
        runningBefore=running;
        renderedRevision=revision;
        var jobs = engine.Snapshot();
        if (page is "Downloads" or "History")
            RefreshJobs(jobs);
        if (Environment.TickCount64 - lastStats > 10000 || disk == "")
        {
            lastStats = Environment.TickCount64;
            try
            {
                disk =
                    $"{Engine.Disk(engine.Config.Destination)!.AvailableFreeSpace / 1073741824d:N1} GiB free";
            }
            catch
            {
                disk = "Storage unavailable";
            }
        }
        status.Text =
            $"{engine.Running} active      {jobs.Count(x => x.State == "Queued")} queued      {jobs.Count(x => x.State == "Failed")} failed      ↓  {jobs.Sum(x => x.Speed) / 1024:N0} KiB/s       ·       {disk}";
    }

    T[] Selected<T>() => grid?.SelectedItems.OfType<T>().ToArray() ?? [];

    async Task CancelSelected()
    {
        var selected=Selected<Job>().Where(j=>j.State is not ("Completed" or "Finalizing" or "Cancelled")).ToArray();
        if(selected.Length==0)return;
        if(selected.Any(j=>j.Done>0) && !await Dialog("Cancel transfers?",
            Label($"Remove partial files for {selected.Length} selected transfers?"),"Cancel transfers"))return;
        engine.Action(selected,"Cancel");
        Tick();
    }

    void Operate(string op, bool all = false)
    {
        var jobs = all
            ? engine
                .Snapshot()
                .Where(j =>
                    op == "Resume"
                        ? j.State == "Paused"
                        : j.State is "Queued" or "Resolving" or "Downloading" or "Retrying"
                )
                .ToArray()
            : Selected<Job>();
        engine.Action(jobs, op);
        Tick();
    }

    Control Downloads()
    {
        details = Label("");
        empty = Label("");
        progress = new() { Height = 4, Foreground = teal };
        grid = Table(
            ("Title", "Recording", 0),
            ("Rate", "Speed", 92),
            ("Eta", "ETA", 89),
            ("ActiveTime", "Active", 90),
            ("Transfer", "Size", 138),
            ("Output", "Output", 85),
            ("Artist", "Artist", 130),
            ("Host", "Source", 138),
            ("Quality", "Audio", 165),
            ("Priority", "Priority", 80),
            ("Tries", "Retries", 75),
            ("Schedule", "Scheduled", 160),
            ("Info", "Details", 350)
        );
        grid.Columns.Insert(1,TransferMeter.Column());
        filter.TextChanged += (_, _) => RefreshJobs(engine.Snapshot());
        grid.Background = Brushes.Transparent;
        grid.HorizontalGridLinesBrush = stroke;
        var actions = new List<MenuItem>();
        foreach (var op in new[] { "Pause", "Resume", "Cancel" })
        {
            var mi = new MenuItem { Header = op };
            mi.Click += async (_, _) => {
                try { if(op=="Cancel") await CancelSelected(); else Operate(op); }
                catch(Exception e) { Error(e); }
            };
            actions.Add(mi);
        }
        if (page != "History")
            grid.ContextMenu = new ContextMenu { ItemsSource = actions };
        grid.SelectionChanged += (_, _) => Detail();
        grid.DoubleTapped += (_, _) => Open(Selected<Job>().FirstOrDefault()?.Result);
        return QueuePanel();
    }

    void Detail()
    {
        var j = grid?.SelectedItem as Job;
        selectionBar.IsVisible = j != null;
        progress.IsVisible = j != null;
        details.IsVisible = j != null;
        progress.Value =
            j?.State == "Completed" ? 100
            : j?.Size > 0 ? 100d * j.Done / j.Size
            : 0;
        details.Text =
            j == null
                ? "Select a transfer for details"
                : $"{j.Host}   ·   {j.State}   ·   {j.ActiveTime} active   ·   {j.Average/1024:N0} KiB/s avg   {j.Info}   {j.Result?.PathName}";
        ToolTip.SetTip(details, details.Text);
    }

    void RefreshJobs(Job[] all)
    {
        if (grid == null || page is not ("Downloads" or "History"))
            return;
        var query = filter.Text?.Trim() ?? "";
        var view = all.Where(j =>
                (page == "History") == (j.State == "Completed")
                && (j.Result == null || engine.Visible(j.Result))
                && MatchesState(stateFilter, j.State)
                && (query.Length == 0 || $"{j.Title} {j.Artist} {j.Host} {j.State}".Contains(query, StringComparison.OrdinalIgnoreCase))
            )
            .ToArray();
        if (grid.ItemsSource is not Job[] old || !view.SequenceEqual(old))
        {
            var selected = Selected<Job>();
            grid.ItemsSource = view;
            foreach (var j in selected.Intersect(view))
                grid.SelectedItems.Add(j);
        }
        foreach (var j in view) j.Update();
        bool history = page == "History";
        bool filtered = query.Length > 0 || stateFilter != "All states";
        bool none = view.Length == 0;
        grid.IsVisible = !none;
        blankState.IsVisible = none;
        emptyButtons.IsVisible = !history || filtered;
        clearFilters.IsVisible = filtered;
        findMusic.IsVisible = !filtered && !history;
        queueToolbar.IsVisible = !none || filtered;
        bulkActions.IsVisible = all.Any(j => j.State is "Paused" or "Queued" or "Downloading" or "Retrying" or "Resolving");
        counter.Text = view.Length == 1 ? "1 transfer" : $"{view.Length} transfers";
        emptyTitle.Text = filtered ? "No matching transfers" : history ? "No completed downloads" : "Drop a track, album or playlist link";
        empty.Text = filtered ? "Try another search or clear the filters." : history ? "Files appear here when the download finishes." : "Spotify  ·  TIDAL  ·  Apple Music  ·  YouTube Music  ·  SoundCloud";

        Detail();
    }

    async Task QueueOptions()
    {
        var jobs = Selected<Job>();
        if (jobs.Length == 0)
            return;
        var format = Choice(["Unchanged", .. AudioOutput.Choices], "Unchanged");
        var priority = Box(jobs[0].Priority.ToString());
        var cap = Box(jobs[0].Limit.ToString());
        var date = Box("", "YYYY-MM-DD HH:mm  ·  local time");
        if (
            await Dialog(
                "Queue options",
                Stack(
                    Row(Label("Output for waiting jobs"), format),
                    Label("Priority  ·  higher runs first"),
                    priority,
                    Label("Per transfer KiB/s  ·  0 unlimited"),
                    cap,
                    Label("Optional start time for waiting jobs"),
                    date
                ),
                "Apply"
            )
        )
        {
            var p = int.Parse(priority.Text!);
            var n = Math.Clamp(int.Parse(cap.Text!), 0, 1000000);
            if (!string.IsNullOrWhiteSpace(date.Text))
                engine.Action(jobs, "Schedule", 0, DateTime.Parse(date.Text).ToUniversalTime());
            if (format.SelectedIndex > 0)
                engine.SetFormat(jobs, (string)format.SelectedItem!);
            engine.Action(jobs, "Priority", p);
            engine.Action(jobs, "Limit", n);
        }
    }

    async Task<bool> Dialog(string title, Control content, string confirm, bool large = false)
    {
        var w = new Window
        {
            Title = title,
            Icon = Icon,
            Background = surface,
            Foreground = Foreground,
            Width = large ? 810 : 510,
            Height = large ? 505 : 410,
            MinWidth = 400,
            MinHeight = 310,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var yes = B(confirm, () => w.Close(true), true);
        yes.IsDefault = true;
        var no = B("Close", () => w.Close(false));
        no.IsCancel = true;
        var heading = Label(title, 18);
        heading.FontWeight = FontWeight.SemiBold;
        var layout = Layout("Auto,*,Auto", heading, content, Row(yes, no));
        layout.Margin = new Thickness(19);
        w.Content = new Border { Child = layout, BorderBrush = stroke, BorderThickness = new Thickness(2) };
        return await w.ShowDialog<bool>(this);
    }
}
