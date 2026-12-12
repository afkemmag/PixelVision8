The `Workspace` is a directory created when Pixel Vision 8 boots with workspace creation enabled. Use slash-separated virtual paths such as `/Workspace/My Game/data.json`. Physical mounts reject `.` and `..` components, backslashes, and native special names. Symbolic links and junctions inside a mounted directory are not followed; copy linked assets into the game directory, or open the intended directory itself as a separate disk. A host-selected mount root may itself be a link.

This virtual filesystem boundary is not an OS sandbox. Run Lua and C# games only from sources you trust because they execute in the runner process; see [Security and Trusted Code](security).

ZIP and `.pv8` disks are loaded into memory. Imports default to 4,096 entries, 64 MiB of archive data, 32 MiB per expanded file, and 256 MiB total expanded data. Invalid entry names or data that exceeds these limits are reported as import errors rather than mounting an incomplete disk. If a legitimate disk exceeds a limit, remove unused assets, use a game directory, or configure `WorkspaceService.ArchiveImportLimits` in a custom runner.

Lua `Zip` and `CreateDisk` are asynchronous. A returned `success = true` with `status = "started"` means the request was accepted, not that its `path` exists yet. Poll `IsExporting()` and read `ReadExportMessage()` after it returns `false`. The final `status` is `"completed"` or `"failed"`, and `success` reflects the final write result. Check the final result before opening or publishing the archive.

## Physical and virtual paths

With the bundled Desktop BIOS, `CreateWorkspace = "True"` and `WorkspaceDir = "Workspace"`. The runner uses the OS Documents directory (which may be redirected), adds `PixelVision8`, and mounts that directory at `/User/`. Its `Workspace` subdirectory is mounted at `/Workspace/`.

| Virtual path | Default physical location |
| --- | --- |
| `/User/` | `<OS Documents>/PixelVision8/` |
| `/Workspace/` | `<OS Documents>/PixelVision8/Workspace/` |
| `/Storage/` | `<OS local application data>/PixelVision8/` |
| `/Tmp/` | `<OS local application data>/PixelVision8/Tmp/` |

On Windows, a typical Workspace is `C:\Users\UserName\Documents\PixelVision8\Workspace\`, but Documents can be redirected to OneDrive or elsewhere. On macOS/Linux, use the Documents location returned by .NET rather than assuming `/Users/` on every platform. `workspacePath` in `/Storage/system-bios.json` can override the Documents root. The user BIOS lives at `/User/user-bios.json`. See [BIOS](bios.md).

The folder name is **Workspace**, not Sandbox. Changing `WorkspaceDir` does not move an old workspace automatically; copy your projects into the intended directory after closing PV8. Do not replace your entire user directory to install the restored tools.

## Upgrading from the Games folder

Earlier builds of this fork shipped `WorkspaceDir = "Games"`, so projects were saved in `<OS Documents>/PixelVision8/Games/` and mounted at `/Games/`. The bundled BIOS now uses `Workspace`, which is what Workspace Explorer and the other Pixel Vision OS tools read from, so those projects no longer show up.

Your `Games` folder is left untouched. To bring the projects back:

1. Close Pixel Vision 8.
2. Move or copy each project folder from `<OS Documents>/PixelVision8/Games/` into `<OS Documents>/PixelVision8/Workspace/`. Start PV8 once first if `Workspace` doesn't exist yet.
3. Start Pixel Vision 8. The projects appear in Workspace Explorer.

Don't set `WorkspaceDir` back to `"Games"` in `user-bios.json` as a shortcut. The runner mounts the folder under its own name (`/Games/`), and the OS tools and shared libraries only look under `/Workspace/`, so Workspace Explorer and the editors wouldn't find your projects or the `Workspace/System` overrides.

## Optional examples and tools

The Desktop build supplies the OS, not the optional example collections. Copy `Disks/APIExamples`, `ArtPacks`, `Demoscene`, `Games`, or `TinyCard` into your Workspace if wanted, including their license files. For example, `/Workspace/APIExamples/DrawSprite/info.json` identifies the DrawSprite project. Dragging that individual project folder onto the window also works without copying the whole collection. See [Disks](disks.md).

Workspace Explorer opens the relevant tool for a file when that editor is present in your build: CodeTool for Lua/text, PaintTool for sprites, tilemaps and fonts, ChipTool for `data.json`, SoundTool for `sounds.json`, and MusicTool for `music.json`. These editors are restored in companion changes; a missing editor folder means that association is not installed, not that an external OS download is required. The standalone TilemapTool is a separate v1.0.0 port; fonts use PaintTool rather than a separate FontTool.

One of the advantages of the `PixelVision8` directory is a place to store the games you are working on to make it easier to use external text and image editors when making PV8 games. You can drag any game folder onto PV8 in order to load it and changes you make can be reloaded while running a game or tool by pressing `Ctrl + 4`. Feel free to use whatever tools you are comfortable with when creating PV8 games. The workflow was designed to be open so you can be as productive as possible.

Local storage is mounted at `/Storage/` (not `/Shared/`). The runner creates its `Tmp` subdirectory for temporary files; do not store project originals there. Use `/Workspace/` or another explicitly mounted project directory for durable files.
