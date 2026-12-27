using System.Diagnostics;
using System.Security.Cryptography;
using PdaStudio.Core;

namespace PdaStudio.Tests;

public class UpdaterTests
{
    private static readonly byte[] Bytes = [.. Enumerable.Range(0, 200_000).Select(i => (byte)(i * 7))];
    private static string Sum => Convert.ToHexString(SHA256.HashData(Bytes)).ToLowerInvariant();

    [Fact]
    public void The_release_names_its_setup_only_if_it_comes_from_GitHub()
    {
        string Json(string url) => $$"""{"tag_name":"v2.3.4","assets":[{"name":"PDA-Studio-Setup.exe","size":5,"digest":"sha256:abc","browser_download_url":"{{url}}"}]}""";
        var good = Updater.Read(Json("https://github.com/x/y/PDA-Studio-Setup.exe"));
        Assert.Equal(("2.3.4", 5L, "abc"), (good.Version, good.Size, good.Sha256));
        Assert.NotNull(good.Setup);
        Assert.Null(Updater.Read(Json("http://example.org/PDA-Studio-Setup.exe")).Setup);
        Assert.Null(Updater.Read("""{"tag_name":"v2.3.4","assets":[]}""").Setup);
    }

    [Fact]
    public async Task Only_a_file_that_matches_is_kept()
    {
        var file = Path.GetTempFileName();
        try
        {
            await Updater.Save(new MemoryStream(Bytes), file, new Release("1", "u", Bytes.Length, Sum));
            Assert.Equal(Bytes, File.ReadAllBytes(file));
            foreach (var wrong in new[] { new Release("1", "u", Bytes.Length, new string('0', 64)), new Release("1", "u", Bytes.Length + 1, Sum), new Release("1", "u", 10, Sum) })
            {
                await Assert.ThrowsAsync<InvalidDataException>(() => Updater.Save(new MemoryStream(Bytes), file, wrong));
                Assert.False(File.Exists(file));
            }
        }
        finally { File.Delete(file); }
    }

    private sealed class Silent : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken stop = default)
        {
            await Task.Delay(Timeout.Infinite, stop);
            return 0;
        }
    }

    [Fact]
    public async Task A_download_that_stalls_is_given_up()
    {
        var file = Path.GetTempFileName();
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                Updater.Save(new Silent(), file, new Release("1", "u", 10, Sum), patience: TimeSpan.FromMilliseconds(200)));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void The_program_starts_again_after_the_setup_has_finished()
    {
        // the paths are never part of the command line itself, so nothing in them is read as a command
        var strange = Updater.Handover(@"C:\a & b\setup.exe", @"C:\c%d%\app.exe", @"C:\e ^ f.pdaproj");
        Assert.DoesNotContain("C:\\", strange.Arguments);
        Assert.Contains("\"%PDA_PROJECT%\"", strange.Arguments);
        Assert.Equal(@"C:\c%d%\app.exe", strange.Environment["PDA_PROGRAM"]);
        var folder = Directory.CreateTempSubdirectory("pda update ").FullName;
        try
        {
            string Script(string name, string body) { var p = Path.Combine(folder, name); File.WriteAllText(p, "@echo off\r\n" + body + "\r\n"); return p; }
            var log = Path.Combine(folder, "log.txt");
            var setup = Script("setup.cmd", "ping -n 2 127.0.0.1 >nul\r\necho setup %1 >>\"%~dp0log.txt\"\r\nexit");
            var program = Script("program.cmd", "echo program >>\"%~dp0log.txt\"\r\nexit");
            using var shell = Process.Start(Updater.Handover(setup, program, null))!;
            Assert.True(shell.WaitForExit(30000));
            for (int i = 0; i < 100 && !(File.Exists(log) && File.ReadAllLines(log).Length == 2); i++) Thread.Sleep(100);
            var lines = File.ReadAllLines(log);
            Assert.StartsWith("setup /SILENT", lines[0]);
            Assert.StartsWith("program", lines[1]);
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }
}
