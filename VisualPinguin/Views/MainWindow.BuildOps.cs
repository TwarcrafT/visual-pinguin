using System.Diagnostics;
using Avalonia.Threading;
using VisualPinguin.Models;
using VisualPinguin.Services;

namespace VisualPinguin.Views;

public partial class MainWindow
{
    // Build state
    private BuildResult? _lastBuild;
    private CancellationTokenSource? _buildCts;
    private bool _isBuilding;

    // =====================================================================
    // Build / Rebuild / Clean / Restore
    // =====================================================================

    private void CancelBuild()
    {
        if (_buildCts == null || _buildCts.IsCancellationRequested) return;
        try { _buildCts.Cancel(); } catch { }
        SetStatus("Canceling build...");
    }

    private void SetBuildUiBusy(bool busy)
    {
        _isBuilding = busy;
        if (_btnBuild != null) _btnBuild.IsEnabled = !busy;
        if (_btnCancelBuild != null) _btnCancelBuild.IsVisible = busy;
        if (_miCancelBuild != null) _miCancelBuild.IsEnabled = busy;
    }

    private async Task<bool> BuildSolutionAsync(bool rebuild, bool fromDebug = false)
    {
        if (_isBuilding)
        {
            if (!fromDebug) SetStatus("A build is already in progress.");
            return false;
        }
        var solution = _solution;
        if (solution == null || !solution.HasBuildableProject)
        {
            SetStatus("No buildable project is loaded.");
            EnsureBottomVisible();
            SelectBottom(BottomPanel.ErrorList);
            return false;
        }

        if (!fromDebug && !await SaveAllAsync(autoSave: true)) return false;
        if (_activeDoc != null && !_activeDoc.IsStartPage) SaveCurrentBuffer();

        var config = _settings.BuildConfiguration == "Release" ? "Release" : "Debug";
        var action = rebuild ? "Rebuild" : "Build";
        var sw = Stopwatch.StartNew();

        using var cts = new CancellationTokenSource();
        _buildCts = cts;
        SetBuildUiBusy(true);
        _lastBuild = null;
        _errorItems.Clear();
        UpdateErrorList();

        // Fresh Build output per build.
        var header = $"------ {action} started: {solution.Name} ({config}) ------" + Environment.NewLine;
        lock (_outputLock) { _outputBuffers["Build"] = new System.Text.StringBuilder(); }
        AppendOutput("Build", header);
        EnsureBottomVisible();
        SelectBottom(BottomPanel.Output);
        if (_outputChannel != null) _outputChannel.SelectedIndex = 0;
        RefreshOutputBox();
        SetStatus($"{action} {solution.Name} ({config})...");
        if (_statusBuild != null) _statusBuild.Text = $"{action}...";

        // Keep a diagnostic parse fallback in case the service result is empty.
        var parsed = new List<BuildDiagnostic>();
        var gate = new object();

        BuildResult result;
        try
        {
            result = await BuildService.BuildAsync(solution, config, rebuild, line =>
            {
                AppendOutput("Build", line + Environment.NewLine);
                var diag = BuildService.TryParseDiagnostic(line);
                if (diag != null)
                {
                    lock (gate) parsed.Add(diag);
                }
            }, cts.Token);
        }
        catch (Exception ex)
        {
            result = new BuildResult { Success = false, ExitCode = -1, Output = ex.ToString() };
            AppendOutput("Build", ex.Message + Environment.NewLine);
        }
        finally
        {
            _buildCts = null;
            SetBuildUiBusy(false);
        }

        sw.Stop();
        _lastBuild = result;

        var diagnostics = result.Diagnostics.Count > 0 ? result.Diagnostics : parsed;
        _errorItems.Clear();
        _errorItems.AddRange(diagnostics
            .GroupBy(d => $"{d.File}|{d.Line}|{d.Column}|{d.Code}|{d.Message}")
            .Select(g => g.First())
            .OrderByDescending(d => d.Severity == DiagnosticSeverity.Error)
            .ThenBy(d => d.File, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Line));

        UpdateErrorList();

        if (result.Canceled)
        {
            if (_statusBuild != null) _statusBuild.Text = "Build canceled";
            AppendOutput("Build", $"========== {action}: canceled after {sw.Elapsed.TotalSeconds:0.0}s ==========" + Environment.NewLine);
            SetStatus("Build canceled");
            return false;
        }

        var errors = result.ErrorCount > 0 ? result.ErrorCount : _errorItems.Count(d => d.Severity == DiagnosticSeverity.Error);
        var warnings = result.WarningCount > 0 ? result.WarningCount : _errorItems.Count(d => d.Severity == DiagnosticSeverity.Warning);

        if (result.Success)
        {
            AppendOutput("Build", $"========== {action} succeeded: {errors} error(s), {warnings} warning(s), {sw.Elapsed.TotalSeconds:0.0}s ==========" + Environment.NewLine);
            if (_statusBuild != null) _statusBuild.Text = $"{action} succeeded — {errors} errors, {warnings} warnings ({sw.Elapsed.TotalSeconds:0.0}s)";
            SetStatus($"{action} succeeded");
            if (warnings > 0)
            {
                // Keep Output visible so the user sees warnings, but make Error List available.
                SelectBottom(BottomPanel.Output);
            }
            // Refresh fresh output in case the selected channel changed while building.
            RefreshOutputBox();
            return true;
        }

        if (errors == 0 && _errorItems.Count == 0)
        {
            // Process failed without parseable diagnostics; surface a generic error.
            var lastLines = string.Join(" ", (result.Output ?? string.Empty)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .TakeLast(3));
            _errorItems.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "VPBUILD",
                Message = string.IsNullOrWhiteSpace(lastLines) ? $"Build failed with exit code {result.ExitCode}." : lastLines,
            });
            UpdateErrorList();
            errors = 1;
        }

        AppendOutput("Build", $"========== {action} FAILED: {errors} error(s), {warnings} warning(s), {sw.Elapsed.TotalSeconds:0.0}s ==========" + Environment.NewLine);
        if (_statusBuild != null) _statusBuild.Text = $"{action} FAILED — {errors} errors, {warnings} warnings ({sw.Elapsed.TotalSeconds:0.0}s)";
        SetStatus($"{action} failed: {errors} error(s), {warnings} warning(s)");
        RefreshOutputBox();
        SelectBottom(BottomPanel.ErrorList);
        return false;
    }

    private async Task CleanSolutionAsync()
    {
        var solution = _solution;
        if (solution == null || !solution.HasBuildableProject)
        {
            SetStatus("No buildable project is loaded.");
            return;
        }
        if (_isBuilding)
        {
            SetStatus("A build is already in progress.");
            return;
        }
        var config = _settings.BuildConfiguration == "Release" ? "Release" : "Debug";
        using var cts = new CancellationTokenSource();
        _buildCts = cts;
        SetBuildUiBusy(true);
        lock (_outputLock) { _outputBuffers["Build"] = new System.Text.StringBuilder(); }
        AppendOutput("Build", $"------ Clean started: {solution.Name} ({config}) ------" + Environment.NewLine);
        EnsureBottomVisible();
        SelectBottom(BottomPanel.Output);
        if (_outputChannel != null) _outputChannel.SelectedIndex = 0;
        RefreshOutputBox();
        SetStatus($"Cleaning {solution.Name}...");
        if (_statusBuild != null) _statusBuild.Text = "Clean...";
        try
        {
            var result = await BuildService.CleanAsync(solution, config, line => AppendOutput("Build", line + Environment.NewLine), cts.Token);
            AppendOutput("Build", result.Success
                ? $"========== Clean succeeded =========={Environment.NewLine}"
                : $"========== Clean failed (exit code {result.ExitCode}) =========={Environment.NewLine}");
            if (_statusBuild != null) _statusBuild.Text = result.Success ? "Clean succeeded" : "Clean failed";
            SetStatus(result.Success ? "Clean succeeded" : "Clean failed");
            RefreshOutputBox();
        }
        catch (Exception ex)
        {
            AppendOutput("Build", "Clean failed: " + ex.Message + Environment.NewLine);
            SetStatus("Clean failed: " + FirstLine(ex.Message));
        }
        finally
        {
            _buildCts = null;
            SetBuildUiBusy(false);
        }
    }

    private async Task RestorePackagesAsync()
    {
        var solution = _solution;
        if (solution == null || !solution.HasBuildableProject)
        {
            SetStatus("No buildable project is loaded.");
            return;
        }
        if (_isBuilding)
        {
            SetStatus("A build is already in progress.");
            return;
        }
        using var cts = new CancellationTokenSource();
        _buildCts = cts;
        SetBuildUiBusy(true);
        lock (_outputLock) { _outputBuffers["Build"] = new System.Text.StringBuilder(); }
        AppendOutput("Build", $"------ Restore started: {solution.Name} ------" + Environment.NewLine);
        EnsureBottomVisible();
        SelectBottom(BottomPanel.Output);
        if (_outputChannel != null) _outputChannel.SelectedIndex = 0;
        RefreshOutputBox();
        SetStatus("Restoring NuGet packages...");
        if (_statusBuild != null) _statusBuild.Text = "Restore...";
        try
        {
            var result = await BuildService.RestoreAsync(solution, cts.Token);
            var combined = (result.StdOut ?? string.Empty) + (result.StdErr ?? string.Empty);
            foreach (var line in combined.Split('\n'))
            {
                var trimmed = line.TrimEnd('\r');
                if (trimmed.Length > 0) AppendOutput("Build", trimmed + Environment.NewLine);
            }
            AppendOutput("Build", result.ExitCode == 0
                ? $"========== Restore succeeded =========={Environment.NewLine}"
                : $"========== Restore failed (exit code {result.ExitCode}) =========={Environment.NewLine}");
            if (_statusBuild != null) _statusBuild.Text = result.ExitCode == 0 ? "Restore succeeded" : "Restore failed";
            SetStatus(result.ExitCode == 0 ? "Restore succeeded" : "Restore failed");
            RefreshOutputBox();
            if (result.ExitCode == 0)
            {
                RefreshIgnoreState();
                RebuildExplorer(keepSelection: true);
                await ResetCompletionAsync();
            }
        }
        catch (Exception ex)
        {
            AppendOutput("Build", "Restore failed: " + ex.Message + Environment.NewLine);
            SetStatus("Restore failed: " + FirstLine(ex.Message));
        }
        finally
        {
            _buildCts = null;
            SetBuildUiBusy(false);
        }
    }

    // =====================================================================
    // Add Reference dialog / SCP:SL core references
    // =====================================================================

    private async Task ShowAddReferenceDialogAsync(ProjectInfo? project = null)
    {
        project ??= _solution?.PrimaryProject;
        if (project == null || _solution == null)
        {
            await Dialogs.MessageAsync(this, "Add Reference", "Open or create a project first to add references.");
            return;
        }

        var managed = ScpReferenceService.AutoDetectServerManagedFolder(_settings.ServerManagedFolder)
                      ?? (_settings.ServerManagedFolder ?? string.Empty);

        async Task<string?> LocateManagedFolderAsync()
        {
            var picked = await Dialogs.PickFolderAsync(this,
                "Select SCP:SL Managed folder (SCPSL_Data/Managed)",
                ScpReferenceService.IsManagedFolder(managed) ? managed : project.Directory);
            if (string.IsNullOrWhiteSpace(picked)) return null;
            if (!ScpReferenceService.IsManagedFolder(picked))
            {
                var use = await Dialogs.ConfirmAsync(this, "SCP:SL Managed folder",
                    $"Folder does not contain Assembly-CSharp.dll:\n{picked}\n\nUse it anyway?",
                    "Use anyway", "Cancel");
                if (!use) return null;
            }
            managed = picked;
            return picked;
        }

        try
        {
            var dialog = new AddReferenceDialog(project, _solution.Projects, _settings, managed, LocateManagedFolderAsync);
            var added = await dialog.ShowDialog<int>(this);
            if (added > 0)
            {
                if (!string.IsNullOrWhiteSpace(managed))
                {
                    _settings.ServerManagedFolder = managed;
                    SettingsService.Save(_settings);
                }
                ProjectService.ReloadProject(project);
                RefreshIgnoreState();
                RebuildExplorer(keepSelection: true);
                _ = ResetCompletionAsync();
                await RefreshGitAsync();
                AppendOutput("Build", $"Added {added} reference(s) to {project.Name}.{Environment.NewLine}");
                SetStatus($"Added {added} reference(s) to {project.Name}");
            }
        }
        catch (Exception ex)
        {
            await Dialogs.MessageAsync(this, "Add Reference", "Failed to add references:\n" + ex.Message);
        }
    }

    private async Task AddScpCoreRefsAsync(bool exiled)
    {
        var project = _solution?.PrimaryProject;
        if (project == null)
        {
            await Dialogs.MessageAsync(this, exiled ? "SCP:SL Core References (Exiled)" : "SCP:SL Core References (LabAPI)",
                "Open or create a project first.");
            return;
        }

        var managed = ScpReferenceService.AutoDetectServerManagedFolder(_settings.ServerManagedFolder);
        if (managed == null)
        {
            var hint = _settings.ServerManagedFolder ?? project.Directory;
            managed = await Dialogs.PickFolderAsync(this,
                "Select SCP:SL server Managed folder (SCPSL_Data/Managed with Assembly-CSharp.dll)", hint);
            if (string.IsNullOrWhiteSpace(managed)) return;
            if (!ScpReferenceService.IsManagedFolder(managed))
            {
                var use = await Dialogs.ConfirmAsync(this, "SCP:SL Managed folder",
                    $"Folder does not contain Assembly-CSharp.dll:\n{managed}\n\nContinue? Missing DLLs will be skipped.",
                    "Continue", "Cancel");
                if (!use) return;
            }
            _settings.ServerManagedFolder = managed;
            SettingsService.Save(_settings);
        }

        try
        {
            SetStatus($"Adding SCP:SL references ({(exiled ? "Exiled" : "LabAPI")})...");
            var added = await ScpReferenceService.AddCoreReferencesAsync(project, managed, exiled);
            ProjectService.ReloadProject(project);
            _expanded.Add(ProjectRowId(project));
            _expanded.Add(DepsRowId(project));
            _expanded.Add(DepGroupRowId(project, ReferenceKind.Assembly));
            RefreshIgnoreState();
            RebuildExplorer(keepSelection: true);
            _ = ResetCompletionAsync();
            await RefreshGitAsync();
            var total = project.References.Count(r => r.Kind == ReferenceKind.Assembly);
            AppendOutput("Build", $"SCP:SL core references ({(exiled ? "Exiled" : "LabAPI")}): added {added} from {managed}. Assemblies in project: {total}.{Environment.NewLine}");
            SetStatus(added > 0
                ? $"Added {added} SCP:SL reference(s) to {project.Name}"
                : "No new SCP:SL references were added (already present or DLLs missing).");
        }
        catch (Exception ex)
        {
            await Dialogs.MessageAsync(this, "SCP:SL Core References", "Failed to add references:\n" + ex.Message);
        }
    }
}
