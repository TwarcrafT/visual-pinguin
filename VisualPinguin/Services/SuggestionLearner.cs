using System.Text.RegularExpressions;

namespace VisualPinguin.Services;

/// <summary>
/// A tiny, fully local "learning" suggestion engine. It does not use any AI service:
/// it remembers identifiers the user accepted or typed and boosts them in the completion list.
/// </summary>
public sealed class SuggestionLearner
{
    public sealed class LearningFile
    {
        public Dictionary<string, Dictionary<string, int>> Projects { get; set; } = new();
    }

    private static readonly Regex IdentifierRegex = new(@"[A-Za-z_][A-Za-z0-9_]*", RegexOptions.Compiled);
    private static readonly object FileLock = new();
    private static LearningFile? _file;

    private readonly string _projectKey;
    private Dictionary<string, int> _scores;
    private const int MaxEntriesPerProject = 900;

    public SuggestionLearner(string projectKey)
    {
        _projectKey = projectKey;
        lock (FileLock)
        {
            _file ??= SettingsService.LoadDictionary<LearningFile>(SettingsService.LearningPath);
            _file!.Projects ??= new();
            if (!_file.Projects.TryGetValue(projectKey, out var scores))
            {
                scores = new Dictionary<string, int>(StringComparer.Ordinal);
                _file.Projects[projectKey] = scores;
            }
            _scores = scores;
        }
    }

    public int Count
    {
        get { lock (FileLock) return _scores.Count; }
    }

    public int GetScore(string word)
    {
        lock (FileLock)
            return _scores.TryGetValue(word, out var score) ? score : 0;
    }

    public void RecordAcceptance(string word, int weight = 3)
    {
        word = Sanitize(word);
        if (word.Length < 2) return;
        lock (FileLock)
        {
            _scores[word] = Math.Min(9999, (_scores.TryGetValue(word, out var s) ? s : 0) + weight);
            TrimLocked();
        }
        Save();
    }

    /// <summary>Learns identifiers from a document when the user saves it. Tiny and local.</summary>
    public void LearnFromText(string text, int maxPerWord = 2)
    {
        if (string.IsNullOrEmpty(text)) return;
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (Match m in IdentifierRegex.Matches(text))
        {
            var word = m.Value;
            if (word.Length < 3) continue;
            if (!counts.TryGetValue(word, out var c)) counts[word] = 0;
            if (c >= maxPerWord) continue;
            counts[word] = c + 1;
        }

        if (counts.Count == 0) return;
        lock (FileLock)
        {
            foreach (var kv in counts)
            {
                _scores[kv.Key] = Math.Min(9999, (_scores.TryGetValue(kv.Key, out var s) ? s : 0) + kv.Value);
            }
            TrimLocked();
        }
        Save();
    }

    public List<string> Suggest(string prefix, int max = 6)
    {
        if (string.IsNullOrEmpty(prefix)) return new List<string>();
        lock (FileLock)
        {
            return _scores
                .Where(kv => kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && kv.Key.Length > prefix.Length)
                .OrderByDescending(kv => kv.Value)
                .ThenBy(kv => kv.Key.Length)
                .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .Take(max)
                .Select(kv => kv.Key)
                .ToList();
        }
    }

    public void ResetProject()
    {
        lock (FileLock)
        {
            _scores.Clear();
        }
        Save();
    }

    private void TrimLocked()
    {
        if (_scores.Count <= MaxEntriesPerProject) return;
        var remove = _scores.OrderBy(kv => kv.Value).ThenBy(kv => kv.Key).Take(_scores.Count - MaxEntriesPerProject).Select(kv => kv.Key).ToList();
        foreach (var key in remove) _scores.Remove(key);
    }

    private void Save()
    {
        lock (FileLock)
        {
            if (_file == null) return;
            try
            {
                // Keep the in-memory dictionary that _scores points to in sync.
                if (!_file.Projects.TryGetValue(_projectKey, out var current) || !ReferenceEquals(current, _scores))
                    _file.Projects[_projectKey] = _scores;
                SettingsService.SaveObject(SettingsService.LearningPath, _file);
            }
            catch
            {
            }
        }
    }

    private static string Sanitize(string word)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var c in word.Trim())
        {
            if (char.IsLetterOrDigit(c) || c == '_') sb.Append(c);
        }
        return sb.ToString();
    }
}
