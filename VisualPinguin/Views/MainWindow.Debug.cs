using System.Diagnostics;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Threading;
using VisualPinguin.Models;
using VisualPinguin.Services;

namespace VisualPinguin.Views;

public partial class MainWindow
{
    // Debug session state
    private DapClient? _dap;
    private bool _isDebugging;
    private bool _isPaused;
    private bool _isStartingDebug;
    private int _debugEpoch;
    private int _debugThreadId;
    private int? _currentFrameId;
    private string? _debugLocationFile;
    private int? _debugLocationLine;
    private string? _debugProgramDll;
    private string? _debugWorkingDir;

    private static readonly JsonSerializerOptions DebugJson = new() { WriteIndented = false };

    // =====================================================================
    // Breakpoints (persisted in ~/.config/VisualPinguin/breakpoints.json)
    // =====================================================================

    private void LoadBreakpoints()
    {
        try
        {
            var stored = SettingsService.LoadDictionary<List<BreakpointInfo>>(SettingsService.BreakpointsPath);
            if (stored == null) return;
            foreach (var bp in stored)
            {
                if (string.IsNullOrWhiteSpace(bp.File) || bp.Line <= 0) continue;
                if (_breakpoints.Any(b => b.Line == bp.Line && PathsEqual(b.File, bp.File))) continue;
                _breakpoints.Add(new BreakpointInfo { File = bp.File, Line = bp.Line, Enabled = bp.Enabled });
            }
        }
        catch
        {
        }
    }

    private void SaveBreakpoints()
    {
        var copy = _breakpoints.Select(b => new BreakpointInfo { File = b.File, Line = b.Line, Enabled = b.Enabled }).ToList();
        SettingsService.SaveObject(SettingsService.BreakpointsPath, copy);
    }

    private static bool PathsEqual(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        try
        {
            return Path.GetFullPath(a).Equals(Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return a.Equals(b, StringComparison.OrdinalIgnoreCase);
        }
    }

    private IEnumerable<BreakpointInfo> GetBreakpointsForFile(string file) =>
        _breakpoints.Where(b => PathsEqual(b.File, file));

    private void ToggleBreakpointAtCaret()
    {
        if (_activeDoc == null || _activeDoc.IsStartPage)
        {
            SetStatus("Open a source file to toggle a breakpoint.");
            return;
        }
        if (_activeDoc.IsUntitled || string.IsNullOrEmpty(_activeDoc.FilePath))
        {
            SetStatus("Save the file before setting a breakpoint.");
            return;
        }
        ToggleBreakpoint(_activeDoc.FilePath, _codeEditor.CaretLine);
    }

    private void ToggleBreakpoint(string file, int line)
    {
        if (string.IsNullOrWhiteSpace(file) || line <= 0) return;
        file = Path.GetFullPath(file);
        var existing = _breakpoints.FirstOrDefault(b => b.Line == line && PathsEqual(b.File, file));
        if (existing != null)
        {
            _breakpoints.Remove(existing);
            SetStatus($"Breakpoint removed: {Path.GetFileName(file)}:{line}");
        }
        else
        {
            _breakpoints.Add(new BreakpointInfo { File = file, Line = line, Enabled = true });
            SetStatus($"Breakpoint added: {Path.GetFileName(file)}:{line}");
        }
        SaveBreakpoints();
        UpdateEditorBreakpoints();
        RebuildBreakpointsPanel();
        if (_isDebugging && _dap != null) _ = SyncBreakpointsToDebuggerAsync(file);
    }

    /// <summary>Pushes breakpoints to the active debugger session. Pass <paramref name="onlyFile"/> after toggling one file, or null for all.</summary>
    private async Task SyncBreakpointsToDebuggerAsync(string? onlyFile = null)
    {
        var dap = _dap;
        if (dap == null || !_isDebugging) return;
        try
        {
            if (onlyFile != null)
            {
                await SendBreakpointsForFileAsync(dap, onlyFile);
            }
            else
            {
                var files = _breakpoints.Select(b => b.File).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (_debugProgramDll != null)
                {
                    // Nothing to do for files without breakpoints; existing ones were set at launch.
                }
                foreach (var file in files)
                    await SendBreakpointsForFileAsync(dap, file);
            }
        }
        catch (Exception ex)
        {
            AppendDebugConsole("  Failed to update breakpoints: " + ex.Message + Environment.NewLine);
        }
    }

    private async Task SendBreakpointsForFileAsync(DapClient dap, string file)
    {
        var bps = _breakpoints.Where(b => PathsEqual(b.File, file)).ToList();
        var enabledLines = bps.Where(b => b.Enabled).Select(b => b.Line).Distinct().OrderBy(l => l).ToList();
        // netcoredbg reports verification asynchronously via DAP "breakpoint" events,
        // which are handled by OnDapBreakpointChanged (bound through the DapId set here).
        foreach (var bp in bps.Where(b => !b.Enabled))
        {
            bp.DapId = null;
            bp.Verified = false;
        }
        await dap.SetBreakpointsAsync(file, enabledLines);
        RebuildBreakpointsPanel();
    }

    private void UpdateEditorBreakpoints()
    {
        if (_activeDoc == null || _activeDoc.IsStartPage || _activeDoc.IsUntitled) return;
        var bps = GetBreakpointsForFile(_activeDoc.FilePath).Select(b => (b.Line, b.Enabled)).ToList();
        _codeEditor.SetBreakpoints(bps);
    }

    private async Task DeleteAllBreakpointsAsync()
    {
        if (_breakpoints.Count == 0) return;
        var ok = await Dialogs.ConfirmAsync(this, "Delete All Breakpoints", $"Remove all breakpoints ({_breakpoints.Count})?", "Delete All", "Cancel", danger: true);
        if (!ok) return;
        var affectedFiles = _breakpoints.Select(b => b.File).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _breakpoints.Clear();
        SaveBreakpoints();
        RebuildBreakpointsPanel();
        UpdateEditorBreakpoints();
        if (_isDebugging && _dap != null)
        {
            foreach (var file in affectedFiles)
                await SyncBreakpointsToDebuggerAsync(file);
        }
        SetStatus("All breakpoints removed");
    }

    // =====================================================================
    // Debug UI state
    // =====================================================================

    private void UpdateDebugUiState()
    {
        if (_btnStart == null) return;
        var running = _isDebugging || _isStartingDebug;
        _startLabel.Text = _isPaused ? "Continue" : "Start";
        _btnStart.IsEnabled = !_isStartingDebug && !(running && !_isPaused);
        ToolTip.SetTip(_btnStart, _isPaused ? "Continue Debugging (F5)" : "Start Debugging (F5)");
        _btnPause.IsEnabled = _isDebugging && !_isPaused;
        _btnStop.IsEnabled = _isStartingDebug || _isDebugging;
        _btnRestart.IsEnabled = !_isStartingDebug;
        _btnStepOver.IsEnabled = _isPaused;
        _btnStepInto.IsEnabled = _isPaused;
        _btnStepOut.IsEnabled = _isPaused;
    }

    private static JsonElement DapBody(JsonElement response) =>
        response.ValueKind == JsonValueKind.Object && response.TryGetProperty("body", out var body) ? body : default;

    private void ClearDebugLocation()
    {
        _debugLocationFile = null;
        _debugLocationLine = null;
        if (_codeEditor != null && _codeEditor.HasDocument) _codeEditor.SetDebugLine(null);
        if (_activeDoc != null && !_activeDoc.IsStartPage && !_activeDoc.IsUntitled)
            _codeEditor?.SetBreakpoints(GetBreakpointsForFile(_activeDoc.FilePath).Select(b => (b.Line, b.Enabled)));
    }

    private void ClearExecutionViews()
    {
        _currentFrameId = null;
        if (_callStackList != null)
        {
            _suppressFrameSelection = true;
            _callStackItems.Clear();
            _callStackList.SelectedItem = null;
            _suppressFrameSelection = false;
            if (_callStackEmpty != null) _callStackEmpty.IsVisible = true;
        }
        ClearLocals();
        foreach (var w in _watchItems) { w.Value = string.Empty; w.Type = string.Empty; }
        RebuildWatchView();
    }

    // =====================================================================
    // Start / continue / step / stop
    // =====================================================================

    private async Task StartOrContinueDebuggingAsync()
    {
        if (_isStartingDebug) return;
        if (_isDebugging || _dap != null)
        {
            if (_isPaused)
                await ContinueDebugAsync();
            else
                SetStatus("Debugger is already running. Pause or stop it first.");
            return;
        }

        var project = _solution?.PrimaryProject;
        if (project == null)
        {
            await Dialogs.MessageAsync(this, "Debug", "Open or create a project to start debugging (F5).");
            return;
        }
        if (!await SaveAllAsync(autoSave: true)) return;

        _isStartingDebug = true;
        UpdateDebugUiState();
        try
        {
            if (!project.IsConsoleApp || !project.IsNetCoreApp)
            {
                // .NET Framework libraries run inside a host app: F5 builds and copies the DLL to the deploy folder.
                await BuildAndDeployAsync(project);
                return;
            }
            await StartDotNetDebuggingAsync(project);
        }
        catch (Exception ex)
        {
            AppendOutput("Debug", "Debug start failed: " + ex + Environment.NewLine);
            AppendDebugConsole("Debug start failed: " + ex.Message + Environment.NewLine);
            SetStatus("Debug start failed");
            await CleanupDebugSessionAsync(stoppedByUser: true, expectedEpoch: null);
            await Dialogs.MessageAsync(this, "Debug", "Failed to start the debugger:\n" + ex.Message);
        }
        finally
        {
            _isStartingDebug = false;
            UpdateDebugUiState();
        }
    }

    private async Task StartDotNetDebuggingAsync(ProjectInfo project)
    {
        var config = _settings.BuildConfiguration == "Release" ? "Release" : "Debug";
        AppendOutput("Debug", $"------ Debug started: {project.Name} ({project.TargetFramework}) ------{Environment.NewLine}");
        SetStatus($"Building {project.Name}...");

        var ok = await BuildSolutionAsync(false, fromDebug: true);
        if (!ok)
        {
            SetStatus("Build failed — debugger not started");
            AppendDebugConsole("Build failed. Fix the errors in the Error List and press F5 again." + Environment.NewLine);
            EnsureBottomVisible();
            SelectBottom(BottomPanel.ErrorList);
            return;
        }

        var dll = project.OutputDllPath(config);
        if (!File.Exists(dll))
            throw new FileNotFoundException("Built program DLL was not found.", dll);

        var netcoredbg = DapClient.FindNetCoreDbg();
        if (netcoredbg == null)
            throw new FileNotFoundException("netcoredbg was not found. Expected: tools/netcoredbg/netcoredbg (or set NETCOREDBG_PATH).");

        var epoch = ++_debugEpoch;
        var dap = new DapClient();
        _dap = dap;
        _isDebugging = true;
        _isPaused = false;
        _debugThreadId = 0;
        _currentFrameId = null;
        _debugProgramDll = dll;
        _debugWorkingDir = project.Directory;
        ClearExecutionViews();
        ClearDebugLocation();

        dap.Stopped += e =>
        {
            if (epoch != _debugEpoch) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (epoch != _debugEpoch) return;
                _ = HandleStoppedAsync(e);
            });
        };
        dap.OutputReceived += e =>
        {
            if (epoch != _debugEpoch) return;
            var text = e.Text ?? string.Empty;
            if (text.Length == 0) return;
            AppendOutput("Debug", text);
            var category = e.Category ?? "console";
            if (category is "stdout" or "stderr" or "console" or "important")
                AppendDebugConsole(text);
        };
        dap.Terminated += () =>
        {
            if (epoch != _debugEpoch) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (epoch != _debugEpoch) return;
                AppendDebugConsole("Debuggee terminated." + Environment.NewLine);
                _ = CleanupDebugSessionAsync(stoppedByUser: false, expectedEpoch: epoch);
            });
        };
        dap.Exited += code =>
        {
            if (epoch != _debugEpoch) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (epoch != _debugEpoch) return;
                AppendOutput("Debug", $"Process exited with code {code}.{Environment.NewLine}");
                AppendDebugConsole($"Process exited with code {code}.{Environment.NewLine}");
            });
        };
        dap.BreakpointChanged += e =>
        {
            if (epoch != _debugEpoch) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (epoch != _debugEpoch) return;
                OnDapBreakpointChanged(e);
            });
        };
        dap.DebuggerLog += msg =>
        {
            if (epoch != _debugEpoch) return;
            if (string.IsNullOrWhiteSpace(msg)) return;
            AppendOutput("Debug", "[netcoredbg] " + msg + Environment.NewLine);
        };

        UpdateDebugUiState();
        AppendDebugConsole($"Launching {Path.GetFileName(dll)} with netcoredbg..." + Environment.NewLine);
        SetStatus("Starting debugger...");

        await dap.LaunchAsync(dll, project.Directory);

        // Send breakpoints for every file that has at least one enabled breakpoint.
        var files = _breakpoints.Where(b => b.Enabled).Select(b => b.File).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var file in files)
            await SendBreakpointsForFileAsync(dap, file);

        await dap.ConfigurationDoneAsync();

        AppendOutput("Debug", $"Debugger attached (PID {dap.ProcessId}). Breakpoints: {_breakpoints.Count(b => b.Enabled)}.{Environment.NewLine}");
        SetStatus("Debugging");
        if (_debugLocationFile == null && !_isPaused)
            AppendDebugConsole("Program is running. Oczekiwanie na breakpoint (F9 w edytorze) lub Pause." + Environment.NewLine);
    }

    private void OnDapBreakpointChanged(DapBreakpointEvent e)
    {
        var bp = _breakpoints.FirstOrDefault(b => b.DapId == e.Id);
        if (bp == null)
        {
            bp = _breakpoints.FirstOrDefault(b => b.Line == e.Line && b.Verified != e.Verified && b.Enabled);
        }
        if (bp == null) return;
        if (e.Id > 0) bp.DapId = e.Id;
        bp.Verified = e.Verified;
        if (!string.IsNullOrEmpty(e.Message))
            AppendOutput("Debug", $"Breakpoint {Path.GetFileName(bp.File)}:{bp.Line}: {e.Message}{Environment.NewLine}");
        RebuildBreakpointsPanel();
    }

    private async Task HandleStoppedAsync(DapStoppedEvent e)
    {
        var dap = _dap;
        if (dap == null || !_isDebugging) return;
        _isPaused = true;
        _debugThreadId = e.ThreadId > 0 ? e.ThreadId : _debugThreadId;
        SetStatus($"Debugger paused ({e.Reason}) — thread {_debugThreadId}");
        AppendDebugConsole($"Stopped ({e.Reason}) on thread {_debugThreadId}." + Environment.NewLine);
        UpdateDebugUiState();

        try
        {
            if (_debugThreadId <= 0)
            {
                var threads = await dap.ThreadsAsync();
                var body = DapBody(threads);
                if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("threads", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var t in arr.EnumerateArray())
                    {
                        _debugThreadId = DapClient.GetInt(t, "id");
                        if (_debugThreadId > 0) break;
                    }
                }
            }
            await RefreshStackTraceAsync();
        }
        catch (Exception ex)
        {
            AppendDebugConsole("  Failed to refresh debug state: " + ex.Message + Environment.NewLine);
        }

        EnsureBottomVisible();
        SelectBottom(BottomPanel.Locals);
    }

    private async Task RefreshStackTraceAsync()
    {
        var dap = _dap;
        if (dap == null || !_isPaused) return;
        var response = await dap.StackTraceAsync(_debugThreadId);
        var body = DapBody(response);
        var frames = new List<CallStackFrame>();
        if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("stackFrames", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in arr.EnumerateArray())
            {
                frames.Add(new CallStackFrame
                {
                    Id = DapClient.GetInt(f, "id"),
                    Name = DapClient.GetString(f, "name"),
                    File = DapClient.GetString(f, "source") is { Length: > 0 } ? DapClient.GetString(f, "source") : ReadSourcePath(f),
                    Line = DapClient.GetInt(f, "line"),
                    Column = DapClient.GetInt(f, "column"),
                });
            }
        }

        _callStackItems.Clear();
        foreach (var f in frames) _callStackItems.Add(f);
        _callStackEmpty.IsVisible = frames.Count == 0;

        _suppressFrameSelection = true;
        _callStackList.ItemsSource = null;
        _callStackList.ItemsSource = _callStackItems;
        _callStackList.SelectedIndex = frames.Count > 0 ? 0 : -1;
        _suppressFrameSelection = false;

        if (frames.Count > 0)
        {
            _currentFrameId = frames[0].Id;
            await ApplyFrameLocationAsync(frames[0]);
        }
        else
        {
            _currentFrameId = null;
            ClearDebugLocation();
        }

        await RefreshLocalsAsync();
        await RefreshWatchesAsync();
    }

    /// <summary>DAP stack frames carry the source path in body.stackFrames[i].source.path.</summary>
    private static string ReadSourcePath(JsonElement frame)
    {
        if (frame.ValueKind == JsonValueKind.Object && frame.TryGetProperty("source", out var src) && src.ValueKind == JsonValueKind.Object)
            return DapClient.GetString(src, "path");
        return string.Empty;
    }

    private async Task ApplyFrameLocationAsync(CallStackFrame frame)
    {
        _debugLocationFile = string.IsNullOrEmpty(frame.File) ? null : frame.File;
        _debugLocationLine = frame.Line > 0 ? frame.Line : null;
        if (string.IsNullOrEmpty(frame.File))
        {
            if (_codeEditor.HasDocument) _codeEditor.SetDebugLine(null);
            return;
        }
        try
        {
            var path = frame.File;
            if (!File.Exists(path)) return;
            await OpenFileAsync(path, frame.Line > 0 ? frame.Line : null, frame.Column > 0 ? frame.Column : null);
            if (_codeEditor.HasDocument && PathsEqual(_codeEditor.FilePath, path))
                _codeEditor.SetDebugLine(frame.Line > 0 ? frame.Line : null);
        }
        catch (Exception ex)
        {
            AppendOutput("Debug", "Cannot show source location: " + ex.Message + Environment.NewLine);
        }
    }

    private async Task RefreshFrameScopedAsync()
    {
        if (_dap == null || !_isPaused || _currentFrameId == null) return;
        await RefreshLocalsAsync();
        await RefreshWatchesAsync();
    }

    private async Task ContinueDebugAsync()
    {
        var dap = _dap;
        if (dap == null || !_isDebugging) return;
        if (!_isPaused)
        {
            SetStatus("Debugger is not paused.");
            return;
        }
        try
        {
            var threadId = _debugThreadId > 0 ? _debugThreadId : 1;
            await dap.ContinueAsync(threadId);
            _isPaused = false;
            AppendOutput("Debug", $"Continuing thread {threadId}..." + Environment.NewLine);
            ClearDebugLocation();
            ClearExecutionViews();
            UpdateDebugUiState();
            SetStatus("Running...");
        }
        catch (Exception ex)
        {
            AppendDebugConsole("  Continue failed: " + ex.Message + Environment.NewLine);
        }
    }

    private async Task PauseDebugAsync()
    {
        var dap = _dap;
        if (dap == null || !_isDebugging) return;
        if (_isPaused) return;
        try
        {
            var threadId = _debugThreadId;
            if (threadId <= 0)
            {
                var threads = await dap.ThreadsAsync();
                var body = DapBody(threads);
                if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("threads", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var t in arr.EnumerateArray())
                    {
                        threadId = DapClient.GetInt(t, "id");
                        if (threadId > 0) break;
                    }
                }
            }
            if (threadId <= 0) threadId = 1;
            _debugThreadId = threadId;
            await dap.PauseAsync(threadId);
            SetStatus("Pausing...");
        }
        catch (Exception ex)
        {
            AppendDebugConsole("  Pause failed: " + ex.Message + Environment.NewLine);
            SetStatus("Pause failed: " + FirstLine(ex.Message));
        }
    }

    private async Task StepOverAsync() => await StepAsync("Step Over", dap => dap.NextAsync(_debugThreadId));
    private async Task StepIntoAsync() => await StepAsync("Step Into", dap => dap.StepInAsync(_debugThreadId));
    private async Task StepOutAsync() => await StepAsync("Step Out", dap => dap.StepOutAsync(_debugThreadId));

    private async Task StepAsync(string label, Func<DapClient, Task<JsonElement>> command)
    {
        var dap = _dap;
        if (dap == null || !_isDebugging)
        {
            SetStatus($"{label}: debugger is not running.");
            return;
        }
        if (!_isPaused)
        {
            SetStatus($"{label}: debugger is not paused.");
            return;
        }
        try
        {
            _isPaused = false;
            UpdateDebugUiState();
            ClearDebugLocation();
            ClearExecutionViews();
            SetStatus(label + "...");
            await command(dap);
        }
        catch (Exception ex)
        {
            _isPaused = true;
            UpdateDebugUiState();
            AppendDebugConsole($"  {label} failed: {ex.Message}{Environment.NewLine}");
            SetStatus($"{label} failed: {FirstLine(ex.Message)}");
        }
    }

    private async Task StopDebuggingAsync()
    {
        var dap = _dap;
        if (dap == null && !_isDebugging && !_isStartingDebug)
        {
            SetStatus("Debugger is not running.");
            return;
        }
        try
        {
            if (dap != null && dap.IsRunning)
                await dap.StopAsync();
        }
        catch
        {
        }
        await CleanupDebugSessionAsync(stoppedByUser: true, expectedEpoch: null);
        AppendDebugConsole("Debugging stopped." + Environment.NewLine);
        SetStatus("Debugging stopped");
    }

    private async Task CleanupDebugSessionAsync(bool stoppedByUser, int? expectedEpoch)
    {
        if (expectedEpoch != null && expectedEpoch.Value != _debugEpoch) return;
        var dap = _dap;
        _dap = null;
        _debugEpoch++;
        _isDebugging = false;
        _isPaused = false;
        _isStartingDebug = false;
        _debugThreadId = 0;
        _currentFrameId = null;
        ClearExecutionViews();
        ClearDebugLocation();
        UpdateDebugUiState();
        if (dap != null)
        {
            try { await dap.DisposeAsync(); } catch { }
        }
        if (stoppedByUser)
            SetStatus("Debugging stopped");
        else
            SetStatus("Debug session ended");
    }

    private async Task RestartDebuggingAsync()
    {
        if (_isStartingDebug) return;
        var project = _solution?.PrimaryProject;
        if (project == null)
        {
            await Dialogs.MessageAsync(this, "Debug", "Open or create a project to start debugging (F5).");
            return;
        }
        var wasDebugging = _isDebugging || _dap != null;
        if (wasDebugging)
        {
            await StopDebuggingAsync();
            await Task.Delay(150);
        }
        await StartOrContinueDebuggingAsync();
    }

    private async Task StartWithoutDebuggingAsync()
    {
        var project = _solution?.PrimaryProject;
        if (project == null)
        {
            await Dialogs.MessageAsync(this, "Start Without Debugging", "Open or create a project to run it (Ctrl+F5).");
            return;
        }
        if (!await SaveAllAsync(autoSave: true)) return;

        if (!project.IsConsoleApp || !project.IsNetCoreApp)
        {
            await BuildAndDeployAsync(project);
            return;
        }
        if (_isDebugging)
        {
            SetStatus("Stop the debugger (Shift+F5) before running without debugging.");
            return;
        }

        var config = _settings.BuildConfiguration == "Release" ? "Release" : "Debug";
        AppendOutput("Debug", $"------ Run without debugging: {project.Name} ------{Environment.NewLine}");
        SetStatus($"Building {project.Name}...");
        var ok = await BuildSolutionAsync(false, fromDebug: true);
        if (!ok)
        {
            SetStatus("Build failed — program not started");
            EnsureBottomVisible();
            SelectBottom(BottomPanel.ErrorList);
            return;
        }
        var dll = project.OutputDllPath(config);
        if (!File.Exists(dll))
        {
            await Dialogs.MessageAsync(this, "Run", "Built DLL was not found:\n" + dll);
            return;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "dotnet",
                WorkingDirectory = project.Directory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add(dll);
            psi.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
            var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
            AppendOutput("Debug", $"$ dotnet \"{Path.GetFileName(dll)}\"{Environment.NewLine}");
            AppendDebugConsole($"> Running {project.Name} without debugging..." + Environment.NewLine);
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data == null) return;
                AppendOutput("Debug", e.Data + Environment.NewLine);
                AppendDebugConsole(e.Data + Environment.NewLine);
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data == null) return;
                AppendOutput("Debug", e.Data + Environment.NewLine);
                AppendDebugConsole("[stderr] " + e.Data + Environment.NewLine);
            };
            process.Exited += (_, _) =>
            {
                var code = 0;
                try { code = process.ExitCode; } catch { }
                AppendOutput("Debug", $"[process exited with code {code}]{Environment.NewLine}");
                AppendDebugConsole($"[process exited with code {code}]{Environment.NewLine}");
                try { process.Dispose(); } catch { }
            };
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            EnsureBottomVisible();
            SelectBottom(BottomPanel.DebugConsole);
            SetStatus($"Running {project.Name} (PID {process.Id}, no debugger)");
            await Task.CompletedTask;
        }
        catch (Exception ex)
        {
            AppendOutput("Debug", "Failed to start process: " + ex.Message + Environment.NewLine);
            await Dialogs.MessageAsync(this, "Run", "Failed to start the program:\n" + ex.Message);
        }
    }

    // =====================================================================
    // .NET Framework library build + deploy
    // =====================================================================

    private string? GetDeployFolder(ProjectInfo project)
    {
        return _settings.ProjectDeployFolders.TryGetValue(project.CsprojPath, out var folder) && !string.IsNullOrWhiteSpace(folder)
            ? folder
            : null;
    }

    private async Task<string?> GetOrPromptDeployFolderAsync(ProjectInfo project)
    {
        var existing = GetDeployFolder(project);
        if (!string.IsNullOrWhiteSpace(existing) && Directory.Exists(existing)) return existing;

        var exiled = project.HasPackage("ExMod.Exiled") || project.Name.Contains("exiled", StringComparison.OrdinalIgnoreCase);
        var guess = ScpReferenceService.GuessDeployFolder(exiled);
        if (!string.IsNullOrWhiteSpace(guess))
        {
            _settings.ProjectDeployFolders[project.CsprojPath] = guess!;
            SettingsService.Save(_settings);
            return guess;
        }

        var picked = await Dialogs.PickFolderAsync(this, "Select deploy folder (where the built DLL should be copied)", project.Directory);
        if (string.IsNullOrWhiteSpace(picked)) return null;
        _settings.ProjectDeployFolders[project.CsprojPath] = picked;
        SettingsService.Save(_settings);
        UpdatePropertiesPanel(_selectedTreeRow?.Tag, _selectedTreeRow);
        return picked;
    }

    private async Task SetDeployFolderAsync(ProjectInfo? project = null)
    {
        project ??= _solution?.PrimaryProject;
        if (project == null)
        {
            await Dialogs.MessageAsync(this, "Plugin Deploy Folder", "Open or create a project first.");
            return;
        }
        var exiled = project.HasPackage("ExMod.Exiled") || project.Name.Contains("exiled", StringComparison.OrdinalIgnoreCase);
        var start = GetDeployFolder(project) ?? ScpReferenceService.GuessDeployFolder(exiled) ?? project.Directory;
        var picked = await Dialogs.PickFolderAsync(this, $"Select plugin deploy folder for {project.Name}", start);
        if (string.IsNullOrWhiteSpace(picked)) return;
        _settings.ProjectDeployFolders[project.CsprojPath] = picked;
        SettingsService.Save(_settings);
        AppendOutput("Deploy", $"Deploy folder for {project.Name}: {picked}{Environment.NewLine}");
        SetStatus($"Deploy folder set: {ShortenPath(picked)}");
        UpdatePropertiesPanel(_selectedTreeRow?.Tag, _selectedTreeRow);
    }

    private async Task BuildAndDeployAsync(ProjectInfo project)
    {
        var config = _settings.BuildConfiguration == "Release" ? "Release" : "Debug";
        AppendOutput("Deploy", $"------ Deploy plugin: {project.Name} ({project.TargetFramework}) ------{Environment.NewLine}");
        SetStatus($"Building {project.Name}...");

        var ok = await BuildSolutionAsync(false, fromDebug: true);
        if (!ok)
        {
            SetStatus("Build failed — plugin not deployed");
            AppendOutput("Deploy", "Build failed. Deploy aborted — fix the errors in Error List." + Environment.NewLine);
            EnsureBottomVisible();
            SelectBottom(BottomPanel.ErrorList);
            return;
        }

        var dll = project.OutputDllPath(config);
        if (!File.Exists(dll))
        {
            await Dialogs.MessageAsync(this, "Deploy", "Build succeeded, but the DLL file was not found:\n" + dll);
            return;
        }

        var deploy = await GetOrPromptDeployFolderAsync(project);
        if (string.IsNullOrWhiteSpace(deploy))
        {
            AppendOutput("Deploy", "Deploy anulowany — nie wybrano folderu pluginu." + Environment.NewLine);
            SetStatus("Deploy canceled");
            return;
        }

        try
        {
            Directory.CreateDirectory(deploy);
            var target = Path.Combine(deploy, Path.GetFileName(dll));
            File.Copy(dll, target, overwrite: true);
            AppendOutput("Deploy", $"[{DateTime.Now:HH:mm:ss}] Copied {Path.GetFileName(dll)} → {target}{Environment.NewLine}");
            var pdb = Path.ChangeExtension(dll, ".pdb");
            if (File.Exists(pdb))
            {
                File.Copy(pdb, Path.Combine(deploy, Path.GetFileName(pdb)), overwrite: true);
                AppendOutput("Deploy", $"[{DateTime.Now:HH:mm:ss}] Copied {Path.GetFileName(pdb)} (debug symbols) → {deploy}{Environment.NewLine}");
            }
            if (project.References.Any(r => r.Kind == ReferenceKind.Assembly))
            {
                var deps = project.OutputDllPath(config);
                AppendOutput("Deploy", "DLL references (HintPath) are not copied — target runtimes provide their own assemblies." + Environment.NewLine);
            }
            AppendOutput("Deploy", "Note: .NET Framework 4.8 libraries run inside a host application and cannot be stepped through from this IDE." + Environment.NewLine);
            AppendOutput("Deploy", "The Visual pinguin debugger (breakpoints, Step, Locals, Watch, Call Stack) supports .NET 8 applications (Console App template)." + Environment.NewLine);
            AppendOutput("Deploy", "To load the library, restart the host application or use its reload command." + Environment.NewLine);
            AppendOutput("Deploy", $"DLL: {dll}{Environment.NewLine}Deploy: {target}{Environment.NewLine}");
            AppendDebugConsole($"[deploy] {project.Name} → {target}" + Environment.NewLine);
            SetStatus($"Deployed {project.Name} → {ShortenPath(deploy)}");
        }
        catch (Exception ex)
        {
            AppendOutput("Deploy", "Deploy failed: " + ex.Message + Environment.NewLine);
            SetStatus("Deploy failed: " + ex.Message);
            await Dialogs.MessageAsync(this, "Deploy", $"Failed to copy the output to:\n{deploy}\n\n{ex.Message}");
        }

        EnsureBottomVisible();
        SelectBottom(BottomPanel.Output);
        _outputChannel.SelectedIndex = 3;
        RefreshOutputBox();
    }
}
