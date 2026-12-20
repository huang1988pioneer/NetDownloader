using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using NetDownloader.Models;
using NetDownloader.Services;

namespace NetDownloader.Views;

public partial class MainWindow : Window
{
    private readonly List<Transfer> transfers = [];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(300) };

    public MainWindow()
    {
        InitializeComponent();
        Folder.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        Filter.SelectionChanged += (_, _) => Refresh();
        timer.Tick += (_, _) => Refresh();
        foreach (var item in ResumeStore.Load())
        {
            var transfer = new Transfer(item);
            transfers.Add(transfer);
            Rows.Children.Add(transfer.Card);
            if (item.ShouldAutoResume) transfer.Start();
        }
        Refresh();
        timer.Start();
        bool closing = false;
        Closing += async (_, args) =>
        {
            if (transfers.All(t => t.Running.IsCompleted)) return;
            args.Cancel = true;
            if (closing) return;
            closing = true;
            IsEnabled = false;
            foreach (var transfer in transfers) transfer.Stop(forShutdown: true);
            await Task.Yield();
            await Task.WhenAll(transfers.Select(t => t.Running));
            Close();
        };
    }

    private async void ShowForm(object? sender, RoutedEventArgs e)
    {
        Add.IsEnabled = false;
        Link.Text = await ReadClipboardTextAsync();
        Filename.Text = "";
        Form.IsVisible = true;
        Link.Focus();
        Link.SelectAll();
        Refresh();
    }

    private void HideForm(object? sender, RoutedEventArgs e)
    {
        Form.IsVisible = Error.IsVisible = false;
        Add.IsEnabled = true;
        Refresh();
    }

    private async void Browse(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new() { AllowMultiple = false });
        if (folders.FirstOrDefault()?.TryGetLocalPath() is string path) Folder.Text = path;
    }

    private void Submit(object? sender, RoutedEventArgs e)
    {
        var path = Folder.Text?.Trim() ?? "";
        var name = Filename.Text?.Trim() ?? "";
        Error.IsVisible = true;
        if (!Uri.TryCreate(Link.Text?.Trim(), UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https"))
        {
            Error.Text = "請輸入有效的 HTTP 或 HTTPS 網址。";
            return;
        }
        if (!Path.IsPathFullyQualified(path) || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ||
            name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name is "." or "..")
        {
            Error.Text = "請確認資料夾為完整路徑，並檢查檔案名稱。";
            return;
        }
        var item = new DownloadItem {
            Url = uri.AbsoluteUri, SavePath = path, FileName = name,
            TempFilePath = Path.Combine(path, $"{Guid.NewGuid():N}.part"),
            ConnectionCount = (int)Math.Clamp(Connections.Value ?? 4, 1, 16)
        };
        var transfer = new Transfer(item);
        transfer.Save();
        transfers.Add(transfer);
        Rows.Children.Insert(0, transfer.Card);
        Filter.SelectedIndex = 0;
        if (Immediate.IsChecked == true) transfer.Start();
        HideForm(sender, e);
    }

    private void Refresh()
    {
        foreach (var transfer in transfers) transfer.Update(Filter.SelectedIndex);
        Speed.Text = Size(transfers.Sum(t => t.Speed)) + "/s";
        Empty.IsVisible = !Form.IsVisible && !transfers.Any(t => t.Card.IsVisible);
        Help.IsVisible = transfers.Count == 0;
        Hint.Text = Help.IsVisible ? "尚無下載任務" : "此分類目前沒有任務";
    }

    private static string Size(double bytes) => bytes switch {
        >= 1073741824 => $"{bytes / 1073741824:F2} GB",
        >= 1048576 => $"{bytes / 1048576:F1} MB",
        >= 1024 => $"{bytes / 1024:F1} KB",
        _ => $"{bytes:F0} B"
    };

    private sealed class Transfer
    {
        private readonly DownloadItem item;
        private readonly DownloadEngine engine;
        private readonly TextBlock title = new() { FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock detail = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap };
        private readonly ProgressBar progress = new() { Height = 5, ShowProgressText = false };
        private readonly Button action = new() { VerticalAlignment = VerticalAlignment.Center };
        private Task running = Task.CompletedTask;
        public Border Card { get; }
        public double Speed => item.Status == DownloadStatus.Downloading ? engine.CurrentSpeedBytesPerSec : 0;

        public Transfer(DownloadItem model)
        {
            item = model;
            engine = new(item);
            var grid = new Grid { ColumnDefinitions = new("*,Auto") };
            grid.Children.Add(new StackPanel { Spacing = 10, Margin = new Thickness(0,0,20,0),
                Children = { title, progress, detail } });
            Grid.SetColumn(action, 1);
            grid.Children.Add(action);
            Card = new Border { Background = Brushes.White, CornerRadius = new(12), Padding = new(20), Child = grid };
            action.Click += (_, _) =>
            {
                if (!running.IsCompleted) Stop();
                else if (item.Status == DownloadStatus.Completed)
                {
                    try { Process.Start(new ProcessStartInfo(item.SavePath) { UseShellExecute = true }); }
                    catch (Exception ex) { item.ErrorMessage = ex.Message; }
                }
                else Start();
            };
        }

        public Task Running => running;
        public void Save() => engine.SaveProgress();

        public void Start()
        {
            item.ErrorMessage = null;
            running = engine.StartAsync();
            action.IsEnabled = false;
        }

        public void Stop(bool forShutdown = false)
        {
            if (!running.IsCompleted) engine.Pause(forShutdown);
        }

        public void Update(int filter)
        {
            var (category, label, button) = item.Status switch {
                DownloadStatus.Completed => (3, "已完成", "開啟資料夾"),
                DownloadStatus.Failed => (4, "下載失敗", "重試"),
                DownloadStatus.Paused => (2, "已暫停", "繼續"),
                DownloadStatus.Queued => (2, "等待中", "開始"),
                DownloadStatus.Connecting => (1, "連線中", "暫停"),
                _ => (1, "下載中", "暫停")
            };
            if (item.DownloadedBytes > 0 && category is 2 or 4)
                button = item.SupportsResume && File.Exists(item.TempFilePath) ? "繼續" : "重新下載";
            Card.IsVisible = filter == 0 || filter == category;
            title.Text = string.IsNullOrEmpty(item.FileName) ? new Uri(item.Url).Host : item.FileName;
            ToolTip.SetTip(title, item.FinalFilePath);
            action.Content = button;
            action.IsEnabled = running.IsCompleted || category == 1;
            progress.IsIndeterminate = category == 1 && item.TotalBytes <= 0;
            progress.Value = category == 3 ? 100 : 100d * item.DownloadedBytes / Math.Max(1,item.TotalBytes);
            detail.Foreground = item.ErrorMessage != null ? Brushes.Firebrick : Brushes.SlateGray;
            var total = item.TotalBytes > 0 ? $" / {Size(item.TotalBytes)}    {progress.Value:F0}%" : "";
            detail.Text = $"{label}    {Size(item.DownloadedBytes)}{total}" +
                (category == 1 ? $"    {Size(Speed)}/s" : "") + "    " + item.ErrorMessage + engine.SaveError;
        }
    }
    private async Task<string> ReadClipboardTextAsync()
    {
        try
        {
            var clipboard = Clipboard;
            if (clipboard is null)
                return string.Empty;

            var text = await clipboard.TryGetTextAsync();
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;

            // Prefer first line (browsers / link copy often include trailing newlines).
            var line = text
                .Replace("\r\n", "\n")
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault() ?? text.Trim();

            return line.Trim().Trim('"', '\'');
        }
        catch
        {
            return string.Empty;
        }
    }
}
