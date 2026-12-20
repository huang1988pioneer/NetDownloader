using System.Text.Json;
using NetDownloader.Models;

namespace NetDownloader.Services;

public sealed class ResumeStore(string root)
{
    public static ResumeStore Default { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetDownloader", "Pending"));
    private static readonly JsonSerializerOptions Options = new() { IncludeFields = true, IgnoreReadOnlyProperties = true };

    public void Save(DownloadItem item)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, $"{item.Id:N}.json");
        if (item.Status == DownloadStatus.Completed)
        {
            File.Delete(path);
            return;
        }
        var tmp = path + ".tmp";
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var stream = new FileStream(tmp, options))
            JsonSerializer.Serialize(stream, item, Options);
        File.Move(tmp, path, true);
    }

    public void Remove(DownloadItem item)
    {
        if (item.Status != DownloadStatus.Completed && !string.IsNullOrEmpty(item.TempFilePath))
        {
            if (!OwnsPartial(item)) throw new IOException("暫存檔路徑不正確。");
            if (File.Exists(item.TempFilePath)) File.Delete(item.TempFilePath);
        }
        File.Delete(Path.Combine(root, $"{item.Id:N}.json"));
    }

    private static bool OwnsPartial(DownloadItem item) =>
        Path.GetExtension(item.TempFilePath) == ".part" &&
        Guid.TryParseExact(Path.GetFileNameWithoutExtension(item.TempFilePath), "N", out _) &&
        item.TempFilePath == Path.Combine(item.SavePath, Path.GetFileName(item.TempFilePath));

    private static bool IsValid(DownloadItem item, string path)
    {
        // Files copied by backup/sync tools must not start a second writer for the same job.
        if (Path.GetFileNameWithoutExtension(path) != item.Id.ToString("N") ||
            !Enum.IsDefined(item.Status) || item.Status is DownloadStatus.Completed or DownloadStatus.Cancelled)
            return false;

        if (item.FileName == null || item.SavePath == null || !Path.IsPathFullyQualified(item.SavePath) ||
            !Uri.TryCreate(item.Url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return false;

        if (!string.IsNullOrEmpty(item.TempFilePath) && !OwnsPartial(item)) return false;
        return item.Segments is { Count: <= 16 } &&
            item.Segments.All(s => s != null && s.Downloaded >= 0 && s.Downloaded <= long.MaxValue / 16);
    }

    public IEnumerable<DownloadItem> Load()
    {
        if (!Directory.Exists(root)) yield break;
        var paths = Directory.EnumerateFiles(root, "*.json", new EnumerationOptions
        {
            IgnoreInaccessible = true
        }).ToArray();
        foreach (var path in paths)
        {
            DownloadItem? item;
            try { item = JsonSerializer.Deserialize<DownloadItem>(File.ReadAllText(path), Options); }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { continue; }
            if (item == null || !IsValid(item, path)) continue;
            item.DownloadedBytes = item.Segments.Sum(s => s.Downloaded);
            yield return item;
        }
    }
}
