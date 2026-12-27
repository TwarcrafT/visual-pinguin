using System.Diagnostics;
using System.Text;

namespace VisualPinguin.Services;

public sealed record ProcessResult(int ExitCode, string StdOut, string StdErr)
{
    public string Combined
    {
        get
        {
            if (string.IsNullOrEmpty(StdErr)) return StdOut;
            if (string.IsNullOrEmpty(StdOut)) return StdErr;
            return StdOut.TrimEnd() + Environment.NewLine + StdErr;
        }
    }
}

public static class ProcessRunner
{
    public static ProcessStartInfo CreateStartInfo(string file, IEnumerable<string> args, string? cwd = null, IDictionary<string, string?>? env = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = file,
            WorkingDirectory = string.IsNullOrWhiteSpace(cwd) ? Environment.CurrentDirectory : cwd,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args)
            psi.ArgumentList.Add(a);
        if (env != null)
        {
            foreach (var kv in env)
                psi.Environment[kv.Key] = kv.Value;
        }
        return psi;
    }

    public static async Task<ProcessResult> RunAsync(string file, IEnumerable<string> args, string? cwd = null,
        IDictionary<string, string?>? env = null, CancellationToken ct = default)
    {
        try
        {
            using var process = new Process { StartInfo = CreateStartInfo(file, args, cwd, env) };
            process.Start();
            try { process.StandardInput.Close(); } catch { }

            var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
            var stderrTask = process.StandardError.ReadToEndAsync(ct);
            try
            {
                await process.WaitForExitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                throw;
            }

            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            return new ProcessResult(process.ExitCode, stdout, stderr);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ProcessResult(-1, string.Empty, ex.Message);
        }
    }

    public static async Task<ProcessResult> GitAsync(string args, string cwd, CancellationToken ct = default)
    {
        // Split simple git command strings while preserving quoted values.
        var parts = SplitArguments(args);
        var env = new Dictionary<string, string?>
        {
            ["GIT_TERMINAL_PROMPT"] = "0",
            ["LC_ALL"] = "C",
        };
        return await RunAsync("git", parts, cwd, env, ct).ConfigureAwait(false);
    }

    public static List<string> SplitArguments(string commandLine)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        var quote = '\0';
        var escaping = false;
        foreach (var c in commandLine)
        {
            if (escaping)
            {
                current.Append(c);
                escaping = false;
                continue;
            }
            if (c == '\\' && quote != '\'')
            {
                escaping = true;
                continue;
            }
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
                else current.Append(c);
                continue;
            }
            if (c is '"' or '\'')
            {
                quote = c;
                continue;
            }
            if (char.IsWhiteSpace(c))
            {
                if (current.Length > 0)
                {
                    result.Add(current.ToString());
                    current.Clear();
                }
                continue;
            }
            current.Append(c);
        }
        if (current.Length > 0) result.Add(current.ToString());
        return result;
    }
}
