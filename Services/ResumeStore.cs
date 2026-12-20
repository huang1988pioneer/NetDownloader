using System.Text.Json;
using NetDownloader.Models;

namespace NetDownloader.Services;

public static class ResumeStore
{
    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetDownloader", "Pending");
    private static readonly JsonSerializerOptions Options = new() { IncludeFields = true };

    public static void Save(DownloadItem item)
    {
        Directory.CreateDirectory(Root);
        var path = Path.Combine(Root, $"{item.Id:N}.json");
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

    public static IEnumerable<DownloadItem> Load()
    {
        if (!Directory.Exists(Root)) yield break;
        foreach (var path in Directory.EnumerateFiles(Root, "*.json"))
        {
            DownloadItem? item;
            try { item = JsonSerializer.Deserialize<DownloadItem>(File.ReadAllText(path), Options); }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { continue; }
            if (item == null || item.Segments == null || item.Status == DownloadStatus.Completed) continue;
            item.DownloadedBytes = item.Segments.Sum(s => s.Downloaded);
            if (item.Status != DownloadStatus.Queued) item.Status = DownloadStatus.Paused;
            yield return item;
        }
    }
}
