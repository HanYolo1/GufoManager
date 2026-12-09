using System.Net;
using System.Security.Cryptography;
using System.Text;
using GufoManager.Core.Models;
using GufoManager.Core.Servers;

namespace GufoManager.Tests;

/// <summary>0.26.0: experimental models (not in Gufo's catalog), their list, download, SHA-256 check and removal.</summary>
public class ExperimentalModelsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gm-exp-" + Guid.NewGuid().ToString("N")[..8]);
    public ExperimentalModelsTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static readonly byte[] A = Encoding.ASCII.GetBytes("first part of a split gguf, not a real model");
    private static readonly byte[] B = Encoding.ASCII.GetBytes("second part");
    private static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

    private static ExperimentalModel Fake(string? shaA = null) => new("fake-q8", "Fake Q8", "", ServerKind.Llm, "someone/Fake-GGUF",
        new string('a', 40), "Fake-Q8",
        new[] { new ExperimentalFile("Q8/Fake-Q8-00001-of-00002.gguf", A.Length, shaA ?? Sha(A)), new ExperimentalFile("Q8/Fake-Q8-00002-of-00002.gguf", B.Length, Sha(B)) },
        32768, true, "0.40.0", "", "");

    /// <summary>Serves the two files, honouring Range, and counts the requests.</summary>
    private sealed class FakeHub(bool ignoreRange = false) : HttpMessageHandler
    {
        public List<(string Url, long? From)> Requests { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var url = req.RequestUri!.ToString();
            var body = url.EndsWith("00001-of-00002.gguf", StringComparison.Ordinal) ? A : B;
            var from = req.Headers.Range?.Ranges.First().From;
            Requests.Add((url, from));
            if (from is { } f && !ignoreRange)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(body[(int)f..]) });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
        }
    }

    [Fact]
    public void TheBuiltInListHasTheTestedQ8()
    {
        var q8 = Assert.Single(ExperimentalModels.All, m => m.Id == "qwen4-35b-a3b-q8_0");
        Assert.Equal(ServerKind.Llm, q8.Kind);
        Assert.Equal("unsloth/Qwen4-35B-A3B-GGUF", q8.Repo);
        Assert.Equal("85a51187d937d87d799be9a10fa30732ee31432c", q8.Revision);
        Assert.Equal(2, q8.Files.Count);
        Assert.Equal(59_993_231_392, q8.Bytes);
        Assert.Equal("f39d36937454185d1b29cd90efba3a00ab83ff99e21dccd63df153948a8909f8", q8.Files[0].Sha256);
        Assert.Equal("Qwen4-35B-A3B-Q8_0-00001-of-00002.gguf", q8.Files[0].Name);
        Assert.Equal("https://huggingface.co/unsloth/Qwen4-35B-A3B-GGUF/resolve/85a51187d937d87d799be9a10fa30732ee31432c/Q8_0/Qwen4-35B-A3B-Q8_0-00001-of-00002.gguf", q8.Url(q8.Files[0]));
        Assert.True(q8.Mtp);
        Assert.Equal("0.41.0", q8.TestedWith);
        Assert.Contains("Gufo's catalog", ExperimentalModels.Label);
        Assert.Contains("quality reports", ExperimentalModels.Label);
    }

    [Theory, MemberData(nameof(GufoContractTests.Versions), MemberType = typeof(GufoContractTests))]
    public void NoExperimentalModelIsAlsoInGufosCatalogFixture(string version)
    {
        var catalog = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "gufo-" + version, "model-list.json"));
        foreach (var m in ExperimentalModels.All) Assert.DoesNotContain($"\"id\":\"{m.Id}\"", catalog);
    }

    [Theory]
    [InlineData("\"sha256\":\"abc\"")]                 // not a full SHA-256
    [InlineData("\"revision\":\"main\"")]              // not a pinned commit
    [InlineData("\"folder\":\"..\\\\x\"")]             // outside the GGUF folder
    [InlineData("\"kind\":\"Toaster\"")]
    public void ABadEntryFailsLoudly(string bad)
    {
        var good = """
            {"models":[{"id":"x","name":"X","kind":"Llm","repo":"a/b","revision":"0123456789012345678901234567890123456789",
            "folder":"X","files":[{"path":"X/x.gguf","bytes":5,"sha256":"0000000000000000000000000000000000000000000000000000000000000000"}],
            "context":0,"mtp":false,"testedWith":"0.40.0","tested":""}]}
            """;
        Assert.Single(ExperimentalModels.Parse(good));
        var key = bad[..(bad.IndexOf(':') + 1)];
        var start = good.IndexOf(key, StringComparison.Ordinal);
        var end = good.IndexOf(',', start) is var c && good.IndexOf('}', start) is var b && b < c ? b : c;
        var broken = good[..start] + bad + good[end..];
        Assert.Throws<FormatException>(() => ExperimentalModels.Parse(broken));
    }

    [Fact]
    public async Task DownloadsChecksAndNamesTheFiles()
    {
        var m = Fake();
        Assert.Equal(ExperimentalState.NotDownloaded, ExperimentalModels.State(m, _dir));
        var hub = new FakeHub();
        await ExperimentalModels.DownloadAsync(m, _dir, new HttpClient(hub), null, CancellationToken.None);
        Assert.Equal(A, File.ReadAllBytes(m.FilePath(_dir, m.Files[0])));
        Assert.Equal(B, File.ReadAllBytes(m.FilePath(_dir, m.Files[1])));
        Assert.Equal(ExperimentalState.Downloaded, ExperimentalModels.State(m, _dir));
        Assert.Empty(Directory.GetFiles(m.Dir(_dir), "*" + ExperimentalModels.PartSuffix));
        Assert.All(hub.Requests, r => Assert.StartsWith("https://huggingface.co/someone/Fake-GGUF/resolve/" + new string('a', 40) + "/Q8/", r.Url));

        // Again: the files are there and right, so nothing is downloaded.
        var again = new FakeHub();
        await ExperimentalModels.DownloadAsync(m, _dir, new HttpClient(again), null, CancellationToken.None);
        Assert.Empty(again.Requests);
        Assert.Empty(await ExperimentalModels.CheckAsync(m, _dir, null, CancellationToken.None));
    }

    [Fact]
    public async Task AWrongSha256IsDeletedAndNeverGetsTheRealName()
    {
        var m = Fake(shaA: new string('0', 64));
        var e = await Assert.ThrowsAsync<InvalidDataException>(() => ExperimentalModels.DownloadAsync(m, _dir, new HttpClient(new FakeHub()), null, CancellationToken.None));
        Assert.Contains("SHA-256", e.Message);
        Assert.False(File.Exists(m.FilePath(_dir, m.Files[0])));
        Assert.False(File.Exists(m.FilePath(_dir, m.Files[0]) + ExperimentalModels.PartSuffix));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // a server that ignores Range sends the whole file: start that file again
    public async Task ResumesAnUnfinishedFile(bool serverIgnoresRange)
    {
        var m = Fake();
        Directory.CreateDirectory(m.Dir(_dir));
        File.WriteAllBytes(m.FilePath(_dir, m.Files[0]) + ExperimentalModels.PartSuffix, A[..10]);
        Assert.Equal(ExperimentalState.Partial, ExperimentalModels.State(m, _dir));
        var hub = new FakeHub(serverIgnoresRange);
        await ExperimentalModels.DownloadAsync(m, _dir, new HttpClient(hub), null, CancellationToken.None);
        Assert.Equal(10, hub.Requests[0].From);
        Assert.Equal(A, File.ReadAllBytes(m.FilePath(_dir, m.Files[0])));
        Assert.Equal(ExperimentalState.Downloaded, ExperimentalModels.State(m, _dir));
    }

    [Fact]
    public async Task TheCheckFindsADamagedFile()
    {
        var m = Fake();
        await ExperimentalModels.DownloadAsync(m, _dir, new HttpClient(new FakeHub()), null, CancellationToken.None);
        var bad = (byte[])B.Clone(); bad[0] ^= 1;
        File.WriteAllBytes(m.FilePath(_dir, m.Files[1]), bad);
        var problems = await ExperimentalModels.CheckAsync(m, _dir, null, CancellationToken.None);
        Assert.Contains(problems, p => p.Contains("Fake-Q8-00002-of-00002.gguf") && p.Contains("SHA-256"));
    }

    [Fact]
    public void FindsTheModelOfAServersPath()
    {
        var m = Fake();
        var list = new[] { m };
        Assert.Same(m, ExperimentalModels.ForModelPath(m.ModelPath(_dir), _dir, list));
        Assert.Same(m, ExperimentalModels.ForFileName(@"D:\elsewhere\Fake-Q8-00001-of-00002.gguf", list));
        Assert.Null(ExperimentalModels.ForModelPath("qwen4-35b-a3b-q4", _dir, list));
        Assert.Null(ExperimentalModels.ForFileName(@"C:\gguf\Other-00001-of-00002.gguf", list));
    }

    [Fact]
    public async Task RemoveDeletesItsFilesAndEmptyFolderOnly()
    {
        var m = Fake();
        await ExperimentalModels.DownloadAsync(m, _dir, new HttpClient(new FakeHub()), null, CancellationToken.None);
        var mine = Path.Combine(_dir, "my-own.gguf");
        File.WriteAllText(mine, "keep");
        ExperimentalModels.Remove(m, _dir);
        Assert.False(Directory.Exists(m.Dir(_dir)));
        Assert.True(File.Exists(mine));
        Assert.Equal(ExperimentalState.NotDownloaded, ExperimentalModels.State(m, _dir));
    }
}
