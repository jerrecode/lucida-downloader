using System.Diagnostics;
namespace LucidaDownloader;
static partial class Checks
{
    static async Task Resilience(string root,string host)
    {
        var path=Path.Combine(root,"recovery");
        var db=new Store(path);
        Diagnostics.Start(path);
        var config=db.Preferences() with { Output="WAV", Downloads=Path.Combine(path,"Audio") };
        db.WritePreferences(config);
        db.WritePreferences(config with {Output="MP3"});
        File.WriteAllText(Path.Combine(path,"settings.json"),"{");
        Check(db.Preferences().Output=="WAV","restore last good settings after truncated JSON");
        Directory.CreateDirectory(config.Downloads);
        var song=new Song { Title="Test",Format="wav",Url=host+"tone.wav" };
        var job=new Job { Root=config.Downloads,State="Finalizing",Source=song };
        var final=Path.Combine(job.Root,"published.wav");
        File.WriteAllBytes(final,Audio());
        File.WriteAllBytes(job.Part,Audio());
        job.Publishing=song with {PathName=final,Hash=Media.Digest(final)};
        db.Save(job);
        File.WriteAllText(Path.Combine(path,"queue","invalid.json"),"broken");
        var engine=new Engine(db,path);
        var restored=engine.Snapshot().Single();
        Check(restored.State=="Completed" && !File.Exists(job.Part) && File.Exists(final),"reconcile published file after interruption");
        Check(Directory.EnumerateFiles(Path.Combine(path,"queue"),"*.invalid").Any(),"quarantine corrupt job without losing other jobs");
        job.Publishing=job.Publishing with {Hash="DIFFERENT"};
        db.Save(job);
        engine=new Engine(db,path);
        Check(engine.Snapshot().Single().State=="Paused" && File.ReadAllBytes(final).SequenceEqual(Audio()),"conflicting file never adopted or deleted");
        var api=engine.Api;
        var one=await api.Resolve(host+"foo.wav");
        one[0].Title="changed";
        Check((await api.Resolve(host+"foo.wav")).Single().Title=="foo","isolated Lucida cache reads");
        Check(api.CachedBytes is >0 and <=8388608,"bounded metadata cache");
        await api.Reset();
        Check(api.CachedBytes==0,"cache reset");
        var publicTrack=new Song {MetadataOnly=true,Url="https://open.spotify.com/track/1"};
        bool refused=false;
        try { engine.Add([publicTrack],false); } catch(InvalidDataException) {refused=true;}
        Check(refused,"metadata-only item cannot enter transfer queue");
        foreach(var name in Providers.SearchUrls.Keys)
            Check(Providers.Match(Providers.SearchUrls[name]+"test")==name,"search routing "+name);
        Check(Providers.Match("https://open.spotify.com.example.org/track/1")==null,"reject lookalike service name");
        job.State="Downloading";job.Done=10240;job.Size=20480;job.ActiveMs=10000;job.Speed=1024;
        Check(job.ActiveTime=="00:00:10" && job.Eta=="00:00:10","active elapsed and ETA");
        job.State="Paused";
        Check(job.Eta=="" && job.ActiveTime=="00:00:10","paused ETA suppressed");
        Diagnostics.Record("test",new Exception("PRIVATE_SENTINEL /home/private https://example.com"),true);
        Diagnostics.Stop();
        var logs=Path.Combine(path,".diagnostics");
        Check(File.Exists(Path.Combine(logs,"crashes.jsonl")) && !File.ReadAllText(Path.Combine(logs,"crashes.jsonl")).Contains("PRIVATE_SENTINEL"),"crash log excludes message data");
        Check(!File.Exists(Path.Combine(logs,"running")),"clean shutdown marker removal");
        var timer=Stopwatch.StartNew();
        var before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<10000;i++)engine.Snapshot();
        var bytes=GC.GetAllocatedBytesForCurrentThread()-before;
        Console.WriteLine($"10k warm queue snapshot calls: {timer.Elapsed.TotalMilliseconds:F2} ms, {bytes} bytes");
        Check(bytes<4096,"warm queue snapshots reuse ordering");
    }
}
