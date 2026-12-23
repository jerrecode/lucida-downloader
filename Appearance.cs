using Avalonia.Styling;

namespace LucidaDownloader;

partial class Shell
{
    readonly SolidColorBrush surface = new();
    readonly SolidColorBrush stroke = new();
    readonly SolidColorBrush secondary = new();
    readonly SolidColorBrush emphasis = new();
    Control selectionBar = new Border(), blankState = new Border(), bulkActions = new Border();
    string stateFilter = "All states";

    void Palette()
    {
        bool dark = ActualThemeVariant == ThemeVariant.Dark;
        Background = Brush.Parse(dark ? "#101620" : "#F2F5F8");
        Foreground = Brush.Parse(dark ? "#EFF5FC" : "#162333");
        surface.Color = Color.Parse(dark ? "#182230" : "#FFFFFF");
        stroke.Color = Color.Parse(dark ? "#2D3A4B" : "#CED8E2");
        secondary.Color = Color.Parse(dark ? "#B0C2D6" : "#465B70");
        emphasis.Color = Color.Parse(dark ? "#6DE9C6" : "#00685B");
    }

    Border Card(Control child, int inset = 12) => new()
    {
        Background = surface, BorderBrush = stroke, BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10), Padding = new Thickness(inset), Child = child
    };

    static Control Symbol(string name, IBrush color, double size = 17)
    {
        var path = name switch
        {
            "Search" => "M17 10 A7 7 0 1 1 3 10 A7 7 0 1 1 17 10 M15 15 L22 22",
            "History" => "M3 11 A9 9 0 1 1 5 18 M3 4 V11 H10 M12 6 V12 L16 15",
            "Settings" => "M2 6 H8 M12 6 H22 M8 3 H12 V9 H8 Z M2 17 H13 M17 17 H22 M13 14 H17 V20 H13 Z",
            "Playlists" => "M2 4 H21 M2 11 H13 M2 18 H10 M15 12 L22 17 L15 22 Z",
            "Library" => "M3 3 V21 M8 3 V21 M13 3 L20 21",
            "Albums" => "M2 2 H22 V22 H2 Z M17 12 A5 5 0 1 1 7 12 A5 5 0 1 1 17 12",
            _ => "M12 2 V15 M5 9 L12 16 L19 9 M2 16 V21 H22 V16"
        };
        return new Viewbox { Width = size, Height = size, Child = new Avalonia.Controls.Shapes.Path {
            Data = Geometry.Parse(path), Width = 24, Height = 24, Stroke = color,
            StrokeThickness = 2, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round
        }};
    }

    Control NavLabel(string name, bool active)
    {
        var color = active ? mint : Brush.Parse("#C4D1E2");
        var text = Label(name, 14, color);
        if (active) text.FontWeight = FontWeight.SemiBold;
        return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 11,
            Children = { Symbol(name, color), text } };
    }

    static bool MatchesState(string filter, string state) => filter switch
    {
        "All states" => true,
        "Active" => state is "Resolving" or "Downloading" or "Finalizing" or "Stopping",
        _ => filter == state
    };

    Control QueuePanel()
    {
        bool history = page == "History";
        stateFilter = "All states";
        var states = Choice(["All states", "Active", "Queued", "Paused", "Retrying", "Failed", "Cancelled"], stateFilter);
        states.MinWidth = 115;
        states.SelectionChanged += (_, _) => {
            if (states.SelectedItem is string s) { stateFilter = s; RefreshJobs(engine.Snapshot()); }
        };
        filter.PlaceholderText = "Filter transfers   Ctrl+F";
        filter.Width = 196;
        bulkActions = Row(B("Pause all", () => Operate("Pause", true)), B("Resume all", () => Operate("Resume", true)));
        var toolbar = history ? Row(filter) : Row(filter, states, bulkActions);
        var count = Label("", 12, secondary);
        var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(count, 1);
        line.Children.Add(toolbar);
        line.Children.Add(count);
        counter = count;
        queueToolbar = line;
        var tools = history
            ? Row(B("Open file", () => Open(Selected<Job>().FirstOrDefault()?.Result)),
                  B("Show folder", () => Open(Selected<Job>().FirstOrDefault()?.Result, true)))
            : Row(B("Pause", () => Operate("Pause")), B("Resume / retry", () => Operate("Resume")),
                Btn("Format & priority", QueueOptions),
                B("Move up", () => { engine.Move(Selected<Job>(), -1); Tick(); }),
                B("Move down", () => { engine.Move(Selected<Job>(), 1); Tick(); }),
                Btn("Cancel", CancelSelected));
        selectionBar = tools;
        var caption = Label(history ? "Completed downloads" : "Drop audio links or playlists here", 20);
        caption.FontWeight = FontWeight.SemiBold;
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        empty = Label("", 13, secondary);
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        clearFilters = B("Clear filters", () => {
            filter.Text = "";
            states.SelectedIndex = 0;
            RefreshJobs(engine.Snapshot());
        });
        findMusic = B("Search music", () => Navigate("Search"));
        var buttons = Row(findMusic, clearFilters);
        buttons.HorizontalAlignment = HorizontalAlignment.Center;
        var stack = Stack(Symbol(history ? "History" : "Downloads", emphasis, 36), caption, empty, buttons);
        stack.VerticalAlignment = VerticalAlignment.Center;
        stack.HorizontalAlignment = HorizontalAlignment.Center;
        blankState = stack;
        emptyTitle = caption;
        emptyButtons = buttons;
        var panel = new Grid();
        panel.Children.Add(grid!);
        panel.Children.Add(stack);
        var bottom = Layout("Auto,Auto,Auto", tools, progress, details);
        bottom.RowSpacing = 5;
        details.Foreground = secondary;
        progress.Foreground = emphasis;
        RefreshJobs(engine.Snapshot());
        return Layout("Auto,*,Auto", line, Card(panel, 5), bottom);
    }
    TextBlock counter = Label(""), emptyTitle = Label("");
    Control emptyButtons = new Border(), queueToolbar = new Border(),
        clearFilters = new Border(), findMusic = new Border();
}
