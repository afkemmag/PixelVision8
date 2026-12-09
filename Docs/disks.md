# Disks and optional examples

A disk is a project folder containing `info.json`, or a `.pv8`/`.zip` archive of that folder. A runnable Lua project also needs `code.lua`; C# projects select the C# engine in `info.json`. Treat disks as executable code and only open trusted ones; see [Security](security.md).

## Bundled OS versus optional disks

The Desktop build bundles Pixel Vision OS from `Disks/PixelVisionOS/System/` at `/PixelVisionOS/`, with Workspace Explorer as its default `AutoRun`. There is no separate OS download or installer step. BootTool, LoadTool and ErrorTool are runner content; the Workspace and editor scripts are restored from v1.0.18. Editor components are restored in companion changes, so check that the relevant tool folder exists in your build before using its file association.

The following collections are restored from **v1.0.18**, with compatibility changes recorded separately in Git. They remain optional source content, not Desktop Content and not automatically installed into your Workspace:

| Source directory | Contents | How to use |
| --- | --- | --- |
| `Disks/APIExamples/` | 54 Lua API examples; 53 also have C# twins | Open an individual example folder, such as `DrawSprite`, not the collection as a game. Lua runs by default; test C# twins in a copy whose `info.json` selects `"runnerType": "csharp"`. |
| `Disks/ArtPacks/` | CGACiv and ReaperBoy image assets | Browse/copy assets into a project; these are not runnable games. Preserve each pack's attribution and CC BY-SA license. |
| `Disks/Demoscene/` | Ten Lua demos | Run an individual demo folder. |
| `Disks/Games/` | RPG8 and Terminal | Run an individual game folder. |
| `Disks/TinyCard/` | Experimental C# card-editor sample | Open the TinyCard folder as a disk; this is a sample application, not the OS editor suite. Its legacy menus include unfinished actions (including Save); do not rely on it for persistent editing. |

Copy a collection into the physical Workspace directory described in [Workspace](workspace.md), retaining license files alongside its contents. Alternatively, drag a runnable project folder onto the Desktop window. Work in copies when experimenting. A folder containing only the collection's `info.json` is a browser container, not a runnable game.

The compatibility suite loads 66 Lua examples and compiles/runs 54 C# examples headlessly. This checks initialization, short and long update frames, and a non-flat framebuffer; it does **not** verify audio output, controller playthroughs, editing, or save dialogs. No GUI validation is implied by these tests.

## Create a disk

Copy [Build/Templates/EmptyDisk](../Build/Templates/EmptyDisk) into your Workspace, or create a new project in Workspace Explorer. Use a writable project folder for editing. Archives are imported into memory; use the OS's export action to create a distributable disk and check its completion before sharing it. See [Workspace](workspace.md) for archive limits and asynchronous export results.

## Startup recovery

If PV8 opens an old disk instead of Workspace Explorer, check `Disk0` and `AutoRun` in the persisted BIOS after closing the runner. The default `AutoRun` is `/PixelVisionOS/Tools/WorkspaceTool/`. Holding Shift during startup ignores user BIOS overrides; it does not reinstall the OS. See [BIOS](bios.md).

## Licenses

Keep the original per-file headers and `License.txt` files. Demoscene is MIT-licensed; CGACiv (Cold Rice Games) and ReaperBoy (Christina Antoinette Neofotistou) use CC BY-SA 4.0. Other source headers and project notices still apply. See [Credits](credits.md); the engine's MS-PL is not a blanket relicensing of bundled assets.
