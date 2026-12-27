using System.Collections.Immutable;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Completion;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Host.Mef;
using Microsoft.CodeAnalysis.Text;
using VisualPinguin.Models;
using ProjectInfo = VisualPinguin.Models.ProjectInfo;
using RoslynProjectInfo = Microsoft.CodeAnalysis.ProjectInfo;

namespace VisualPinguin.Services;

public sealed class CompletionResult
{
    public List<CompletionEntry> Entries { get; } = new();
    public string Prefix { get; set; } = string.Empty;
    public int PrefixStart { get; set; }
    public int ReplaceLength { get; set; }
    public bool IsMemberAccess { get; set; }
}

/// <summary>
/// Roslyn-powered IntelliSense. Keeps an in-memory workspace with the project's source files and
/// all metadata references (framework, NuGet packages and server assemblies) and asks
/// Roslyn's CompletionService for context-aware suggestions at the caret.
/// </summary>
public sealed class CompletionEngine : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AdhocWorkspace? _workspace;
    private ProjectId? _projectId;
    private string? _projectKey;
    private readonly Dictionary<string, DocumentId> _documents = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _lastReset;

    public string? LastError { get; private set; }
    public int ReferenceCount { get; private set; }
    public int DocumentCount => _documents.Count;
    public bool IsReady => _workspace != null && _projectId != null;
    public DateTime LastReset => _lastReset;

    public async Task ResetAsync(ProjectInfo project, string? solutionDirectory = null, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            BuildWorkspace(project, solutionDirectory);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
        finally
        {
            _gate.Release();
        }
    }

    private void BuildWorkspace(ProjectInfo project, string? solutionDirectory)
    {
        _workspace?.Dispose();
        _documents.Clear();
        _workspace = new AdhocWorkspace();
        _projectId = ProjectId.CreateNewId();
        _projectKey = project.CsprojPath;

        var parseOptions = new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.None, SourceCodeKind.Regular,
            preprocessorSymbols: new[] { "DEBUG", "TRACE" });
        var compilationOptions = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
            allowUnsafe: true,
            nullableContextOptions: NullableContextOptions.Enable,
            concurrentBuild: false);

        var metadataPaths = CollectMetadataPaths(project, solutionDirectory);
        var references = new List<MetadataReference>();
        foreach (var path in metadataPaths)
        {
            try
            {
                references.Add(MetadataReference.CreateFromFile(path));
            }
            catch
            {
                // Not a managed assembly, skip.
            }
        }
        ReferenceCount = references.Count;

        var projectInfo = RoslynProjectInfo.Create(
            _projectId,
            VersionStamp.Create(),
            project.Name,
            string.IsNullOrWhiteSpace(project.AssemblyName) ? project.Name : project.AssemblyName,
            LanguageNames.CSharp,
            compilationOptions: compilationOptions,
            parseOptions: parseOptions,
            metadataReferences: references);
        var solution = _workspace.CurrentSolution.AddProject(projectInfo);

        var ignore = GitIgnoreMatcher.Load(project.Directory);
        var files = new List<string>();
        if (Directory.Exists(project.Directory))
        {
            CollectSourceFiles(project.Directory, ignore, files, 0);
        }

        // Always include the project root files first, then nested files.
        files.Sort((a, b) =>
        {
            var da = Path.GetDirectoryName(a)?.Length ?? 0;
            var db = Path.GetDirectoryName(b)?.Length ?? 0;
            return da != db ? da.CompareTo(db) : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        });

        foreach (var file in files)
        {
            try
            {
                var text = File.ReadAllText(file);
                var relName = Path.GetRelativePath(project.Directory, file).Replace('\\', '/');
                var docId = DocumentId.CreateNewId(_projectId);
                solution = solution.AddDocument(docId, relName, SourceText.From(text), filePath: file);
                _documents[file] = docId;
            }
            catch
            {
            }
        }

        if (!_workspace.TryApplyChanges(solution))
            LastError = "Failed to initialize the Roslyn workspace.";
        _lastReset = DateTime.Now;
    }

    private static void CollectSourceFiles(string dir, GitIgnoreMatcher ignore, List<string> files, int depth)
    {
        if (depth > 24) return;
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.cs"))
            {
                if (!ignore.IsIgnored(file, isDirectory: false))
                    files.Add(file);
            }
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                var name = Path.GetFileName(sub);
                if (name.Equals(".git", StringComparison.OrdinalIgnoreCase) || name.Equals(".vs", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (ignore.IsIgnored(sub, isDirectory: true))
                    continue;
                CollectSourceFiles(sub, ignore, files, depth + 1);
            }
        }
        catch
        {
        }
    }

    public async Task UpdateDocumentAsync(string filePath, string text, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_workspace == null || _projectId == null) return;
            filePath = Path.GetFullPath(filePath);
            var solution = _workspace.CurrentSolution;
            if (!_documents.TryGetValue(filePath, out var docId) || solution.GetDocument(docId) == null)
            {
                if (!File.Exists(filePath)) return;
                var relName = Path.GetRelativePath(Path.GetDirectoryName(_projectKey ?? filePath) ?? filePath, filePath).Replace('\\', '/');
                docId = DocumentId.CreateNewId(_projectId);
                solution = solution.AddDocument(docId, relName, SourceText.From(text), filePath: filePath);
                _documents[filePath] = docId;
            }
            else
            {
                solution = solution.WithDocumentText(docId, SourceText.From(text));
            }
            _workspace.TryApplyChanges(solution);
        }
        catch
        {
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RemoveDocumentAsync(string filePath)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_workspace == null) return;
            filePath = Path.GetFullPath(filePath);
            if (_documents.TryGetValue(filePath, out var docId))
            {
                _documents.Remove(filePath);
                _workspace.TryApplyChanges(_workspace.CurrentSolution.RemoveDocument(docId));
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<CompletionResult?> GetCompletionsAsync(string filePath, string text, int caret, bool explicitRequest, CancellationToken ct = default)
    {
        var analysis = AnalyzeCaret(text, caret);
        if (!explicitRequest && analysis.Prefix.Length == 0 && !analysis.IsMemberAccess)
            return null;

        var result = new CompletionResult
        {
            Prefix = analysis.Prefix,
            PrefixStart = analysis.PrefixStart,
            ReplaceLength = analysis.ReplaceLength,
            IsMemberAccess = analysis.IsMemberAccess,
        };

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_workspace == null || _projectId == null)
                return result;
            filePath = Path.GetFullPath(filePath);
            var solution = _workspace.CurrentSolution;
            if (!_documents.TryGetValue(filePath, out var docId) || solution.GetDocument(docId) == null)
            {
                var relName = Path.GetRelativePath(Path.GetDirectoryName(_projectKey ?? filePath) ?? filePath, filePath).Replace('\\', '/');
                docId = DocumentId.CreateNewId(_projectId);
                solution = solution.AddDocument(docId, relName, SourceText.From(text), filePath: filePath);
                _documents[filePath] = docId;
            }
            else
            {
                solution = solution.WithDocumentText(docId, SourceText.From(text));
            }

            if (!_workspace.TryApplyChanges(solution))
                return result;
            var document = _workspace.CurrentSolution.GetDocument(docId);
            if (document == null) return result;

            var service = CompletionService.GetService(document);
            if (service == null)
            {
                LastError = "CompletionService is unavailable.";
                return result;
            }

            var completions = await service.GetCompletionsAsync(document, caret, cancellationToken: ct).ConfigureAwait(false);
            if (completions == null) return result;

            var prefix = analysis.Prefix;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in completions.Items)
            {
                ct.ThrowIfCancellationRequested();
                var display = (item.DisplayText ?? string.Empty) + (item.DisplayTextSuffix ?? string.Empty);
                if (string.IsNullOrWhiteSpace(display)) continue;
                var insert = item.DisplayText ?? string.Empty;
                if (string.IsNullOrWhiteSpace(insert)) continue;

                var filter = string.IsNullOrEmpty(item.FilterText) ? item.DisplayText ?? string.Empty : item.FilterText;
                if (prefix.Length > 0)
                {
                    var match = filter.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                                || display.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
                    if (!match) continue;
                }

                // Avoid duplicate rows caused by overloads with identical display text.
                var key = display + "|" + (item.InlineDescription ?? string.Empty);
                if (!seen.Add(key)) continue;

                var tag = PickTag(item);
                var (glyph, color) = GlyphForTag(tag);
                var description = !string.IsNullOrWhiteSpace(item.InlineDescription) ? item.InlineDescription! : tag;
                var exact = filter.StartsWith(prefix, StringComparison.Ordinal) ? 1 : 0;
                result.Entries.Add(new CompletionEntry
                {
                    DisplayText = display,
                    InsertText = insert,
                    Description = description,
                    Tag = tag,
                    Glyph = glyph,
                    GlyphColor = color,
                    ReplaceStart = analysis.PrefixStart,
                    ReplaceLength = analysis.ReplaceLength,
                    Priority = exact * 100 - Math.Min(display.Length, 50),
                });
            }

            result.Entries.Sort((a, b) =>
            {
                var p = b.Priority.CompareTo(a.Priority);
                return p != 0 ? p : string.Compare(a.DisplayText, b.DisplayText, StringComparison.OrdinalIgnoreCase);
            });

            if (result.Entries.Count > 300)
                result.Entries.RemoveRange(300, result.Entries.Count - 300);
            LastError = null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
        finally
        {
            _gate.Release();
        }
        return result;
    }

    public sealed record CaretAnalysis(string Prefix, int PrefixStart, int ReplaceLength, bool IsMemberAccess);

    public static CaretAnalysis AnalyzeCaret(string text, int caret)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        var start = caret;
        while (start > 0 && IsIdentifierChar(text[start - 1]))
            start--;
        var end = caret;
        while (end < text.Length && IsIdentifierChar(text[end]))
            end++;

        var before = start - 1;
        while (before >= 0 && char.IsWhiteSpace(text[before])) before--;
        var isMember = before >= 0 && text[before] == '.';
        // "?." and ".." are also member-access-like contexts.
        return new CaretAnalysis(text[start..caret], start, end - start, isMember);
    }

    private static bool IsIdentifierChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static string PickTag(CompletionItem item)
    {
        if (item.Tags == null || item.Tags.Length == 0) return "Item";
        foreach (var preferred in new[] { "Method", "ExtensionMethod", "Property", "Field", "Event", "Class", "Structure", "Interface", "Enum", "EnumMember", "Delegate", "Namespace", "Keyword", "Local", "Parameter", "Constant", "Snippet", "TypeParameter", "Module" })
        {
            if (item.Tags.Contains(preferred)) return preferred;
        }
        return item.Tags[0];
    }

    public static (string Glyph, string Color) GlyphForTag(string tag) => tag switch
    {
        "Class" => ("C", "#4FC1FF"),
        "Structure" => ("S", "#86C691"),
        "Interface" => ("I", "#B8D7A3"),
        "Enum" => ("E", "#D9A440"),
        "EnumMember" => ("E", "#D9A440"),
        "Delegate" => ("D", "#C586C0"),
        "Method" => ("M", "#C586C0"),
        "ExtensionMethod" => ("X", "#C586C0"),
        "Property" => ("P", "#9CDCFE"),
        "Field" => ("F", "#75BEFF"),
        "Event" => ("V", "#E8A15A"),
        "Namespace" => ("N", "#D4D4D4"),
        "Keyword" => ("K", "#569CD6"),
        "Local" => ("L", "#9CDCFE"),
        "Parameter" => ("A", "#9CDCFE"),
        "Constant" => ("C", "#4FC1FF"),
        "TypeParameter" => ("T", "#B8D7A3"),
        "Snippet" => ("✂", "#F48FB1"),
        "Learned" => ("★", "#FFD166"),
        "Module" => ("M", "#B0BEC5"),
        _ => ("•", "#C8C8C8"),
    };

    // -----------------------------------------------------------------
    // Reference discovery for the Roslyn workspace
    // -----------------------------------------------------------------

    private static List<string> CollectMetadataPaths(ProjectInfo project, string? solutionDirectory)
    {
        var ordered = new List<string>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddPath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            if (!File.Exists(path)) return;
            var name = Path.GetFileName(path);
            if (name.EndsWith(".resources.dll", StringComparison.OrdinalIgnoreCase)) return;
            if (!seenNames.Add(name)) return;
            ordered.Add(Path.GetFullPath(path));
        }

        // 1. Direct assembly references (SCP:SL server DLLs, local libraries).
        foreach (var r in project.References.Where(r => r.Kind == ReferenceKind.Assembly))
            AddPath(r.HintPath);

        // 2. NuGet packages: prefer project.assets.json (includes transitive packages).
        var assetsFound = false;
        var assetsPath = Path.Combine(project.Directory, "obj", "project.assets.json");
        if (File.Exists(assetsPath))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(assetsPath));
                var root = doc.RootElement;
                var packageFolders = new List<string>();
                if (root.TryGetProperty("packageFolders", out var pf) && pf.ValueKind == JsonValueKind.Object)
                {
                    foreach (var folder in pf.EnumerateObject())
                        packageFolders.Add(folder.Name);
                }
                if (root.TryGetProperty("targets", out var targets) && targets.ValueKind == JsonValueKind.Object)
                {
                    var target = targets.EnumerateObject().FirstOrDefault();
                    if (target.Value.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var lib in target.Value.EnumerateObject())
                        {
                            var key = lib.Name;
                            var slash = key.IndexOf('/');
                            if (slash <= 0) continue;
                            var id = key[..slash].ToLowerInvariant();
                            var version = key[(slash + 1)..];
                            if (!lib.Value.TryGetProperty("compile", out var compile) || compile.ValueKind != JsonValueKind.Object) continue;
                            foreach (var asset in compile.EnumerateObject())
                            {
                                var rel = asset.Name.Replace('\\', '/');
                                if (rel.EndsWith("/_._", StringComparison.Ordinal) || rel == "_._") continue;
                                foreach (var folder in packageFolders)
                                {
                                    var candidate = Path.Combine(folder, id, version, rel.Replace('/', Path.DirectorySeparatorChar));
                                    if (File.Exists(candidate))
                                    {
                                        AddPath(candidate);
                                        assetsFound = true;
                                        break;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
            }
        }

        // 3. Fallback: scan the NuGet global packages folder for directly referenced packages.
        if (!assetsFound)
        {
            foreach (var r in project.References.Where(r => r.Kind == ReferenceKind.Package && !string.IsNullOrWhiteSpace(r.Version)))
            {
                foreach (var path in FindPackageAssemblies(r.Name, r.Version!))
                    AddPath(path);
            }
        }

        // 4. Framework / runtime references.
        foreach (var path in FindFrameworkReferences(project))
            AddPath(path);

        return ordered;
    }

    private static IEnumerable<string> FindPackageAssemblies(string id, string version)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var root = Path.Combine(home, ".nuget", "packages", id.ToLowerInvariant());
        version = version.Trim('[', ']', '(', ')');
        var dirs = new List<string>();
        var specific = Path.Combine(root, version);
        if (Directory.Exists(specific)) dirs.Add(specific);
        else
        {
            try { dirs.AddRange(Directory.GetDirectories(root).OrderByDescending(d => d)); } catch { }
        }

        foreach (var dir in dirs)
        {
            var libRoot = Directory.Exists(Path.Combine(dir, "lib")) ? Path.Combine(dir, "lib") : Path.Combine(dir, "ref");
            if (!Directory.Exists(libRoot)) continue;
            string[] tfms;
            try { tfms = Directory.GetDirectories(libRoot); } catch { continue; }
            var best = tfms.OrderByDescending(TfmScore).FirstOrDefault();
            if (best == null) continue;
            string[] dlls;
            try { dlls = Directory.GetFiles(best, "*.dll"); } catch { continue; }
            foreach (var dll in dlls) yield return dll;
            yield break;
        }
    }

    private static int TfmScore(string path)
    {
        var tfm = Path.GetFileName(path).ToLowerInvariant();
        if (tfm.StartsWith("net48")) return 100;
        if (tfm.StartsWith("net8.0")) return 98;
        if (tfm.StartsWith("net7.0")) return 90;
        if (tfm.StartsWith("net6.0")) return 85;
        if (tfm.StartsWith("netstandard2.0")) return 80;
        if (tfm.StartsWith("netstandard2.1")) return 78;
        if (tfm.StartsWith("netstandard")) return 60;
        if (tfm.StartsWith("net4")) return 70;
        return 10;
    }

    private static IEnumerable<string> FindFrameworkReferences(ProjectInfo project)
    {
        var tfm = project.TargetFramework.ToLowerInvariant();
        if (tfm.StartsWith("net4"))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var pkgRoot = Path.Combine(home, ".nuget", "packages", "microsoft.netframework.referenceassemblies.net48");
            var dirs = new List<string>();
            var version = tfm.Replace("net", ""); // 48 -> net48 folder
            if (tfm is "net40" or "net45" or "net451" or "net452" or "net46" or "net461" or "net462" or "net47" or "net471" or "net472" or "net48" or "net481")
            {
                var shortName = tfm.Replace(".", "");
                var pkg = Path.Combine(home, ".nuget", "packages", $"microsoft.netframework.referenceassemblies.{shortName}");
                if (Directory.Exists(pkg)) dirs.Add(pkg);
            }
            if (Directory.Exists(pkgRoot)) dirs.Add(pkgRoot);
            foreach (var pkg in dirs)
            {
                string[] versions;
                try { versions = Directory.GetDirectories(pkg); } catch { continue; }
                foreach (var v in versions.OrderByDescending(x => x))
                {
                    var build = Path.Combine(v, "build", ".NETFramework");
                    if (!Directory.Exists(build)) continue;
                    var fw = Directory.GetDirectories(build).OrderByDescending(d => d).FirstOrDefault();
                    if (fw == null) continue;
                    string[] dlls;
                    try { dlls = Directory.GetFiles(fw, "*.dll"); } catch { continue; }
                    foreach (var dll in dlls) yield return dll;
                    yield break;
                }
            }
            yield break;
        }

        // .NET Core / .NET 5+ : use the runtime assemblies next to System.Private.CoreLib.
        var runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location);
        if (string.IsNullOrEmpty(runtimeDir) || !Directory.Exists(runtimeDir)) yield break;
        string[] files;
        try { files = Directory.GetFiles(runtimeDir, "*.dll"); } catch { yield break; }
        foreach (var file in files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(file);
            if (name.StartsWith("System.", StringComparison.OrdinalIgnoreCase)
                || name.Equals("System.dll", StringComparison.OrdinalIgnoreCase)
                || name.Equals("mscorlib.dll", StringComparison.OrdinalIgnoreCase)
                || name.Equals("netstandard.dll", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Microsoft.CSharp.dll", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Microsoft.VisualBasic.Core.dll", StringComparison.OrdinalIgnoreCase))
                yield return file;
        }
    }

    public void Dispose()
    {
        _workspace?.Dispose();
        _gate.Dispose();
    }
}
