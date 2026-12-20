using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using NetDownloader.Models;

namespace NetDownloader.Services;

public sealed class DownloadEngine
{
    private const int MaxAttempts = 3;
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(45);
    private static readonly HttpClient SharedHttp = CreateHttpClient();

    public DownloadItem Item { get; }
    private readonly ResumeStore _store;
    private readonly HttpClient _client;
    private readonly object _writeLock = new();
    private readonly Stopwatch _speedWatch = new();
    private CancellationTokenSource? _cts;
    private FileStream? _fileStream;
    private long _lastSave;
    private long _lastSpeedSampleBytes;
    private long _lastWrite;
    private double _currentSpeed;

    public string? SaveError { get; private set; }
    public double CurrentSpeedBytesPerSec =>
        Environment.TickCount64 - _lastWrite < 3000 ? _currentSpeed : 0;

    public event Action<DownloadItem, double>? ProgressChanged;
    public event Action<DownloadItem>? StatusChanged;

    public DownloadEngine(DownloadItem item, ResumeStore? store = null, HttpClient? client = null)
    {
        Item = item;
        _store = store ?? ResumeStore.Default;
        _client = client ?? SharedHttp;
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new HttpClientHandler { MaxAutomaticRedirections = 10 })
        {
            // Only time out idle connections, not the whole download.
            Timeout = IdleTimeout
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NetDownloader/1.1");
        return client;
    }

    public void SaveProgress()
    {
        lock (_writeLock)
        {
            _lastSave = Environment.TickCount64;
            try
            {
                _fileStream?.Flush(true);
                _store.Save(Item);
                SaveError = null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                SaveError = "無法儲存續傳進度：" + ex.Message;
            }
        }
    }

    public async Task StartAsync(CancellationToken externalToken = default)
    {
        if (Item.Status == DownloadStatus.Completed || _cts != null) return;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
        _cts = source;
        var token = source.Token;
        Item.ManuallyPaused = false;
        Item.ErrorMessage = null;
        SetStatus(DownloadStatus.Connecting);

        try
        {
            // Keep checkpoints and disk I/O off the UI thread, including at startup.
            await Task.Run(() => DownloadAsync(token), token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            FinalizeFile();
            Item.CompletedAt = DateTime.Now;
            SetStatus(DownloadStatus.Completed);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (Item.Status != DownloadStatus.Cancelled) SetStatus(DownloadStatus.Paused);
        }
        catch (Exception ex)
        {
            Item.ErrorMessage = ex is OperationCanceledException ? "連線逾時，請重試。" : ex.Message;
            SetStatus(DownloadStatus.Failed);
        }
        finally
        {
            _speedWatch.Stop();
            SaveProgress();
            _cts = null;
            ProgressChanged?.Invoke(Item, _currentSpeed);
        }
    }

    public void Pause(bool forShutdown = false)
    {
        if (Item.Status is not (DownloadStatus.Downloading or DownloadStatus.Connecting)) return;
        Item.ManuallyPaused = !forShutdown;
        SetStatus(DownloadStatus.Paused);
        CancelCurrentRequest();
    }

    public void Cancel()
    {
        SetStatus(DownloadStatus.Cancelled);
        CancelCurrentRequest();
    }

    private void CancelCurrentRequest()
    {
        try { _cts?.Cancel(); }
        catch (ObjectDisposedException) { /* A concurrent transfer just finished. */ }
    }

    public void Remove()
    {
        if (_cts != null) throw new InvalidOperationException("任務仍在執行中。");
        _store.Remove(Item);
    }

    private async Task DownloadAsync(CancellationToken token)
    {
        SaveProgress();
        // A one-byte GET tests actual Range support. If ignored, consume this same
        // response as the full download, even when the size is unknown.
        using var probe = await ProbeAsync(token).ConfigureAwait(false);
        probe.EnsureSuccessStatusCode();
        var partial = probe.StatusCode == HttpStatusCode.PartialContent;
        var range = probe.Content.Headers.ContentRange;
        if (partial && (range is not { From: 0, To: 0, Length: > 0 } ||
            !string.Equals(range.Unit, "bytes", StringComparison.OrdinalIgnoreCase) ||
            probe.Content.Headers.ContentLength is > 1))
            throw new IOException("伺服器未提供有效的檔案範圍。");
        if (!partial && (probe.StatusCode != HttpStatusCode.OK || range != null))
            throw new IOException("伺服器未提供完整的檔案。");

        var length = partial ? range!.Length!.Value : probe.Content.Headers.ContentLength ?? 0;
        var tag = probe.Headers.ETag?.ToString();
        var modified = probe.Content.Headers.LastModified?.ToString("R");
        if (string.IsNullOrWhiteSpace(Item.FileName))
            Item.FileName = ResolveFileName(probe);

        EnsurePaths();
        var resume = partial && Item.SupportsResume && Item.TotalBytes == length &&
            Item.ETag == tag && Item.LastModified == modified && ValidSegments(length);
        token.ThrowIfCancellationRequested();

        using var file = new FileStream(Item.TempFilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite,
            FileShare.Read, 64 * 1024, FileOptions.RandomAccess);
        _fileStream = file;
        try
        {
            Item.SupportsResume = partial;
            Item.TotalBytes = length;
            Item.ETag = tag;
            Item.LastModified = modified;
            if (!resume || file.Length != length)
            {
                InitSegments();
                Item.DownloadedBytes = 0;
                SaveProgress();
                file.SetLength(0);
                if (partial) file.SetLength(length);
            }

            Item.DownloadedBytes = Item.Segments.Sum(s => s.Downloaded);
            SaveProgress();
            token.ThrowIfCancellationRequested();
            SetStatus(DownloadStatus.Downloading);
            _lastSpeedSampleBytes = Item.DownloadedBytes;
            _speedWatch.Restart();

            if (partial)
            {
                probe.Dispose();
                await Task.WhenAll(Item.Segments.Where(s => !s.IsComplete)
                    .Select(segment => DownloadRangeAsync(segment, token))).ConfigureAwait(false);
            }
            else
            {
                await CopyAsync(probe, Item.Segments[0], token).ConfigureAwait(false);
                if (probe.Content.Headers.ContentLength == null) Item.TotalBytes = Item.DownloadedBytes;
            }

            token.ThrowIfCancellationRequested();
            if (Item.DownloadedBytes != Item.TotalBytes || file.Length != Item.TotalBytes)
                throw new IOException("下載長度與原始檔案不符，請重試。");
            file.Flush(true);
        }
        finally
        {
            _fileStream = null;
        }
    }

    private async Task<HttpResponseMessage> ProbeAsync(CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Item.Url);
        request.Headers.Range = new RangeHeaderValue(0, 0);
        var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
            .ConfigureAwait(false);
        // Includes empty files (416) and origins that reject the Range header.
        if ((int)response.StatusCode is not (400 or 403 or 405 or 416 or 501)) return response;

        response.Dispose();
        return await _client.GetAsync(Item.Url, HttpCompletionOption.ResponseHeadersRead, token)
            .ConfigureAwait(false);
    }

    private bool ValidSegments(long length)
    {
        long next = 0;
        foreach (var segment in Item.Segments)
        {
            if (segment.Start != next || segment.End < next || segment.End >= length ||
                segment.Downloaded < 0 || segment.Downloaded > segment.Length) return false;
            next = segment.End + 1;
        }
        return next == length;
    }

    private void InitSegments()
    {
        Item.Segments.Clear();
        var count = Item.SupportsResume && Item.TotalBytes >= 1024 * 1024
            ? Math.Clamp(Item.ConnectionCount, 1, 16) : 1;
        var chunk = Item.TotalBytes / count;
        for (var i = 0; i < count; i++)
        {
            long end = i == count - 1 ? Item.TotalBytes - 1 : (i + 1) * chunk - 1;
            Item.Segments.Add(new DownloadSegment
            {
                Index = i, Start = i * chunk, End = end < 0 ? long.MaxValue - 1 : end
            });
        }
    }

    private async Task DownloadRangeAsync(DownloadSegment segment, CancellationToken token)
    {
        for (var attempt = 1; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            var from = segment.Start + segment.Downloaded;
            using var request = new HttpRequestMessage(HttpMethod.Get, Item.Url);
            request.Headers.Range = new RangeHeaderValue(from, segment.End);
            if (EntityTagHeaderValue.TryParse(Item.ETag, out var etag) && !etag.IsWeak)
                request.Headers.IfRange = new RangeConditionHeaderValue(etag);
            else if (DateTimeOffset.TryParse(Item.LastModified, out var date))
                request.Headers.IfRange = new RangeConditionHeaderValue(date);

            try
            {
                using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                    .ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                var range = response.Content.Headers.ContentRange;
                if (response.StatusCode != HttpStatusCode.PartialContent ||
                    range == null || !string.Equals(range.Unit, "bytes", StringComparison.OrdinalIgnoreCase) ||
                    range.From != from || range.To != segment.End || range.Length != Item.TotalBytes ||
                    (response.Content.Headers.ContentLength is long length && length != segment.Remaining) ||
                    (Item.ETag != null && response.Headers.ETag is { } tag && tag.ToString() != Item.ETag) ||
                    (Item.LastModified != null && response.Content.Headers.LastModified is { } last &&
                     last.ToString("R") != Item.LastModified))
                    throw new InvalidDataException("伺服器回傳的檔案範圍或版本已改變，請重試。");

                await CopyAsync(response, segment, token).ConfigureAwait(false);
                if (segment.IsComplete) return;
                throw new EndOfStreamException("下載提前中斷，請重試。");
            }
            catch (Exception ex) when (attempt < MaxAttempts && !token.IsCancellationRequested &&
                ex is EndOfStreamException or HttpIOException or OperationCanceledException or
                HttpRequestException { StatusCode: null or HttpStatusCode.RequestTimeout or
                    HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError })
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt), token).ConfigureAwait(false);
            }
        }
    }

    private async Task CopyAsync(HttpResponseMessage response, DownloadSegment segment, CancellationToken token)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(token);
        var buffer = new byte[64 * 1024];
        while (!segment.IsComplete)
        {
            token.ThrowIfCancellationRequested();
            idle.CancelAfter(IdleTimeout);
            var count = (int)Math.Min(buffer.Length, segment.Remaining);
            var read = await stream.ReadAsync(buffer.AsMemory(0, count), idle.Token).ConfigureAwait(false);
            if (read == 0) break;
            // For a chunked 206, verify EOF before committing the final bytes to a checkpoint.
            if (read == segment.Remaining && response.Content.Headers.ContentLength == null)
            {
                idle.CancelAfter(IdleTimeout);
                if (await stream.ReadAsync(new byte[1], idle.Token).ConfigureAwait(false) != 0)
                    throw new InvalidDataException("伺服器傳回的資料超出指定範圍。");
            }
            lock (_writeLock)
            {
                token.ThrowIfCancellationRequested();
                _fileStream!.Position = segment.Start + segment.Downloaded;
                _fileStream.Write(buffer, 0, read);
                segment.Downloaded += read;
                Item.DownloadedBytes += read;
                _lastWrite = Environment.TickCount64;
                if (_lastWrite - _lastSave >= 3000) SaveProgress();
                if (_speedWatch.ElapsedMilliseconds >= 750)
                {
                    var speed = (Item.DownloadedBytes - _lastSpeedSampleBytes) / _speedWatch.Elapsed.TotalSeconds;
                    _currentSpeed = _currentSpeed <= 0 ? speed : _currentSpeed * 0.65 + speed * 0.35;
                    _lastSpeedSampleBytes = Item.DownloadedBytes;
                    _speedWatch.Restart();
                    ProgressChanged?.Invoke(Item, _currentSpeed);
                }
            }
        }
    }

    private void EnsurePaths()
    {
        Directory.CreateDirectory(Item.SavePath);
        if (string.IsNullOrWhiteSpace(Item.FileName) || Item.FileName is "." or "..")
            Item.FileName = "download.bin";
        foreach (var c in Path.GetInvalidFileNameChars())
            Item.FileName = Item.FileName.Replace(c, '_');
        if (string.IsNullOrWhiteSpace(Item.TempFilePath))
            Item.TempFilePath = Path.Combine(Item.SavePath, $"{Item.Id:N}.part");
    }

    private string ResolveFileName(HttpResponseMessage response)
    {
        var cd = response.Content.Headers.ContentDisposition;
        var name = cd?.FileNameStar ?? cd?.FileName;
        if (!string.IsNullOrWhiteSpace(name)) return name.Trim('"');
        var uri = response.RequestMessage?.RequestUri ?? new Uri(Item.Url);
        name = Path.GetFileName(uri.LocalPath);
        return string.IsNullOrWhiteSpace(name) ? $"download_{Item.Id:N}.bin" : name;
    }

    private void FinalizeFile()
    {
        var name = Path.GetFileNameWithoutExtension(Item.FileName);
        var ext = Path.GetExtension(Item.FileName);
        for (var suffix = 0; ; suffix++)
        {
            var target = suffix == 0 ? Item.FinalFilePath :
                Path.Combine(Item.SavePath, $"{name} ({suffix}){ext}");
            try
            {
                File.Move(Item.TempFilePath, target, overwrite: false);
                Item.FileName = Path.GetFileName(target);
                Item.TempFilePath = "";
                return;
            }
            catch (IOException) when (File.Exists(target) || Directory.Exists(target))
            {
                // A concurrent download may have just claimed this name.
            }
        }
    }

    private void SetStatus(DownloadStatus status)
    {
        if (status != DownloadStatus.Downloading) _currentSpeed = 0;
        Item.Status = status;
        StatusChanged?.Invoke(Item);
    }
}
