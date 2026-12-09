# v1.0.0 TilemapTool port

## Scope and provenance

Branch: `feat/os-tilemap-tool`. Restore commit `f300223` contains the unmodified v1.0.0 tool and its private v1.0.0 library dependencies. The port keeps those private libraries under `TilemapTool/Src` so it does not replace the v1.0.18 libraries used by the other tools.

**No engine/SDK C# or shared `System/Libs` changes.** The C# changes are tests only. No GUI or network operation was performed. The port is headlessly verified, not live-GUI verified.

## Verification

Using the scratch .NET 10 SDK and cached NuGet packages only:

- `dotnet build PixelVision8.sln --no-restore -t:Rebuild`: **0 errors, 32 existing warnings** (sealed protected member, unused fields/locals, inexact stream reads).
- `dotnet test tests/PixelVision8.CompatibilityTests/PixelVision8.CompatibilityTests.csproj --no-restore`: **111 passed, 1 skipped, 0 failed**. The skip is the existing Windows child-link test.
- Includes the existing loader/compilation case for TilemapTool and nine new executable TilemapTool cases.
- New cases exercise palette-to-raw canvas conversion, inclusive rectangle corners, sprite-grid flipping/skipping, multi-row sprite reads, connected sprite/flag flood fill, actual GameEditor tile painting and raw layer caches, duplicate palette indices, JSON export/parser round-trip, and tool initialization/update/draw with normal and non-multiple-of-four map sizes.
- The initialization cases load the real bundled tool PNG/font/JSON assets and Lua through the current loaders. They use **explicit doubles** for runner services, physical input and the initial GameEditor.Load call; actual game/tool CPU engines and actual GameEditor userdata are separate. They do not verify DesktopRunner file loading, physical mouse input, GPU output, Explorer routing or the final on-disk Save action.
- Regression evidence: the initialization test failed on removed `canvas.wrap` before its removal, and both small-map initialization cases failed on missing scrollbars before their nil guards. The same cases now pass. The progress rendering exercise also exposed remaining removed Canvas.DrawSprites calls that the static audit missed.
- The OS script test and executable tool tests share an xUnit collection because PhysicalFileSystem opens files exclusively on Windows. Their original parallel reads produced a real file-sharing failure; they now run serially with respect to each other.

## Change map

All paths in this table are relative to `Disks/PixelVisionOS/System/Tools/TilemapTool/`. Line numbers identify the relevant functions, not every modified line.

| File:line | Reason |
| --- | --- |
| `Src/tilemap-tool-compat.lua:12` | New tool-private adapters: canvas palette colors, legacy inclusive rectangles, global/canvas DrawSprites grids, game sprite blocks, iterative connected sprite/flag flood fill, tool palette resizing and reserved-slot-aware color reads. |
| `Src/pixel-vision-os-v2.lua:21` | Load those adapters before the private v1.0.0 UI. |
| `Src/pixel-vision-ui-v2.lua:27` | Use restored toggle-group v2, not a missing legacy dependency. |
| `Src/pixel-vision-os-color-utils-v2.lua:21,59,144` | Replace removed editor color-memory API; skip the engine's reserved empty slot; pad missing colors; preserve source palette indices, duplicates and masks for current raw sprite pixels. |
| `Src/pixel-vision-os-color-picker-v4.lua:235` | Replace removed Canvas.DrawSprites in the default color renderer. Sprite-derived patterns remain raw. |
| `Src/pixel-vision-os-file-modal-v1.lua:63,112` | Convert palette strokes/patterns, inclusive rectangles and canvas sprite grids to current APIs. |
| `Src/pixel-vision-os-message-modal-v3.lua:58` | Convert modal strokes/patterns/rectangles to current canvas semantics. |
| `Src/pixel-vision-os-progress-modal-v2.lua:51,108,130` | Convert modal canvas drawing, colored rectangular Clear calls to Fill with raw colors, and removed canvas sprite-grid drawing. |
| `Src/pixel-vision-os-item-picker-v3.lua:374,382,687,717` | Offset game background colors into imported tool memory; use current DrawPixels argument order; clear regions with raw transparent Fill; correct NewImage pixels/colors argument order. |
| `Src/pixel-vision-os-sprite-picker-v4.lua:70` | Use Lua sprite-block reader instead of removed GameEditor API. |
| `Src/pixel-vision-os-tilemap-picker-v2.lua:46,118,167,337,409,506` | Raw transparent masks/caches; Lua flood fill; current `spriteId` userdata member spelling; current MergePixels arguments; Lua brush preview sprite blocks. |
| `Src/pixel-vision-os-title-bar-v2.lua:92,113,197,204,227,442,526` | Raw time mask; explicit sprite flips before draw mode; current strokes/patterns/rectangles/merge/fill; remove nonexistent wrap properties; use runner CurrentTime; fix invalid trailing comma in assignment. |
| `Src/pixel-vision-ui-text-editor-v1.lua:419` | Shift generated palette-color pixel data to current raw pixel values. |
| `code-export-tilemap-modal.lua:68` | Port the retained export-dialog drawing code to current canvas APIs, although the incomplete exporter entry is disabled. |
| `code-palette-panel.lua:39` | Current canvas sprite grid and raw colored Fill for palette cells. |
| `code-drop-down-menu.lua:6,22,47,50` | Correct BG/flip/quit indices, account for optional Run Game entry, bind Run Game to the tool instance; disable unfinished upstream exporter/Auto Load/Shift Colors entries with explicit tooltips. |
| `code-process-tiles.lua:139` | Replace nonexistent tile cache rebuild call with existing layer pre-rendering. |
| `code-tilemap-builder.lua:110,121` | Remove surplus Clamp argument and correct nonexistent reset method in retained, disabled builder code. The builder itself remains unfinished upstream. |
| `code-tilemap-tool.lua:116,351,396,432,635,1088,1136,1206,1236` | Remove nonexistent ColorMap flag; restore resize confirmation flow; correct palette-application receiver and map-size typo; current spriteId spelling; use numeric brush scale for arrows; guard optional scrollbars and uninitialized picker on quit/shutdown. |
| `code.lua:37` | Set delta seconds once and let TilemapTool.Update update the OS once instead of updating the UI twice each frame. |

Test changes: `tests/PixelVision8.CompatibilityTests/TilemapToolTests.cs` contains the execution harness/cases; the test csproj copies only this tool's PNG/JSON fixtures in addition to the existing scripts; `PixelVisionOSScriptTests.cs:13` joins the shared fixture collection. No production C# changes.

## Static API audit disposition

Re-run the existing scratch audit with:

```
python C:/Users/emmag/AppData/Local/hermes/cache/scratch/pv8-os-tilemap-tool/audit_tool.py
```

The machine-readable result is in that scratch directory's `audit.json`. This audit flags any signature-text difference, not necessarily an incompatible call, and is not a runtime verifier.

- **Fixed removed capabilities:** DrawSprites/Canvas.DrawSprites, Canvas.DrawSquare, patterned SetStroke, regional colored Clear, ReadGameSpriteData, FloodFillTilemap, ResizeToolColorMemory, ColorMap flag and canvas.wrap; all handled in tool Lua.
- **Compatible trailing-argument/overload changes:** global Display, DrawSprite, DrawText, NewCanvas; methods Clear, ClearColors, Contains, DrawRectangle, DrawText, Fill, GetPixels, Name, SetPixels and TotalSprites. Calls use supported arities/defaults. Contains passes the engine Point userdata.
- **Adjusted signature/semantic changes:** NewImage and SaveImage now use ImageData; Colors skips the reserved slot for palette import but keeps it for image export; DrawPixels uses current argument order; MergePixels no longer receives the old boolean in the mask position; SetPattern consumes raw sprite pixels or shifted palette patterns; SetStroke receives a scalar raw pixel and size. Load/Save still use the registered Lua name SaveFlags, which is the current FileFlags enum.
- **Dynamic callback false positive:** GetState in the generic undo library is a callback on history data, not a missing engine method. The tool's own undo implementation is a stub and never populates that history.
- **Deferred, unavailable upstream features:** OnEditSprites, OnFlipH and OnFlipV have no implementation and their menu entries remain disabled. TextEditorDrawIncSearchState is an unused incremental-search path in the private generic text-editor library; this tool uses input fields, not that editor. The unfinished template exporter, Auto Load and Shift Colors are disabled rather than advertised as functioning actions.
- **Audit limitation found and checked manually:** a global Lua DrawSprites helper masks missing colon/dot Canvas.DrawSprites calls in this name-only audit. Both spellings were searched and all active calls replaced. Canvas properties such as wrap also require runtime execution to catch.

## Known gaps and risks

- v1.0.0 itself shipped unfinished Undo/Redo, Copy/Paste, flips, Edit Sprites, template export, Auto Load and Shift Colors. This port does not invent these features; their nonfunctional entries are disabled. Saving the normal tilemap JSON is separate from the disabled template exporter.
- The tool keeps its historical 16-column game-sprite sheet assumption. The current engine uses that layout; a future sheet-width change requires updating the adapters and tests.
- Tool colors use slots 256-510 (palette offsets), within 512 raw slots. The current normal game palette has 255 nonempty raw slots; the nonexistent legacy 256th game color is padded with the mask rather than expanding to a partly filled third GPU palette row.
- The removed isolate-colors DrawPixels argument is not implemented. Standard transparency/background drawing is preserved, but unusual custom isolated-color picker behavior is not covered.
- Flipped imported tiles, drag/swap at map edges, all brush sizes at edges, physical shortcuts, and GPU palette-row sampling still need live coverage. Do not infer GUI correctness from the fixture's successful draw calls.
- Save retains v1.0.0's System/Colors/Tilemap flags, so it may rewrite `data.json` and `colors.png` as well as `tilemap.json`; it does not save `sprites.png` or overwrite `tilemap.png`.

## Live test plan (parent only)

1. Use a disposable game folder under the configured `Workspace` with valid `data.json`, `colors.png`, `sprites.png`, and `tilemap.json`. Keep an untouched copy outside the running tool. Start with a map size divisible by four and a known visible sprite ID S. Ensure the folder is recognized as a game.
2. In Workspace Explorer, double-click **tilemap.json's tilemap icon** (not tilemap.png's Paint mode). It should resolve edit type `tilemap` to TilemapTool and pass directory/fileName metadata. Verify the title, top-left sprite picker, top-right palette/flag picker, tools at y=56 and map viewport starting near (8,80). Wait for rendering to finish and the wait cursor to unlock.
3. Select S in the sprite picker, choose the pen (P), and click map column 1,row 1. The tile should visibly become S. For the default unscrolled 8px map view its center is about (20,92); use the tooltip's tile coordinates as the authority. Paint another tile, erase it (E), and fill a bounded region (F); confirm no disconnected region changes. Repeat with 2x2 and 4x4 brushes and test the right/bottom boundaries explicitly.
4. Use the flag button or Ctrl+L, select a flag, and paint column 1,row 1. Switch back and confirm the sprite remains. Test flag fill separately. Toggle BG Color in tile mode and check transparent pixels show the game background without shifting sprite colors.
5. Open the top-left options menu and choose **Save**, or Ctrl+S. The title's `*` should clear. On disk, `tilemap.json` must change: the edited tile's serialized sprite reference must decode to S (the current exporter stores a one-based GID), its colorOffset must match the chosen palette, and its flag must match the selected flag. Compare parsed data, not only whitespace. `data.json`/`colors.png` may be rewritten; `sprites.png` must stay byte-identical. `tilemap.png` is not the save target.
6. Quit and reopen tilemap.json. Verify painted/erased/filled tiles and flags survived. Run the disposable game if it has code. Also test quit with unsaved changes, menu dismissal and a tool launch without an edit target (clean error modal).
7. Repeat with a 3x5 tilemap. Accepting the warning should produce a 4x8 editable map, and that size should reach disk only on Save. Declining should leave disk unchanged and quit. Check small maps without either scrollbar.
8. Test maps containing flipped tiles, palette indices above 127, transparent sprites, duplicate colors, scrolling and actual mouse/keyboard interactions. Record screenshots and any mismatches before claiming runtime completion.
