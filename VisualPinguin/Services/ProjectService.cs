using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using VisualPinguin.Models;

namespace VisualPinguin.Services;

public static class ProjectService
{
    private static readonly XNamespace MsbuildNs = "http://schemas.microsoft.com/developer/msbuild/2003";

    public static async Task<SolutionInfo> CreateProjectAsync(
        TemplateDefinition template,
        string projectName,
        string location,
        bool initGit,
        string? serverManagedFolder,
        CancellationToken ct = default)
    {
        projectName = projectName.Trim();
        if (string.IsNullOrWhiteSpace(projectName))
            throw new InvalidOperationException("Enter a project name.");
        if (projectName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || projectName.Contains('/') || projectName.Contains('\\'))
            throw new InvalidOperationException("Nazwa projektu zawiera niedozwolone znaki.");
        if (string.IsNullOrWhiteSpace(location))
            throw new InvalidOperationException("Choose the folder where the project will be created.");

        var rootDir = Path.Combine(location, projectName);
        if (Directory.Exists(rootDir) && Directory.EnumerateFileSystemEntries(rootDir).Any())
            throw new InvalidOperationException($"Folder '{rootDir}' already exists and is not empty.");

        var id = SafeIdentifier(projectName);
        var ns = id;
        var projectDir = Path.Combine(rootDir, id);

        Directory.CreateDirectory(projectDir);

        // .gitignore and documentation
        await File.WriteAllTextAsync(Path.Combine(rootDir, ".gitignore"), Templates.DefaultGitIgnore, new UTF8Encoding(false), ct);
        await File.WriteAllTextAsync(Path.Combine(rootDir, "README.md"),
            Templates.ProjectReadme(projectName, template, serverManagedFolder), new UTF8Encoding(false), ct);
        await File.WriteAllTextAsync(Path.Combine(rootDir, ".gitattributes"),
            "* text=auto\n*.cs text eol=lf\n*.csproj text eol=lf\n*.sln text eol=crlf\n", new UTF8Encoding(false), ct);

        // Source files
        if (template.Id == Templates.LabApiId)
        {
            await File.WriteAllTextAsync(Path.Combine(projectDir, "Plugin.cs"),
                Templates.LabApiPlugin(projectName, ns), new UTF8Encoding(false), ct);
        }
        else if (template.Id == Templates.ExiledId)
        {
            await File.WriteAllTextAsync(Path.Combine(projectDir, "Plugin.cs"),
                Templates.ExiledPlugin(projectName, ns), new UTF8Encoding(false), ct);
            await File.WriteAllTextAsync(Path.Combine(projectDir, "Config.cs"),
                Templates.ExiledConfig(ns), new UTF8Encoding(false), ct);
        }
        else if (template.Id == Templates.ClassLibraryId)
        {
            await File.WriteAllTextAsync(Path.Combine(projectDir, "Class1.cs"),
                Templates.ClassLibrary(projectName, ns), new UTF8Encoding(false), ct);
        }
        else
        {
            await File.WriteAllTextAsync(Path.Combine(projectDir, "Program.cs"),
                Templates.ConsoleProgram(projectName, ns), new UTF8Encoding(false), ct);
        }

        // Project file
        var csprojPath = Path.Combine(projectDir, id + ".csproj");
        var csproj = BuildCsproj(template, projectName, id, ns);
        await File.WriteAllTextAsync(csprojPath, csproj, new UTF8Encoding(false), ct);

        // Solution file (standard Visual Studio format, also understood by the dotnet CLI)
        var slnPath = Path.Combine(rootDir, projectName + ".sln");
        await File.WriteAllTextAsync(slnPath, BuildSolution(projectName, id + ".csproj", id), new UTF8Encoding(false), ct);

        // Optional automatic SCP:SL server references
        var project = LoadProject(csprojPath);
        if (template.IsScp && !string.IsNullOrWhiteSpace(serverManagedFolder) && Directory.Exists(serverManagedFolder))
        {
            await ScpReferenceService.AddCoreReferencesAsync(project, serverManagedFolder, template.IsExiled, ct);
            ReloadProject(project);
        }

        if (initGit)
        {
            await ProcessRunner.GitAsync("init -q", rootDir, ct);
            // Use "main" as the initial branch when the repository was just created.
            await ProcessRunner.GitAsync("symbolic-ref HEAD refs/heads/main", rootDir, ct);
        }

        return await OpenAsync(slnPath, ct);
    }

    private static string BuildCsproj(TemplateDefinition template, string projectName, string assemblyName, string rootNamespace)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<Project Sdk=\"Microsoft.NET.Sdk\">");
        sb.AppendLine();
        sb.AppendLine("  <PropertyGroup>");
        sb.AppendLine("    <TargetFramework>" + (template.IsNet8 ? "net8.0" : "net48") + "</TargetFramework>");
        sb.AppendLine("    <OutputType>" + (template.IsConsole ? "Exe" : "Library") + "</OutputType>");
        sb.AppendLine("    <LangVersion>12.0</LangVersion>");
        sb.AppendLine("    <Nullable>enable</Nullable>");
        sb.AppendLine("    <ImplicitUsings>" + (template.IsNet8 ? "enable" : "disable") + "</ImplicitUsings>");
        sb.AppendLine($"    <AssemblyName>{EscapeXml(assemblyName)}</AssemblyName>");
        sb.AppendLine($"    <RootNamespace>{EscapeXml(rootNamespace)}</RootNamespace>");
        sb.AppendLine("    <Version>1.0.0</Version>");
        sb.AppendLine("    <Platforms>AnyCPU</Platforms>");
        if (!template.IsNet8)
            sb.AppendLine("    <NoWarn>$(NoWarn);MSB3270</NoWarn>");
        if (template.IsNet8)
            sb.AppendLine("    <DebugType>portable</DebugType>");
        sb.AppendLine("  </PropertyGroup>");
        sb.AppendLine();

        if (template.Id == Templates.LabApiId)
        {
            sb.AppendLine("  <ItemGroup>");
            sb.AppendLine("    <PackageReference Include=\"Northwood.LabAPI\" Version=\"1.1.7\" />");
            sb.AppendLine("    <PackageReference Include=\"Microsoft.NETFramework.ReferenceAssemblies\" Version=\"1.0.3\">");
            sb.AppendLine("      <PrivateAssets>all</PrivateAssets>");
            sb.AppendLine("      <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>");
            sb.AppendLine("    </PackageReference>");
            sb.AppendLine("  </ItemGroup>");
        }
        else if (template.Id == Templates.ExiledId)
        {
            sb.AppendLine("  <ItemGroup>");
            sb.AppendLine("    <PackageReference Include=\"ExMod.Exiled\" Version=\"9.15.3\" />");
            sb.AppendLine("    <PackageReference Include=\"Microsoft.NETFramework.ReferenceAssemblies\" Version=\"1.0.3\">");
            sb.AppendLine("      <PrivateAssets>all</PrivateAssets>");
            sb.AppendLine("      <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>");
            sb.AppendLine("    </PackageReference>");
            sb.AppendLine("  </ItemGroup>");
        }

        sb.AppendLine("</Project>");
        return sb.ToString();
    }

    private static string BuildSolution(string projectName, string csprojRelativePath, string assemblyName)
    {
        var guid = Guid.NewGuid().ToString("B").ToUpperInvariant();
        var typeGuid = "{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}";
        var sln = new StringBuilder();
        sln.AppendLine("Microsoft Visual Studio Solution File, Format Version 12.00");
        sln.AppendLine("# Visual Studio Version 17");
        sln.AppendLine("VisualStudioVersion = 17.0.31903.59");
        sln.AppendLine("MinimumVisualStudioVersion = 10.0.40219.1");
        sln.AppendLine($"Project(\"{typeGuid}\") = \"{projectName}\", \"{assemblyName}\\{csprojRelativePath.Replace('/', '\\')}\", \"{guid}\"");
        sln.AppendLine("EndProject");
        sln.AppendLine("Global");
        sln.AppendLine("\tGlobalSection(SolutionConfigurationPlatforms) = preSolution");
        sln.AppendLine("\t\tDebug|Any CPU = Debug|Any CPU");
        sln.AppendLine("\t\tRelease|Any CPU = Release|Any CPU");
        sln.AppendLine("\tEndGlobalSection");
        sln.AppendLine("\tGlobalSection(ProjectConfigurationPlatforms) = postSolution");
        sln.AppendLine($"\t\t{guid}.Debug|Any CPU.ActiveCfg = Debug|Any CPU");
        sln.AppendLine($"\t\t{guid}.Debug|Any CPU.Build.0 = Debug|Any CPU");
        sln.AppendLine($"\t\t{guid}.Release|Any CPU.ActiveCfg = Release|Any CPU");
        sln.AppendLine($"\t\t{guid}.Release|Any CPU.Build.0 = Release|Any CPU");
        sln.AppendLine("\tEndGlobalSection");
        sln.AppendLine("\tGlobalSection(SolutionProperties) = preSolution");
        sln.AppendLine("\t\tHideSolutionNode = FALSE");
        sln.AppendLine("\tEndGlobalSection");
        sln.AppendLine("EndGlobal");
        return sln.ToString();
    }

    public static Task<SolutionInfo> OpenAsync(string path, CancellationToken ct = default)
    {
        path = Path.GetFullPath(path.Trim());
        if (File.Exists(path))
        {
            var ext = Path.GetExtension(path);
            if (ext.Equals(".sln", StringComparison.OrdinalIgnoreCase))
                return Task.FromResult(LoadSolution(path));
            if (ext.Equals(".csproj", StringComparison.OrdinalIgnoreCase))
            {
                var project = LoadProject(path);
                var root = Path.GetDirectoryName(path)!;
                var solution = new SolutionInfo { FilePath = path, RootDirectory = root, PreferredProjectPath = path };
                solution.Projects.Add(project);
                return Task.FromResult(solution);
            }
            throw new InvalidOperationException("Supported files are .sln and .csproj.");
        }

        if (Directory.Exists(path))
        {
            var dir = new DirectoryInfo(path);
            var sln = dir.EnumerateFiles("*.sln").OrderBy(f => f.Name).FirstOrDefault();
            if (sln != null)
                return Task.FromResult(LoadSolution(sln.FullName));
            var csproj = dir.EnumerateFiles("*.csproj").OrderBy(f => f.Name).FirstOrDefault();
            if (csproj != null)
                return OpenAsync(csproj.FullName, ct);
            return Task.FromResult(new SolutionInfo { FilePath = path, RootDirectory = path, IsFolderOnly = true });
        }

        throw new FileNotFoundException("Project or solution was not found.", path);
    }

    private static SolutionInfo LoadSolution(string slnPath)
    {
        var root = Path.GetDirectoryName(slnPath)!;
        var solution = new SolutionInfo { FilePath = slnPath, RootDirectory = root };
        var text = File.ReadAllText(slnPath);
        var regex = new Regex("^Project\\(\"\\{[^}]+\\}\"\\)\\s*=\\s*\"[^\"]*\",\\s*\"([^\"]+\\.csproj)\"", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        foreach (Match match in regex.Matches(text))
        {
            var rel = match.Groups[1].Value.Replace('\\', Path.DirectorySeparatorChar);
            var csproj = Path.GetFullPath(Path.Combine(root, rel));
            if (!File.Exists(csproj)) continue;
            try
            {
                solution.Projects.Add(LoadProject(csproj));
            }
            catch
            {
                // A broken project should not hide the rest of the solution.
            }
        }
        return solution;
    }

    public static ProjectInfo LoadProject(string csprojPath)
    {
        csprojPath = Path.GetFullPath(csprojPath);
        var dir = Path.GetDirectoryName(csprojPath)!;
        var doc = XDocument.Load(csprojPath, LoadOptions.PreserveWhitespace);
        var root = doc.Root ?? throw new InvalidOperationException("Invalid csproj file.");
        var isSdk = root.Attribute("Sdk") != null || root.Elements().Any(e => e.Name.LocalName == "Sdk");
        XNamespace ns = isSdk ? XNamespace.None : MsbuildNs;
        if (ns == XNamespace.None && root.Name.Namespace != XNamespace.None)
            ns = root.Name.Namespace;

        string? Prop(string name) => root.Descendants(ns + name).Select(e => e.Value.Trim()).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

        var name = Path.GetFileNameWithoutExtension(csprojPath);
        var target = Prop("TargetFramework") ?? Prop("TargetFrameworks")?.Split(';').FirstOrDefault()?.Trim() ?? "net48";
        var outputType = Prop("OutputType") ?? "Library";
        var assembly = Prop("AssemblyName") ?? name;
        var nsName = Prop("RootNamespace") ?? assembly;

        var project = new ProjectInfo
        {
            Name = name,
            CsprojPath = csprojPath,
            TargetFramework = target,
            OutputType = outputType,
            AssemblyName = assembly,
            RootNamespace = nsName,
            LangVersion = Prop("LangVersion") ?? "latest",
        };

        var versionOverride = Prop("Version");
        foreach (var itemGroup in root.Elements(ns + "ItemGroup"))
        {
            foreach (var el in itemGroup.Elements())
            {
                var local = el.Name.LocalName;
                var include = el.Attribute("Include")?.Value?.Trim();
                if (string.IsNullOrWhiteSpace(include)) continue;

                if (local.Equals("Reference", StringComparison.OrdinalIgnoreCase))
                {
                    var hint = el.Element(ns + "HintPath")?.Value?.Trim();
                    hint = ResolveMsbuildPath(hint, dir);
                    var refName = include.Split(',')[0].Trim();
                    project.References.Add(new ReferenceInfo { Kind = ReferenceKind.Assembly, Name = refName, HintPath = hint });
                }
                else if (local.Equals("PackageReference", StringComparison.OrdinalIgnoreCase))
                {
                    var version = el.Attribute("Version")?.Value?.Trim() ?? el.Element(ns + "Version")?.Value?.Trim();
                    project.References.Add(new ReferenceInfo { Kind = ReferenceKind.Package, Name = include, Version = version });
                }
                else if (local.Equals("ProjectReference", StringComparison.OrdinalIgnoreCase))
                {
                    var full = ResolveMsbuildPath(include, dir) ?? include;
                    project.References.Add(new ReferenceInfo
                    {
                        Kind = ReferenceKind.Project,
                        Name = Path.GetFileNameWithoutExtension(include.Replace('\\', '/')),
                        HintPath = full,
                    });
                }
            }
        }
        return project;
    }

    private static string? ResolveMsbuildPath(string? value, string projectDir)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        v = v.Replace("$(MSBuildThisFileDirectory)", projectDir + Path.DirectorySeparatorChar)
             .Replace("$(MSBuildProjectDirectory)", projectDir);
        if (v.Contains("$(")) return v; // unresolved MSBuild variable - keep as-is for display
        return Path.GetFullPath(Path.IsPathRooted(v) ? v : Path.Combine(projectDir, v.Replace('\\', Path.DirectorySeparatorChar)));
    }

    public static bool ReferencePathExists(string? hintPath)
    {
        if (string.IsNullOrWhiteSpace(hintPath)) return false;
        if (hintPath.Contains("$(")) return true; // unresolved MSBuild property; cannot verify here
        try
        {
            if (File.Exists(hintPath)) return true;
            // Case-insensitive fallback for Linux filesystems.
            var dir = Path.GetDirectoryName(hintPath);
            var name = Path.GetFileName(hintPath);
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(name) || !Directory.Exists(dir)) return false;
            return Directory.EnumerateFiles(dir).Any(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    public static void ReloadProject(ProjectInfo project)
    {
        var fresh = LoadProject(project.CsprojPath);
        project.TargetFramework = fresh.TargetFramework;
        project.OutputType = fresh.OutputType;
        project.AssemblyName = fresh.AssemblyName;
        project.RootNamespace = fresh.RootNamespace;
        project.LangVersion = fresh.LangVersion;
        project.References.Clear();
        project.References.AddRange(fresh.References);
    }

    // ---------------------------------------------------------------------
    // Reference editing
    // ---------------------------------------------------------------------

    private static XDocument LoadEditable(string csprojPath, out XNamespace ns)
    {
        var doc = XDocument.Load(csprojPath);
        var root = doc.Root!;
        ns = root.Name.Namespace;
        return doc;
    }

    private static XElement GetOrCreateItemGroup(XDocument doc, XNamespace ns)
    {
        var root = doc.Root!;
        var group = root.Elements(ns + "ItemGroup").LastOrDefault();
        if (group == null)
        {
            group = new XElement(ns + "ItemGroup");
            root.Add(group);
        }
        return group;
    }

    private static void SaveEditable(XDocument doc, string path)
    {
        doc.Save(path);
    }

    public static async Task<bool> AddAssemblyReferenceAsync(ProjectInfo project, string name, string dllPath, bool copyLocal = false, CancellationToken ct = default)
    {
        if (!File.Exists(dllPath))
            throw new FileNotFoundException("Reference file was not found.", dllPath);

        var doc = LoadEditable(project.CsprojPath, out var ns);
        var full = Path.GetFullPath(dllPath);
        var existing = doc.Root!.Descendants(ns + "Reference")
            .FirstOrDefault(e => string.Equals(e.Attribute("Include")?.Value?.Split(',')[0].Trim(), name, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            // Update the hint path if the user pointed at a new copy of the same assembly.
            var hint = existing.Element(ns + "HintPath");
            if (hint == null)
            {
                hint = new XElement(ns + "HintPath");
                existing.Add(hint);
            }
            hint.Value = full;
            if (existing.Element(ns + "Private") == null)
                existing.Add(new XElement(ns + "Private", copyLocal ? "true" : "false"));
            SaveEditable(doc, project.CsprojPath);
            ReloadProject(project);
            return false;
        }

        var reference = new XElement(ns + "Reference",
            new XAttribute("Include", name),
            new XElement(ns + "HintPath", full),
            new XElement(ns + "Private", copyLocal ? "true" : "false"));
        GetOrCreateItemGroup(doc, ns).Add(reference);
        SaveEditable(doc, project.CsprojPath);
        ReloadProject(project);
        await Task.CompletedTask;
        return true;
    }

    public static Task<bool> AddPackageReferenceAsync(ProjectInfo project, string packageId, string version)
    {
        var doc = LoadEditable(project.CsprojPath, out var ns);
        var existing = doc.Root!.Descendants(ns + "PackageReference")
            .FirstOrDefault(e => string.Equals(e.Attribute("Include")?.Value, packageId, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            existing.SetAttributeValue("Version", version);
        }
        else
        {
            GetOrCreateItemGroup(doc, ns).Add(new XElement(ns + "PackageReference",
                new XAttribute("Include", packageId),
                new XAttribute("Version", version)));
        }
        SaveEditable(doc, project.CsprojPath);
        ReloadProject(project);
        return Task.FromResult(existing == null);
    }

    public static Task<bool> AddProjectReferenceAsync(ProjectInfo project, ProjectInfo other)
    {
        var doc = LoadEditable(project.CsprojPath, out var ns);
        var relative = Path.GetRelativePath(project.Directory, other.CsprojPath).Replace('/', '\\');
        var existing = doc.Root!.Descendants(ns + "ProjectReference")
            .FirstOrDefault(e => string.Equals(e.Attribute("Include")?.Value?.Replace('/', '\\'), relative, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
            return Task.FromResult(false);

        GetOrCreateItemGroup(doc, ns).Add(new XElement(ns + "ProjectReference",
            new XAttribute("Include", relative)));
        SaveEditable(doc, project.CsprojPath);
        ReloadProject(project);
        return Task.FromResult(true);
    }

    public static Task<bool> RemoveReferenceAsync(ProjectInfo project, ReferenceInfo reference)
    {
        var doc = LoadEditable(project.CsprojPath, out var ns);
        XElement? target = null;
        switch (reference.Kind)
        {
            case ReferenceKind.Assembly:
                target = doc.Root!.Descendants(ns + "Reference")
                    .FirstOrDefault(e => string.Equals(e.Attribute("Include")?.Value?.Split(',')[0].Trim(), reference.Name, StringComparison.OrdinalIgnoreCase));
                break;
            case ReferenceKind.Package:
                target = doc.Root!.Descendants(ns + "PackageReference")
                    .FirstOrDefault(e => string.Equals(e.Attribute("Include")?.Value, reference.Name, StringComparison.OrdinalIgnoreCase));
                break;
            case ReferenceKind.Project:
                target = doc.Root!.Descendants(ns + "ProjectReference")
                    .FirstOrDefault(e =>
                    {
                        var full = ResolveMsbuildPath(e.Attribute("Include")?.Value, project.Directory);
                        return (!string.IsNullOrEmpty(full) && string.Equals(full, reference.HintPath, StringComparison.OrdinalIgnoreCase))
                            || string.Equals(Path.GetFileNameWithoutExtension(e.Attribute("Include")?.Value?.Replace('\\', '/')), reference.Name, StringComparison.OrdinalIgnoreCase);
                    });
                break;
        }

        if (target == null)
            return Task.FromResult(false);

        target.Remove();
        SaveEditable(doc, project.CsprojPath);
        ReloadProject(project);
        return Task.FromResult(true);
    }

    public static string SafeIdentifier(string name)
    {
        var sb = new StringBuilder();
        foreach (var c in name.Trim())
        {
            if (char.IsLetterOrDigit(c) || c == '_') sb.Append(c);
            else if (char.IsWhiteSpace(c) || c == '-' || c == '.') { /* skip */ }
        }
        if (sb.Length == 0) return "Plugin";
        if (!char.IsLetter(sb[0]) && sb[0] != '_') sb.Insert(0, '_');
        return sb.ToString();
    }

    public static string EscapeXml(string text) => System.Security.SecurityElement.Escape(text) ?? text;

    public static string NewCSharpFileContent(string className, string rootNamespace) => $$"""
using System;

namespace {{rootNamespace}};

public class {{className}}
{
    
}
""";
}
