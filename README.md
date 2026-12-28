# Pixel Vision 8 v2.0 (Archived)
![Pixel Vision 8](https://github.com/PixelVision8/PixelVision8/workflows/Pixel%20Vision%208/badge.svg)

## Due to a lack of free time over the past year, I've decided to pause the development of PV8 for the foreseeable future. The code is still open source and free for everyone to fork, modify, and use. I hope to return to this project when I can give it more of my attention and thank everyone for their support over the years.

Pixel Vision 8's core philosophy is to teach retro game development with streamlined workflows. PV8 is also a platform that standardizes 8-bit fantasy console limitations built on top of [MonoGame](https://monogame.net) (DesktopGL). Earlier releases used [MonoVision](https://github.com/PixelVision8/MonoVision), a stripped-down MonoGame fork. This engine provides a standard set of APIs to create authentic-looking 8-bit games with modern programming languages and workflows. It also allows you to define specific limitations for the resolution, colors, number of sprites on screen, and more. 

There are several different ways to build and run Pixel Vision 8, depending on your choice of language, skill level, and goals. You can always get the latest compiled version on [itch.io](https://pixelvision8.itch.io/pv8) or browse the upstream [GitHub releases](https://github.com/PixelVision8/PixelVision8/releases). Those archived builds do not include this fork's restoration changes.

The platform is incredibly modular and built on a "chip" system that supports swapping out core functionality with new chips. This allows you to customize it to your own needs. While there are tools and a dedicated OS to help make games, nothing stops you from using your external tools and workflows. In fact, the best way to make Pixel Vision 8 games is with the tools and workflow you are most comfortable with already!

## Disclaimer

[I have been working on Pixel Vision 8 for the past 6+ years](https://jessefreeman.hashnode.dev/the-dark-side-of-supporting-an-open-source-project) and it's still a work in process. I'm doing my best to keep [the docs](https://github.com/PixelVision8/PixelVision8/wiki), [code base](https://github.com/PixelVision8/PixelVision8/tree/master), and [examples](https://github.com/PixelVision8/Examples) as up to date as possible, but to help speed up development, consider all the code in this repo experimental. Please join the [Discord](https://discord.gg/pixelvision8) or subscribe to the new [Tutorial Site](https://hashnode.com/@pixelvision8) to learn more about getting started.

## Security

Pixel Vision 8 runs Lua and C# game code inside the runner process with your user account's permissions, so treat a game folder, `.pv8`, or `.zip` disk like an executable and only run disks from sources you trust. Lua games have MoonSharp's `io` and `os` file functions plus the runner's workspace APIs, C# games run as ordinary .NET code, and the virtual filesystem is not a sandbox. See [Security and Trusted Code](Docs/security.md) for what game code can access, how the loopback-only Lua debugger is exposed, and a proposed isolated execution mode.

## Quick Start Guide

I've tried my best to make compiling Pixel Vision 8 from the source as easy as possible. While you can learn more about this in the [docs](https://github.com/PixelVision8/PixelVision8/wiki), here is the quickest way to build PV8 from scratch:

From the repository root, build all four runners with the [.NET 10 LTS SDK](https://dotnet.microsoft.com/download/dotnet/10.0) selected by `global.json` (10.0.404 or a later patch in the 10.0.4xx feature band). The framework-dependent runner uses the .NET 10 runtime included in the SDK. No Node.js installation is needed for the direct build.

```sh
dotnet build PixelVision8.sln
dotnet "Runners/Desktop/bin/Debug/Pixel Vision 8.dll"
```

To use the Gulp packaging or VS Code tasks, install [Node.js 24 LTS](https://nodejs.org/) and run `npm ci`. `npx gulp` builds the Desktop runner.

Run `npm test` to build the solution and smoke-test game template generation. This refreshes `Releases/DotnetTemplate` and builds a sample in a temporary directory; it does not launch a game or publish a release.

Run `dotnet test tests/PixelVision8.CompatibilityTests/PixelVision8.CompatibilityTests.csproj` for the headless compatibility suite. It uses the same .NET 10 SDK selection as CI, references the shipped Desktop engine, and exercises game scripts, archives, saves, and the software framebuffer without opening a window.

The `npx gulp package` task stages Windows, macOS, and Linux ZIPs in `Releases/Final/`.

On Linux, unpack the ZIP and run `sh install.sh` to install Pixel Vision 8 for your user in `~/.local/opt/pixel-vision-8` and add it to the applications menu. Run it again from a newer ZIP to update. `sh ~/.local/opt/pixel-vision-8/install.sh --uninstall` removes it and keeps your projects.

Finally, you can use Visual Studio Code to debug a build by running one of the custom tasks included in the `.vscode` folder.

## Runners

A runner is a wrapper for Pixel Vision 8's core code which allows it to run on different platforms. When you compile PV8 from the default Gulp action, it creates a `DesktopRunner` that includes all of the "bells and whistles." You may not need that or want to code a PV8 game closer to the metal. You can find the following runners in the `Runners/` folder.

1. Pixel Vision 8 Runner - Includes the Lua and Roslyn engines plus a virtual file system, bios, and other hooks to edit games.
2. CSharp Runner - For building pure C# games without the virtual file system, reloading, or boot tools.
3. Roslyn Runner - This is a hybrid CSharp Runner that allows you to reload C# games without recompiling.
4. Lua Runner - For building pure Lua games which support hot reloading but no virtual file system or boot tools.
5. Unity - This is an experimental runner designed to work inside of Unity.

If you are working on a Lua or C# game and would like to distribute it without all of the extra Pixel Vision 8 features, you can look at each of the Runner's `.csproj` file and replace the path to the `Empty Disk` with your own game:

```<Game>../../Build/Templates/EmptyDisk</Game>```

Then when you compile the Runner, the game files will be copied into the game's `Content` folder and are automatically loaded when the Runner starts. Pay special attention to how the CSharp Runner is structured because you will need to include all of your game's C# code in addition to copying over the game file for it to work.

## Games

A lot of people ask where they can find example games. You can check out some of my games like [Space Station 8](https://github.com/PixelVision8/SpaceStation8) and [Terminal](https://github.com/PixelVision8/Terminal) in their repos. I've also created a new [Game Repo](https://github.com/PixelVision8/Games) that people can contribute to by submitting a pull request.

## OS

This fork restores Pixel Vision OS from **v1.0.18** onto the current engine. The Desktop build copies `Disks/PixelVisionOS/System/` into its output's `Content/PixelVisionOS/`; the default BIOS opens `/PixelVisionOS/Tools/WorkspaceTool/`. No separate OS download or installer is required. The other runners remain game runners, not OS desktops.

Workspace Explorer is the entry point for projects under `/Workspace/`. Editor restoration is split into companion changes: CodeTool for Lua/text, PaintTool for sprites, `tilemap.png` and `.font.png`, ChipTool for system data, SoundTool for sounds, and MusicTool for songs. These associations only work when the corresponding tool is included in your checkout/build. The separate TilemapTool port comes from **v1.0.0**; there is no separate FontTool port (fonts use PaintTool).

The optional `Disks/APIExamples`, `ArtPacks`, `Demoscene`, `Games`, and `TinyCard` collections are restored from v1.0.18. They are **not** copied into the Desktop runner's Content or into your personal Workspace automatically. Copy a collection to your Workspace, or drag a runnable game folder onto the Desktop window. See [Disks](Docs/disks.md), [Workspace](Docs/workspace.md), and the [quick start](Docs/quick-start.md). Only run trusted disks.

Existing user BIOS settings override the bundled defaults. If an older `AutoRun` path prevents startup, close PV8 and update that setting to `/PixelVisionOS/Tools/WorkspaceTool/`; see [BIOS](Docs/bios.md).

**Upgrading from an earlier build of this fork:** earlier builds stored projects in `<Documents>/PixelVision8/Games/`. The bundled BIOS now uses `<Documents>/PixelVision8/Workspace/`, the folder Pixel Vision OS and its tools expect, so projects in `Games` no longer appear in Workspace Explorer. Nothing is deleted. Close PV8 and move or copy your project folders from `Games` into `Workspace`. Do not set `WorkspaceDir` back to `Games`: the folder is mounted under its own name (`/Games/`), and the OS tools only look in `/Workspace/`. See [Workspace](Docs/workspace.md#upgrading-from-the-games-folder).

## Credits

Pixel Vision 8 was created by Jesse Freeman ([@jessefreeman](http://twitter.com/jessefreeman)) in collaboration with Christina-Antoinette Neofotistou ([@CastPixel](http://twitter.com/CastPixel)) for art, and Christer Kaitila ([@McFunkypants](http://twitter.com/McFunkypants)) for music. 

With additional contributions by the following people:

* Pedro Medeiros
* Shawn Rakowski
* Drake Williams
* Matt Hughson
* Dean Ellis

And special thanks to Jan Rochat, Ethan Shaughnessy, and our other sponsors.

## License

Pixel Vision 8 engine code is licensed under the [Microsoft Public License (MS-PL)](LICENSE.txt). Restored disks retain their own copyright and license notices: notably the MIT-licensed Demoscene collection and CC BY-SA 4.0 art packs. Do not assume the engine license covers every asset. See [credits and disk licenses](Docs/credits.md).

Pixel Vision 8 is Copyright (c) 2017-2021 Jesse Freeman. All rights reserved.
