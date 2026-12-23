namespace LucidaDownloader;
static partial class Checks
{
    static async Task Tagging(string root)
    {
        var pic=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Packaging","icon.png"));
        var s=new Song {Title="Tone", Artist="Lead; Guest", Album="Tone album",ReleaseDate="2023-07-14", Year=2023,
            Genre="Electronic", Subgenre="Ambient",TrackArt=["bad"],AlbumArt=["album"],ArtistArt=["artist"]};
        var seen=new List<string>();
        Task<byte[]> Load(string url,CancellationToken _){
            seen.Add(url);
            return Task.FromResult(url=="bad"?new byte[]{1,2}:pic);
        }
        Check(await CoverFetch.Choose(s,default,Load)==pic && seen.SequenceEqual(["bad","album"]),"invalid track art falls back to album");
        seen.Clear();
        Check(await CoverFetch.Choose(s with {AlbumArt=[]},default,Load)==pic && seen.SequenceEqual(["bad","artist"]),"artist fallback");
        Check(!CoverFetch.Public(System.Net.IPAddress.Loopback)&&!CoverFetch.Public(System.Net.IPAddress.Parse("::ffff:169.254.169.254")),"artwork address guard");
        foreach(var ext in new[]{"flac","mp3","m4a","ogg","wav"}){
            var file=Path.Combine(root,"embedded."+ext);
            if(ext=="wav")File.WriteAllBytes(file,Audio());
            else File.Copy(Path.Combine(AppContext.BaseDirectory,"Tests","Audio","note."+ext),file);
            Media.Read(file,s,true,pic);
            using var read=TagLib.File.Create(file);
            var t=read.Tag;
            var exact=(read.GetTag(TagLib.TagTypes.Id3v2,false) is TagLib.Id3v2.Tag id ? TagLib.Id3v2.UserTextInformationFrame.Get(id,"RELEASEDATE",false)?.Text?.FirstOrDefault() : null)
                ?? (read.GetTag(TagLib.TagTypes.Xiph,false) as TagLib.Ogg.XiphComment)?.GetFirstField("RELEASEDATE")
                ?? (read.GetTag(TagLib.TagTypes.Apple,false) as TagLib.Mpeg4.AppleTag)?.GetDashBox("com.apple.iTunes","RELEASEDATE");
            Check(exact==s.ReleaseDate,ext+" full release date");
            Console.WriteLine($"{ext} {t.JoinedPerformers} {t.JoinedGenres} {t.Year} {t.Pictures.Length} {read.TagTypesOnDisk}");
            Check(t.JoinedPerformers.Contains("Lead") && t.JoinedPerformers.Contains("Guest") &&
                t.JoinedGenres.Contains("Ambient") && t.Year==2023 && t.Pictures.Any(p=>p.Data.Data.SequenceEqual(pic)),
                ext+" embedded artists, subgenre, year and artwork");
        }
    }
}
