using System.Net;
using System.Net.Sockets;

namespace LucidaDownloader;

internal static class CoverFetch
{
    // Resolve and connect to the same public address. Never accept cookies or ambient credentials.
    static readonly HttpClient client = new(new SocketsHttpHandler {
        AllowAutoRedirect=false, UseCookies=false, UseProxy=false,
        PooledConnectionLifetime=TimeSpan.FromMinutes(3),
        ConnectCallback=async (ctx,ct)=>{
            var ips=await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host,ct);
            var valid=ips.Where(Public).ToArray();
            if(valid.Length==0) throw new IOException("Non-public artwork host");
            var socket=new Socket(SocketType.Stream,ProtocolType.Tcp);
            try {
                await socket.ConnectAsync(valid,443,ct);
                return new NetworkStream(socket,true);
            } catch { socket.Dispose(); throw; }
        }
    }) {Timeout=TimeSpan.FromSeconds(5)};
    internal static bool Public(IPAddress ip)
    {
        if(ip.IsIPv4MappedToIPv6) ip=ip.MapToIPv4();
        var b=ip.GetAddressBytes();
        if(b.Length==16)return b[0] is >=32 and <=63 && !(b[0]==32 && b[1] is 1 or 2);
        return b[0] is >0 and <224 and not 10 and not 127 &&
            !(b[0]==169&&b[1]==254 || b[0]==192&&b[1] is 168 or 0 ||
            b[0]==172&&b[1] is >=16 and <=31 || b[0]==100&&b[1] is >=64 and <=127 ||
            b[0]==198&&b[1] is 18 or 19);
    }
    static async Task<byte[]> Fetch(string url,CancellationToken ct)
    {
        var uri=new Uri(url);
        for(int i=0;i<4;i++){
            if(uri.Scheme!="https"||!uri.IsDefaultPort||uri.UserInfo!=""||uri.Query!=""||uri.Fragment!="")
                throw new InvalidDataException();
            using var r=await client.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,ct);
            if((int)r.StatusCode is >=300 and <400 && r.Headers.Location!=null){
                uri=new Uri(uri,r.Headers.Location);
                continue;
            }
            if(r.StatusCode!=HttpStatusCode.OK || r.Content.Headers.ContentLength>8388608)
                throw new InvalidDataException();
            await r.Content.LoadIntoBufferAsync(8388608,ct);
            return await r.Content.ReadAsByteArrayAsync(ct);
        }
        throw new InvalidDataException();
    }
    internal static async Task<byte[]?> Choose(Song song,CancellationToken ct,
        Func<string,CancellationToken,Task<byte[]>>? load=null)
    {
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(15));
        load??=Fetch;
        foreach(var url in song.TrackArt.Take(3).Concat(song.AlbumArt.Take(3)).Concat(song.ArtistArt.Take(3)).Distinct()){
            ct.ThrowIfCancellationRequested();
            if(budget.IsCancellationRequested)break;
            try {
                using var step=CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
                step.CancelAfter(TimeSpan.FromSeconds(5));
                var bytes=Artwork.Check(await load(url,step.Token));
                using var image=SkiaSharp.SKBitmap.Decode(bytes);
                if(image!=null)return bytes;
            } catch(Exception e) when(e is IOException or InvalidDataException or HttpRequestException or OperationCanceledException or UriFormatException){
                ct.ThrowIfCancellationRequested();
                Diagnostics.Record("artwork-unavailable",e);
            }
        }
        return null;
    }
    internal static async Task<byte[]?> For(Job job,CancellationToken ct)
    {
        var s=job.Source;
        if(s.TrackArt.Length+s.AlbumArt.Length+s.ArtistArt.Length==0)return null;
        using(var audio=TagLib.File.Create(new AudioPart(job.Part,Media.Detect(job.Part)))){
            foreach(var p in audio.Tag.Pictures.Where(x=>x.Type is TagLib.PictureType.FrontCover or TagLib.PictureType.Other)){
                try { Artwork.Check(p.Data.Data);return null; }catch(InvalidDataException){}
            }
        }
        return await Choose(s,ct);
    }
    sealed class AudioPart(string path,string extension):TagLib.File.IFileAbstraction
    {
        public string Name=>path+"."+extension;
        public Stream ReadStream=>File.OpenRead(path);
        public Stream WriteStream=>throw new NotSupportedException();
        public void CloseStream(Stream stream)=>stream.Dispose();
    }
}
