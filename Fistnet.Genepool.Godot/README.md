# Genepool Godot viewer

This application uses the existing Control/Dna simulation in a Godot window.

Start with the [illustrated viewer guide](../docs/index.html#viewer) and [setup and troubleshooting](../docs/index.html#engineering). References below to `KnowledgeBase/` runners and reports describe development work outside this checkout; they are not required to play. Earlier verification results are historical, not current SDK instructions. See the [current checks](../docs/index.html#tests).

## Start

Build the solution in **Debug**, then double click `Genepool.exe` in the root folder of the repository. Every build writes this file. Build again after changes in the C# code.

```powershell
dotnet build Fistnet.Genepool.slnx -c Debug
.\Genepool.exe            # run the viewer
.\Genepool.exe --editor   # edit scenes and UI in Godot
```

- `--observatory` is a [launcher command](#optional-observatory) rather than a Godot argument. Put it first, or immediately after `--wait`. Other arguments on a normal launch go to Godot, unchanged and in the same order.
- With `--wait` as the first argument, `Genepool.exe` stays until Godot ends and returns Godot's exit code. Its messages then go to the error output and not to a message box. Scripts and checks need this.
- The launcher finds the repository relative to the loaded `Genepool.dll`, not the current folder or the location of `dotnet.exe`. Use a shortcut to start it from elsewhere; a copy of the EXE alone does not work.
- If Godot or the built viewer is missing, it says what to do.

### Running under a process supervisor or in a sandbox

Run this from the repository folder using the .NET 11 runtime available **inside** that environment:

```powershell
dotnet .\bin\Genepool.dll --wait
```

This is the same launcher, not a second implementation. It may help if the native host fails before our code starts (`0x80008085`, “Failed to resolve full path of the current executable”), provided `dotnet` can read the application and start Godot. It does not repair that host or change any permissions. Keep the entire build together. The root `bin` copy is refreshed with the root EXE, including on Release builds, and removed by clean. Do not select an older copy from a project’s Debug subfolder.

If the supervisor ends child processes when a command returns, use `--wait` first with **either** entry point. Otherwise the launcher can return after five seconds, taking the viewer down with it. Allow time for the whole session or append `--quit-after 120` for a short window test. A desktop shell in the same folder is not a sandboxed command.

Godot always loads the Debug build of the viewer; a Release build of the solution builds the Godot project as ExportRelease. If Release was built last, `Genepool.exe` does not start a viewer that may be older than the code, but asks for a Debug build. A standalone exported package and its export templates are deferred.

`Genepool.exe` and the Visual Studio profile below select the Compatibility renderer. They keep the application data and temporary files of Godot in `.tools/godot-process`, use `.tools/nuget/packages`, and set no machine-wide environment variables or PATH entries. The empty file `._sc_` beside the Godot program keeps the editor settings in `.tools/godot/4.8/editor_data`; `Genepool.exe` creates it if it is missing.

## Optional Observatory

The [field guide](../docs/index.html#observatory) walks through a pin, an agent request and reading the files. **Off by default.** From the repository root after building Debug, choose a new folder dedicated to observations. For example:

```powershell
dotnet .\bin\Genepool.dll --observatory setup "..\My Genepool observations"
dotnet .\bin\Genepool.dll --observatory status
dotnet .\bin\Genepool.dll --wait
```

Setup associates this checkout with the folder for subsequent player launches. The launcher passes the validated path and store identity to the player process (`GENEPOOL_OBSERVATORY_ROOT`, `GENEPOOL_OBSERVATORY_ID`); the editor is not the recording path. The direct Godot debug profile bypasses launcher setup. Use `dotnet .\bin\Genepool.dll --observatory off` to detach future launches. It neither deletes the folder nor stops an open viewer.

**F8 pins what you are looking at.** Pause, select an organism, step once and let the details catch up before pressing it. Check for **Pinned** beside the title before closing. Hover for the full status. Hiding Top hides the label but doesn’t stop recording. A pin goes to `pinned/` and can outlast the run. An [agent request](../docs/index.html#observatory-agents) asks the viewer for an ordinary capture, not a pin. Neither changes the selection or asks the worker to execute a turn. A restart gets a new run ID even with the same seed.

The viewer offers detached frames to a background writer. The frame, inspector and displayed brain can refer to different seasons; read the manifest and `viewer.json` before interpreting a decision. A picture comes from the Godot viewport, not the desktop. A minimized or headless window, an oversized viewport or no draw within two seconds can give data without a picture. See `imageNote` for omissions and resizing. Reading pixels back can briefly slow drawing; writing history and encoding captures also cost CPU, memory and disk space. Leave automatic captures off for a light workload. When measuring speed, state whether recording was enabled and how often pictures were requested.

## Speed and memory

The Debug build optimizes the Control and Dna libraries, not the viewer UI. For source stepping through the simulation use `dotnet build Fistnet.Genepool.slnx -c Debug -p:GenepoolDebugSimulation=true`. Rebuild without that property to restore the normal speed.

For play, `Genepool.exe` asks .NET to use server garbage collection in the child process. This can spend more memory and CPU on collecting short-lived objects, so the simulation spends less time waiting. No computer settings change. Existing `DOTNET_gcServer` or `COMPlus_gcServer` settings take precedence. Set `DOTNET_gcServer=0` in the launching environment for workstation collection. Editor starts and direct Godot launches (including the separate breakpoints profile) keep their environment.

To measure the actual viewer loop without drawing, run this from the repository root in PowerShell after building Debug. Save an existing report first; this replaces it.

```powershell
.\Genepool.exe --wait --headless res://Scenes/Verification.tscn -- --mode=throughput --evolved "--output=$PWD\KnowledgeBase\throughput_headless.json"
```

This selects Fastest, Realism numbers, GP16, seed 11, both species options on, no selection and no influence comparison. With `--evolved`, one run starts at 10% density and measures at least 128 seasons from the first displayed season ≥640. Without it, three runs start full and measure at least 96 seasons from ≥32. `measurements` includes the actual endpoints and populations, the opening rate from ≥2 to the start, the wall rate, GC mode and optimization flags. Use repeated starts and compare similar populations. The world checks have no speed threshold. Rendering and GPU costs are excluded.

## Visual Studio 2026 and .NET 11

Open `Fistnet.Genepool.slnx`, choose **Debug** and press **F5**. The startup project is **Fistnet.Genepool.Launcher**, the first in the list; it builds the viewer and starts it. The debugger does not follow into Godot.

Only for breakpoints in the viewer you need these steps:

1. Close the Godot editor, so that it cannot overwrite its settings on exit. From the repository root, run `& .\Fistnet.Genepool.Godot\tools\Setup.ps1` in PowerShell. It writes the launch profile with local absolute paths and selects Visual Studio as Godot's C# editor. Run it again after moving the checkout.
2. Open `Fistnet.Genepool.slnx` in Visual Studio 2026 and use **Debug**. All projects target .NET 11; `global.json` requests SDK `11.0.100` with `latestPatch` roll-forward and prerelease SDKs disabled.
3. Set **Fistnet.Genepool.Godot** as the startup project and select the **Genepool (Godot)** executable launch profile. Build, then press **F5**.

Setup enables native debugging as required by the [Godot C# Visual Studio instructions](https://docs.godotengine.org/en/4.8/tutorials/scripting/c_sharp/c_sharp_basics.html#visual-studio-windows-only). The generated `Properties/launchSettings.json` is local configuration. Godot's external-editor setting uses its built-in Visual Studio integration; no custom editor path or global IDE preference is changed.

## Editor dependency and attribution

Use **Godot .NET 4.8 stable, Windows x64**, with its complete `GodotSharp` companion directory. The verified distribution is installed at `.tools/godot/4.8`; its main executable is `Godot_v4.8-stable_mono_win64.exe`. Use that executable for debugging. The console companion is a separate file.

- [Official version archive](https://godotengine.org/download/archive/4.8-stable/)
- [Official .NET Windows x64 ZIP](https://github.com/godotengine/godot-builds/releases/download/4.8-stable/Godot_v4.8-stable_mono_win64.zip)
- [Publisher release metadata](https://github.com/godotengine/godot-builds/releases/expanded_assets/4.8-stable) and [SHA-512 checksums](https://github.com/godotengine/godot-builds/releases/download/4.8-stable/SHA512-SUMS.txt)

The downloaded ZIP's verified SHA-256 is `b541d52f0da14d4e568d1bea2a60f3d3d35fd3598d9ccf18c831ba5b276dadf6`. To prepare another checkout, verify that ZIP, extract its contents into `.tools/godot/4.8` with the executable directly in that directory, and retain all companion files. Then build and start as described above. Setup is only for breakpoints in Visual Studio; it performs no download or installation. If editor settings have not yet been generated, run `Genepool.exe --editor` once, close the editor, and run Setup again.

This viewer uses **Godot Engine**, developed by Juan Linietsky, Ariel Manzur and Godot contributors, under the [MIT license](https://godotengine.org/license/). Godot also includes third-party components with their own notices; retain the [versioned copyright and license information](https://github.com/godotengine/godot/blob/4.8-stable/COPYRIGHT.txt) when preparing a distributable package. See Godot's [attribution guidance](https://docs.godotengine.org/en/4.8/about/complying_with_licenses.html). This first view uses built-in geometry and UI controls and requires no external artwork pack.

## Controls and observation

Run/Pause, one-season Step, an eight-season Cycle, Restart, New simulation and target speeds use the existing simulation worker. Pause is acknowledged immediately and settles after the current calculation finishes. Restart repeats the active seed and settings. The viewer starts with [Realism](../docs/index.html#settings-realism) and unrestricted random founders. New simulation → Starting template lets you switch back to Random defaults (classic economy), or edit the current setup. Restore defaults loads Realism. Expand **Survival numbers** for 15 integer controls; hover for their meaning. Disabled numbers require the matching policy. The settings line and its tooltip describe the active survival numbers. Restart preserves custom numbers; closing the application does not. In the verification scene, `--mode=realism` checks startup, templates, editing, folding, sizing and restart (`realism_headless.json` in headless mode).

Use the wheel to zoom, right/middle drag to pan, and Fit to return to the whole board. Combined view leaves local food visible around each organism; Organisms and Food isolate the layers. Click an organism for its DNA and completed actions, or an empty cell for food. Click the [species ID](../docs/index.html#viewer-dna) between age and health to highlight the group, or click a card in **Patterns**. Both show the same swatch. Click again to clear. The ID works even outside the twelve most common patterns. A bar at the top left of the board shows the highlighted ID, the living count and **Clear**, even in Full view or after the last member dies. Clearing keeps the selected organism. In GP8 and GP16 two independent [species options](../docs/index.html#settings-species) control who can be heard and whether sensor 9 compares patterns instead of gene sums. Activity and the optional history explain what was observed and what was sampled. History starts hidden in shorter windows and can be enabled with its checkbox.

The original 2D board uses two reusable GPU instance batches and detached completed snapshots. Camera and controls keep updating while the worker calculates; this rendering change does not speed up simulation calculations or change the ecosystem rules.

**Panels.** Four small buttons in the top left corner of the board show and hide what is around it: **Top** (title, settings, playback, view and level rows, statistics), **Right** (the four tabs), **Bottom** (history charts and the last line), and **Full view** for all three, so the board fills the window. When all are hidden it reads **Show panels** and brings back those that were visible before. The key **H** does the same, except in a text field or a dialog. Cells keep their size and the place in the middle stays there, so a larger board shows more of the world; a fitted board is fitted again. An untouched camera returns exactly. Original 2D still centres a board that is narrower than the window. Ticking History shows a hidden bottom again, and the top returns when the simulation stops with an error. The choice lasts until the program is closed.

**Organism Brain.** In a world with GP8 brains this tab shows how the selected organism decided: its eight neurons with action, target and activation, which actions were possible, which one was chosen and which was next in line; the largest contributions to one neuron; the lights it saw and sent; and its last sixteen seasons since you selected it. Click a slot to look at its inputs, and again to follow the choice. **Larger view** opens the same over the board with all 24 inputs; Close or Esc closes it. The numbers belong to the season that is named; tooltips give them unrounded. A brain is recorded from the moment you select its organism, so in a paused world press Step season to see the first decision. Repaired legacy and Bounded exploration have no neural network, and the tab says so. [How the brains work](../docs/GP8.md)

**Species.** A blocked neighbor remains visible, but its lights and messages do not reach the selected organism. See [recognition and communication](../docs/index.html#signals-species). With the filter off, the usual links and values are unchanged.

**Signals.** A world with GP16 brains has more to see. [How they work](../docs/GP16.md)

- **On the board**, in Original 2D, a list next to the layers replaces food and species colours: **Activity** (the strongest channel of each organism, without its sign), **Channel 1 to 4** (blue is negative, orange positive, grey exactly zero) and **Influence of signals**. **Signals: off** brings the usual board back.
- **Influence of signals** marks each decision where it was made: yellow if another action would have won without the received signals. The comparison starts with the next season after you choose this mode, so in a paused world press Step season. It costs calculation time and stops when you leave the mode.
- **Signal links** show where the selected organism read signals for its last watched decision: white arrows from its neighbours, a violet dashed one from its distant place, two pixels wide for two channels and one for one. A ring means that nobody was there, a cross that the place is outside the board. A diamond marks where it decided if it has moved since. **Zoom to selection** keeps the distant place in view.
- **In the tab**, the actions are A1 to A8, the inference neurons N1 to N8 and the channels C1 to C4. It says what the signals changed in the decision, which numbers came from which cell, and what the organism sent. **Larger view** adds the inference neurons with all 21 inputs; click one to look at it.

The arrows and the tab show what was read, which was sent one season earlier. The colours of the board show what is readable now.

## Habitat and depth views — R03 Step 4

The default viewer uses a Godot 3D viewport with a centred, shallow perspective view across the board. Its level front edge is wider than its level back edge, forming a trapezoid, and the grid recedes into the distance. Choose **Habitat · top-down** for a direct overhead orthographic view, or **Original 2D** for the earlier renderer. All of these and **Full 3D** (below) observe the same running world; switching views does not restart it.

The terrain runs from brown dirt through olive to green using the existing food quantity. Close views reveal small grass fans. Organisms look like flat, irregular mould colonies with fuzzy edges. Their decorative shape stays stable as they move. All views and minimaps use the same species swatch. Only the ID identifies a pattern exactly. Neither the ID nor the swatch tells you directions or learned preferences. These materials are generated on the GPU and require no downloaded artwork or new dependency.

In the Habitat views, **Organisms** replaces the food terrain with light grey ground and hides the grass, clearly distinguishing hidden food from empty brown soil. Its minimap uses the same grey ground and a dark viewport outline. **Combined** and **Food** retain the brown-to-green food scale; switching layers preserves the world's food quantities.

Four detail buttons complement smooth wheel zoom:

| Level | Display |
| --- | --- |
| 1 · World | Whole-board distribution, simple colony dots and food colors. |
| 2 · Habitat | A quiet neighborhood with textured ground and mould silhouettes. |
| 3 · Organism | Muted actual outcomes across every relevant visible cell. |
| 4 · Inspect | Full cues only for the focused organism; no unrelated action effects. |

Right/middle drag pans the view. The minimap shows the whole board and the camera's visible ground outline, including its perspective taper; click it to navigate. **Zoom to selection** centers the selected life. At close levels only cells intersecting the actual camera footprint are submitted to the GPU. A clipped viewport is a view into the continuing world: borders appear only at the real world edge. Angled/top-down switching preserves the viewed location and center detail scale. Perspective makes distant cells smaller than nearby cells; detail presets use the projected size at the view center.

Action cues come from the displayed completed season's entire observed cohort, including unsuccessful choices. Fast playback may skip complete seasons. Paused outcomes remain available for inspection; running cues expire without restarting on a same-season acknowledgment. Food gathering, reserve consumption, healing, damage, actual movement, placed children and confirmed DNA changes have distinct feedback. Choosing an action alone does not create its success effect. Target cells mark where an effect happened; affected organisms may move later in that season. A dead selected life retains a muted last-location marker and its inspector, without selecting a replacement occupant.

The sixteen-entry focused history and earlier 2D marker behavior are retained. The separately requested grow/grow/hold/decay food cycle remains deferred. No simulation policy, scheduling or randomness was changed for the new appearance.

## Final graphics polish — R03 Step 5

`SpeciesDisplay` maps the eight ordered actions to an ID (`S-` plus eight digits, 0–7) and a vivid display colour. Changing one action always changes the colour family. Colours can repeat. The original 24 bits in `ViewCell.ColorArgb` still encode the actions, not the displayed RGB. No registration, rank or random draw is involved.

World dots normally have no outline. Closer views retain their irregular edges. A highlighted pattern keeps its swatch, while other bodies dim. Look for a white disc in Habitat, a ring in Full 3D or a square in Original 2D. On the minimap a white surround can cover neighbouring cells; inspect them on the main board. Food alone hides organisms. Activity and Channel keep their own scales, and completed Influence marks are unaffected.

Step 5's implementation review and current renderer captures are in `KnowledgeBase/R03_STEP5_GRAPHICS_RESULT.md`. Passing checks do not establish owner visual acceptance or close R03 automatically.

## Full 3D view — R04 Steps 3 and 4

Choose **Full 3D** in the view list. Organisms are low, branching mats with real thickness: a mat joins occupied side neighbours, thins out towards empty cells, and carries eight small organs decoded from the eight DNA slots, independently of display colour. The first DNA slot has the largest organ. Shape and turn vary per organism but carry no information. The other views are unchanged and the viewer still starts in Habitat.

**Fit** shows the whole board, **Oblique** looks across it, and **Side** is low enough to see thickness and the horizon. The wheel zooms and right/middle drag pans; there is no free orbit. A click selects the frontmost organism actually drawn at that pixel, otherwise the ground cell. The minimap outlines the ground that is really in view, also when the horizon is visible. Whole-board bodies are flat species colour without outlines unless highlighted; relief and organs appear as cells get larger on screen.

**Movement.** When a season is shown, the view plays what its records say, once: an organism that moved glides from its source cell, a placed child grows, and the organ of the DNA slot that acted moves, towards the recorded target where the action has one. The full movement means that the recorded effect happened; without an effect the organ only twitches. If the slot no longer holds that action type, the organ stays still and only the mark is shown. An organ movement takes 0.4 s. Glides and growth take at most 0.25 s and at most 80 % of the time between the last two displayed seasons; in a running world the shorter of its last two intervals counts, because they are uneven. Fast playback skips seasons, and skipped outcomes are not shown. Nothing replays on pause, resume, camera moves or a change of view, and a settled board is completely still.

**Marks and trail** follow the Habitat rules and share its drawing code: muted marks for all visible cells at level 3, the full mark with its text for the selected organism at level 4, none at levels 1 and 2 or where a cell is narrower than 32 pixels or, towards the horizon, flatter than 12. The muted marks are quieter than in Habitat, because the acting organs themselves stand out. Unlike in Habitat they stay until the next season is shown. The **Actions** box switches off marks and all movement together.

Clicking always uses the resting shapes: during a glide the organism is already at its destination, and a moving organ is selected where it stands at rest. A click on grass selects the cell on which it grows. The side panel lists which organ belongs to which action.

**Look.** Shading makes the species and food colours lighter or darker. Apart from the highlight ring, two things may add neutral light: raised strands of very dark organisms, and an acting organ, which turns towards white or black, whichever differs more from its body. Tissue has fine fibres that belong to the organism and move with it. The ground is darker under and just beside an organism. Neighbouring food levels meet in an uneven border, the middle of a cell always shows its own food colour, and the soil has a fine pattern. Low grass in the colour of the food grows from about 32 pixels per cell on: none at food 0, most at food 10, a few short blades beside an organism, none in the Organisms layer. Below 12 pixels per cell the board shows plain colours only.

**Detail** (shown only in Full 3D) is Normal by default. Low leaves out the grass and the patterns of tissue and soil and smooths edges less, for a slower graphics card. Shapes, shade, movements, marks and clicking are the same.

There are no cast shadows, sound or idle movements; the grass stands still.

## Repeatable verification

After building the root solution, run the existing console test suite in either configuration:

```powershell
& .\Fistnet.Genepool.Tests\bin\Debug\net11.0-windows7.0\Fistnet.Genepool.Tests.exe --all
& .\Fistnet.Genepool.Tests\bin\Release\net11.0-windows7.0\Fistnet.Genepool.Tests.exe --all
```

The opt-in `Scenes/Verification.tscn` exercises real Godot controls, transformed selection, pixels, settings, simulation passivity and shutdown. `KnowledgeBase/tools/run_godot_checks.py` runs it with an external deadline and current-result files. With an existing Python 3.11+ runtime, use `--mode headless` for logic, `--mode smoke` for the actual GPU window, or `--mode benchmark` for the 45-second renderer workload. Run graphics measurements while the desktop is otherwise idle. The runner deliberately replaces its current reports and previews; it does not create historical test archives. See the implementation review for the verified local Python path.

For Habitat and its Step 5 polish, use `--mode step4-headless`, `--mode step4`, and `--mode step4-benchmark` respectively. The Habitat suite checks the palette mapping and, with a window, actual pixels. Synthetic material and picking checks in Habitat and Full 3D supply explicit test colours such as pure black and white; live worlds always use the palette. The benchmark includes 0/1,000/10,000-organism overview fixtures plus a dense close view with complete outcome batches. These opt-in scenes close their own window and simulation worker when finished. Historical results and screenshots are linked in `KnowledgeBase/R03_STEP5_GRAPHICS_RESULT.md`; Step 4 reports remain dated evidence of the accepted baseline.

For the Observatory, run the verification scene **with a rendered window**, not `--headless`. From the repository root after a Debug build, save any previous report first:

```powershell
New-Item -ItemType Directory -Force KnowledgeBase | Out-Null
$report = "$PWD\KnowledgeBase\observatory_verification.json"
& .\Genepool.exe --wait res://Scenes/Verification.tscn -- --mode=observatory "--output=$report" | Out-Null
$LASTEXITCODE
```

This mode uses its own scratch folder under `.tools`, not your launcher binding. It checks a paused GP16 selection, an F8 pin and a file request, sampled board pixels, state preservation, restart and close. The report names the scratch folder in `measurements` (`observatory_scratch`). The evidence stays there; it’s separate from your observations and their retention limits. The console [test group](../Fistnet.Genepool.Tests/README.md#observatory-files-and-viewer-handoff) checks data without a window.

For species controls, use `--mode=palette` in the verification scene itself, not the older wrapper. The output is `palette_headless.json` without a window or `palette_verification.json` with one. See the [invocation and report paths](../docs/index.html#tests-viewer).

For R04 Step 1, supply `--build-report r04_step1_builds.json` and `--build-stage <exact Debug stage>` together. Select the matching current `--report` name for each mode:

| Mode | Current report |
| --- | --- |
| `headless` | `r04_step1_godot_headless.json` |
| `smoke` | `r04_step1_godot_verification.json` |
| `benchmark` | `r04_step1_godot_benchmark.json` |
| `step4-headless` | `r04_step1_godot_step4_headless.json` |
| `step4` | `r04_step1_godot_step4_verification.json` |
| `step4-benchmark` | `r04_step1_godot_step4_benchmark.json` |

The Full 3D view has its own modes: `full3d` (report `r04_step3_full3d_headless.json` when run headless, otherwise `r04_step3_full3d_verification.json`; it also checks the panels in all four views) and `full3d-benchmark` (`r04_step3_full3d_benchmark.json`). The tab Organism Brain is checked by `brain` (`brain_headless.json` or `brain_verification.json`, which also holds a few recorded turns next to the displayed texts). Signals are checked by `gp16` (`gp16_headless.json` or `gp16_verification.json`): made-up boards for every mode and distance, a live world whose turns are calculated a second time, and an unobserved twin of it.

The build evidence must identify the Debug assembly used by these development checks. Solution Release builds compile the Godot ExportRelease configuration; these Debug runtime checks do not verify an exported Release application. Use an existing Python 3.11+ runtime with `-X utf8 -B` and preserve the runner's bounded process and current-result cleanup behavior.

## Earlier 2D verification

Whole-solution **Visual Studio 2022 MSBuild Debug and Release builds passed**, preserving SDK9.0.315 and the net9 target. The existing suite plus new board/settings checks passed **149/149 in each configuration**. The 106 CA1416 Windows platform warnings remain in the existing application/visualization code; the new Godot project compiled without warnings.

Actual Compatibility rendering on the **AMD Radeon RX 6800** passed pixel, layout, controls, populated-world selection/actions and shutdown checks. At 1920×1080, independent 0/1,000/10,000-organism fixtures achieved about **60 FPS** and **16.7 ms p95 main-loop frame intervals**, with all requested 10 Hz snapshot updates delivered. Each used five seconds of warmup and ten seconds of sampling. These are bounded local measurements, not physical presentation timings or a general hardware guarantee.

Godot's native host selected the already-installed **.NET10.0.9** through its own roll-forward policy; the project still targets **net9** and builds with **SDK9.0.315**. Actual **VS2022 F5, breakpoint binding, stepping and inspecting locals remain for owner review**. Command launches and VS2022 builds have passed; they do not establish IDE debugger interaction. The profile follows the official Godot workflow. Do not force the host down to .NET8, which cannot load the net9 application.

These are the earlier 2D measurements, retained in `KnowledgeBase/IMPROVEMENT_RESULT_R03_2D.md`; that practical viewer was accepted by the owner. Step 4's accepted result is recorded in `KnowledgeBase/R03_STEP4_TRAPEZOID_RESULT.md`, with acceptance in KB decision DEC-0036. Final Step 5 graphics polish is recorded in `KnowledgeBase/R03_STEP5_GRAPHICS_RESULT.md`. Standalone export remains deferred.
