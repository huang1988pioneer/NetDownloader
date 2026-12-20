using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace NetDownloader.Tests;

// Local HTTP fixture with deterministic pauses and one interrupted response.
internal sealed class RangeServer : IAsyncDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource shutdown = new();
    private readonly Task serving;
    private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int interrupt;

    public byte[] Source { get; } = new byte[3 * 1024 * 1024 + 17];
    public ConcurrentBag<int> ResumedOffsets { get; } = [];
    public string Url => $"http://{listener.LocalEndpoint}/test.iso";

    public RangeServer()
    {
        new Random(991).NextBytes(Source);
        listener.Start();
        serving = ServeAsync(shutdown.Token);
    }

    public void ResumeWithInterruption()
    {
        interrupt = 1;
        release.TrySetResult();
    }

    private async Task ServeAsync(CancellationToken token)
    {
        var responses = new List<Task>();
        try
        {
            while (!token.IsCancellationRequested)
                responses.Add(RespondAsync(await listener.AcceptTcpClientAsync(token), token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { await Task.WhenAll(responses); }
    }

    private async Task RespondAsync(TcpClient socket, CancellationToken token)
    {
        using var client = socket;
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII);
        try
        {
            string? range = null;
            while (await reader.ReadLineAsync(token) is { Length: > 0 } line)
                if (line.StartsWith("Range: bytes=", StringComparison.OrdinalIgnoreCase))
                    range = line["Range: bytes=".Length..];

            if (range == null) throw new InvalidDataException("Expected Range request");
            var bounds = range.Split('-');
            var start = int.Parse(bounds[0]);
            var end = int.Parse(bounds[1]);
            var length = end - start + 1;
            var header = "HTTP/1.1 206 Partial Content\r\nConnection: close\r\nETag: \"one\"\r\n" +
                         $"Content-Range: bytes {start}-{end}/{Source.Length}\r\nContent-Length: {length}\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(header), token);
            if (length == 1)
            {
                await stream.WriteAsync(Source.AsMemory(start, 1), token);
                return;
            }
            if (!release.Task.IsCompleted)
            {
                await stream.WriteAsync(Source.AsMemory(start, 32768), token);
                await release.Task.WaitAsync(token);
                return;
            }

            ResumedOffsets.Add(start);
            if (Interlocked.Exchange(ref interrupt, 0) == 1) length = 16384;
            await stream.WriteAsync(Source.AsMemory(start, length), token);
        }
        catch (IOException) { /* A paused client closes the connection. */ }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    public async ValueTask DisposeAsync()
    {
        shutdown.Cancel();
        await serving;
        listener.Stop();
        shutdown.Dispose();
    }
}
