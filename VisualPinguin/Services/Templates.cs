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
using LabApi.Events.Arguments.PlayerEvents;
using LabApi.Events.Handlers;
using LabApi.Features;
using LabApi.Features.Console;

namespace {{rootNamespace}};

/// <summary>
/// Punkt wejścia pluginu LabAPI.
/// Po zbudowaniu skopiuj plik DLL z folderu bin/Debug/net48 do folderu pluginu serwera
/// (np. ~/.config/SCP Secret Laboratory/LabAPI/plugins/global).
/// </summary>
public class Plugin : LabApi.Loader.Features.Plugins.Plugin
{
    public override string Name => "{{projectName}}";

    public override string Description => "Mój pierwszy plugin SCP: Secret Laboratory.";

    public override string Author => "Twój nick";

    public override Version Version => new(1, 0, 0);

    public override Version RequiredApiVersion { get; } = new(LabApiProperties.CompiledVersion);

    public override void Enable()
    {
        PlayerEvents.Joined += OnPlayerJoined;
        Logger.Info($"{Name} v{Version} został włączony.");
    }

    public override void Disable()
    {
        PlayerEvents.Joined -= OnPlayerJoined;
        Logger.Info($"{Name} został wyłączony.");
    }

    private static void OnPlayerJoined(PlayerJoinedEventArgs ev)
    {
        // Ustaw breakpoint w tej linii (kliknij lewy margines) i naciśnij F9, aby przejść do debugowania.
        Logger.Info($"Gracz {ev.Player.DisplayName} dołączył do serwera.");
        ev.Player.SendBroadcast("Witaj na serwerze!", 5);
    }
}
""";

    public static string ExiledConfig(string rootNamespace) => $$"""
using System.ComponentModel;
using Exiled.API.Interfaces;

namespace {{rootNamespace}};

/// <summary>
/// Konfiguracja pluginu. Exiled zapisuje ją automatycznie do pliku config.yml.
/// </summary>
public sealed class Config : IConfig
{
    [Description("Czy plugin ma być włączony?")]
    public bool IsEnabled { get; set; } = true;

    [Description("Czy wyświetlać komunikaty debugowania?")]
    public bool Debug { get; set; } = false;

    [Description("Treść powitania wysyłanego graczowi po dołączeniu.")]
    public string WelcomeMessage { get; set; } = "Witaj na serwerze!";
}
""";

    public static string ExiledPlugin(string projectName, string rootNamespace) => $$"""
using System;
using Exiled.API.Features;
using Exiled.Events.EventArgs.Player;

namespace {{rootNamespace}};

/// <summary>
/// Punkt wejścia pluginu Exiled. Po zbudowaniu skopiuj DLL do folderu Plugins serwera.
/// </summary>
public class Plugin : Plugin<Config>
{
    public override string Name => "{{projectName}}";

    public override string Prefix => "{{projectName}}";

    public override string Author => "Twój nick";

    public override Version Version => new(1, 0, 0);

    public override void OnEnabled()
    {
        Exiled.Events.Handlers.Player.Verified += OnVerified;
        Log.Info($"{Name} v{Version} został włączony.");
        base.OnEnabled();
    }

    public override void OnDisabled()
    {
        Exiled.Events.Handlers.Player.Verified -= OnVerified;
        Log.Info($"{Name} został wyłączony.");
        base.OnDisabled();
    }

    private void OnVerified(VerifiedEventArgs ev)
    {
        // Kliknij lewy margines (czerwona kropka), aby ustawić breakpoint.
        ev.Player.Broadcast(5, Config.WelcomeMessage);
    }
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

        Console.WriteLine($"Suma = {total}");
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
