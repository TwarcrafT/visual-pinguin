# Visual pinguin (Work in progress)

**A universal, Visual Studio 2022–inspired C#/.NET IDE for Linux**, built with Avalonia 11, AvaloniaEdit, Roslyn and netcoredbg.

![Linguistic style](https://img.shields.io/badge/language-C%23-239120) ![Runtime](https://img.shields.io/badge/.NET-8.0-512BD4) ![UI](https://img.shields.io/badge/UI-Avalonia%2011-8B5CF6)

## Features

- **Visual Studio 2022 dark theme** with a dedicated VS2022 C# syntax palette (comments, keywords, types, strings, numbers, method calls).
- **Universal C#/.NET workflow**: open any `.sln`, `.csproj` or folder, create Console App or Class Library projects for .NET 8, or work on existing codebases.
- **Editor**: AvaloniaEdit with line numbers, current-line highlight, undo/redo, find panel, C# syntax highlighting and **Ctrl + mouse wheel zoom**.
- **IntelliSense**: local Roslyn completion (members, types, namespaces, keywords), code snippets (`cw`, `prop`, `for`, `foreach`, `class`, `try`, `main`, …) and a small local learner that adapts to your identifiers. No AI service and no code leaves your machine.
- **Solution Explorer on the right**, with Git Changes and Properties underneath it. It shows projects, dependencies, references, Properties nodes and files; it respects `.gitignore` rules (including nested `.gitignore`, negations and directory patterns), with an optional “Show ignored files” mode.
- **Reference Manager**: Assemblies / Projects / COM / Browse / Recent tabs. Add NuGet packages, DLLs, project references or any assembly from disk.
- **Build**: `Build`, `Rebuild`, `Clean`, `Restore`, cancelable builds, Error List with diagnostics navigation, Output channels (Build / Debug / Git / Deploy / Tests).
- **Debugger (netcoredbg, net8.0 console apps)**: breakpoints in the gutter (or F9), Start / Continue (F5), Pause, Stop (Shift+F5), Restart (Ctrl+Shift+F5), Step Over / Into / Out (F10 / F11 / Shift+F11), current-line highlight, Locals (expandable), Watch, Call Stack and Debug Console expression evaluation.
- **Git integration**: Git Changes panel with stage/unstage/commit, branch display, repository initialization and a `.gitignore` editor. Ordinary `.NET` build output is never staged.
- **Terminal**: built-in bash command runner with `cd`, history and clear.
- **Layout**: dockable/visible side and bottom panels, persisted window size and configuration, VS2022-style dark shell.

## Requirements

- Linux with X11/XWayland
- .NET 8 SDK (`dotnet`)
- `git` (for Git features)
- Optional: `bash` (built-in terminal)

## Run from source

```bash
cd VisualPinguin
dotnet run
```

Or build a release bundle:

```bash
dotnet publish VisualPinguin/VisualPinguin.csproj -c Release -o dist
./dist/VisualPinguin
```

`netcoredbg` is bundled under `tools/netcoredbg/` and copied to `tools/netcoredbg/` in the output directory.

## Quick start

1. Start **Visual pinguin**.
2. Choose **Console App (.NET 8)** or **Class Library (.NET 8)**, or open an existing `.sln` / `.csproj` / folder.
3. Click the editor gutter on a line to add a breakpoint, then press **F5** to debug.
4. Use **Ctrl + mouse wheel** to zoom the editor.
5. Open **Git Changes** (below Solution Explorer on the right) to stage and commit changes.

### Keyboard shortcuts

| Shortcut | Action |
| --- | --- |
| `F5` | Start / Continue debugging |
| `F9` | Toggle breakpoint |
| `F10` / `F11` / `Shift+F11` | Step Over / Step Into / Step Out |
| `Shift+F5` / `Ctrl+Shift+F5` | Stop / Restart debugging |
| `Ctrl+F5` | Start without debugging |
| `Ctrl+Shift+B` | Build solution |
| `Ctrl+Space` | Show IntelliSense |
| `Ctrl+F` | Find in file |
| `Ctrl+Shift+N` | New project |
| `Ctrl+Shift+O` | Open solution or project |
| `Ctrl+Shift+S` | Save all |
| `Ctrl + mouse wheel` | Zoom editor font |

## Notes

- The debugger runs **.NET 8 console applications** (`net8.0`). Class libraries and `.NET Framework 4.8` projects are built; for libraries, F5 can build and deploy the output DLL to a configured folder.
- Reference Manager **COM** tab is empty on Linux (COM is Windows-only).
- The project uses a custom `.gitignore` engine plus `git` CLI for staging, committing and status.

## Project layout

```
VisualPinguin/
  VisualPinguin/            Avalonia desktop application
    Controls/               CodeEditor + breakpoint margin + debug line renderer
    Models/                 Data models
    Services/               Build, Git, debugger (DAP), Roslyn completion, templates, settings
    Styles/                 Palette, icons and control factories
    Views/                  Main window (partial), dialogs, start page, panels
    Assets/                 Icons, VS2022 C# syntax definition
  tools/netcoredbg/         Bundled debugger (MIT, Samsung)
```

## License

MIT. See [LICENSE](LICENSE).
