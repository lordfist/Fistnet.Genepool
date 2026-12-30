# Genepool rule: documentation ships with the change

**Every Genepool change includes a documentation review. Update the affected documentation in the same change, before it is considered complete.** This applies to people and coding agents, direct commits and pull requests, fixes and new features. Don’t leave a known mismatch for a later documentation pass.

## What to update

The [field guide](docs/index.html) is the player and developer manual. Edit its HTML directly; there is no generator, server or external library. Keep stable fragment IDs so saved links work. Use an `h2` per chapter and an `h3` with a unique descriptive ID per topic. Update the chapter navigation if you add a chapter. Chapter contents and search are built locally from the headings and text. Keep explanations, diagrams, tables and worked values readable without JavaScript.

| If you change… | Check together |
| --- | --- |
| Start, setup, versions, launcher, solution, worker or data formats | [Setup & architecture](docs/index.html#engineering), [first steps](docs/index.html#start), [README](README.md), [Godot notes](Fistnet.Genepool.Godot/README.md) |
| UI, settings, rendering, controls, legends, charts or observations | [Viewer](docs/index.html#viewer), [settings](docs/index.html#settings), first steps, screenshots, captions and the Godot notes |
| Season order, food, DNA, inheritance, action availability, costs or effects | [World](docs/index.html#world), [actions](docs/index.html#actions), settings, examples, README |
| Learning, signals, diagnostics or brain display | [Worked decision](docs/index.html#case), [brain](docs/index.html#brain), [signals](docs/index.html#signals), [GP8](docs/GP8.md), [GP16](docs/GP16.md), calculator in `docs/guide.js` |
| Commands, tests, metrics, evidence or reproducibility | [Testing](docs/index.html#tests), [test reference](Fistnet.Genepool.Tests/README.md), example commands and outputs |

For any change, also check the [glossary and index](docs/index.html#glossary), cross-links, tooltips and inline explanations. New functionality needs plain-language instructions, its limits and a concrete example. Explain what the user sees, how to get there and how to interpret it. Show visual changes with a current diagram or a clean project-owned capture in `docs/images/` with alternative text and a caption. Don’t include private paths or unrelated desktop content. Mark teaching examples and older captures explicitly; never pass off an old result as a new measurement.

## Before handoff or merge

1. Compare the changed behavior against its implementation and relevant tests. Recalculate affected examples, including eligibility, signs, units, rounding and timing. For a changed UI, check the instructions against the actual controls and refresh outdated pictures.
2. From the repository root run `python -B docs/check_guide.py` (Python 3.11+, standard library). It checks local links, anchors, offline assets, image descriptions, navigation and structural mistakes. It cannot decide whether a claim is true.
3. Open `docs/index.html` locally. Follow the affected instructions; check links, search, narrow and wide layouts, and any changed interactive example. Verify the essential text with scripting disabled. No network should be required for the guide itself. Do not treat this as a substitute for application tests when code changes.
4. State **Documentation:** which sections and illustrations changed, and **Verified:** what was checked, in the pull request or direct-commit handoff. If nothing written or pictured changes (for example a purely internal rename not mentioned in the guide), name the sections checked and give the reason. A reviewer must reject stale or missing coverage; “docs later” is not an exception.
