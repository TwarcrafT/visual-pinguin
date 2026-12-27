using System.Text;
using VisualPinguin.Models;

namespace VisualPinguin.Services;

public sealed class GitSnapshot
{
    public bool IsRepo { get; set; }
    public string RepoRoot { get; set; } = string.Empty;
    public string Branch { get; set; } = string.Empty;
    public List<GitFileStatus> Files { get; } = new();
    public string Error { get; set; } = string.Empty;
    public int StagedCount => Files.Count(f => f.Staged && !f.HasUnstaged);
    public int UnstagedCount => Files.Count(f => f.HasUnstaged || f.Status == "U");
}

public static class GitService
{
    private static Dictionary<string, string?> Env => new()
    {
        ["GIT_TERMINAL_PROMPT"] = "0",
        ["LC_ALL"] = "C",
    };

    private static Task<ProcessResult> RunAsync(IEnumerable<string> args, string cwd, CancellationToken ct = default)
        => ProcessRunner.RunAsync("git", args, cwd, Env, ct);

    public static async Task<GitSnapshot> GetSnapshotAsync(string startDirectory, CancellationToken ct = default)
    {
        var snapshot = new GitSnapshot();
        if (string.IsNullOrWhiteSpace(startDirectory) || !Directory.Exists(startDirectory))
            return snapshot;

        var root = await RunAsync(new[] { "rev-parse", "--show-toplevel" }, startDirectory, ct);
        if (root.ExitCode != 0)
        {
            snapshot.Error = root.StdErr.Trim();
            return snapshot;
        }

        snapshot.IsRepo = true;
        snapshot.RepoRoot = root.StdOut.Trim();

        var branch = await RunAsync(new[] { "symbolic-ref", "--short", "-q", "HEAD" }, snapshot.RepoRoot, ct);
        if (branch.ExitCode == 0 && !string.IsNullOrWhiteSpace(branch.StdOut))
        {
            snapshot.Branch = branch.StdOut.Trim();
        }
        else
        {
            var shortSha = await RunAsync(new[] { "rev-parse", "--short", "HEAD" }, snapshot.RepoRoot, ct);
            snapshot.Branch = shortSha.ExitCode == 0 ? "HEAD " + shortSha.StdOut.Trim() : "main";
        }

        var status = await RunAsync(new[] { "status", "--porcelain=v1", "-z", "--untracked-files=all" }, snapshot.RepoRoot, ct);
        if (status.ExitCode != 0)
        {
            snapshot.Error = status.StdErr.Trim();
            return snapshot;
        }

        ParsePorcelain(status.StdOut, snapshot);
        return snapshot;
    }

    public static void ParsePorcelain(string output, GitSnapshot snapshot)
    {
        var records = output.Split('\0');
        for (var i = 0; i < records.Length; i++)
        {
            var rec = records[i];
            if (rec.Length < 3) continue;
            var x = rec[0];
            var y = rec[1];
            var path = rec[3..];
            // Renames/copies are followed by the original path as a separate NUL record.
            if (x is 'R' or 'C' || y is 'R' or 'C')
                i++;

            var untracked = x == '?' && y == '?';
            var staged = !untracked && x != ' ' && x != '?';
            var unstaged = untracked || (y != ' ' && y != '?');

            string label;
            if (untracked) label = "U";
            else if (unstaged) label = y == '?' ? "U" : y.ToString();
            else label = x.ToString();

            snapshot.Files.Add(new GitFileStatus
            {
                Path = path,
                Status = label,
                Staged = staged && !unstaged,
                HasUnstaged = unstaged,
                OriginalStatus = $"{x}{y}",
            });
        }

        // If a file has both staged and unstaged changes, surface the worktree status
        // and let the per-file button stage the rest.
        snapshot.Files.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));
    }

    public static Task<ProcessResult> StageFileAsync(string repoRoot, string relativePath, CancellationToken ct = default)
        => RunAsync(new[] { "add", "--", relativePath }, repoRoot, ct);

    public static async Task<ProcessResult> UnstageFileAsync(string repoRoot, string relativePath, CancellationToken ct = default)
    {
        var result = await RunAsync(new[] { "reset", "-q", "HEAD", "--", relativePath }, repoRoot, ct);
        if (result.ExitCode == 0) return result;
        // Unborn branch (no initial commit yet): remove the entry from the index.
        return await RunAsync(new[] { "rm", "--cached", "-r", "-q", "--ignore-unmatch", "--", relativePath }, repoRoot, ct);
    }

    public static Task<ProcessResult> StageAllAsync(string repoRoot, CancellationToken ct = default)
        => RunAsync(new[] { "add", "-A" }, repoRoot, ct);

    public static async Task<ProcessResult> UnstageAllAsync(string repoRoot, CancellationToken ct = default)
    {
        var result = await RunAsync(new[] { "reset", "-q" }, repoRoot, ct);
        if (result.ExitCode == 0) return result;
        return await RunAsync(new[] { "rm", "--cached", "-r", "-q", "--ignore-unmatch", "." }, repoRoot, ct);
    }

    public static async Task<ProcessResult> CommitAllAsync(string repoRoot, string message, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(message))
            return new ProcessResult(-1, string.Empty, "Podaj opis commita.");

        var args = new List<string>();
        var name = (await RunAsync(new[] { "config", "user.name" }, repoRoot, ct)).StdOut.Trim();
        var email = (await RunAsync(new[] { "config", "user.email" }, repoRoot, ct)).StdOut.Trim();
        if (string.IsNullOrEmpty(name))
        {
            args.Add("-c");
            args.Add("user.name=Visual pinguin");
        }
        if (string.IsNullOrEmpty(email))
        {
            args.Add("-c");
            args.Add("user.email=visual-pinguin@localhost");
        }

        args.Add("commit");
        args.Add("-m");
        args.Add(message);
        return await RunAsync(args, repoRoot, ct);
    }

    public static async Task<ProcessResult> InitAsync(string directory, CancellationToken ct = default)
    {
        var init = await RunAsync(new[] { "init", "-q" }, directory, ct);
        if (init.ExitCode == 0)
            await RunAsync(new[] { "symbolic-ref", "HEAD", "refs/heads/main" }, directory, ct);
        return init;
    }

    public static async Task<string> GetDiffSummaryAsync(string repoRoot, string relativePath, CancellationToken ct = default)
    {
        var result = await RunAsync(new[] { "diff", "--stat", "--", relativePath }, repoRoot, ct);
        return result.StdOut.Trim();
    }

    public static string GetFileStatusDescription(GitFileStatus file)
    {
        if (file.Status == "U") return "Untracked";
        return file.Status switch
        {
            "M" => "Modified",
            "A" => "Added",
            "D" => "Deleted",
            "R" => "Renamed",
            "C" => "Copied",
            "T" => "Type changed",
            _ => "Changed",
        };
    }
}
