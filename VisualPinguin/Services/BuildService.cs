using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using VisualPinguin.Models;

namespace VisualPinguin.Services;

public sealed class BuildResult
{
    public bool Success { get; set; }
    public int ExitCode { get; set; }
    public List<BuildDiagnostic> Diagnostics { get; } = new();
    public string Output { get; set; } = string.Empty;
    public TimeSpan Duration { get; set; }
    public bool Canceled { get; set; }
    public int ErrorCount => Diagnostics.Count(d => d.Severity == DiagnosticSeverity.Error);
    public int WarningCount => Diagnostics.Count(d => d.Severity == DiagnosticSeverity.Warning);
}

public static class BuildService
{
    private static readonly Regex FileDiagnosticRegex = new(
        @"^(?<file>.+?)\((?<line>\d+),(?<col>\d+)(?:,\d+,\d+)?\):\s+(?<sev>error|warning)\s+(?<code>[A-Za-z]+\d+):\s+(?<msg>.*?)(?:\s+\[(?<proj>[^\]]+)\])?\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex GeneralDiagnosticRegex = new(
        @"^(?<file>[^:\r\n]+?)\s*:\s*(?<sev>error|warning)\s+(?<code>[A-Za-z]+\d+):\s+(?<msg>.*?)(?:\s+\[(?<proj>[^\]]+)\])?\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex SummaryRegex = new(
        @"^\s*(?<count>\d+)\s+(?<kind>Warning\(s\)|Error\(s\))\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static readonly string[] DefaultBuildEnvironmentKeys = { "DOTNET_CLI_UI_LANGUAGE", "DOTNET_NOLOGO", "MSBUILDTERMINALLOGGER", "DOTNET_CLI_TELEMETRY_OPTOUT", "NO_COLOR" };

    public static Dictionary<string, string?> CreateEnvironment()
    {
        return new Dictionary<string, string?>
        {
            ["DOTNET_CLI_UI_LANGUAGE"] = "en",
            ["DOTNET_NOLOGO"] = "1",
            ["MSBUILDTERMINALLOGGER"] = "off",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            ["NO_COLOR"] = "1",
            ["TERM"] = "dumb",
        };
    }

    public static BuildDiagnostic? TryParseDiagnostic(string line)
    {
        var trimmed = line.TrimEnd();
        if (trimmed.Length == 0) return null;

        Match m = FileDiagnosticRegex.Match(trimmed);
        if (!m.Success)
            m = GeneralDiagnosticRegex.Match(trimmed);
        if (!m.Success) return null;

        var file = m.Groups["file"].Value.Trim();
        // Ignore things like "MSBuild version ..." or random text containing "error XX".
        var code = m.Groups["code"].Value;
        var sevText = m.Groups["sev"].Value;
        var diag = new BuildDiagnostic
        {
            Severity = sevText.Equals("error", StringComparison.OrdinalIgnoreCase) ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning,
            Code = code,
            Message = m.Groups["msg"].Value.Trim(),
            File = file,
            Project = m.Groups["proj"].Value.Trim(),
        };

        if (m.Groups["line"].Success && int.TryParse(m.Groups["line"].Value, out var lineNo))
        {
            diag.Line = lineNo;
            diag.Column = int.Parse(m.Groups["col"].Value);
        }
        else
        {
            // "Program.cs : error CS..." or "/path/proj.csproj : error NU1101: ..."
            if (!file.Contains(" : ") && (file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                                          || file.EndsWith(".props", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".targets", StringComparison.OrdinalIgnoreCase)
                                          || file.EndsWith(".sln", StringComparison.OrdinalIgnoreCase)))
            {
                diag.File = file;
                diag.Line = 1;
                diag.Column = 1;
            }
            else
            {
                diag.File = string.Empty;
                diag.Line = 0;
                diag.Column = 0;
            }
        }

        return diag;
    }

    public static async Task<BuildResult> BuildAsync(
        SolutionInfo solution,
        string configuration,
        bool rebuild,
        Action<string>? onOutput,
        CancellationToken ct)
    {
        var result = new BuildResult();
        if (!solution.HasBuildableProject)
        {
            result.Success = false;
            result.ExitCode = -1;
            result.Output = "No buildable project is loaded. Open a .sln / .csproj or create a new project first.";
            onOutput?.Invoke(result.Output);
            result.Diagnostics.Add(new BuildDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "VP0001",
                Message = "No buildable project is loaded.",
            });
            return result;
        }

        var target = solution.BuildTarget;
        var args = new List<string>
        {
            "build", target,
            "-c", configuration,
            "--nologo",
            "-v:minimal",
            "-p:GenerateFullPaths=true",
            "-clp:NoSummary",
        };
        if (rebuild)
            args.Add("--no-incremental");

        var info = ProcessRunner.CreateStartInfo("dotnet", args, solution.RootDirectory, CreateEnvironment());
        info.RedirectStandardInput = false;

        var output = new StringBuilder();
        var diagnostics = new List<BuildDiagnostic>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var stopwatch = Stopwatch.StartNew();

        try
        {
            using var process = new Process { StartInfo = info, EnableRaisingEvents = true };
            process.Start();

            async Task PumpAsync(StreamReader reader)
            {
                while (true)
                {
                    var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                    if (line == null) break;
                    lock (output)
                    {
                        output.AppendLine(line);
                    }
                    onOutput?.Invoke(line);
                    var diag = TryParseDiagnostic(line);
                    if (diag != null)
                    {
                        var key = $"{diag.File}|{diag.Line}|{diag.Column}|{diag.Code}|{diag.Message}";
                        lock (diagnostics)
                        {
                            if (seen.Add(key))
                                diagnostics.Add(diag);
                        }
                    }
                }
            }

            var stdoutTask = PumpAsync(process.StandardOutput);
            var stderrTask = PumpAsync(process.StandardError);

            try
            {
                await process.WaitForExitAsync(ct).ConfigureAwait(false);
                await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                result.Canceled = true;
                result.Success = false;
                result.ExitCode = -1;
                result.Output = output.ToString();
                onOutput?.Invoke("Build canceled.");
                return result;
            }

            result.ExitCode = process.ExitCode;
            result.Success = process.ExitCode == 0;
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.ExitCode = -1;
            output.AppendLine(ex.Message);
            onOutput?.Invoke(ex.Message);
            diagnostics.Add(new BuildDiagnostic { Severity = DiagnosticSeverity.Error, Code = "VP0002", Message = ex.Message });
        }

        stopwatch.Stop();
        result.Duration = stopwatch.Elapsed;
        result.Output = output.ToString();
        result.Diagnostics.AddRange(diagnostics
            .OrderByDescending(d => d.Severity == DiagnosticSeverity.Error)
            .ThenBy(d => d.File, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.Line));
        return result;
    }

    public static async Task<BuildResult> CleanAsync(SolutionInfo solution, string configuration, Action<string>? onOutput, CancellationToken ct)
    {
        var result = new BuildResult();
        if (!solution.HasBuildableProject)
        {
            result.Success = false;
            result.Output = "No buildable project is loaded.";
            onOutput?.Invoke(result.Output);
            return result;
        }

        var args = new[]
        {
            "clean", solution.BuildTarget, "-c", configuration, "--nologo", "-v:minimal", "-clp:NoSummary",
        };
        result.Output = string.Empty;
        var sb = new StringBuilder();
        var info = ProcessRunner.CreateStartInfo("dotnet", args, solution.RootDirectory, CreateEnvironment());
        using var process = new Process { StartInfo = info };
        try
        {
            process.Start();
            var stdout = process.StandardOutput.ReadToEndAsync(ct);
            var stderr = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            var text = await stdout + await stderr;
            sb.Append(text);
            foreach (var line in text.Split('\n'))
                onOutput?.Invoke(line.TrimEnd('\r'));
            result.Success = process.ExitCode == 0;
            result.ExitCode = process.ExitCode;
        }
        catch (Exception ex)
        {
            result.Success = false;
            sb.AppendLine(ex.Message);
            onOutput?.Invoke(ex.Message);
        }
        result.Output = sb.ToString();
        await Task.CompletedTask;
        return result;
    }

    public static async Task<ProcessResult> RestoreAsync(SolutionInfo solution, CancellationToken ct = default)
    {
        if (!solution.HasBuildableProject)
            return new ProcessResult(-1, string.Empty, "No project loaded.");
        var args = new[] { "restore", solution.BuildTarget, "--nologo", "-v:quiet" };
        return await ProcessRunner.RunAsync("dotnet", args, solution.RootDirectory, CreateEnvironment(), ct).ConfigureAwait(false);
    }
}
