namespace LucidaDownloader;

public sealed partial class Engine
{
    volatile HashSet<string> absent = new(StringComparer.Ordinal);

    public bool Visible(Song song) => !absent.Contains(song.PathName);

    public bool RefreshPresence()
    {
        var paths = Snapshot()
            .Where(x => x.State == "Completed" && x.Result != null)
            .Select(x => x.Result!.PathName);
        if (Config.Advanced)
            paths = paths.Concat(db.IndexedPaths());
        var next = paths.Distinct().Where(p => !File.Exists(p)).ToHashSet(StringComparer.Ordinal);
        bool changed = !next.SetEquals(absent);
        absent = next;
        return changed;
    }
}

partial class Shell
{
    long checkAfter;
    bool checking;
    Action? refreshPresence;

    async void CheckFiles()
    {
        if (checking || closing || Environment.TickCount64 < checkAfter)
            return;
        checking = true;
        try
        {
            if (await Task.Run(engine.RefreshPresence) && !closing)
            {
                playlist.RemoveAll(s => !engine.Visible(s));
                if (page == "History")
                    RefreshJobs(engine.Snapshot());
                else
                    refreshPresence?.Invoke();
            }
        }
        catch (Exception e)
        {
            Error(e);
        }
        finally
        {
            checking = false;
            checkAfter = Environment.TickCount64 + 2000;
        }
    }
}
