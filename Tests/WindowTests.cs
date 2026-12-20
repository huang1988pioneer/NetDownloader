using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using NetDownloader.Models;
using NetDownloader.Services;
using NetDownloader.Views;
using Xunit;

namespace NetDownloader.Tests;

public class WindowTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory().FullName;

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions
        {
            UseHeadlessDrawing = false
        });

    private static void Click(Control parent, string name)
    {
        var button = parent.FindControl<Button>(name)!;
        Assert.True(button.IsEffectivelyVisible && button.IsEffectivelyEnabled);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static void CheckFrame(MainWindow window, string name)
    {
        using var bitmap = window.CaptureRenderedFrame();
        Assert.NotNull(bitmap);
        if (Environment.GetEnvironmentVariable("NETDOWNLOADER_SCREENSHOTS") is { } dir)
            bitmap.Save(Path.Combine(dir, name + ".png"));
    }

    [Fact]
    public async Task AddFilterAndRemoveWithoutStarting()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(WindowTests));
        await session.Dispatch(() =>
        {
            var store = new ResumeStore(Path.Combine(root, "pending"));
            var window = new MainWindow(store) { Width = 760, Height = 560 };
            window.Show();
            try
            {
                CheckFrame(window, "empty");
                window.KeyPressQwerty(PhysicalKey.N, OperatingSystem.IsMacOS()
                    ? RawInputModifiers.Meta : RawInputModifiers.Control);
                Assert.True(window.FindControl<Border>("Overlay")!.IsVisible);
                window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                Assert.False(window.FindControl<Border>("Overlay")!.IsVisible);
                Click(window, "Add");
                var link = window.FindControl<TextBox>("Link")!;
                link.Text = "bad input";
                Click(window, "Confirm");
                Assert.True(window.FindControl<TextBlock>("Error")!.IsVisible);
                CheckFrame(window, "form");
                link.Text = "https://example.test/ubuntu.iso";
                window.FindControl<TextBox>("Folder")!.Text = root;
                window.FindControl<TextBox>("Filename")!.Text = "ubuntu.iso";
                window.FindControl<CheckBox>("Immediate")!.IsChecked = false;
                Click(window, "Confirm");
                var pending = Assert.Single(store.Load());
                Assert.False(pending.ShouldAutoResume);
                var rows = window.FindControl<StackPanel>("Rows")!;
                var row = Assert.IsType<TransferRow>(Assert.Single(rows.Children));
                var filters = window.FindControl<WrapPanel>("Filters")!;
                ((Button)filters.Children[4]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(row.IsVisible);
                Click(window, "EmptyAction");
                Assert.True(row.IsVisible);
                Click(row, "Remove");
                CheckFrame(window, "remove");
                Click(window, "Dismiss");
                Assert.Single(store.Load());
                Click(row, "Remove");
                Click(window, "Confirm");
                Assert.Empty(rows.Children);
                Assert.Empty(store.Load());
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task RenderResumeStateAndClearCompletedWithoutDeletingFile()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(WindowTests));
        await session.Dispatch(() =>
        {
            var store = new ResumeStore(Path.Combine(root, "pending"));
            foreach (var name in new[] { "ubuntu-26.04.1-desktop-amd64.iso", "課程講義.pdf", "旅行照片.zip", "demo.mp4" })
            {
                var temp = Path.Combine(root, $"{Guid.NewGuid():N}.part");
                File.WriteAllText(temp, "partial");
                store.Save(new DownloadItem
                {
                    Url = "https://example.test/file", SavePath = root, FileName = name,
                    Status = DownloadStatus.Paused, ManuallyPaused = true, TempFilePath = temp,
                    TotalBytes = 1024L * 1024 * 128, SupportsResume = true,
                    Segments = { new DownloadSegment { Downloaded = 48000000, End = 1024L * 1024 * 128 - 1 } }
                });
            }
            var window = new MainWindow(store);
            window.Show();
            try
            {
                var rows = window.FindControl<StackPanel>("Rows")!.Children.Cast<TransferRow>().ToArray();
                Assert.All(rows, row => Assert.False(row.Active));
                rows[0].Item.Status = DownloadStatus.Downloading;
                rows[2].Item.Status = DownloadStatus.Queued;
                rows[2].Item.DownloadedBytes = rows[2].Item.TotalBytes = 0;
                var completed = rows[3].Item;
                completed.Status = DownloadStatus.Completed;
                completed.DownloadedBytes = completed.TotalBytes;
                File.WriteAllText(completed.FinalFilePath, "finished");
                var filters = window.FindControl<WrapPanel>("Filters")!;
                ((Button)filters.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                CheckFrame(window, "list");
                window.Width = window.MinWidth;
                window.Height = window.MinHeight;
                CheckFrame(window, "compact");
                Assert.True(window.FindControl<Button>("ResumeAll")!.IsVisible);
                Assert.True(window.FindControl<Button>("PauseAll")!.IsVisible);
                ((Button)filters.Children[4]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Click(window, "Clear");
                Assert.Equal("finished", File.ReadAllText(completed.FinalFilePath));
                Assert.Equal(3, window.FindControl<StackPanel>("Rows")!.Children.Count);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(4, false)]
    public async Task RestartResumesOnlyActiveTransfers(int connections, bool manual)
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(WindowTests));
        await using var server = new RangeServer();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var store = new ResumeStore(Path.Combine(root, "pending"));
        store.Save(new DownloadItem
        {
            Url = server.Url, FileName = "test.iso", SavePath = root, Status = DownloadStatus.Connecting,
            ConnectionCount = connections
        });
        await session.Dispatch(async () =>
        {
            var first = new MainWindow(store);
            first.Show();
            var row = Assert.IsType<TransferRow>(Assert.Single(first.FindControl<StackPanel>("Rows")!.Children));
            while (row.Item.DownloadedBytes < connections * 32768L && !row.Running.IsCompleted)
                await Task.Delay(20, timeout.Token);
            Assert.Equal(connections * 32768L, row.Item.DownloadedBytes);
            if (manual) Click(first, "PauseAll");
            first.Close();
            while (first.IsVisible) await Task.Delay(20, timeout.Token);
            var saved = Assert.Single(store.Load());
            Assert.Equal(!manual, saved.ShouldAutoResume);
            Assert.Equal(connections * 32768L, saved.DownloadedBytes);

            server.ResumeWithInterruption();
            var second = new MainWindow(store);
            second.Show();
            try
            {
                var restored = Assert.IsType<TransferRow>(Assert.Single(second.FindControl<StackPanel>("Rows")!.Children));
                if (manual)
                {
                    Assert.False(restored.Active);
                    Assert.Empty(server.ResumedOffsets);
                    Click(second, "ResumeAll");
                }
                await restored.Running.WaitAsync(timeout.Token);
                Assert.True(restored.Item.Status == DownloadStatus.Completed, restored.Item.ErrorMessage);
                Assert.Equal(connections + 1, server.ResumedOffsets.Count);
                foreach (var part in saved.Segments)
                    Assert.Contains((int)part.Start + 32768, server.ResumedOffsets);
                Assert.True(File.ReadAllBytes(restored.Item.FinalFilePath).AsSpan().SequenceEqual(server.Source));
                Assert.Empty(store.Load());
            }
            finally { second.Close(); }
            return true;
        }, timeout.Token);
    }

    public void Dispose() => Directory.Delete(root, true);
}
