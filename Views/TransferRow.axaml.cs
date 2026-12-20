using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using NetDownloader.Models;
using NetDownloader.Services;

namespace NetDownloader.Views;

public partial class TransferRow : UserControl
{
    private static readonly IBrush Blue = Brush.Parse("#245CD1");
    private static readonly IBrush Green = Brush.Parse("#087860");
    private static readonly IBrush Amber = Brush.Parse("#985B10");
    private static readonly IBrush Red = Brush.Parse("#BE354A");
    private static readonly IBrush Grey = Brush.Parse("#52677F");
    public required DownloadEngine Engine { get; init; }
    public DownloadItem Item => Engine.Item;
    public Task Running { get; private set; } = Task.CompletedTask;
    public bool Active => Item.Status is DownloadStatus.Connecting or DownloadStatus.Downloading;
    public double Speed => Active ? Engine.CurrentSpeedBytesPerSec : 0;
    public event Action<TransferRow>? RemovalRequested;
    public event Action? Changed;
    public string DisplayName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Item.FileName)) return Item.FileName;
            var uri = new Uri(Item.Url);
            var name = Path.GetFileName(uri.LocalPath);
            return string.IsNullOrWhiteSpace(name) ? uri.Host : name;
        }
    }

    public TransferRow() => InitializeComponent();

    public void Start(bool notify = true)
    {
        if (!Running.IsCompleted || Item.Status == DownloadStatus.Completed) return;
        Running = Engine.StartAsync();
        if (notify) Changed?.Invoke();
    }

    public void Stop(bool forShutdown = false, bool notify = true)
    {
        if (!Running.IsCompleted) Engine.Pause(forShutdown);
        if (notify) Changed?.Invoke();
    }

    public async Task RemoveAsync()
    {
        Stop();
        await Running;
        Engine.Remove();
    }

    private void RequestRemoval(object? sender, RoutedEventArgs args) => RemovalRequested?.Invoke(this);

    private void Act(object? sender, RoutedEventArgs args)
    {
        if (!Running.IsCompleted) Stop();
        else if (Item.Status == DownloadStatus.Completed)
        {
            try
            {
                Process.Start(new ProcessStartInfo(Item.SavePath) { UseShellExecute = true });
                Item.ErrorMessage = null;
            }
            catch (Exception ex) { Item.ErrorMessage = ex.Message; }
            Changed?.Invoke();
        }
        else Start();
    }

    public static string Size(double bytes) => bytes switch
    {
        >= 1073741824 => $"{bytes / 1073741824:F2} GB",
        >= 1048576 => $"{bytes / 1048576:F1} MB",
        >= 1024 => $"{bytes / 1024:F1} KB",
        _ => $"{bytes:F0} B"
    };

    private static string Estimate(double seconds)
    {
        if (seconds < 1 || !double.IsFinite(seconds)) return "";
        if (seconds >= 86400) return $"約剩 {Math.Ceiling(seconds / 86400)} 天";
        var time = TimeSpan.FromSeconds(Math.Ceiling(seconds));
        if (time.Hours > 0) return $"約剩 {time.Hours} 小時 {time.Minutes} 分";
        if (time.Minutes > 0) return $"約剩 {time.Minutes} 分 {time.Seconds} 秒";
        return $"約剩 {time.Seconds} 秒";
    }

    public void Refresh()
    {
        var status = Item.Status;
        var downloaded = Item.DownloadedBytes;
        var total = Item.TotalBytes;
        var speed = Speed;
        var (label, button, color) = status switch
        {
            DownloadStatus.Completed => ("已完成", "開啟資料夾", Green),
            DownloadStatus.Failed => ("下載失敗", "重試", Red),
            DownloadStatus.Paused => ("已暫停", "繼續", Amber),
            DownloadStatus.Queued => ("等待中", "開始", Grey),
            DownloadStatus.Connecting => ("連線中", "暫停", Blue),
            _ => ("下載中", "暫停", Blue)
        };
        var complete = status == DownloadStatus.Completed;
        var title = DisplayName;
        if (title != FileTitle.Text)
        {
            FileTitle.Text = title;
            ToolTip.SetTip(FileTitle, Path.Combine(Item.SavePath, title));
            var extension = Path.GetExtension(title).TrimStart('.');
            Extension.Text = extension.Length is > 0 and <= 4 && extension.All(char.IsAsciiLetterOrDigit)
                ? extension.ToUpperInvariant() : "FILE";
        }

        var canResume = Item.SupportsResume && (Active || (!complete && File.Exists(Item.TempFilePath)));
        if (downloaded > 0 && status is DownloadStatus.Paused or DownloadStatus.Failed)
            button = canResume ? "繼續" : "重新下載";
        Action.Content = button;
        Action.IsEnabled = Running.IsCompleted || Active;
        ToolTip.SetTip(Remove, complete ? "從清單移除，保留檔案" : "移除任務");
        Bar.IsIndeterminate = Active && total <= 0;
        Bar.Value = complete ? 100 : total > 0 ? 100d * downloaded / total : 0;
        Bar.Foreground = State.Foreground = Percent.Foreground = color;
        State.Text = label;
        Percent.Text = complete ? "100%" : total > 0 ? $"{Math.Min(99, Math.Floor(Bar.Value))}%" : "";
        Amount.Text = complete || total <= 0 ? Size(downloaded) : $"{Size(downloaded)} / {Size(total)}";
        Rate.IsVisible = speed > 0;
        Rate.Text = speed > 0 ? $"{Size(speed)}/s" : "";
        Remaining.Text = status switch
        {
            DownloadStatus.Downloading when !canResume => "不支援續傳",
            DownloadStatus.Downloading when speed > 0 && total > downloaded => Estimate((total - downloaded) / speed),
            DownloadStatus.Downloading => "可續傳",
            DownloadStatus.Paused when downloaded > 0 => canResume ? "可續傳" : "需從頭下載",
            _ => ""
        };
        Message.Text = string.Join(" ", new[] { Item.ErrorMessage, Engine.SaveError }.Where(s => s != null));
        Message.IsVisible = !string.IsNullOrEmpty(Message.Text);
    }
}
