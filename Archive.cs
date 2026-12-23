using System.Net;
using System.Security.Cryptography;

namespace LucidaDownloader;

static class Archive
{
    internal static readonly string[] Presets =
    [
        "Best available",
        "Original files",
        "Smallest files",
        "Lossless only",
        "All variants",
    ];

    internal static bool IsItem(Uri u) =>
        u.Host is "archive.org" or "www.archive.org"
        && (u.AbsolutePath.StartsWith("/details/") || u.AbsolutePath.StartsWith("/download/"));

    internal static bool SafeMirror(Uri u) =>
        u.Scheme == "https"
        && u.IsDefaultPort
        && u.UserInfo == ""
        && (u.Host == "archive.org" || u.Host.EndsWith(".archive.org", StringComparison.Ordinal));

    internal static List<Song> Choose(IEnumerable<Song> items, string mode)
    {
        return items
            .GroupBy(s => s.VariantGroup == "" ? s.Url : s.VariantGroup)
            .SelectMany(g =>
            {
                var variants = g.OrderByDescending(s => Rules.Lossless(s))
                    .ThenByDescending(s => s.Original)
                    .ThenByDescending(s => Rules.Rank(s, ""));
                if (g.First().VariantGroup == "")
                    return g.AsEnumerable();
                return mode switch
                {
                    "Original files" => variants.Where(s => s.Original).Take(1),
                    "Smallest files" => g.OrderBy(s => s.Bytes).Take(1),
                    "Lossless only" => variants.Where(Rules.Lossless).Take(1),
                    "All variants" => variants.AsEnumerable(),
                    _ => variants.Take(1),
                };
            })
            .OrderBy(s => s.Disc)
            .ThenBy(s => s.Track)
            .ToList();
    }

    internal static async Task<HttpResponseMessage> Send(
        HttpClient client,
        HttpRequestMessage request,
        bool archive,
        CancellationToken ct
    )
    {
        var current = request.RequestUri!;
        if (!archive)
            return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        for (int hops = 0; hops < 5; hops++)
        {
            if (!SafeMirror(current))
                throw new InvalidDataException("Unexpected file mirror");
            using var next = new HttpRequestMessage(HttpMethod.Get, current);
            foreach (var h in request.Headers)
                next.Headers.TryAddWithoutValidation(h.Key, h.Value);
            var response = await client.SendAsync(
                next,
                HttpCompletionOption.ResponseHeadersRead,
                ct
            );
            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308))
                return response;
            using (response)
            {
                var loc = response.Headers.Location
                    ?? throw new InvalidDataException("Missing mirror address");
                current = new Uri(current, loc);
            }
        }
        throw new InvalidDataException("Too many redirects");
    }

    internal static async Task Verify(Job job, CancellationToken ct)
    {
        if (job.Source.ArchiveHash == "")
            return;
        await using var f = File.OpenRead(job.Part);
        // Provider-supplied checksum checks transport integrity. TLS authenticates the connection.
        if (
            f.Length != job.Source.Bytes
            || !Convert
                .ToHexString(await SHA1.HashDataAsync(f, ct))
                .Equals(job.Source.ArchiveHash, StringComparison.OrdinalIgnoreCase)
        )
        {
            job.Validator = "";
            throw new InvalidDataException(
                "Source checksum or size changed. Reopen the release before retrying."
            );
        }
    }
}
