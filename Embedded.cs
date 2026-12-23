using TagLib.Id3v2;
using TagLib.Ogg;
using TagLib.Mpeg4;
using TagLib;
namespace LucidaDownloader;

static class Embedded
{
    internal static string[] Values(params string[] values)=>values
        .SelectMany(v=>v.Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    internal static void Write(TagLib.File f,Song s,byte[]? cover)
    {
        var t=f.Tag;
        if(cover!=null){
            var pic=new Picture(new ByteVector(Artwork.Check(cover))) {Type=PictureType.FrontCover,Description="Cover"};
            t.Pictures=[pic,..t.Pictures.Where(x=>x.Type!=PictureType.FrontCover)];
        }
        var id=f.GetTag(TagTypes.Id3v2,false) as TagLib.Id3v2.Tag;
        var vorbis=f.GetTag(TagTypes.Xiph,false) as XiphComment;
        var apple=f.GetTag(TagTypes.Apple,false) as AppleTag;
        void Extra(string key,string? value){
            if(string.IsNullOrWhiteSpace(value))return;
            if(id!=null && UserTextInformationFrame.Get(id,key,false)==null)
                UserTextInformationFrame.Get(id,key,true).Text=[value];
            if(vorbis!=null && string.IsNullOrEmpty(vorbis.GetFirstField(key)))vorbis.SetField(key,value);
            if(apple!=null && string.IsNullOrEmpty(apple.GetDashBox("com.apple.iTunes",key)))
                apple.SetDashBox("com.apple.iTunes",key,value);
        }
        if(s.ReleaseDate.Length>=7 && s.ReleaseDate.StartsWith(s.Year.ToString()) &&
           DateTime.TryParseExact(s.ReleaseDate,["yyyy-MM-dd","yyyy-MM"],System.Globalization.CultureInfo.InvariantCulture,
             System.Globalization.DateTimeStyles.None,out _)){
            Extra("RELEASEDATE",s.ReleaseDate);
            if(id!=null && (id.GetTextAsString("TDRC")??"").Length<=4)id.SetTextFrame("TDRC",s.ReleaseDate);
            if(vorbis!=null && (vorbis.GetFirstField("DATE")??"").Length<=4)vorbis.SetField("DATE",s.ReleaseDate);
            ByteVector day=new byte[]{0xa9,100,97,121};
            if(apple!=null && (apple.GetText(day).FirstOrDefault()??"").Length<=4)apple.SetText(day,s.ReleaseDate);
        }
        var artists=Values(s.Artist);
        Extra("MAINARTIST",artists.FirstOrDefault());
        Extra("OTHERARTISTS",string.Join("; ",artists.Skip(1)));
        Extra("SUBGENRE",s.Subgenre);
        Extra("PRODUCER",s.Producer);
        Extra("LABEL",s.Label);
        Extra("BARCODE",s.Upc);
        Extra("ISRC",s.Isrc);
        Extra("EXPLICIT",s.Explicit);
        Extra("SOURCEID",s.ServiceId);
        Extra("LICENSE",s.License);
        Extra("DURATION_MS",s.Ms.ToString());
        id?.SetTextFrame("TLEN",s.Ms.ToString());
    }
}
