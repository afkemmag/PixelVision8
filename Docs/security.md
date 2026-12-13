Pixel Vision 8 runs game code with the same permissions as the runner itself. Treat a game disk (a game folder, `.pv8` file, or `.zip` file) like an executable: **only run disks from sources you trust.** Neither the Lua nor the C# path is a sandbox today. The opt-in [restricted mode](#restricted-mode-opt-in-hardening-not-a-sandbox) removes the most direct ways for a Lua game to reach your files, but it is a hardening layer, not a security boundary.

This page describes what game code can reach in the current code base, the opt-in restricted mode, how the Lua debugger is exposed, and a proposal for a future isolated mode. Source paths are relative to the repository root.

## Threat Model in Plain Language

- A disk's code runs inside the Pixel Vision 8 process, as your operating system user. There is no separate process, container, or permission prompt between the game and your computer.
- A disk you open can come from anywhere. You can drag a folder, `.pv8` or `.zip` file onto the window (`DesktopRunner.OnFileDropped` → `WorkspaceServicePlus.MountDisk`, `SDK/Editor/Services/WorkspaceServicePlus.cs:169-198`) or pass one on the command line (`DesktopRunner.ParseArguments`, `SDK/Platforms/Runner/DesktopRunner.cs:157-165`). Pixel Vision 8 does not sign or verify disks.
- The virtual filesystem (`/Game`, `/Workspace`, and the other mounts) organizes files for tools and games. It keeps well-behaved file APIs inside their mounts, but it is **not** a security boundary against hostile code. See the sections below for the ways around it.
- Archive imports are bounded, and physical mounts reject path traversal, but those checks protect against malformed or unexpected files. They do not make running untrusted code safe.

If you want to inspect an untrusted disk, unzip it and read its `.lua` and `.cs` files in a text editor instead of running it, or run it in a disposable virtual machine or OS user account that has no access to your files.

## Restricted Mode (Opt-in Hardening, Not a Sandbox)

Restricted mode limits what a **game** disk's Lua code can reach in the Desktop runner. It is **off by default**; with it off, nothing on this page changes. It is not a security boundary. Game code still runs inside the runner process, so keep running only disks you trust (see [What restricted mode does not protect against](#what-restricted-mode-does-not-protect-against)).

### Turning It On

Add this setting to your user BIOS file, `/User/user-bios.json`, and restart Pixel Vision 8. `/User/` is `Documents/<SystemName>/` when the workspace is enabled, otherwise `<LocalApplicationData>/<SystemName>/` (see [Virtual Filesystem Mounts](#virtual-filesystem-mounts-desktop-runner)):

```json
"RestrictedMode": "True"
```

Any value other than `true` (case-insensitive), or no value, leaves restricted mode off. The runner checks the setting each time it loads a disk (`DesktopRunner.Load`), so a change a Pixel Vision OS tool makes through `WriteBiosData` applies from the next disk it loads. Restricted games cannot call `WriteBiosData`.

Restricted mode is a BIOS setting rather than a launch flag because it should persist between launches, and because `DesktopRunner.ParseArguments` treats unrecognized arguments as disk paths. A launch flag can be added later.

### Games and Pixel Vision OS Tools

The runner decides when it loads a disk (`RestrictedModePolicy.IsSystemPath`, `SDK/Runner/Services/RestrictedModePolicy.cs`):

- **Pixel Vision OS tools keep full access.** These are disks loaded from under the `/PixelVisionOS/` mount: the boot, load and error tools named in the BIOS (`BootTool`, `LoadTool`, `ErrorTool`), Workspace Explorer and the other editor tools. `/PixelVisionOS/` is a merged view of `/App/PixelVisionOS/` and `/Workspace/System/` (`WorkspaceServicePlus.cs:71-92`), so **anything in `Workspace/System` is trusted**. A disk you ran with restricted mode off, or a full-trust tool, could have written a tool there.
- **Every other disk is a game.** This covers disks under `/Disks/`, `/Workspace/` and `/User/`, disks you drop on the window, and disks passed on the command line. A path that only looks like an OS path (different case, `.` or `..` segments, backslashes) is also treated as a game.

### What a Restricted Lua Game Gets

- **Standard library.** The script is created with MoonSharp's `CoreModules.Preset_SoftSandbox` (`SDK/Lua/Chips/Game/LuaGameChip.cs`). It has no `io` module. It has no `os` system functions (`os.remove`, `os.rename`, `os.getenv`, `os.exit`, `os.execute`, `os.tmpname`), but keeps `os.time`, `os.clock`, `os.date` and `os.difftime`. It has no `load`, `loadsafe`, `loadfile`, `loadfilesafe` or `dofile`.
- **Module loading.** `require` is put back and resolves modules only through the runner's virtual-filesystem script loader (`ScriptLoaderUtil`: `/Game/`, `/Game/Src/` and the shared `Libs` folders). `LoadScript` works as before. If no virtual-filesystem loader is installed, script loading fails instead of falling back to MoonSharp's host file loader.
- **Game chip APIs.** All `LuaGameChip` APIs are unchanged, including drawing, sound, input, timers, `LoadScript`, `AddScript`, metadata, and `ReadSaveData`/`WriteSaveData`, which only touch the game's own save data.
- **Runner APIs.** From `LuaService` only `ControllerConnected`, `SystemName`, `SystemVersion`, `CurrentTime` and `OperatingSystem` are registered, and `print` still goes to the runner log (`SDK/Lua/Services/LuaService.Restricted.cs`). Nothing else from `LuaService` is registered. That covers the workspace file APIs (`ReadText`, `SaveText`, `Save`, `Delete`, `MoveTo`, `CopyTo`, `GetEntities`, `Zip`, `CreateDisk` and the rest), `ReadBiosData`/`WriteBiosData`, `DocumentPath`/`TmpPath`, `ShutdownSystem`, `QuitCurrentTool`, `MountDisk`/`EjectDisk`/`RebuildWorkspace`/`DiskPaths`/`SharedLibPaths`, `LoadGame`, the clipboard, `RunBackgroundScript`, the export status APIs, `PlayWav`/`StopWav`, display and volume settings (which persist to the BIOS), `EnableAutoRun`, `RefreshActionKeys` and `gameEditor`.

### C# Disks

In restricted mode the Desktop runner refuses any game disk it would otherwise compile with Roslyn: `runnerType` is `csharp`, or no `runnerType` is set (`DesktopRunner.Load`). It shows the error screen and writes the reason to the log before anything is compiled. Pixel Vision OS tools are not affected.

### What Restricted Mode Does Not Protect Against

- **It is still one process.** A bug in MoonSharp or in the .NET interop layer that exposes chip objects to Lua could let a game escape the Lua environment and act with your permissions. The interop surface has not been audited.
- **Denial of service.** A game can still loop forever or use up memory and freeze the runner.
- **Full-trust code paths.** Pixel Vision OS tools, background scripts (only OS tools can start them, and they still use `Preset_Default`), and the Lua debugger behave as before. Restricted mode does not apply to the Lua Runner, Roslyn Runner or CSharp Runner.
- **Reads inside the virtual filesystem.** A game can still read its own disk and the shared library folders through `require` and `LoadScript`.
- **Visibility.** The window title does not show whether restricted mode is on.

## Lua Games

Lua games run in [MoonSharp](https://www.moonsharp.org/) 2.0.0 (`Runners/Desktop/PixelVision8.DesktopRunner.csproj`, `Runners/LuaRunner/PixelVision8.LuaRunner.csproj`) inside the runner process.

### Standard Lua Modules

The game script is created with `CoreModules.Preset_Default` (`SDK/Lua/Chips/Game/LuaGameChip.cs`), unless [restricted mode](#restricted-mode-opt-in-hardening-not-a-sandbox) is on and the disk is a game. Background scripts started with `RunBackgroundScript` use the same preset (`SDK/Editor/Exporters/BackgroundScriptRunner.cs:41`). In MoonSharp, `Preset_Default` is the soft sandbox preset **plus** `LoadMethods`, `OS_System` and `IO`. Only the `debug` module is left out. See `CoreModules.cs` in MoonSharp, vendored at `Build/Templates/UnityRunner/Assets/Plugins/MoonSharp/Interpreter/Modules/CoreModules.cs:89-103`.

Pixel Vision 8 does not replace MoonSharp's platform accessor. `SDK/Editor/Services/LuaPlatformAccessorService.cs` routes `io`/`os` file calls through the workspace, but nothing installs it. No code assigns `Script.GlobalOptions.Platform`. MoonSharp's default accessor is used. On .NET (the `netstandard1.6` package build that the .NET 10 runners consume), that accessor is `DotNetCorePlatformAccessor`. Its methods call the host APIs directly, as shown in the vendored copy at `Build/Templates/UnityRunner/Assets/Plugins/MoonSharp/Interpreter/Platforms/DotNetCorePlatformAccessor.cs`. In practice, a Lua game can:

- **Read and write host files directly.** `io.open` and the other `io` functions open real paths through `FileStream`. They do not go through the virtual filesystem, and the mount and traversal checks do not apply. Access is limited only by your OS user's permissions.
- **Delete and rename host files.** It can call `os.remove` and `os.rename`.
- **Read environment variables and exit the process.** It can call `os.getenv` and `os.exit`.
- **Compile and run Lua code from strings.** It can call `load`.

`os.execute` is not supported by MoonSharp's .NET Core accessor and returns `nil` instead of starting a process. Do not treat this as a boundary. The other capabilities are enough to change your files.

Module loading (`require`, `dofile`, `loadfile`, `LoadScript`) goes through a custom script loader, not the host filesystem:

- Desktop runner: `ScriptLoaderUtil` (`SDK/Platforms/Runner/DesktopRunner.cs:247`, `SDK/Workspace/Utils/ScriptLoaderUtil.cs:44-90`) reads from `/Game/`, `/Game/Src/`, and the shared library folders in the virtual filesystem.
- Lua Runner: `ScriptLoader` (`SDK/Platforms/Runner/LuaRunner.cs:51`, `:143-185`) reads `Path.Combine(RootPath, file)` from the host disk without a containment check.

### Pixel Vision 8 APIs Exposed to Lua (Desktop Runner)

In the Desktop runner, any disk whose `runnerType` is not `csharp` gets a `LuaService` (`SDK/Platforms/Runner/DesktopRunner.cs:1184-1186`, `:1659-1669`). `LuaGameChip.Configure` then registers every `[RegisterLuaService]` method on its script (`SDK/Lua/Services/LuaService.cs:31-64`, `:89-101`). Ordinary games and Pixel Vision OS tools get the same APIs unless [restricted mode](#restricted-mode-opt-in-hardening-not-a-sandbox) is on. Disks are not treated differently based on where they came from. The APIs include:

- **Workspace file APIs** (`SDK/Lua/Services/LuaService.SystemIO.cs:17-80`): `ReadText`, `SaveText`, `ReadJson`, `Save`, `ReadImage`, `SaveImage`, `CreateDirectory`, `MoveTo`, `CopyTo`, `Delete`, `PathExists`, `GetEntities`, `GetEntitiesRecursive`, `Zip`, `CreateDisk`, and the deprecated `ReadTextFile` and `SaveTextToFile`. These take virtual paths and work on any mount listed below. Writes and deletes are included.
- **Runner settings and state**: `ReadBiosData` and `WriteBiosData` (`LuaService.SystemIO.cs:69-71`) read and change persisted runner settings. `DocumentPath` and `TmpPath` (`:73-74`) return host paths. `ShutdownSystem` and `QuitCurrentTool` (`:78-79`) close the runner or the current tool.
- **Disk management** (`SDK/Lua/Services/LuaService.Disks.cs`): `MountDisk`, `EjectDisk`, `RebuildWorkspace` and `DiskPaths`. **Game loading** (`LuaService.Load.cs`): `LoadGame`.
- **Clipboard** (`LuaService.Clipboard.cs`): `GetClipboardText` reads the system clipboard, and `SetClipboardText` replaces it.
- **Background scripts** (`LuaService.Threading.cs`): `RunBackgroundScript` runs another script on a background thread.

The Lua Runner (`SDK/Platforms/Runner/LuaRunner.cs`) does not register `LuaService`. It still uses `Preset_Default`, so the standard `io` and `os` access above still applies.

### Virtual Filesystem Mounts (Desktop Runner)

| Virtual path | Backing location | Source |
| --- | --- | --- |
| `/App/` | The runner's `Content` folder next to the executable | `SDK/Platforms/Runner/DesktopRunner.cs:545-549`, `Runners/Desktop/Program.cs` |
| `/Storage/`, `/Tmp/` | `<LocalApplicationData>/<SystemName>/` and its `Tmp` subfolder | `DesktopRunner.cs:605-628` |
| `/User/` | `<workspacePath>/<SystemName>/` (Documents by default) when workspace creation is enabled, otherwise `/Storage/` | `DesktopRunner.cs:656-679` |
| `/Workspace/` | `Workspace` inside `/User/` when workspace creation is enabled | `DesktopRunner.cs:697-704`, `SDK/Editor/Services/WorkspaceServicePlus.cs:48-69` |
| `/PixelVisionOS/` | Merged view of `/App/PixelVisionOS/` and `/Workspace/System/` | `WorkspaceServicePlus.cs:71-92` |
| `/Disks/<name>/` | Each mounted disk folder or archive | `WorkspaceServicePlus.cs:169-198`, `:368-379` |
| `/Game/` | The running game | `SDK/Workspace/Services/WorkspaceService.cs:275-312` |

Folder-backed mounts are `PhysicalFileSystem` instances. These checks are already on `master` (merged in #9 and #10):

- `PhysicalFileSystem.GetPhysicalPath` rejects `.`, `..`, separators and Windows device names. It also rejects any path that resolves outside the mount root, and it refuses to follow symbolic links or junctions inside the mount (`SDK/Workspace/Workspace/FileSystems/PhysicalFileSystem.cs:133-186`).
- `.pv8` and `.zip` disks are read into memory with entry-count and size limits (`ZipImportLimits`, `SDK/Workspace/Workspace/FileSystems/ZipFileSystem.cs:28-60`). The defaults are 4,096 entries, 64 MiB of archive data, 32 MiB per file and 256 MiB expanded.

These checks keep Pixel Vision 8's own file APIs inside the mounts. They do not affect Lua's `io` and `os` modules or C# code, which work on the host filesystem directly.

## C# Games

C# game code always runs as normal .NET code in the runner process.

- **Roslyn (source disks).** When a disk's `runnerType` is `csharp`, the Desktop runner reads its `.cs` files from the virtual filesystem and compiles them with Roslyn. It loads the result with `Assembly.Load` into the default load context, then creates its `GameChip` subclass (`SDK/Platforms/Runner/DesktopRunner.cs:1547-1650`). The Roslyn Runner does the same from its `Content` folder (`SDK/Platforms/Runner/RoslynRunner.cs:162-267`).
- **Precompiled.** The CSharp Runner builds the game into the executable (`SDK/Platforms/Runner/CSharpRunner.cs`, `Runners/CSharpRunner/Program.cs`).

The Roslyn compilation uses a short `MetadataReference` list (`DesktopRunner.cs:1575-1588`, `RoslynRunner.cs:191-202`). The code comment above it says it excludes `System.IO.File` and `System.Net` for security. **That list is not a security boundary:**

- The list includes `System.Private.CoreLib`. On .NET 10, CoreLib defines `System.IO.File`, `FileStream`, `Environment`, `Thread`, reflection, and `AssemblyLoadContext`. Game code can compile against them directly.
- The list also includes the engine assemblies (`Pixel Vision 8`, `PixelVision8.MonoVision`, or `Roslyn Runner`). All their public types are available to game code, including the runner and workspace services.
- At run time, compiled code has full trust. It can use reflection to load any assembly the runtime can find and call any API, whether or not it was referenced at compile time. .NET has no Code Access Security, and nothing checks the generated IL.

In short, a C# disk can do anything your OS user can do: read and write files, open network connections, start processes, and so on. [Restricted mode](#restricted-mode-opt-in-hardening-not-a-sandbox) does not sandbox C# games; it refuses to compile them.

## Lua Debugger

The Desktop runner hosts a VS Code debug adapter for Lua games:

- **Listening.** `DesktopRunner`'s constructor always creates and starts `MoonSharpVsCodeDebugServer(1985)` (`SDK/Platforms/Runner/DesktopRunner.cs:150-151`). It listens only on the loopback interface, `127.0.0.1:1985` (`SDK/Lua/Debugger/MoonSharpVsCodeDebugServer.cs:193-206`). Other machines cannot connect to it. Any process running on the same machine can, and the protocol has no authentication. The Lua Runner, Roslyn Runner and CSharp Runner do not start the server.
- **Attaching.** A game's script is attached only when its Lua code calls `DebuggerAttached()` during loading. `DebuggerAttached` is registered only while the runner is in `RunnerMode.Loading` (`SDK/Lua/Services/LuaService.Debug.cs:14-15`, `DesktopRunner.AwaitDebuggerAttach` at `DesktopRunner.cs:433-448`). Before that, a connected client gets an empty session (`MoonSharpVsCodeDebugServer.cs:279-286`).
- **What a client can do.** An attached client can set breakpoints, pause, step, read variables, and evaluate watch expressions. Evaluation uses MoonSharp dynamic expressions (`SDK/Lua/Debugger/AsyncDebugger.cs:322-326`), which reject function calls and function definitions in MoonSharp 2.0. That limits evaluation, but a client can still read any value the game holds.

The port is opened whenever the Desktop runner starts, whether or not you use the debugger. On shared or multi-user machines, keep in mind that other local processes can connect to it. Making the listener opt-in, for example behind a launch flag or BIOS setting, would be a reasonable follow-up.

## Future: Isolated Mode (Proposal)

> **This section is a design proposal. The process sandbox, the custom platform accessor and the WebAssembly options are not implemented.** Only the in-process Lua hardening from item 3 exists, as the opt-in [restricted mode](#restricted-mode-opt-in-hardening-not-a-sandbox), which is not a security boundary.

To let users open untrusted disks more safely, Pixel Vision 8 would need a real isolation boundary. The OS process is the smallest practical one.

1. **Out-of-process game runner.**
   - Run game code in a separate, low-privilege child process.
   - The parent (window, input, audio, file access) and the child communicate over a small, explicit protocol. The child sends chip calls or frame and sound buffers. The parent sends input and responses to file requests that it has approved.
   - Give the child no file handles beyond the disk's own data, plus an approved per-game save location.
   - Restrict the child with OS mechanisms: an AppContainer or a restricted token with a Job Object on Windows, seccomp, namespaces, or bubblewrap/Flatpak on Linux, and the App Sandbox on macOS.
   - Disable the debugger in this mode, or bind it to a per-session token.
2. **`AssemblyLoadContext` is not a security boundary.** A collectible `AssemblyLoadContext` helps with unloading and hot reload of Roslyn games. Code loaded into it still shares the process, the full framework and the same permissions. It must not be presented as isolation. Restricting references or scanning IL is also bypassable and should not be relied on alone.
3. **Lua inside the child.**
   - Create scripts with `CoreModules.Preset_SoftSandbox` (no `io`, `os` system functions or `load*`).
   - Install a custom platform accessor that rejects host IO.
   - Register only the game-facing chip APIs, not `LuaService`'s tool and workspace APIs.
   - This hardening is useful on its own, but in-process MoonSharp should still be paired with the process boundary above, because interpreter or interop bugs would otherwise be exploitable.
   - Status: the soft sandbox preset and the game-facing API allow-list are available in-process as restricted mode. The platform accessor and the child process are not implemented.
4. **WebAssembly options.**
   - Run untrusted C# or Lua compiled to WebAssembly in a WASM runtime, such as Wasmtime or Wasmer through their .NET bindings.
   - Expose only the PV8 chip APIs as host imports and give no WASI filesystem or network access.
   - This gives memory isolation and capability-based imports within one process. It would be a large change to the toolchain (for example, NativeAOT-LLVM or a Lua interpreter compiled to WASM), so it is a longer-term option.
5. **User experience.**
   - Use isolated mode by default for disks opened from outside the workspace.
   - Offer an explicit "Trust this disk" action that switches to today's full-trust mode for development.
   - Make the active mode visible in the title bar.

Implementing any of this needs a separate design review covering performance (per-frame IPC), the tool and OS APIs that require full trust, and compatibility with existing disks.
