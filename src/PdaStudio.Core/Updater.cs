using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace PdaStudio.Core;

/// <summary>A release as GitHub names it: its version and, if it has one, the setup file with size and checksum.</summary>
public sealed record Release(string Version, string? Setup, long Size, string? Sha256);

/// <summary>Fetches a newer setup, checks it and hands over to it.</summary>
public static class Updater
{
    public const string SetupName = "PDA-Studio-Setup.exe";

    /// <summary>Reads GitHub's answer about one release.</summary>
    public static Release Read(string json)
    {
        using var answer = JsonDocument.Parse(json);
        var version = answer.RootElement.GetProperty("tag_name").GetString()!.TrimStart('v');
        if (answer.RootElement.TryGetProperty("assets", out var assets))
            foreach (var asset in assets.EnumerateArray())
            {
                if (asset.GetProperty("name").GetString() != SetupName) continue;
                var url = asset.GetProperty("browser_download_url").GetString();
                // only from GitHub and only over an encrypted line
                if (url is null || !url.StartsWith("https://github.com/", StringComparison.Ordinal)) break;
                var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() : null;
                return new Release(version, url, asset.GetProperty("size").GetInt64(),
                    digest?.StartsWith("sha256:", StringComparison.Ordinal) == true ? digest[7..] : null);
            }
        return new Release(version, null, 0, null);
    }

    /// <summary>
    /// Writes the setup to <paramref name="file"/> and compares it with the release's size and checksum. A file that
    /// differs is removed and an <see cref="InvalidDataException"/> thrown: it is never started. A line that delivers
    /// nothing for <paramref name="patience"/> is given up with an <see cref="OperationCanceledException"/>.
    /// </summary>
    public static async Task Save(Stream from, string file, Release release, IProgress<double>? progress = null, TimeSpan? patience = null)
    {
        using var stalled = new CancellationTokenSource();
        var wait = patience ?? TimeSpan.FromSeconds(60);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long got = 0;
        await using (var to = File.Create(file))
        {
            var buffer = new byte[81920];
            int n;
            while (true)
            {
                stalled.CancelAfter(wait);
                if ((n = await from.ReadAsync(buffer, stalled.Token)) <= 0) break;
                await to.WriteAsync(buffer.AsMemory(0, n));
                hash.AppendData(buffer, 0, n);
                got += n;
                if (got > release.Size) break;
                progress?.Report(got / (double)release.Size);
            }
        }
        if (got == release.Size && Convert.ToHexString(hash.GetHashAndReset()).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase)) return;
        File.Delete(file);
        throw new InvalidDataException("The downloaded setup does not match the release.");
    }

    /// <summary>
    /// Runs the setup with only its progress window and starts the program again afterwards. A small shell does the
    /// waiting, not the setup itself: a program started by a setup may not follow folder links (RedirectionGuard), and a
    /// game folder that is only a link would be invisible to it.
    /// </summary>
    public static ProcessStartInfo Handover(string setup, string program, string? project)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            // the paths come through variables, so that nothing in them is read as a command
            Arguments = "/d /s /c \"start \"\" /wait \"%PDA_SETUP%\" /SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS & "
                        + "start \"\" \"%PDA_PROGRAM%\"" + (project is null ? "" : " \"%PDA_PROJECT%\"") + "\"",
        };
        start.Environment["PDA_SETUP"] = setup;
        start.Environment["PDA_PROGRAM"] = program;
        if (project is not null) start.Environment["PDA_PROJECT"] = project;
        return start;
    }
}
