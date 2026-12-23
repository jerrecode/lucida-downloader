using System.Diagnostics;

namespace LucidaDownloader;

static class AudioOutput
{
    internal static readonly string[] Choices = ["Original", "MP3", "FLAC", "M4A", "WAV"];

    internal static string Extension(string requested, string source)
    {
        if (!Choices.Contains(requested))
            throw new InvalidDataException("Unknown output type.");
        return requested == "Original" ? source : requested.ToLowerInvariant();
    }

    internal static string FilePath(Options config, Song track)
    {
        if (config.Advanced)
            return Rules.Target(config, track);
        if (!Path.IsPathFullyQualified(config.Downloads) || !Rules.Formats.Contains(track.Format))
            throw new InvalidDataException("Invalid download destination.");
        var title = Rules.Clean(track.Title);
        var name = track.Artist == "" ? title : Rules.Clean(track.Artist) + " - " + title;
        var file = Path.Combine(config.Downloads, name + "." + track.Format);
        if (OperatingSystem.IsWindows() && file.Length > 245)
            throw new IOException("Choose a shorter download path.");
        return file;
    }

    internal static void ConvertFile(string input, string output, Song source, string target)
    {
        var exe = Path.Combine(
            AppContext.BaseDirectory,
            "Tools",
            OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg"
        );
        if (!File.Exists(exe))
            throw new InvalidDataException(
                "Missing conversion tool. Choose Original or reinstall the complete package."
            );
        var pi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
        };
        var codec = target switch
        {
            "flac" => "flac",
            "mp3" => "libmp3lame",
            "m4a" => "aac",
            "wav" => source.Bits > 16 ? "pcm_s24le" : "pcm_s16le",
            _ => throw new InvalidDataException("Unsupported conversion."),
        };
        var demux = source.Format switch
        {
            "m4a" => "mov",
            "opus" => "ogg",
            "wma" => "asf",
            _ => source.Format,
        };
        foreach (
            var arg in new[]
            {
                "-nostdin",
                "-hide_banner",
                "-loglevel",
                "error",
                "-xerror",
                "-n",
                "-protocol_whitelist",
                "file",
                "-f",
                demux,
                "-i",
                input,
                "-map",
                "0:a:0",
                "-map_metadata",
                "0",
                "-vn",
                "-c:a",
                codec,
            }
        )
            pi.ArgumentList.Add(arg);
        if (target is "mp3" or "m4a")
        {
            pi.ArgumentList.Add("-b:a");
            pi.ArgumentList.Add(target == "mp3" ? "320k" : "256k");
        }
        pi.ArgumentList.Add(output);
        using var process = Process.Start(pi)!;
        process.BeginErrorReadLine();
        if (!process.WaitForExit(900000))
        {
            process.Kill(true);
            throw new IOException("Audio conversion timed out.");
        }
        if (process.ExitCode != 0 || !File.Exists(output))
            throw new InvalidDataException(
                "Conversion failed. Retry with Original to keep the source."
            );
        if (target != "wav")
        {
            using var original = TagLib.File.Create(input);
            if (original.Tag.Pictures.Length != 0)
            {
                using var result = TagLib.File.Create(output);
                result.Tag.Pictures = original.Tag.Pictures;
                result.Save();
            }
        }
    }
}
