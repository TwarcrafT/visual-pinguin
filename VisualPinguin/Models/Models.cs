using System.Collections.ObjectModel;
using VisualPinguin.Services;

namespace VisualPinguin.Models;

public enum ReferenceKind
{
    Assembly,
    Package,
    Project,
}

public sealed class ReferenceInfo
{
    public ReferenceKind Kind { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? HintPath { get; set; }
    public string? Version { get; set; }

    public string DisplayName => Kind switch
    {
        ReferenceKind.Package => $"{Name} {Version}".Trim(),
        _ => Name,
    };

    public string KindLabel => Kind switch
    {
        ReferenceKind.Assembly => "Assembly",
        ReferenceKind.Package => "NuGet package",
        ReferenceKind.Project => "Project",
        _ => "Reference",
    };
}

public sealed class ProjectInfo
{
    public string Name { get; set; } = string.Empty;
    public string CsprojPath { get; set; } = string.Empty;
    public string Directory => Path.GetDirectoryName(CsprojPath) ?? string.Empty;
    public string TargetFramework { get; set; } = "net48";
    public string OutputType { get; set; } = "Library";
    public string AssemblyName { get; set; } = string.Empty;
    public string RootNamespace { get; set; } = string.Empty;
    public string LangVersion { get; set; } = "12.0";
    public List<ReferenceInfo> References { get; } = new();

    public bool IsConsoleApp => OutputType.Equals("Exe", System.StringComparison.OrdinalIgnoreCase)
        || OutputType.Equals("WinExe", System.StringComparison.OrdinalIgnoreCase);

    /// <summary>net8.0 / net9.0 / net6.0 style TFMs can be launched by netcoredbg.</summary>
    public bool IsNetCoreApp
    {
        get
        {
            var tfm = TargetFramework;
            if (!tfm.StartsWith("net", System.StringComparison.OrdinalIgnoreCase)) return false;
            if (tfm.StartsWith("netstandard", System.StringComparison.OrdinalIgnoreCase)) return false;
            if (tfm.StartsWith("net4", System.StringComparison.OrdinalIgnoreCase)) return false;
            if (tfm.StartsWith("netcoreapp", System.StringComparison.OrdinalIgnoreCase)) return true;
            // net5.0+ has a dot right after the major version (net8.0), while net48 does not.
            return System.Text.RegularExpressions.Regex.IsMatch(tfm, @"^net\d+\.\d+");
        }
    }

    public bool HasPackage(string packageId) =>
        References.Any(r => r.Kind == ReferenceKind.Package && r.Name.Equals(packageId, System.StringComparison.OrdinalIgnoreCase));

    public bool HasAssembly(string name) =>
        References.Any(r => r.Kind == ReferenceKind.Assembly && r.Name.Equals(name, System.StringComparison.OrdinalIgnoreCase));

    public string OutputDllPath(string configuration)
    {
        var name = (string.IsNullOrWhiteSpace(AssemblyName) ? Name : AssemblyName) + ".dll";
        var expected = Path.Combine(Directory, "bin", configuration, TargetFramework, name);
        if (File.Exists(expected)) return expected;

        // Fallback: custom OutputPath / AppendTargetFrameworkToOutputPath=false / casing differences.
        try
        {
            var binConfig = Path.Combine(Directory, "bin", configuration);
            if (System.IO.Directory.Exists(binConfig))
            {
                string? match = System.IO.Directory.EnumerateFiles(binConfig, name, SearchOption.AllDirectories)
                    .FirstOrDefault();
                if (match != null) return match;

                // Case-insensitive fallback (Linux).
                match = System.IO.Directory.EnumerateFiles(binConfig, "*.dll", SearchOption.AllDirectories)
                    .FirstOrDefault(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));
                if (match != null) return match;
            }

            // Last resort: any bin/**/<name>.dll
            var bin = Path.Combine(Directory, "bin");
            if (System.IO.Directory.Exists(bin))
            {
                string? match = System.IO.Directory.EnumerateFiles(bin, "*.dll", SearchOption.AllDirectories)
                    .FirstOrDefault(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));
                if (match != null) return match;
            }
        }
        catch
        {
        }

        return expected;
    }

    public string ConfigurationLabel => $"{TargetFramework} · {OutputType}";
}

public sealed class SolutionInfo
{
    public string FilePath { get; set; } = string.Empty;
    public string RootDirectory { get; set; } = string.Empty;
    public List<ProjectInfo> Projects { get; } = new();
    public bool IsFolderOnly { get; set; }
    public string? PreferredProjectPath { get; set; }

    public string Name => IsFolderOnly
        ? Path.GetFileName(RootDirectory.TrimEnd(Path.DirectorySeparatorChar))
        : Path.GetFileNameWithoutExtension(FilePath);

    public ProjectInfo? PrimaryProject =>
        Projects.FirstOrDefault(p => p.CsprojPath.Equals(PreferredProjectPath, StringComparison.OrdinalIgnoreCase))
        ?? Projects.FirstOrDefault();

    public string BuildTarget => IsFolderOnly
        ? string.Empty
        : Path.GetExtension(FilePath).Equals(".sln", StringComparison.OrdinalIgnoreCase) && Projects.Count > 0
            ? FilePath
            : Projects.Count == 1 ? Projects[0].CsprojPath : FilePath;

    public bool HasBuildableProject => !IsFolderOnly && Projects.Count > 0;
}

public enum DiagnosticSeverity
{
    Info,
    Warning,
    Error,
}

public sealed class BuildDiagnostic
{
    public DiagnosticSeverity Severity { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string File { get; set; } = string.Empty;
    public int Line { get; set; }
    public int Column { get; set; }
    public string Project { get; set; } = string.Empty;

    public string SeverityLabel => Severity switch
    {
        DiagnosticSeverity.Error => "Error",
        DiagnosticSeverity.Warning => "Warning",
        _ => "Message",
    };

    public string FileDisplay => string.IsNullOrEmpty(File) ? string.Empty : Path.GetFileName(File);
    public string LineDisplay => Line > 0 ? Line.ToString() : string.Empty;
}

public sealed class GitFileStatus
{
    public string Path { get; set; } = string.Empty;
    public string Status { get; set; } = "?"; // single letter label
    public bool Staged { get; set; }
    public bool HasUnstaged { get; set; }
    public string OriginalStatus { get; set; } = "??";
    public string StageActionLabel => HasUnstaged ? "Stage" : "Unstage";
    public string StageActionTip => HasUnstaged ? "Stage this file" : "Unstage this file";
    public string StatusColor => Status switch
    {
        "M" => "#E2C08D",
        "A" => "#73C991",
        "D" => "#F14C4C",
        "R" => "#C586C0",
        "U" => "#73C991",
        "?" => "#73C991",
        _ => "#C8C8C8",
    };
    public string StatusDescription => GitService.GetFileStatusDescription(this);
}

public sealed class BreakpointInfo
{
    public string File { get; set; } = string.Empty;
    public int Line { get; set; }
    public bool Enabled { get; set; } = true;
    public bool Verified { get; set; }
    public int? DapId { get; set; }
}

public sealed class DebugVariable
{
    public string Name { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public int VariablesReference { get; set; }
    public int Depth { get; set; }
    public string? EvaluateName { get; set; }
    public bool IsExpanded { get; set; }
    public string DisplayName => Depth == 0 ? Name : new string(' ', Depth * 2) + "└ " + Name;
    public bool CanExpand => VariablesReference > 0;
}

public sealed class CallStackFrame
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string File { get; set; } = string.Empty;
    public int Line { get; set; }
    public int Column { get; set; }
    public string Display => $"{Name}  —  {Path.GetFileName(File)}:{Line}";
}

public sealed class WatchItem
{
    public string Expression { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
}

public sealed class CompletionEntry
{
    public string DisplayText { get; set; } = string.Empty;
    public string InsertText { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Tag { get; set; } = string.Empty; // Class, Method, Property, Keyword, Snippet, Local...
    public string Glyph { get; set; } = "•";
    public string GlyphColor { get; set; } = "#C8C8C8";
    public int ReplaceStart { get; set; } = -1;
    public int ReplaceLength { get; set; }
    public int CaretOffset { get; set; } = -1; // absolute offset after insert, -1 = end
    public int Priority { get; set; }
    public bool FromLearner { get; set; }
    public bool FromSnippet { get; set; }
    public string SortKey => (FromLearner ? "0" : FromSnippet ? "1" : "2") + DisplayText;
}

public enum TreeRowKind
{
    Solution,
    Project,
    Folder,
    ProjectFolder,
    File,
    Dependencies,
    DependencyGroup,
    Reference,
    Properties,
}

public sealed class AssemblyCandidate
{
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty; // "SCP:SL server", "NuGet package", "Project"
    public string Description { get; set; } = string.Empty;
    public bool Recommended { get; set; }
    public bool IsPackage { get; set; }
    public string? PackageId { get; set; }
    public string? PackageVersion { get; set; }
    public string DisplayName => string.IsNullOrEmpty(Version) ? Name : $"{Name}  ({Version})";
    public string KindBadge => IsPackage ? "NuGet" : "DLL";
}

public sealed class TreeRow
{
    public string Id { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public string? Secondary { get; set; }
    public int Depth { get; set; }
    public bool HasChildren { get; set; }
    public bool IsExpanded { get; set; }
    public bool IsIgnored { get; set; }
    public TreeRowKind Kind { get; set; }
    public string FullPath { get; set; } = string.Empty;
    public ReferenceInfo? Reference { get; set; }
    public object? Tag { get; set; }
    public bool IsBold { get; set; }
    public bool IsMuted { get; set; }
    public bool IsError { get; set; }
    public bool IsStaged { get; set; }
    public bool ShowStageButton { get; set; }
    public string? Glyph { get; set; }
    public string? GlyphColor { get; set; }
    public string? GlyphBackground { get; set; }
    public string? IconData { get; set; }
    public string? IconColor { get; set; }
}

public sealed class EditorDocument
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string FilePath { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public bool IsDirty { get; set; }
    public bool IsStartPage { get; set; }
    public bool IsWelcome { get; set; }
    public bool IsReadOnly { get; set; }
    public string? OriginalText { get; set; }
    public string? SavedText { get; set; }
    public bool IsUntitled => string.IsNullOrEmpty(FilePath);
}
