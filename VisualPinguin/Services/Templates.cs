namespace VisualPinguin.Services;

public sealed record TemplateDefinition(
    string Id,
    string Name,
    string Framework,
    string Description,
    string Badge,
    string Accent,
    bool IsScp,
    bool IsExiled,
    bool IsConsole,
    bool IsNet8);

public static class Templates
{
    public const string LabApiId = "scpsl-labapi";
    public const string ExiledId = "scpsl-exiled";
    public const string ConsoleId = "console-debug";
    public const string ClassLibraryId = "classlib-net8";

    public static readonly IReadOnlyList<TemplateDefinition> All = new[]
    {
        new TemplateDefinition(
            ConsoleId,
            "Console App (.NET 8)",
            "net8.0 · Console Application",
            "General-purpose .NET 8 console application — a starting point for any C# project and for the debugger (breakpoints, Step, Locals, Watch, Call Stack).",
            ".NET 8",
            "#3FB950",
            IsScp: false,
            IsExiled: false,
            IsConsole: true,
            IsNet8: true),
        new TemplateDefinition(
            ClassLibraryId,
            "Class Library (.NET 8)",
            "net8.0 · Class Library",
            "General-purpose .NET 8 class library — shared code, a NuGet library or a logic layer for any C# application.",
            ".NET 8",
            "#3B82C4",
            IsScp: false,
            IsExiled: false,
            IsConsole: false,
            IsNet8: true),
    };

    public static TemplateDefinition Find(string id) => All.FirstOrDefault(t => t.Id == id) ?? All[0];

    public const string DefaultGitIgnore = """
# Visual pinguin / .NET
bin/
obj/
[Dd]ebug/
[Rr]elease/
x64/
x86/
[Aa][Rr][Mm]/
[Aa][Rr][Mm]64/
bld/
[Ll]og/
[Ll]ogs/

# Visual Studio / IDE
.vs/
.vscode/
.idea/
*.suo
*.user
*.userosscache
*.sln.docstates
*.userprefs
*.rsuser
*.DotSettings.user

# Build results and packages
[Dd]ebugPublic/
[Rr]eleases/
publish/
artifacts/
*.nupkg
*.snupkg
*.pdb
*.tmp
*.cache
*.log

# SCP:SL deployment helpers
deploy/
*.deploy

# OS files
.DS_Store
Thumbs.db
desktop.ini

# Test results
[Tt]est[Rr]esult*/
[Bb]uild[Ll]og.*
*.trx
*.coverage
*.coveragexml
""";

    public static string LabApiPlugin(string projectName, string rootNamespace) => $$"""
using System;

namespace {{rootNamespace}};

public class Plugin
{
    public string Name => "{{projectName}}";
}
""";

    public static string ExiledConfig(string rootNamespace) => $$"""
namespace {{rootNamespace}};

public sealed class Config
{
    public bool IsEnabled { get; set; } = true;
}
""";

    public static string ExiledPlugin(string projectName, string rootNamespace) => $$"""
using System;

namespace {{rootNamespace}};

public class Plugin
{
    public string Name => "{{projectName}}";
}
""";

    public static string ClassLibrary(string projectName, string rootNamespace) => $$"""
namespace {{rootNamespace}};

/// <summary>
/// Starting class for the {{projectName}} library. Add your own types and methods.
/// </summary>
public class Class1
{
    public string Hello(string name)
    {
        return $"Hello, {name}!";
    }
}
""";

    public static string ConsoleProgram(string projectName, string rootNamespace) => $$"""
using System;
using System.Collections.Generic;
using System.Linq;

namespace {{rootNamespace}};

internal class Program
{
    private static void Main(string[] args)
    {
        Console.WriteLine("Hello from Visual pinguin!");
        List<int> numbers = Enumerable.Range(1, 5).ToList();
        int total = 0;

        foreach (int number in numbers)
        {
            int doubled = Double(number);
            total += doubled;
            Console.WriteLine($"{number} x 2 = {doubled}");
        }

        Console.WriteLine($"Sum = {total}");
    }

    private static int Double(int value)
    {
        int result = value * 2;
        return result;
    }
}
""";

    public static string ProjectReadme(string projectName, TemplateDefinition template, string? serverManagedFolder)
    {
        var debugSection = template.IsConsole
            ? """

## Debugging

1. Click the editor gutter next to a line (a red dot appears) or press `F9`.
2. Press `F5` — the project is built and started under the debugger.
3. Use `F10` (Step Over), `F11` (Step Into), `Shift+F11` (Step Out) and watch **Locals**, **Watch**, **Call Stack** and **Debug Console**.
"""
            : string.Empty;

        var refs = serverManagedFolder != null
            ? $"\nServer managed folder: `{serverManagedFolder}`\n"
            : string.Empty;

        return $"""
# {projectName}

Project created in **Visual pinguin** from the **{template.Name}** template.

- Target framework: `{template.Framework}`
- Project file: `{projectName}.csproj`
- `.gitignore`: ready (folders `bin/`, `obj/`, `.vs/` and temporary files are ignored)
{refs}{debugSection}
""";
    
    }
}
