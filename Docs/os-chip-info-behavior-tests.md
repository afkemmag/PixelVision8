# Chip / Info headless behavior regressions

`tests/PixelVision8.CompatibilityTests/ChipInfoBehaviorTests.cs` executes the shipped
Lua through MoonSharp and `ScriptLoaderUtil`, including the actual UI utility
library. It does not boot the OS or simulate a GUI. Targeted `LoadScript` dependencies
are explicitly selected; UI rendering, storage and export-service boundaries are
narrow mocks. The Chip deselection test also executes the real
`EditorUI:EditTextEditor` implementation, including its commit callback.

Covered contracts (15 cases):
- Chip deselection closes the picker, clears focus/selections, commits editing
  fields and leaves idle fields alone.
- Runner metadata survives Save without touching the radio buttons (Lua, C#,
  missing and unknown metadata); subsequent radio changes invalidate/save.
- Reset: confirmation/accept/cancel, clean-document no-op, failed-load preservation;
  metadata-only reload refreshes name, description, libraries, enabled build flags,
  runner radio and dirty state without triggering edit callbacks.
- Build-panel template existence checks use the existing workspace paths.
- Disk export: queued path retention, progress update, success/failure completion
  with current unprefixed result keys, completion independently of queue handling,
  missing metadata and refused-start behavior.

## Verification

Use the local .NET 10 SDK, then:

```
dotnet build PixelVision8.sln --no-restore
dotnet test tests/PixelVision8.CompatibilityTests/PixelVision8.CompatibilityTests.csproj --no-restore
```

The solution does not build this test project; do not use `--no-build` after editing
C# tests unless the test project itself has already been built.

The focused suite passed all 15 cases. Full suite: 118 passed, 1 skipped, 0 failed.
Solution build: 0 warnings, 0 errors (incremental). The test project's rebuild
emitted existing `DebuggerLifecycleTests.cs` nullable/xUnit analyzer warnings.

Negative control: temporarily replaced only copied `bin/.../Fixtures/PixelVisionOS`
Lua with the pre-fix versions from restore commit `d2727a0` and the base export
library from `feat/os-lua-compat`, ran the compiled test suite, then restored every
fixture in a `finally` block. All 15 cases failed; restoring current scripts made
all 15 pass. The isolated completion cases specifically reproduced the old
`attempt to concatenate a nil value` error, rather than stopping at an earlier
metadata error. No production files or git branches were changed for the probe.

## Remaining limits / review findings

No production change was needed for the tested contracts. Passing these tests is
not a claim of interactive usability, actual export persistence, canvas rendering,
or desktop runner-template availability. Existing engine export persistence tests
cover their own C# boundary, not this UI.

- `PixelVisionOS:OpenPath` in `Libs/pixel-vision-os-v2.lua` is still a no-op (its
  `LoadGame` call is commented out). The completion test verifies the request to
  that boundary only; accepting the completion modal cannot currently navigate
  to the output folder through the shipped helper.
- Info's current Build button routes to `OnExportGame` / `CreateDisk` (ZIP-backed
  `.pv8` archive). This route does not use the selected Windows/Mac/Linux flags to
  build native executables, despite the confirmation text. Native packaging is
  not established by these tests.
- Pre-existing Info title text still uses `/data.json` in `InfoTool:Init`, although
  metadata Save/Reset target `info.json`; unrelated to the tested persistence fix.

Manual follow-up: edit an expendable game's `info.json` through Info; Save with
both untouched and changed runner radio settings; make further changes and exercise
both Reset choices. Verify only the saved metadata survives reopening. In Chip,
edit a numeric field then select empty space and confirm a single commit without
an error. Build an expendable game, verify the actual `.pv8` output on disk and
completion message, and treat folder navigation/native executable output as the
known limitations above. No GUI or live workspace was touched during this work.
