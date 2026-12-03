using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

namespace Aml.MatchEval;

// A stuck synchronous product reader must not prevent measuring the next independent Case.
internal sealed class WorldWorker : IDisposable
{
    private Process? process;

    internal static int Serve()
    {
        Console.InputEncoding = new System.Text.UTF8Encoding(false);
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        Console.WriteLine("ready");
        while (Console.ReadLine() is { } line)
        {
            try
            {
                var files = JsonSerializer.Deserialize<Dictionary<string, string>>(line) ?? throw new InvalidDataException();
                Console.WriteLine(JsonSerializer.Serialize(WorldExport.Evaluate(files)));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine("null");
            }
        }
        return 0;
    }

    internal async Task<Observation[]> EvaluateAsync(Dictionary<string, string> files, CancellationToken token)
    {
        if (process == null)
        {
            var start = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                StandardInputEncoding = new System.Text.UTF8Encoding(false),
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                CreateNoWindow = true
            };
            start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
            start.ArgumentList.Add("--world-worker");
            process = Process.Start(start) ?? throw new IOException("Worker unavailable.");
            try
            {
                if (await process.StandardOutput.ReadLineAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(30), token) != "ready")
                    throw new IOException("Worker unavailable.");
            }
            catch (TimeoutException ex)
            {
                Dispose();
                throw new IOException("Worker startup failed.", ex);
            }
            catch (IOException)
            {
                Dispose();
                throw;
            }
        }
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(5));
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(files).AsMemory(), deadline.Token);
            var line = await process.StandardOutput.ReadLineAsync(deadline.Token);
            return JsonSerializer.Deserialize<Observation[]>(line ?? throw new EndOfStreamException())
                ?? throw new InvalidDataException("Case reader or analyser failed.");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            Dispose();
            throw new TimeoutException("Case exceeded five seconds.");
        }
        catch (IOException)
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (process == null) return;
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }
        finally
        {
            process.Dispose();
            process = null;
        }
    }
}
