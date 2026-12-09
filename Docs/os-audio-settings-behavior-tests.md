# Audio / Settings headless behavior regressions

`tests/PixelVision8.CompatibilityTests/AudioSettingsBehaviorTests.cs` executes the
shipped Lua handlers with MoonSharp through the real `ScriptLoaderUtil` dialect
preprocessor and UI utility library. Only selected dependencies are loaded;
engine/storage/UI boundaries are narrow mocks. It does not boot the OS, open a
window, poll controllers, or play audio.

Covered contracts (11 cases):
- Invoke the actual SFX New menu closure; selected sound ID passes through
  BeginUndo -> NewSound -> EndUndo -> LoadSound -> invalidation on the instance.
- Music Run Game passes the root-directory string, including clean, save-first,
  discard and cancel paths. Save precedes loading; cancel only closes its modal.
- Music Shutdown serializes the instance beat (with a poisoned accidental global),
  session/root, song/track/pattern/scroll, generator settings and track settings.
- Generator Reset accept/cancel: instance configuration modal, generator defaults,
  instance preview suppression and confirmation close.
- Controller Reset writes all 16 keyboard defaults as strings under the exact
  runner BIOS keys, preserves unrelated settings and invalidates fields/key cache.
- Display callbacks exercise Scale/CropScreen/FullScreen/CRT keys, control enabling
  and string serialization; volume rounds to integer percent and requests preview.
- Dirty/clean title changes use the instance tool name and are idempotent.

## Verification

With the local .NET 10 SDK:

```
dotnet build PixelVision8.sln --no-restore
dotnet test tests/PixelVision8.CompatibilityTests/PixelVision8.CompatibilityTests.csproj --no-restore
```

The solution does not build this test project. Build the test project itself before
using `dotnet test --no-build` after editing tests.

Focused suite: 11 passed, 0 failed. Full suite: 115 passed, 1 skipped, 0 failed.
Solution build: 0 warnings, 0 errors (incremental). Rebuilding the test project
emitted existing `DebuggerLifecycleTests.cs` nullable/xUnit analyzer warnings.

Negative control: temporarily replaced only copied `bin/.../Fixtures/PixelVisionOS`
Lua with pre-fix versions from restore commit `c0e0dcd`, ran the compiled tests and
restored every output fixture in a `finally` block. Result: 9 failed, 2 passed
(the already-correct cancel paths). Current scripts pass all 11. No production
files or git branches were changed for the probe.

## Remaining limits / review findings

No production changes were needed for the tested contracts. The controller reset
codes were checked against `DesktopRunner.defaultKeys`; these tests pin those
values independently of the Lua table being tested. They assert BIOS write calls,
not live SDL remapping or file persistence. `WriteBiosData` binds to the BIOS
service; `ConfigureKeyboard` runs during game loading, so immediate live remapping
must not be inferred from these results.

Not verified: tracker/piano rendering and hit regions, audio playback/latency,
actual music/SFX synthesis/export bytes, OS save-file persistence, session restore
through all visual panels, or GPU/SDL/OpenAL integration. Music's Export All Songs
menu remains disabled upstream and is outside this suite. These are not claims
that those features are broken; they are the remaining integration boundary.

Manual follow-up on an expendable game: open `sounds.json`, select a nonzero slot,
choose New, Undo, then Save and inspect that slot on disk. Open `music.json`, test
Run Game with save/discard/cancel, reopen in the same session to inspect beat/track
restoration, and accept/cancel generator Reset. In Settings, remap a keyboard key,
Reset and inspect the BIOS Player1*/Player2*Key entries; reload a game before
checking effective keyboard input. No GUI or live user workspace was touched.
