using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using NetDownloader.Models;
using NetDownloader.Services;
using Xunit;

namespace NetDownloader.Tests;

public class DownloadTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory().FullName;
    private readonly byte[] data = new byte[2 * 1024 * 1024 + 17];
    private readonly ResumeStore store;
    private readonly DownloadItem item;
    private readonly ConcurrentBag<long> offsets = [];
    private string version = "\"one\"";
    private bool rejectHead, ignoreRanges;
    private Func<HttpRequestMessage, HttpResponseMessage?>? intercept;

    public DownloadTests()
    {
        new Random(71).NextBytes(data);
        store = new(Path.Combine(root, "pending"));
        item = new()
        {
            Url = "https://example.test/file.bin", SavePath = root, FileName = "",
            TempFilePath = Path.Combine(root, $"{Guid.NewGuid():N}.part"), ConnectionCount = 4
        };
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(respond(request));
        }
    }

    private HttpResponseMessage Respond(HttpRequestMessage request)
    {
        if (intercept?.Invoke(request) is { } custom) return custom;
        if (rejectHead && request.Method == HttpMethod.Head)
            return new(HttpStatusCode.MethodNotAllowed);
        var r = new HttpResponseMessage(HttpStatusCode.OK);
        r.Headers.ETag = EntityTagHeaderValue.Parse(version);
        r.Headers.AcceptRanges.Add("bytes");
        if (!ignoreRanges && request.Headers.Range?.Ranges.Single() is { From: long from } range)
        {
            offsets.Add(from);
            var end = range.To ?? data.Length - 1;
            r.StatusCode = HttpStatusCode.PartialContent;
            r.Content = new ByteArrayContent(data, (int)from, (int)(end - from + 1));
            r.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, end, data.Length);
        }
        else r.Content = new ByteArrayContent(data);
        return r;
    }

    private async Task Download(DownloadItem task)
    {
        using var client = new HttpClient(new Handler(Respond));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await new DownloadEngine(task, store, client).StartAsync(timeout.Token);
    }

    private void Completed(DownloadItem task)
    {
        Assert.True(task.Status == DownloadStatus.Completed, task.ErrorMessage ?? task.Status.ToString());
        Assert.Equal(data.Length, task.TotalBytes);
        Assert.True(data.AsSpan().SequenceEqual(File.ReadAllBytes(task.FinalFilePath)));
        Assert.Empty(store.Load());
    }

    [Fact]
    public async Task HeadRejectedUsesWholeContentRangeLength()
    {
        rejectHead = true;
        await Download(item);
        Completed(item);
    }

    [Fact]
    public async Task AdvertisedButIgnoredRangesUseOneWholeResponse()
    {
        ignoreRanges = true;
        await Download(item);
        Completed(item);
        Assert.False(item.SupportsResume);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task RestoreSegmentsAndCheckVersion(int connections, bool changed)
    {
        item.ConnectionCount = connections;
        item.FileName = "file.bin";
        item.Status = DownloadStatus.Paused;
        item.TotalBytes = data.Length;
        item.SupportsResume = true;
        item.ETag = version;
        using (var temp = File.Create(item.TempFilePath))
        {
            temp.SetLength(data.Length);
            for (var i = 0; i < connections; i++)
            {
                var start = i * data.Length / connections;
                var end = (i + 1) * data.Length / connections - 1;
                temp.Position = start;
                temp.Write(data, start, 4096);
                item.Segments.Add(new() { Index = i, Start = start, End = end, Downloaded = 4096 });
            }
        }
        store.Save(item);
        var saved = Assert.Single(store.Load());
        Assert.True(saved.ShouldAutoResume);
        if (changed)
        {
            version = "\"two\"";
            new Random(90).NextBytes(data);
        }
        await Download(saved);
        Completed(saved);
        if (!changed)
            foreach (var segment in saved.Segments) Assert.Contains(segment.Start + 4096, offsets);
    }

    [Fact]
    public async Task NoOverwriteOnDuplicateName()
    {
        var original = Path.Combine(root, "file.bin");
        File.WriteAllText(original, "original");
        await Download(item);
        Completed(item);
        Assert.Equal("original", File.ReadAllText(original));
        Assert.Equal("file (1).bin", item.FileName);
    }

    [Fact]
    public async Task WrongRangeNeverCreatesFinalFile()
    {
        intercept = request => request.Headers.Range?.Ranges.Single().From > 0
            ? new(HttpStatusCode.PartialContent) { Content = new ByteArrayContent([1]) }
            : null;
        await Download(item);
        Assert.Equal(DownloadStatus.Failed, item.Status);
        Assert.False(File.Exists(item.FinalFilePath));
        Assert.Single(store.Load());
    }

    [Fact]
    public async Task RejectedRangeFallsBackToWholeFile()
    {
        intercept = r => r.Headers.Range == null ? null : new(HttpStatusCode.RequestedRangeNotSatisfiable);
        await Download(item);
        Completed(item);
        Assert.False(item.SupportsResume);
    }

    [Fact]
    public async Task RejectsMoreDataThanRequestedEvenWithCorrectRangeHeader()
    {
        item.ConnectionCount = 1;
        intercept = r =>
        {
            if (r.Headers.Range?.Ranges.Single().To != data.Length - 1) return null;
            var result = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(new byte[data.Length + 1])
            };
            result.Content.Headers.ContentRange = new ContentRangeHeaderValue(0, data.Length - 1, data.Length);
            return result;
        };
        await Download(item);
        Assert.Equal(DownloadStatus.Failed, item.Status);
        Assert.False(File.Exists(item.FinalFilePath));
    }

    [Fact]
    public async Task EmptyFileCanCompleteAfterRangeIsRejected()
    {
        intercept = r => r.Headers.Range != null ? new(HttpStatusCode.RequestedRangeNotSatisfiable)
            : new(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
        await Download(item);
        Assert.Equal(DownloadStatus.Completed, item.Status);
        Assert.Equal(0, new FileInfo(item.FinalFilePath).Length);
    }

    [Fact]
    public async Task MissingPartialRequiresFreshDownload()
    {
        item.Status = DownloadStatus.Paused;
        item.SupportsResume = true;
        item.TotalBytes = data.Length;
        item.ETag = version;
        item.Segments.Add(new() { Start = 0, End = data.Length - 1, Downloaded = 100 });
        store.Save(item);
        var restored = Assert.Single(store.Load());
        await Download(restored);
        Completed(restored);
        Assert.DoesNotContain(100, offsets);
    }

    [Fact]
    public void RemoveOnlyDeletesOwnedTemporaryFileAndRecord()
    {
        item.FileName = "file.bin";
        File.WriteAllText(item.FinalFilePath, "keep");
        File.WriteAllText(item.TempFilePath, "partial");
        store.Save(item);
        store.Remove(item);
        Assert.Empty(store.Load());
        Assert.False(File.Exists(item.TempFilePath));
        Assert.Equal("keep", File.ReadAllText(item.FinalFilePath));
        item.TempFilePath = item.FinalFilePath;
        Assert.Throws<IOException>(() => store.Remove(item));
        Assert.Equal("keep", File.ReadAllText(item.FinalFilePath));
    }

    [Fact]
    public void InvalidCheckpointDoesNotPreventRestoringOtherItems()
    {
        store.Save(item);
        var pending = Path.Combine(root, "pending");
        File.WriteAllText(Path.Combine(pending, "broken.json"), "{invalid");
        File.Copy(Path.Combine(pending, $"{item.Id:N}.json"), Path.Combine(pending, "duplicate.json"));
        Assert.Equal(item.Id, Assert.Single(store.Load()).Id);
    }

    public void Dispose() => Directory.Delete(root, true);
}
