using System.Diagnostics;
namespace LucidaDownloader;

// Never record exception messages, command arguments, provider payloads, local paths or URLs.
static class Diagnostics
{
    static readonly object gate = new();
    static string? directory;
    static string Marker => Path.Combine(directory!, "running");
    public static bool Interrupted { get; private set; }
    public static int Faults;
    public static void Start(string root)
    {
        try
        {
            directory = Path.Combine(root, ".diagnostics");
            if (new DirectoryInfo(directory).LinkTarget != null) { directory = null; return; }
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(directory);
                File.SetAttributes(directory, File.GetAttributes(directory) | FileAttributes.Hidden);
            }
            else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Interrupted = File.Exists(Marker);
            if (Interrupted) Record("previous-unclean-exit", crash:true);
            Profile.Write(Marker, new { start = DateTime.UtcNow });
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                Record("unhandled", e.ExceptionObject as Exception, true);
            TaskScheduler.UnobservedTaskException += (_, e) => {
                Record("unobserved-task", e.Exception.GetBaseException());
                e.SetObserved();
            };
            Record("startup");
        }
        catch (Exception) { directory = null; }
    }
    public static void Stop()
    {
        Record("shutdown");
        try { if (directory != null) File.Delete(Marker); } catch (Exception) { }
    }
    public static void Record(string code, Exception? error = null, bool crash = false, Job? job = null)
    {
        if (error is OperationCanceledException && !crash) return;
        if (error != null) Interlocked.Increment(ref Faults);
        if (directory == null) return;
        try
        {
            lock (gate)
            {
                var file = Path.Combine(directory, crash ? "crashes.jsonl" : "events.jsonl");
                var f = new FileInfo(file);
                if (f.LinkTarget != null) return;
                if (f.Exists && f.Length > 512*1024) File.Move(file, file+".1", true);
                var frames = error == null ? null : new StackTrace(error, false).GetFrames()
                    .Take(12).Select(x=>x.GetMethod()).Select(m=>m?.DeclaringType?.Name+"."+m?.Name).ToArray();
                var line = JsonSerializer.Serialize(new { utc=DateTime.UtcNow, code,
                    type=error?.GetType().Name, hresult=error?.HResult, frames,
                    job=job?.Id, bytes=job?.Done, retries=job?.Tries });
                File.AppendAllText(file,line+"\n");
            }
        }
        catch (Exception) { /* Logging must never mask the original failure. */ }
    }
}
