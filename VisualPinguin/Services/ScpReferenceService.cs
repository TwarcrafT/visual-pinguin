using System.Diagnostics;
using System.Text.RegularExpressions;
using VisualPinguin.Models;

namespace VisualPinguin.Services;

public static class ScpReferenceService
{
    private static readonly string[] LabApiCoreAssemblies =
    {
        "Assembly-CSharp",
        "Assembly-CSharp-firstpass",
        "CommandSystem.Core",
        "Mirror",
        "Mirror.Components",
        "NorthwoodLib",
        "Pooling",
        "UnityEngine",
        "UnityEngine.CoreModule",
        "UnityEngine.PhysicsModule",
        "UnityEngine.AudioModule",
    };

    private static readonly string[] ExiledCoreAssemblies =
    {
        "UnityEngine",
        "UnityEngine.CoreModule",
        "UnityEngine.PhysicsModule",
        "UnityEngine.AudioModule",
    };

    private static readonly (string Id, string Version, string Description)[] RecommendedPackages =
    {
        ("Northwood.LabAPI", "1.1.7", "Oficjalny framework pluginu SCP:SL (LabAPI)"),
        ("ExMod.Exiled", "9.15.3", "Framework Exiled 9.x dla SCP:SL"),
        ("Newtonsoft.Json", "13.0.4", "Popularna biblioteka JSON"),
        ("YamlDotNet", "11.0.1", "Parser YAML (używany przez LabAPI)"),
        ("Microsoft.NETFramework.ReferenceAssemblies", "1.0.3", "Assembly referencyjne .NET Framework 4.8"),
    };

    public static bool IsPackageProvidedAssembly(ProjectInfo project, string assemblyName)
    {
        if (project.HasPackage("ExMod.Exiled"))
        {
            if (assemblyName.Equals("Assembly-CSharp", StringComparison.OrdinalIgnoreCase)
                || assemblyName.Equals("Assembly-CSharp-Publicized", StringComparison.OrdinalIgnoreCase)
                || assemblyName.Equals("LabApi", StringComparison.OrdinalIgnoreCase)
                || assemblyName.Equals("Exiled.API", StringComparison.OrdinalIgnoreCase)
                || assemblyName.Equals("Exiled.Events", StringComparison.OrdinalIgnoreCase)
                || assemblyName.Equals("Exiled.Loader", StringComparison.OrdinalIgnoreCase)
                || assemblyName.Equals("CommandSystem.Core", StringComparison.OrdinalIgnoreCase)
                || assemblyName.Equals("NorthwoodLib", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        if (project.HasPackage("Northwood.LabAPI") && assemblyName.Equals("LabApi", StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    public static IReadOnlyList<string> GetCoreAssemblyNames(bool exiled) => exiled ? ExiledCoreAssemblies : LabApiCoreAssemblies;

    public static async Task<int> AddCoreReferencesAsync(ProjectInfo project, string managedFolder, bool exiled, CancellationToken ct = default)
    {
        var added = 0;
        foreach (var name in GetCoreAssemblyNames(exiled))
        {
            if (IsPackageProvidedAssembly(project, name)) continue;
            var path = Path.Combine(managedFolder, name + ".dll");
            if (!File.Exists(path)) continue;
            if (project.HasAssembly(name)) continue;
            if (await ProjectService.AddAssemblyReferenceAsync(project, name, path, copyLocal: false, ct))
                added++;
        }
        return added;
    }

    public static List<AssemblyCandidate> GetCandidates(ProjectInfo? project, string? managedFolder, string? search = null)
    {
        var list = new List<AssemblyCandidate>();
        var exiled = project?.HasPackage("ExMod.Exiled") == true;

        foreach (var (id, version, description) in RecommendedPackages)
        {
            if (project?.HasPackage(id) == true) continue;
            list.Add(new AssemblyCandidate
            {
                Name = id,
                Version = version,
                Source = "NuGet package",
                Description = description,
                Recommended = true,
                IsPackage = true,
                PackageId = id,
                PackageVersion = version,
            });
        }

        if (!string.IsNullOrWhiteSpace(managedFolder) && Directory.Exists(managedFolder))
        {
            var core = new HashSet<string>(GetCoreAssemblyNames(exiled), StringComparer.OrdinalIgnoreCase);
            var coreLab = new HashSet<string>(LabApiCoreAssemblies, StringComparer.OrdinalIgnoreCase);
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(managedFolder, "*.dll"); }
            catch { files = Array.Empty<string>(); }

            foreach (var file in files.OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (project != null && IsPackageProvidedAssembly(project, name)) continue;
                if (name.StartsWith("System.", StringComparison.OrdinalIgnoreCase) || name.Equals("System", StringComparison.OrdinalIgnoreCase)
                    || name.Equals("mscorlib", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (IsManagedOnly(name))
                    continue;

                var recommended = core.Contains(name) || (coreLab.Contains(name) && project != null && project.HasPackage("Northwood.LabAPI") && !project.HasAssembly(name));
                list.Add(new AssemblyCandidate
                {
                    Name = name,
                    Path = file,
                    Version = TryGetVersion(file),
                    Source = "SCP:SL server",
                    Description = recommended ? "Zalecana referencja serwera SCP:SL" : "Assembly z folderu Managed serwera",
                    Recommended = recommended,
                });
            }
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            list = list.Where(c => c.Name.Contains(s, StringComparison.OrdinalIgnoreCase)
                                   || c.Description.Contains(s, StringComparison.OrdinalIgnoreCase)
                                   || c.Source.Contains(s, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        // Recommended first, then server assemblies, then packages, alphabetically.
        return list.OrderByDescending(c => c.Recommended)
            .ThenBy(c => c.Source == "SCP:SL server" ? 0 : 1)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsManagedOnly(string name)
    {
        // Interop is a native helper, not a managed assembly that can be referenced from C#.
        return name.Equals("Interop", StringComparison.OrdinalIgnoreCase);
    }

    public static string TryGetVersion(string file)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(file);
            var v = info.FileVersion ?? info.ProductVersion;
            if (!string.IsNullOrWhiteSpace(v))
                return v.Split(' ')[0];
        }
        catch
        {
        }
        return string.Empty;
    }

    public static string? AutoDetectServerManagedFolder(string? preferred = null)
    {
        if (!string.IsNullOrWhiteSpace(preferred) && IsManagedFolder(preferred))
            return preferred;

        foreach (var candidate in EnumerateManagedFolderCandidates())
        {
            try
            {
                if (IsManagedFolder(candidate))
                    return candidate;
            }
            catch
            {
            }
        }
        return null;
    }

    public static bool IsManagedFolder(string folder) =>
        Directory.Exists(folder) && File.Exists(Path.Combine(folder, "Assembly-CSharp.dll"));

    private static IEnumerable<string> EnumerateManagedFolderCandidates()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var relative = Path.Combine("steamapps", "common", "SCP Secret Laboratory Dedicated Server", "SCPSL_Data", "Managed");

        yield return Path.Combine(home, ".steam", "steam", relative);
        yield return Path.Combine(home, ".local", "share", "Steam", relative);
        yield return Path.Combine(home, ".steam", "root", relative);
        yield return Path.Combine(home, ".config", "SCP Secret Laboratory", "Managed");

        // Steam library folders listed in libraryfolders.vdf
        foreach (var vdf in new[]
                 {
                     Path.Combine(home, ".steam", "steam", "steamapps", "libraryfolders.vdf"),
                     Path.Combine(home, ".local", "share", "Steam", "steamapps", "libraryfolders.vdf"),
                 })
        {
            if (!File.Exists(vdf)) continue;
            string text;
            try { text = File.ReadAllText(vdf); } catch { continue; }
            foreach (Match m in Regex.Matches(text, "\"path\"\\s+\"([^\"]+)\""))
            {
                var lib = m.Groups[1].Value.Replace("\\\\", "\\");
                yield return Path.Combine(lib, relative);
            }
        }

        // Mounted Steam libraries (common on multi-drive Linux setups).
        foreach (var pattern in new[]
                 {
                     "/run/media/*/*/SteamLibrary/steamapps/common/SCP Secret Laboratory Dedicated Server/SCPSL_Data/Managed",
                     "/run/media/*/*/Steam/steamapps/common/SCP Secret Laboratory Dedicated Server/SCPSL_Data/Managed",
                     "/media/*/*/SteamLibrary/steamapps/common/SCP Secret Laboratory Dedicated Server/SCPSL_Data/Managed",
                     "/mnt/*/SteamLibrary/steamapps/common/SCP Secret Laboratory Dedicated Server/SCPSL_Data/Managed",
                 })
        {
            foreach (var m in ExpandGlobDirectories(pattern))
                yield return m;
        }
    }

    private static IEnumerable<string> ExpandGlobDirectories(string pattern)
    {
        // Only the first wildcard section is expanded via directory enumeration; the rest is probed.
        var normalized = pattern.Replace('\\', '/');
        var firstStar = normalized.IndexOf('*');
        if (firstStar < 0) yield break;

        var prefix = normalized[..firstStar].TrimEnd('/');
        var remainder = normalized[firstStar..];
        var segments = remainder.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var wildcardCount = 0;
        while (wildcardCount < segments.Length && segments[wildcardCount] == "*") wildcardCount++;
        var fixedTail = string.Join('/', segments.Skip(wildcardCount));

        var roots = new List<string> { prefix };
        for (var i = 0; i < wildcardCount; i++)
        {
            var next = new List<string>();
            foreach (var root in roots)
            {
                try
                {
                    next.AddRange(Directory.EnumerateDirectories(root));
                }
                catch
                {
                }
            }
            roots = next;
            if (roots.Count == 0) break;
        }

        foreach (var root in roots)
            yield return Path.Combine(root, fixedTail.Replace('/', Path.DirectorySeparatorChar));
    }

    public static string? GuessDeployFolder(bool exiled)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var configRoot = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrWhiteSpace(configRoot))
            configRoot = Path.Combine(home, ".config");
        var candidates = exiled
            ? new[]
            {
                Path.Combine(configRoot, "SCP Secret Laboratory", "EXILED", "Plugins"),
                Path.Combine(configRoot, "EXILED", "Plugins"),
            }
            : new[]
            {
                Path.Combine(configRoot, "SCP Secret Laboratory", "LabAPI", "plugins", "global"),
                Path.Combine(configRoot, "SCP Secret Laboratory", "LabAPI", "plugins", "7777"),
            };
        return candidates.FirstOrDefault(Directory.Exists);
    }
}
