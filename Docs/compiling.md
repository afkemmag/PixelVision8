Pixel Vision 8 is fully open source. The [Github repo](http://github.com/PixelVision8/pixelVision8/) contains everything you need to build a bare-bones C# and Lua runner, as well as a C# Runner that supports run-time recompiling via Roslyn. Finally, you can also build the full version of Pixel Vision 8 from scratch. All you need is NodeJS or an IDE capable of compiling the .NET Core framework such as [Visual Studio Code](https://code.visualstudio.com/Download), Visual Studio ([Win](https://visualstudio.microsoft.com/vs/)/[Mac](https://visualstudio.microsoft.com/vs/mac/)), or [Jetbrains’ Rider](https://www.jetbrains.com/rider/).


## Cloning From Github

Before you clone from Github, let’s talk about how the repo is structured, and which branch or tag you should clone. While you can simply check out the master branch, each stable build is tagged based on its version.

![image alt text](images/CloningFromGithub_image_0_v2.png)

Each tag is considered "stable" and will no longer get updated. The master branch will always represent the lastest stable codebase and is updated after each new version is released. That means you’ll need to do a pull to get updates after each release.

![image alt text](images/CloningFromGithub_image_1_v2.png)

Finally, for those looking for nightly builds or patches to bugs as they are closed, the branches offer the most up-to-date fixes. Simply find the latest version if you are looking for patches to issues recently closed.

![image alt text](images/CloningFromGithub_image_2_v2.png)

There is an up-to-date list of issues currently being worked on and each issue is tagged to the version they will be fixed. Feel free to log bugs or submit fixes and we’ll figure out how to handle them.

![image alt text](images/CloningFromGithub_image_3_v2.png)


## Runners

A Pixel Vision 8 Runner is any code wrapper that bridges the gap between the core engine and the host OS. The Runner performs the following tasks:

* Facilitates rendering the `DisplayChip`’s pixel data on the screen.

* It provides a native application wrapper so PV8 can run as a self-contained executable.

* Calls the `GameChip`’s `Init()`method on startup as well as the `Update()` and `Draw()` methods during each frame.

* Feeds the engine input data such as the mouse, keyboard and any connected controllers.

* It provides a way to play audio.

* Manages the loading and playing of games plus their associated files.

Open `PixelVision8.sln` at the repository root to build the Desktop, C#, Lua, and Roslyn runners. The projects live under `Runners/`.

![MakingCSharpGames_image_2_v2](images/MakingCSharpGames_image_2_v2.png)

## MonoGame Runners

MonoGame Runners are bare bone wrappers for PV8 games build on top of the MonoGame framework. There are three runners, one for pure C# games, another for Lua games, and a Roslyn Runner. The Roslyn Runner allows you to reload C# games at runtime, similar to how Lua games work in Pixel Vision 8. Each runner helps bridge the gap between the Pixel Vision 8’s C# code and the native operating system. All three runners have the same basic functionality, so you’ll need to figure out the one that best suits your needs base on the programming language you prefer to use.

Each runner has a Game Property you can modify in the .cs project file which points to a path for the game you want to run. By default, they are all set up to load the same background color API example in the Disks/APIExamples/ folder.

```	xml
<PropertyGroup>
	<Game>../../Disks/APIExamples/BackgroundColor</Game>
</PropertyGroup> 
```

You can change the path to any game folder you want the Runner to load.

Whiley you can build the Runner in from the solution in VS Code, Visual Code, or Rider directly. There are build scripts that help make this process easier. In order to use them you'll need to have NodeJS installed on your computer. Once installed, open up VS Code's terminal, or the command line on your computer and run the following:

``` > npm install ```

Node will install all of the dependencies you need to run the build script to your local computer.

![compiling_npm_install](images/compiling_npm_install.png)

Once the dependencies are installed, use the following commands to build individual runners:

| Runner        | Command           | Notes                                                        |
| ------------- | ----------------- | ------------------------------------------------------------ |
| C# Runner     | `npx gulp build-csharp-runner-task` | Builds the standalone C# runner. |
| Lua Runner    | `npx gulp build-lua-runner-task` | Builds the standalone Lua runner. |
| Roslyn Runner | `npx gulp build-roslyn-runner-task` | Builds the runtime-compiled C# runner. |

From here you can start the build and you will end up with the following based on which Runner you launch.

![charp_runner_bgcolor](images/roslyn_runner_bgcolor.png)

To load another example from the API Example Disk, simply change the `Game` property value in the `.cs` file. The build script will automatically load it for you. Remember that recompiling the Runner will reload the files located in the build’s Contents folder and not found in the solution since they are copied over on each new build.

![image alt text](images/roslyn_content_folder.png)

Any chances you make here will be overwritten if you recompile in Visual Studio, so be sure to copy these back over to your project's Contents folder.

Finally, it’s important to point out that each of the runners has dependencies on MonoGame, which is automatically downloaded from NuGet. and the Lua Runner requires a reference to [MoonSharp](https://www.nuget.org/packages/MoonSharp) which is the Lua Interpritore Pixel Vision 8 uses.

![image alt text](images/MonoGameRunners_image_8.png)

These NuGet projects are not included in the git repo so you may need to force the project to reimport them or install them by hand. This is automtically done if you run the build script.

## Compiling Pixel Vision 8

To build only the Desktop runner, open `Runners/Desktop/PixelVision8.DesktopRunner.csproj` in your IDE or run the following from the repository root:

```sh
dotnet build Runners/Desktop/PixelVision8.DesktopRunner.csproj
dotnet "Runners/Desktop/bin/Debug/Pixel Vision 8.dll"
```

Use the .NET 10 LTS SDK selected by the repository's `global.json`. The framework-dependent build uses the .NET 10 runtime included in the SDK. For VS Code, use the **Desktop Runner** launch configuration after installing the Node.js dependencies.

![pv8_build_from_script](images/pv8_build_from_script.png)

The Pixel Vision 8 project will automatically create a `Workspace` folder when it boots up. By default this will be created on your computer in one of these paths based on the OS you are running it on:

| Version | Path                                                      |
|---------|-----------------------------------------------------------|
| Windows | C:\\Users\\UserName\\Documents\\PixelVision8\\Workspace\\ |
| MacOS   | /Users/UserName/PixelVision8/PixelVision8/Workspace/      |
| Linux   | /Users/UserName/PixelVision8/PixelVision8/Workspace/      |

In Pixel Vision OS, you can drop a `.pv8` disk or game folder onto the runner window to load it.

The Desktop runner mounts the OS folder at `/PixelVisionOS/` and supports the workspace virtual filesystem, the game editor, and both C# and Lua games.

## Release Build

If you would like to create a release build of Pixel Vision 8, or see how the automated but script works, simply type the following in the command line:

```sh
npx gulp package
```

This will run through all of the release tasks and create a new folder called `Releases` in the root of the project folder.

![CloningFromGithub_image_6_v2](images/CloningFromGithub_image_6_v2.png)

There will be two folders. The `Source` folder will contain all of the raw files for each platform that the build script needs to create an optimized final build of the Pixel Vision 8 IDE.

![CloningFromGithub_image_7_v2](images/CloningFromGithub_image_7_v2.png)

The `Final` folder contains the finished builds for each OS and some additional items such as disks, a Unity Runner, and other ideas that are automatically generated when a new release is created on GitHub.

![CloningFromGithub_image_8_v2](images/CloningFromGithub_image_8_v2.png)

You can always get the lates version of Pixel Vision 8 on the [GitHub releases page](https://github.com/PixelVision8/PixelVision8/releases/latest).



## Compiling On Mac

On the latest version of Mac OS you may run into some security warnings when trying to load Pixel Vision 8 after compiling it for the first time.

![CloningFromGithub_image_4_v2](images/CloningFromGithub_image_4_v2.png)

There are several libraries that Pixel Vision 8 relies on that you will need to approve in the security panel. You can do this by opening the Settings > Security & Privacy panel and pressing Allow Anyway.

![CloningFromGithub_image_4_v2.png](images/CloningFromGithub_image_5_v2.png)

You may need to do this a few times before you can run PV8 from the source code without an issue.