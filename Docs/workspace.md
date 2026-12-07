The `Workspace` is a directory created when Pixel Vision 8 boots with workspace creation enabled. Use slash-separated virtual paths such as `/Workspace/My Game/data.json`. Physical mounts reject `.` and `..` components, backslashes, and native special names. Symbolic links and junctions inside a mounted directory are not followed; copy linked assets into the game directory, or open the intended directory itself as a separate disk. A host-selected mount root may itself be a link.

This virtual filesystem boundary is not an OS sandbox. Run Lua and C# games only from sources you trust because they execute in the runner process; see [Security and Trusted Code](security).

ZIP and `.pv8` disks are loaded into memory. Imports default to 4,096 entries, 64 MiB of archive data, 32 MiB per expanded file, and 256 MiB total expanded data. Invalid entry names or data that exceeds these limits are reported as import errors rather than mounting an incomplete disk. If a legitimate disk exceeds a limit, remove unused assets, use a game directory, or configure `WorkspaceService.ArchiveImportLimits` in a custom runner.

Lua `Zip` and `CreateDisk` are asynchronous. A returned `success = true` with `status = "started"` means the request was accepted, not that its `path` exists yet. Poll `IsExporting()` and read `ReadExportMessage()` after it returns `false`. The final `status` is `"completed"` or `"failed"`, and `success` reflects the final write result. Check the final result before opening or publishing the archive.

Here are the paths to the Workspace Folder based on the OS you are running Pixel Vision 8.

| Version | Path                                           |
| ------- | ---------------------------------------------- |
| Windows | C:\\Users\\UserName\\Documents\\PixelVision8\\ |
| MacOS   | /Users/UserName/PixelVision8/PixelVision8/     |
| Linux   | /Users/UserName/PixelVision8/PixelVision8/     |

> If you are using Pixel Vision OS, it will create a `Workspace` folder inside of the root of the `PixelVision8` directory and that will be mapped to `/Workspace/` in the virtual file system. You'll still be able to access the `PixelVision8` folder at `/User/` in the virtual filesystem.

One of the advantages of the `PixelVision8` directory is a place to store the games you are working on to make it easier to use external text and image editors when making PV8 games. You can drag any game folder onto PV8 in order to load it and changes you make can be reloaded while running a game or tool by pressing `Ctrl + 4`. Feel free to use whatever tools you are comfortable with when creating PV8 games. The workflow was designed to be open so you can be as productive as possible.

In addition to the `Workspace`, Pixel Vision 8 also creates a folder inside of the user's local storage. This can be accessed at `/Shared/` inside of PV8 Virtual File System. This location is different based on the OS you are running Pixel Vision 8 on.

| Platform | Path                                           |
| -------- | ---------------------------------------------- |
| Windows  | C:\Users\UserName\AppData\Local\PixelVision8\  |
| MacOS    | /Users/UserName/.local/share/PixelVision8/     |
| Linux    | /Users/UserName/.local/share/PixelVision8/Tmp/ |

A `Tmp` folder is automatically created here when Pixel Vision 8 boots up and is removed when it is closed. This is where temporary files are stored and can be accessed at `/Tmp/` in PV8's Virtual File System.
