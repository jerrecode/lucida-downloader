using System.Diagnostics;
namespace LucidaDownloader;

internal static class Providers
{
    internal const string ArchiveName = "Internet Archive · CC0", Modules = "My Lucida modules";
    internal static readonly Dictionary<string,string> SearchUrls = new()
    {
        ["Spotify"]="https://open.spotify.com/search/",
        ["YouTube Music"]="https://music.youtube.com/search?q=",
        ["Apple Music"]="https://music.apple.com/us/search?term=",
        ["SoundCloud"]="https://soundcloud.com/search?q=",
        ["TIDAL"]="https://listen.tidal.com/search?q=",
        ["Deezer"]="https://www.deezer.com/search/",
        ["Qobuz"]="https://open.qobuz.com/search/"
    };
    public static string? Match(string link)
    {
        if (!Uri.TryCreate(link,UriKind.Absolute,out var uri)) return null;
        var h=uri.Host;
        bool On(string suffix) => h==suffix || h.EndsWith("."+suffix,StringComparison.Ordinal);
        return On("open.spotify.com") || On("spotify.link") ? "Spotify"
            : On("youtube.com") || On("youtu.be") ? "YouTube Music"
            : On("music.apple.com") ? "Apple Music" : On("soundcloud.com") ? "SoundCloud"
            : On("tidal.com") ? "TIDAL" : On("deezer.com") || On("deezer.page.link") ? "Deezer"
            : On("qobuz.com") ? "Qobuz" : Archive.IsItem(uri) ? ArchiveName : null;
    }
    public static void Open(string link)
    {
        var url=Rules.Url(link);
        if (Match(url)==null || new Uri(url).Scheme!="https") throw new InvalidDataException("Unknown service.");
        Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
    }
}
partial class Shell
{
    string lastService = Providers.ArchiveName;
    bool importing;
    CancellationTokenSource? activeImport;
    async Task Metadata(List<Song> items)
    {
        var table=Table(("Title","Recording or collection",0),("Artist","Artist",185),("Host","Source",165));
        table.ItemsSource=items;
        table.SelectedIndex=0;
        var message=Label("Public details only. This source has no authorized audio export. A collection link may describe the whole playlist.",13);
        message.TextWrapping=TextWrapping.Wrap;
        if(await Dialog("Source details",Layout("Auto,*",message,table),"Open on service",true)
            && table.SelectedItem is Song item) Providers.Open(item.Url);
    }
    async Task ResolveLinks(string input)
    {
        if(importing) throw new InvalidOperationException("An import is already running.");
        if(input.Length>4000000) throw new InvalidDataException("Import exceeds 4 MB.");
        importing=true;
        using var importLifetime=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
        activeImport=importLifetime;
        var ct=importLifetime.Token;
        try
        {
            var lines=input.Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
                .Where(x=>!x.StartsWith('#')).ToArray();
            if(lines.Length is 0 or >10000) throw new InvalidDataException("Enter 1 to 10,000 music links.");
            lastService=Providers.Match(lines[0]) ?? Providers.Modules;
            var accepted=new List<Song>();
            string reason="";
            int errors=0;
            var memo=new Dictionary<string,List<Song>>();
            int processed=0;
            foreach(var line in lines)
            {
                ct.ThrowIfCancellationRequested();
                notice.Text=$"Resolving with Lucida   ·   {++processed} / {lines.Length}   ·   Esc to stop";
                List<Song> songs;
                try
                {
                    if(!memo.TryGetValue(line,out songs!))
                        memo[line]=songs=await engine.Api.Resolve(line,false,ct);
                }
                catch(Exception e) when(!ct.IsCancellationRequested)
                {
                    Diagnostics.Record("resolve",e);
                    reason=e.Message;
                    errors++;
                    continue;
                }
                if(accepted.Count+songs.Count>10000) throw new InvalidDataException("Combined list exceeds 10,000 rows.");
                accepted.AddRange(songs);
            }
            ct.ThrowIfCancellationRequested();
            if(closing)return;
            notice.Text=errors==0?"":$"{errors} rejected   ·   {reason}";
            var references=accepted.Where(s=>s.MetadataOnly).ToList();
            if(references.Count>0) await Metadata(references);
            var exportable=accepted.Where(s=>!s.MetadataOnly).ToList();
            if(exportable.Count>0 && !closing) await Preview(exportable);
            if(accepted.Count==0 && errors==0) notice.Text="No matching tracks.";
        }
        finally { importing=false; activeImport=null; }
    }
}
