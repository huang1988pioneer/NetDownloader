namespace NetDownloader.Models;

public enum DownloadStatus { Queued, Connecting, Downloading, Paused, Failed, Completed, Cancelled }

public sealed class DownloadSegment
{
    public int Index;
    public long Start, End, Downloaded;
    public long Length => End - Start + 1;
    public long Remaining => Length - Downloaded;
    public bool IsComplete => Remaining <= 0;
}

public sealed class DownloadItem
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Url, SavePath, FileName;
    public string TempFilePath = "";
    public string FinalFilePath => Path.Combine(SavePath, FileName);
    public string? ETag, LastModified, ErrorMessage;
    public int ConnectionCount;
    public long DownloadedBytes, TotalBytes;
    public DateTime? CompletedAt;
    public bool SupportsResume;
    public bool ManuallyPaused;
    public bool ShouldAutoResume => !ManuallyPaused && Status is
        DownloadStatus.Connecting or DownloadStatus.Downloading or DownloadStatus.Paused or DownloadStatus.Failed;
    public DownloadStatus Status;
    public List<DownloadSegment> Segments { get; init; } = [];
}
