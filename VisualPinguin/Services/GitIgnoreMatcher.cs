using System.Text;
using System.Text.RegularExpressions;

namespace VisualPinguin.Services;

/// <summary>
/// A .gitignore engine that follows git's pattern rules:
/// comments, blank lines, negation, directory-only rules, anchored rules,
/// '*', '?', character classes, '**' and nested .gitignore files.
/// Ignored files are hidden by Solution Explorer and never staged by the Git panel.
/// </summary>
public sealed class GitIgnoreMatcher
{
    private sealed class Rule
    {
        public required string BaseRel { get; init; }
        public required Regex Regex { get; init; }
        public required bool Negated { get; init; }
        public required bool DirectoryOnly { get; init; }
        public required string Source { get; init; }
        public required int Line { get; init; }
    }

    private readonly string _root;
    private readonly List<Rule> _rules = new();

    private GitIgnoreMatcher(string root)
    {
        _root = string.IsNullOrWhiteSpace(root) ? string.Empty : Path.GetFullPath(root);
    }

    public static GitIgnoreMatcher Load(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return new GitIgnoreMatcher(string.Empty);
        var matcher = new GitIgnoreMatcher(root);

        // Rules from the root .gitignore come first, then nested .gitignore files
        // (parents before children), so that deeper files can override parent rules.
        matcher.LoadIgnoreFile(Path.Combine(matcher._root, ".gitignore"), string.Empty);
        matcher.LoadExcludeFile(Path.Combine(matcher._root, ".git", "info", "exclude"), string.Empty);
        matcher.LoadNested(matcher._root, string.Empty, 0);
        return matcher;
    }

    public static GitIgnoreMatcher LoadForFile(string root, string gitIgnoreRelativePath, string content)
    {
        var matcher = new GitIgnoreMatcher(root);
        var baseRel = Path.GetDirectoryName(gitIgnoreRelativePath)?.Replace('\\', '/') ?? string.Empty;
        matcher.AddRules(content, baseRel, gitIgnoreRelativePath);
        return matcher;
    }

    public bool IsIgnored(string fullPath, bool isDirectory)
    {
        var full = Path.GetFullPath(fullPath);
        var rel = Normalize(Path.GetRelativePath(_root, full));
        if (rel == "." || rel.StartsWith("../", StringComparison.Ordinal) || rel == "..")
            return false;

        if (rel.Equals(".git", StringComparison.Ordinal) || rel.StartsWith(".git/", StringComparison.Ordinal))
            return true;

        // A file cannot be re-included when one of its parent directories is excluded.
        var parts = rel.Split('/');
        var prefix = string.Empty;
        for (var i = 0; i < parts.Length - 1; i++)
        {
            prefix = i == 0 ? parts[i] : prefix + "/" + parts[i];
            if (IsPathIgnoredByRules(prefix, isDirectory: true))
                return true;
        }

        return IsPathIgnoredByRules(rel, isDirectory);
    }

    public bool IsIgnoredRelative(string relativePath, bool isDirectory)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return false;
        return IsIgnored(Path.Combine(_root, relativePath.Replace('/', Path.DirectorySeparatorChar)), isDirectory);
    }

    private bool IsPathIgnoredByRules(string relPath, bool isDirectory)
    {
        var ignored = false;
        foreach (var rule in _rules)
        {
            if (!IsUnderBase(relPath, rule.BaseRel))
                continue;
            if (rule.DirectoryOnly && !isDirectory)
                continue;

            var subPath = rule.BaseRel.Length == 0
                ? relPath
                : relPath.Length == rule.BaseRel.Length ? string.Empty : relPath[(rule.BaseRel.Length + 1)..];

            if (subPath.Length == 0)
                continue;

            if (rule.Regex.IsMatch(subPath))
                ignored = !rule.Negated;
        }
        return ignored;
    }

    private static bool IsUnderBase(string relPath, string baseRel)
    {
        if (baseRel.Length == 0) return true;
        return relPath.Equals(baseRel, StringComparison.Ordinal)
            || relPath.StartsWith(baseRel + "/", StringComparison.Ordinal);
    }

    private void LoadNested(string dir, string baseRel, int depth)
    {
        if (depth > 24) return;

        IEnumerable<string> subDirs;
        try
        {
            subDirs = Directory.EnumerateDirectories(dir);
        }
        catch
        {
            return;
        }

        foreach (var sub in subDirs)
        {
            var name = Path.GetFileName(sub);
            if (name.Equals(".git", StringComparison.OrdinalIgnoreCase)
                || name.Equals("node_modules", StringComparison.OrdinalIgnoreCase)
                || name.Equals("bin", StringComparison.OrdinalIgnoreCase)
                || name.Equals("obj", StringComparison.OrdinalIgnoreCase))
                continue;

            var childRel = baseRel.Length == 0 ? name : baseRel + "/" + name;
            LoadIgnoreFile(Path.Combine(sub, ".gitignore"), childRel);
            LoadNested(sub, childRel, depth + 1);
        }
    }

    private void LoadIgnoreFile(string path, string baseRel)
    {
        try
        {
            if (File.Exists(path))
                AddRules(File.ReadAllText(path), baseRel, baseRel.Length == 0 ? ".gitignore" : baseRel + "/.gitignore");
        }
        catch
        {
        }
    }

    private void LoadExcludeFile(string path, string baseRel)
    {
        try
        {
            if (File.Exists(path))
                AddRules(File.ReadAllText(path), baseRel, ".git/info/exclude");
        }
        catch
        {
        }
    }

    private void AddRules(string content, string baseRel, string source)
    {
        var lines = content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var rule = ParseRule(lines[i], baseRel, source, i + 1);
            if (rule != null)
                _rules.Add(rule);
        }
    }

    private static Rule? ParseRule(string rawLine, string baseRel, string source, int lineNumber)
    {
        var line = StripUnescapedTrailingSpaces(rawLine);
        if (line.Length == 0) return null;

        // A backslash escapes a leading '#' or '!'.
        if (line[0] == '\\' && line.Length > 1 && (line[1] == '#' || line[1] == '!'))
            line = line[1..];
        else if (line[0] == '#')
            return null;

        var negated = false;
        if (line[0] == '!')
        {
            negated = true;
            line = line[1..];
        }

        if (line.Length == 0) return null;

        var directoryOnly = false;
        if (line.EndsWith('/'))
        {
            directoryOnly = true;
            line = line.TrimEnd('/');
            if (line.Length == 0) return null;
        }

        var anchored = false;
        if (line.StartsWith('/'))
        {
            anchored = true;
            line = line.TrimStart('/');
        }

        if (line.Length == 0) return null;
        if (line.Contains('/'))
            anchored = true;

        var pattern = GlobToRegex(line, anchored);
        try
        {
            return new Rule
            {
                BaseRel = baseRel,
                Regex = new Regex(pattern, RegexOptions.Compiled | RegexOptions.CultureInvariant),
                Negated = negated,
                DirectoryOnly = directoryOnly,
                Source = source,
                Line = lineNumber,
            };
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string StripUnescapedTrailingSpaces(string line)
    {
        var end = line.Length;
        while (end > 0 && line[end - 1] == ' ')
        {
            var backslashes = 0;
            for (var i = end - 2; i >= 0 && line[i] == '\\'; i--)
                backslashes++;
            if (backslashes % 2 == 1)
                break;
            end--;
        }
        return line[..end];
    }

    private static string GlobToRegex(string glob, bool anchored)
    {
        var sb = new StringBuilder();
        sb.Append(anchored ? "^" : "^(?:.*/)?");

        var i = 0;
        while (i < glob.Length)
        {
            var c = glob[i];
            switch (c)
            {
                case '*':
                    if (i + 1 < glob.Length && glob[i + 1] == '*')
                    {
                        while (i + 1 < glob.Length && glob[i + 1] == '*')
                            i++;
                        if (i + 1 < glob.Length && glob[i + 1] == '/')
                        {
                            sb.Append("(?:.*/)?");
                            i += 2;
                            continue;
                        }
                        sb.Append(".*");
                    }
                    else
                    {
                        sb.Append("[^/]*");
                    }
                    break;
                case '?':
                    sb.Append("[^/]");
                    break;
                case '[':
                    var close = FindClassEnd(glob, i);
                    if (close < 0)
                    {
                        sb.Append("\\[");
                    }
                    else
                    {
                        var cls = glob.Substring(i + 1, close - i - 1);
                        sb.Append('[');
                        if (cls.Length > 0 && cls[0] == '!')
                        {
                            sb.Append('^');
                            cls = cls[1..];
                        }
                        else if (cls.Length > 0 && cls[0] == '^')
                        {
                            sb.Append("\\^");
                            cls = cls[1..];
                        }
                        // Escape regex-special characters except '-' ranges.
                        foreach (var ch in cls)
                        {
                            if (ch is '\\' or '[' or ']' or '^')
                                sb.Append('\\').Append(ch);
                            else
                                sb.Append(ch);
                        }
                        sb.Append(']');
                        i = close;
                    }
                    break;
                case '\\':
                    if (i + 1 < glob.Length)
                    {
                        i++;
                        sb.Append(Regex.Escape(glob[i].ToString()));
                    }
                    else
                    {
                        sb.Append("\\\\");
                    }
                    break;
                default:
                    sb.Append(Regex.Escape(c.ToString()));
                    break;
            }
            i++;
        }

        sb.Append('$');
        return sb.ToString();
    }

    private static int FindClassEnd(string glob, int openIndex)
    {
        var i = openIndex + 1;
        if (i < glob.Length && (glob[i] == '!' || glob[i] == '^'))
            i++;
        if (i < glob.Length && glob[i] == ']')
            i++;
        for (; i < glob.Length; i++)
        {
            if (glob[i] == '\\')
            {
                i++;
                continue;
            }
            if (glob[i] == '/') return -1; // git classes never match '/'
            if (glob[i] == ']') return i;
        }
        return -1;
    }

    private static string Normalize(string path) => path.Replace('\\', '/');

    /// <summary>Loads ignore rules from .gitignore files under a directory, for diagnostics/tests.</summary>
    public IReadOnlyList<(string Source, int Line, string Pattern)> DebugRules =>
        _rules.Select(r => (r.Source, r.Line, r.Regex.ToString())).ToList();
}
