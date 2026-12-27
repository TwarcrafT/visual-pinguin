using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using VisualPinguin.Models;

namespace VisualPinguin.Services;

public sealed class DapException : Exception
{
    public DapException(string message) : base(message) { }
}

public sealed record DapOutputEvent(string Category, string Text);
public sealed record DapStoppedEvent(string Reason, int ThreadId, bool AllThreadsStopped);
public sealed record DapBreakpointEvent(int Id, bool Verified, int Line, string? Message);
public sealed record DapModuleEvent(string Name, string Path, string SymbolStatus, string Reason);

/// <summary>
/// Minimal Debug Adapter Protocol client for Samsung's netcoredbg.
/// Supports launch, breakpoints, stepping, call stack, scopes/variables and expression evaluation.
/// </summary>
public sealed class DapClient : IAsyncDisposable
{
    private Process? _process;
    private Stream? _stdin;
    private BufferedStream? _stdout;
    private CancellationTokenSource _cts = new();
    private Task? _readLoop;
    private Task? _stderrLoop;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private TaskCompletionSource<bool>? _initializedTcs;
    private int _sequence;
    private int _terminatedRaised;

    public event Action<DapStoppedEvent>? Stopped;
    public event Action<DapOutputEvent>? OutputReceived;
    public event Action? Terminated;
    public event Action<int>? Exited;
    public event Action<DapBreakpointEvent>? BreakpointChanged;
    public event Action<DapModuleEvent>? ModuleChanged;
    public event Action<string>? Continued;
    public event Action<string>? DebuggerLog;

    public bool IsRunning => _process is { HasExited: false };
    public int? ProcessId { get; private set; }

    public static string? FindNetCoreDbg()
    {
        var env = Environment.GetEnvironmentVariable("NETCOREDBG_PATH");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env))
            return env;

        var exe = OperatingSystem.IsWindows() ? "netcoredbg.exe" : "netcoredbg";
        var local = Path.Combine(AppContext.BaseDirectory, "tools", "netcoredbg", exe);
        if (File.Exists(local)) return local;

        // Development fallback: walk up looking for tools/netcoredbg/netcoredbg.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "tools", "netcoredbg", exe);
            if (File.Exists(candidate)) return candidate;
        }

        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var p in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(p, exe);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    public async Task LaunchAsync(string programPath, string workingDirectory, IEnumerable<string>? programArgs = null, bool stopAtEntry = false, CancellationToken ct = default)
    {
        var dbg = FindNetCoreDbg() ?? throw new FileNotFoundException("netcoredbg was not found in tools/netcoredbg.");
        if (!File.Exists(programPath))
            throw new FileNotFoundException("Built program DLL was not found.", programPath);

        var psi = new ProcessStartInfo
        {
            FileName = dbg,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("--interpreter=vscode");
        psi.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";

        _process = new Process { StartInfo = psi };
        _process.Start();
        ProcessId = _process.Id;
        _stdin = _process.StandardInput.BaseStream;
        _stdout = new BufferedStream(_process.StandardOutput.BaseStream, 64 * 1024);
        _initializedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Exchange(ref _terminatedRaised, 0);

        _readLoop = Task.Run(() => ReadLoopAsync(_stdout, _cts.Token));
        _stderrLoop = Task.Run(() => ReadStderrLoopAsync(_process.StandardError, _cts.Token));

        await SendAsync("initialize", new
        {
            adapterID = "coreclr",
            clientID = "visual-pinguin",
            clientName = "Visual pinguin",
            locale = "en-US",
            linesStartAt1 = true,
            columnsStartAt1 = true,
            pathFormat = "path",
            supportsVariableType = true,
            supportsRunInTerminalRequest = false,
            supportsMemoryReferences = false,
            supportsProgressReporting = false,
        }, ct).ConfigureAwait(false);

        var launchArgs = new Dictionary<string, object?>
        {
            ["program"] = programPath,
            ["args"] = programArgs?.ToArray() ?? Array.Empty<string>(),
            ["cwd"] = workingDirectory,
            ["stopAtEntry"] = stopAtEntry,
            ["env"] = new Dictionary<string, string>(),
        };
        await SendAsync("launch", launchArgs, ct).ConfigureAwait(false);

        // netcoredbg emits the "initialized" event around the launch handshake.
        var completed = await Task.WhenAny(_initializedTcs.Task, Task.Delay(TimeSpan.FromSeconds(10), ct)).ConfigureAwait(false);
        if (completed != _initializedTcs.Task)
            throw new TimeoutException("Debugger did not send the initialized event.");
        await _initializedTcs.Task.ConfigureAwait(false);
    }

    public async Task SetBreakpointsAsync(string sourcePath, IEnumerable<int> lines, CancellationToken ct = default)
    {
        var bpList = lines.Distinct().OrderBy(l => l).Select(l => new { line = l }).ToArray();
        await SendAsync("setBreakpoints", new
        {
            source = new { path = sourcePath, name = Path.GetFileName(sourcePath) },
            breakpoints = bpList,
            lines = bpList.Select(b => b.line).ToArray(),
            sourceModified = false,
        }, ct).ConfigureAwait(false);
    }

    public Task ConfigurationDoneAsync(CancellationToken ct = default) => SendAsync("configurationDone", new { }, ct);

    public async Task<DapStoppedEvent?> WaitForStoppedAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        var tcs = new TaskCompletionSource<DapStoppedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(DapStoppedEvent e) => tcs.TrySetResult(e);
        Stopped += Handler;
        try
        {
            var completed = await Task.WhenAny(tcs.Task, Task.Delay(timeout, ct)).ConfigureAwait(false);
            if (completed != tcs.Task) return null;
            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            Stopped -= Handler;
        }
    }

    public Task<JsonElement> ContinueAsync(int threadId, CancellationToken ct = default) =>
        SendAsync("continue", new { threadId }, ct);

    public Task<JsonElement> PauseAsync(int threadId, CancellationToken ct = default) =>
        SendAsync("pause", new { threadId }, ct);

    public Task<JsonElement> NextAsync(int threadId, CancellationToken ct = default) =>
        SendAsync("next", new { threadId }, ct);

    public Task<JsonElement> StepInAsync(int threadId, CancellationToken ct = default) =>
        SendAsync("stepIn", new { threadId }, ct);

    public Task<JsonElement> StepOutAsync(int threadId, CancellationToken ct = default) =>
        SendAsync("stepOut", new { threadId }, ct);

    public Task<JsonElement> ThreadsAsync(CancellationToken ct = default) =>
        SendAsync("threads", new { }, ct);

    public Task<JsonElement> StackTraceAsync(int threadId, CancellationToken ct = default) =>
        SendAsync("stackTrace", new { threadId, startFrame = 0, levels = 32 }, ct);

    public Task<JsonElement> ScopesAsync(int frameId, CancellationToken ct = default) =>
        SendAsync("scopes", new { frameId }, ct);

    public Task<JsonElement> VariablesAsync(int variablesReference, CancellationToken ct = default) =>
        SendAsync("variables", new { variablesReference }, ct);

    public Task<JsonElement> EvaluateAsync(string expression, int? frameId = null, string context = "watch", CancellationToken ct = default)
    {
        var args = new Dictionary<string, object?> { ["expression"] = expression, ["context"] = context };
        if (frameId.HasValue) args["frameId"] = frameId.Value;
        return SendAsync("evaluate", args, ct);
    }

    public Task<JsonElement> ExceptionInfoAsync(int threadId, CancellationToken ct = default) =>
        SendAsync("exceptionInfo", new { threadId }, ct);

    public async Task SendAsyncNoWait(string command, object? args = null, CancellationToken ct = default)
    {
        await SendCoreAsync(command, args, ct).ConfigureAwait(false);
    }

    private async Task<JsonElement> SendAsync(string command, object? args, CancellationToken ct)
    {
        var (seq, task) = await SendCoreAsync(command, args, ct).ConfigureAwait(false);
        using var reg = ct.Register(() =>
        {
            if (_pending.TryRemove(seq, out var tcs))
                tcs.TrySetCanceled(ct);
        });
        return await task.ConfigureAwait(false);
    }

    private async Task<(int Seq, Task<JsonElement> Task)> SendCoreAsync(string command, object? args, CancellationToken ct)
    {
        if (_process == null || _stdin == null || !_process.HasExited)
        {
            // Process may not have exited yet; the check above only guards against a disposed state.
        }
        if (_stdin == null)
            throw new InvalidOperationException("Debugger is not running.");

        var seq = Interlocked.Increment(ref _sequence);
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[seq] = tcs;

        var message = new Dictionary<string, object?>
        {
            ["seq"] = seq,
            ["type"] = "request",
            ["command"] = command,
            ["arguments"] = args ?? new { },
        };
        var payload = JsonSerializer.SerializeToUtf8Bytes(message);
        var header = Encoding.ASCII.GetBytes($"Content-Length: {payload.Length}\r\n\r\n");

        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _stdin.WriteAsync(header, ct).ConfigureAwait(false);
            await _stdin.WriteAsync(payload, ct).ConfigureAwait(false);
            await _stdin.FlushAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _pending.TryRemove(seq, out _);
            tcs.TrySetException(ex);
        }
        finally
        {
            _writeLock.Release();
        }

        return (seq, tcs.Task);
    }

    private async Task ReadLoopAsync(Stream stream, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var contentLength = -1;
                // Read headers
                while (true)
                {
                    var line = await ReadHeaderLineAsync(stream, ct).ConfigureAwait(false);
                    if (line == null) return;
                    if (line.Length == 0) break;
                    var colon = line.IndexOf(':');
                    if (colon <= 0) continue;
                    var key = line[..colon].Trim();
                    var value = line[(colon + 1)..].Trim();
                    if (key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                        int.TryParse(value, out contentLength);
                }

                if (contentLength < 0) continue;
                var buffer = new byte[contentLength];
                var read = 0;
                while (read < contentLength)
                {
                    var n = await stream.ReadAsync(buffer.AsMemory(read, contentLength - read), ct).ConfigureAwait(false);
                    if (n <= 0) return;
                    read += n;
                }

                JsonElement root;
                try
                {
                    using var doc = JsonDocument.Parse(buffer);
                    root = doc.RootElement.Clone();
                }
                catch
                {
                    continue;
                }

                HandleMessage(root);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception ex)
        {
            DebuggerLog?.Invoke($"DAP read loop ended: {ex.Message}");
            FailPending(ex);
        }
    }

    private static async Task<string?> ReadHeaderLineAsync(Stream stream, CancellationToken ct)
    {
        var bytes = new List<byte>(32);
        var one = new byte[1];
        while (true)
        {
            var n = await stream.ReadAsync(one.AsMemory(0, 1), ct).ConfigureAwait(false);
            if (n == 0) return bytes.Count == 0 ? null : Encoding.ASCII.GetString(bytes.ToArray());
            if (one[0] == (byte)'\n')
            {
                if (bytes.Count > 0 && bytes[^1] == (byte)'\r') bytes.RemoveAt(bytes.Count - 1);
                return Encoding.ASCII.GetString(bytes.ToArray());
            }
            bytes.Add(one[0]);
        }
    }

    private async Task ReadStderrLoopAsync(StreamReader reader, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line == null) break;
                DebuggerLog?.Invoke(line);
            }
        }
        catch
        {
        }
    }

    private void HandleMessage(JsonElement root)
    {
        if (!root.TryGetProperty("type", out var typeProp)) return;
        var type = typeProp.GetString();

        if (type == "response")
        {
            var requestSeq = root.TryGetProperty("request_seq", out var rs) && rs.TryGetInt32(out var s) ? s : 0;
            if (_pending.TryRemove(requestSeq, out var tcs))
            {
                var success = root.TryGetProperty("success", out var sp) && sp.ValueKind == JsonValueKind.True;
                if (success)
                {
                    tcs.TrySetResult(root);
                }
                else
                {
                    var message = root.TryGetProperty("message", out var mp) ? mp.GetString() : null;
                    tcs.TrySetException(new DapException(message ?? "Debugger command failed."));
                }
            }
            return;
        }

        if (type != "event") return;
        var evt = root.TryGetProperty("event", out var ep) ? ep.GetString() ?? string.Empty : string.Empty;
        var body = root.TryGetProperty("body", out var bp) ? bp : default;

        switch (evt)
        {
            case "initialized":
                _initializedTcs?.TrySetResult(true);
                break;
            case "stopped":
                if (body.ValueKind == JsonValueKind.Object)
                {
                    var reason = GetString(body, "reason") ?? "breakpoint";
                    var tid = GetInt(body, "threadId");
                    var all = body.TryGetProperty("allThreadsStopped", out var at) && at.ValueKind == JsonValueKind.True;
                    Stopped?.Invoke(new DapStoppedEvent(reason, tid, all));
                }
                break;
            case "continued":
                Continued?.Invoke(GetString(body, "reason") ?? string.Empty);
                break;
            case "output":
                if (body.ValueKind == JsonValueKind.Object)
                    OutputReceived?.Invoke(new DapOutputEvent(GetString(body, "category") ?? "console", GetString(body, "output") ?? string.Empty));
                break;
            case "breakpoint":
                if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("breakpoint", out var bpe) && bpe.ValueKind == JsonValueKind.Object)
                {
                    BreakpointChanged?.Invoke(new DapBreakpointEvent(
                        GetInt(bpe, "id"),
                        bpe.TryGetProperty("verified", out var v) && v.ValueKind == JsonValueKind.True,
                        GetInt(bpe, "line"),
                        GetString(bpe, "message")));
                }
                break;
            case "module":
                if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("module", out var me) && me.ValueKind == JsonValueKind.Object)
                {
                    ModuleChanged?.Invoke(new DapModuleEvent(
                        GetString(me, "name") ?? string.Empty,
                        GetString(me, "path") ?? string.Empty,
                        GetString(me, "symbolStatus") ?? string.Empty,
                        GetString(body, "reason") ?? string.Empty));
                }
                break;
            case "exited":
                Exited?.Invoke(GetInt(body, "exitCode"));
                break;
            case "terminated":
                if (Interlocked.Exchange(ref _terminatedRaised, 1) == 0)
                    Terminated?.Invoke();
                break;
        }
    }

    private void FailPending(Exception ex)
    {
        foreach (var kv in _pending)
        {
            if (_pending.TryRemove(kv.Key, out var tcs))
                tcs.TrySetException(ex);
        }
    }

    public async Task StopAsync()
    {
        if (_process == null) return;
        if (!_process.HasExited)
        {
            try
            {
                // Ask the debugger to terminate the debuggee, then shut the adapters down.
                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(600));
                await SendAsync("disconnect", new { terminateDebuggee = true }, cts.Token).ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_process != null && !_process.HasExited)
            {
                try { _stdin?.Close(); } catch { }
                if (!_process.WaitForExit(1200))
                {
                    try { _process.Kill(entireProcessTree: true); } catch { }
                }
            }
        }
        catch
        {
        }

        try { _cts.Cancel(); } catch { }
        FailPending(new ObjectDisposedException(nameof(DapClient)));
        try { await (_readLoop ?? Task.CompletedTask).ConfigureAwait(false); } catch { }
        try { await (_stderrLoop ?? Task.CompletedTask).ConfigureAwait(false); } catch { }
        try { _stdin?.Dispose(); } catch { }
        try { _stdout?.Dispose(); } catch { }
        try { _process?.Dispose(); } catch { }
        _process = null;
        _stdin = null;
        _stdout = null;
        _cts.Dispose();
    }

    public static string GetString(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString() ?? string.Empty
            : string.Empty;

    public static int GetInt(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var p) && p.TryGetInt32(out var v) ? v : 0;
}
