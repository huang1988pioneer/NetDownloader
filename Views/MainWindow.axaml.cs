using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using NetDownloader.Models;
using NetDownloader.Services;

namespace NetDownloader.Views;

public partial class MainWindow : Window
{
    private readonly ResumeStore store;
    private readonly List<TransferRow> transfers = [];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly (string Label, Func<TransferRow, bool> Match)[] categories =
    [
        ("全部", _ => true),
        ("進行中", t => t.Active),
        ("已暫停", t => t.Item.Status == DownloadStatus.Paused),
        ("等待中", t => t.Item.Status == DownloadStatus.Queued),
        ("已完成", t => t.Item.Status == DownloadStatus.Completed),
        ("失敗", t => t.Item.Status == DownloadStatus.Failed)
    ];
    private int selected;
    private TransferRow? removing;
    private bool closing;
    private readonly string shortcut = OperatingSystem.IsMacOS() ? "⌘" : "Ctrl+";

    public MainWindow() : this(ResumeStore.Default) { }

    public MainWindow(ResumeStore store)
    {
        InitializeComponent();
        this.store = store;
        Folder.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        ToolTip.SetTip(Add, $"新增下載  {shortcut}N");
        for (var i = 0; i < categories.Length; i++)
        {
            var index = i;
            var button = new Button { Classes = { "filter" } };
            button.Click += (_, _) => Select(index);
            Filters.Children.Add(button);
        }

        timer.Tick += (_, _) => Refresh();
        Closing += OnClosing;
        Closed += (_, _) => timer.Stop();
        foreach (var item in store.Load()) AddTransfer(item, item.ShouldAutoResume);
        Refresh();
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs args)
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
    }

    private void AddTransfer(DownloadItem item, bool start)
    {
        var row = new TransferRow { Engine = new DownloadEngine(item, store) };
        row.RemovalRequested += ShowRemoval;
        transfers.Add(row);
        Rows.Children.Insert(0, row);
        if (start) row.Start();
        row.Changed += Refresh;
    }

    private void Select(int index)
    {
        selected = index;
        ListScroll.ScrollToHome();
        Refresh();
    }

    private void Refresh()
    {
        if (closing) return;
        var busy = transfers.Any(t => !t.Running.IsCompleted);
        if (busy) timer.Start();
        else timer.Stop();
        for (int i = 0; i < categories.Length; i++)
        {
            var (name, match) = categories[i];
            var count = transfers.Count(match);
            var button = (Button)Filters.Children[i];
            button.Content = count > 0 ? $"{name}  {count}" : name;
            button.Classes.Set("active", selected == i);
        }
        foreach (var t in transfers)
        {
            t.IsVisible = categories[selected].Match(t);
            if (t.IsVisible) t.Refresh();
        }
        Speed.Text = TransferRow.Size(transfers.Sum(t => t.Speed)) + "/s";
        var completed = selected == 4;
        Clear.IsVisible = completed && transfers.Any(t => t.Item.Status == DownloadStatus.Completed);
        PauseAll.IsVisible = !completed && transfers.Any(t => t.Active);
        ResumeAll.IsVisible = !completed && transfers.Any(CanContinue);
        Empty.IsVisible = !transfers.Any(t => t.IsVisible);
        if (!Empty.IsVisible) return;
        var all = selected == 0;
        Hint.Text = all ? "尚無下載任務" : $"沒有「{categories[selected].Label}」任務";
        Help.Text = all ? $"複製檔案連結後，按 {shortcut}V 即可帶入網址。" : "切回全部任務，查看其他下載進度。";
        EmptyAction.Content = all ? "貼上下載連結" : "查看全部任務";
    }

    private static bool CanContinue(TransferRow row) =>
        row.Running.IsCompleted && row.Item.Status == DownloadStatus.Paused;

    private void PauseAllClick(object? sender, RoutedEventArgs e)
    {
        foreach (var t in transfers.Where(t => t.Active)) t.Stop(notify: false);
        Select(0);
    }

    private void ResumeAllClick(object? sender, RoutedEventArgs e)
    {
        foreach (var t in transfers.Where(CanContinue)) t.Start(notify: false);
        Select(0);
    }

    private void ClearCompleted(object? sender, RoutedEventArgs e)
    {
        foreach (var row in transfers.Where(t => t.Item.Status == DownloadStatus.Completed).ToArray())
            Forget(row);
        Select(0);
    }

    private void Forget(TransferRow row)
    {
        transfers.Remove(row);
        Rows.Children.Remove(row);
        row.Changed -= Refresh;
        row.RemovalRequested -= ShowRemoval;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var modifier = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (!Overlay.IsVisible && e.KeyModifiers == modifier && e.Key is Key.N or Key.V)
            ShowForm(this, e);
        else if (Overlay.IsVisible && Overlay.IsEnabled && e.Key == Key.Escape)
            HideForm(this, e);
        else if (Form.IsVisible && Overlay.IsVisible && e.Key == Key.Enter &&
                 (Link.IsFocused || Filename.IsFocused || Folder.IsFocused))
            Submit(this, e);
        else
        {
            base.OnKeyDown(e);
            return;
        }
        e.Handled = true;
    }

    private void EmptyClick(object? sender, RoutedEventArgs e)
    {
        if (selected == 0) ShowForm(sender, e);
        else Select(0);
    }

    private void ShowOverlay(TransferRow? row)
    {
        removing = row;
        Main.IsEnabled = false;
        Overlay.IsVisible = true;
        Form.IsVisible = row == null;
        Removal.IsVisible = row != null;
        Confirm.Classes.Set("primary", row == null);
        Confirm.Classes.Set("danger", row != null);
        Confirm.Content = row == null ? "加入清單" : "確認移除";
    }

    private void ShowRemoval(TransferRow row)
    {
        if (row.Item.Status == DownloadStatus.Completed)
        {
            Forget(row);
            Refresh();
            return;
        }
        ShowOverlay(row);
        RemoveName.Text = row.DisplayName;
        Dismiss.Focus();
    }

    private async void ShowForm(object? sender, RoutedEventArgs e)
    {
        if (Overlay.IsVisible) return;
        ShowOverlay(null);
        Link.Text = Filename.Text = "";
        Link.Focus();
        try
        {
            if (Clipboard is not { } clipboard) return;
            var text = await clipboard.TryGetTextAsync();
            var line = text?.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault()?.Trim('"', '\'');
            if (Overlay.IsVisible && Form.IsVisible && string.IsNullOrEmpty(Link.Text) && IsWebLink(line))
            {
                Link.Text = line;
                Link.SelectAll();
            }
        }
        catch (Exception) { /* Manual entry remains available when the clipboard is inaccessible. */ }
    }

    private static bool IsWebLink(string? text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

    private void HideForm(object? sender, RoutedEventArgs e)
    {
        removing = null;
        Overlay.IsVisible = Error.IsVisible = false;
        Main.IsEnabled = true;
        Add.Focus();
        Refresh();
    }

    private void ShowError(string message)
    {
        Error.Text = message;
        Error.IsVisible = true;
    }

    private async void Browse(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new() { AllowMultiple = false });
            if (folders.FirstOrDefault()?.TryGetLocalPath() is string path) Folder.Text = path;
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private async void Submit(object? sender, RoutedEventArgs e)
    {
        if (removing is { } row)
        {
            Overlay.IsEnabled = false;
            try
            {
                await row.RemoveAsync();
                Forget(row);
                HideForm(sender, e);
            }
            catch (Exception ex) { ShowError("無法移除任務：" + ex.Message); }
            finally { Overlay.IsEnabled = true; }
            return;
        }

        var path = Folder.Text?.Trim() ?? "";
        var name = Filename.Text?.Trim() ?? "";
        var url = Link.Text?.Trim();
        if (!IsWebLink(url))
        {
            ShowError("請輸入有效的 HTTP 或 HTTPS 網址。");
            Link.Focus();
            return;
        }
        if (!Path.IsPathFullyQualified(path) || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ||
            File.Exists(path) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name is "." or "..")
        {
            ShowError("請確認儲存位置是完整的資料夾路徑，並檢查檔案名稱。");
            return;
        }
        var item = new DownloadItem
        {
            Url = new Uri(url!).AbsoluteUri, SavePath = path, FileName = name,
            TempFilePath = Path.Combine(path, $"{Guid.NewGuid():N}.part"),
            ConnectionCount = (int)Math.Clamp(Connections.Value ?? 4, 1, 16)
        };
        if (Immediate.IsChecked != true)
        {
            try { store.Save(item); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ShowError("無法儲存任務：" + ex.Message);
                return;
            }
        }
        AddTransfer(item, Immediate.IsChecked == true);
        Select(0);
        HideForm(sender, e);
    }
}
