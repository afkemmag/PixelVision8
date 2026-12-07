# Effects

`*.fx` files here are the HLSL sources for the compiled MonoGame effects shipped in
`Content/Effects/*.ogl.mgfxo` (copied to `/App/Effects/` in every Desktop runner build).

| Source | Compiled output | Used by |
| --- | --- | --- |
| `crt-lottes-mg.fx` | `Content/Effects/crt-lottes-mg.ogl.mgfxo` | Desktop runner display (palette lookup + CRT filter); default `CRTEffectPath` in `bios.json` |
| `SpriteEffect.fx` (+ `Macros.fxh`) | `Content/Effects/SpriteEffect.ogl.mgfxo` | Not loaded by the runner (MonoGame embeds its own copy); kept so the release `Effects` folder layout is unchanged. Identical to MonoGame's `SpriteEffect.fx`. |

`Macros.fxh` is copied unchanged from MonoGame v3.8.6.1
(`MonoGame.Framework/Platform/Graphics/Effect/Resources/Macros.fxh`, MS-PL).

## Format version

The `.mgfxo` container is versioned and MonoGame only loads its own version:

| Runtime | MGFX header version |
| --- | --- |
| PixelVision8.MonoVision 0.2.2-alpha (MonoGame 3.8.0 fork, used before) | 9 |
| MonoGame.Framework.DesktopGL 3.8.6.1 (current) | 11 |

Effects compiled for the old runtime throw on load. The runner falls back to the bundled
`crt-lottes-mg.ogl.mgfxo` if a custom `CRTEffectPath` fails to load. The generated GLSL inside the
rebuilt files is byte-identical to the previous version-9 files; only the container changed.

## Rebuilding

The compiler is pinned in `.config/dotnet-tools.json` (`dotnet-mgfxc` 3.8.6.1). On Windows, from the
repository root:

```sh
dotnet tool restore
dotnet mgfxc Effects/crt-lottes-mg.fx Content/Effects/crt-lottes-mg.ogl.mgfxo /Profile:OpenGL
dotnet mgfxc Effects/SpriteEffect.fx Content/Effects/SpriteEffect.ogl.mgfxo /Profile:OpenGL
```

`mgfxc` uses the Windows DirectX shader compiler, so it runs on Windows (or Wine on Linux/macOS).
The output is deterministic: rebuilding unchanged sources gives identical files. If you upgrade
MonoGame, upgrade `dotnet-mgfxc` to the same version and rebuild both files.

The previous `Effects/mgfxc.exe` was a framework-dependent single-file build of the old compiler
(MGFX v9 output) that needs the end-of-life .NET Core 3.1 runtime to start; it has been removed in
favour of the tool manifest.
