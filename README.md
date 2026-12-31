# Genepool

A small artificial-life world for Windows, written in C#. Up to 10,000 organisms share a board of 100 × 100 cells. They gather food, move, fight, heal, reproduce and mutate. Nobody tells them how to live: each one only has its DNA and what it learns along the way.

**[Open the illustrated field guide](docs/index.html)** — first steps, every control and setting, DNA, food, actions, brains, signals, worked decisions, troubleshooting and the code behind them. In a downloaded or cloned copy, double-click `docs/index.html` in a browser. No server, build or internet connection is needed to read it. GitHub’s file view shows the HTML source instead.

**Looking at Organism Brain?** Start with [the season 2,234 walkthrough](docs/index.html#case). For contributors: [documentation must stay in sync with every change](CONTRIBUTING.md).

![The Genepool window: a green board seen from above at an angle, with coloured organisms, details of the selected one on the right and charts below](docs/images/window.jpg)

*Screenshots show an earlier version. See the [current species colours and IDs](docs/index.html#viewer-dna).*

## How the world works

- **DNA.** Every organism has eight DNA slots. Each slot holds one action and a direction: one of the eight neighbouring cells, or the organism itself.
- **Seasons.** Time passes in seasons. Each organism has eight turns to try actions and then an aging turn, which costs food from its reserves. A ground cycle is eight seasons, not nine.
- **Food.** Each cell holds 0 to 10 food and slowly grows more. An organism that has no reserves left when it ages loses health instead.
- **Children.** A child gets a mix of its parents' DNA. What it inherits from their brains depends on the learning rule; GP8 and GP16 pass on weights, not learned biases. Now and then a slot changes by chance.

| Action | What it does |
| --- | --- |
| Gather | Moves food from the ground into the reserves of the target |
| Eat | Turns its own reserves into health |
| Move | Goes to a free neighbouring cell |
| Attack | Damages the target |
| Reproduce | Combines DNA with a partner, or with itself, and places a child on a free cell beside it |
| Mutate | Replaces up to two other slots of its own DNA |
| Heal | Gives health to a target with the same sum of gene codes, for example itself |
| Infect | Tries to replace up to two DNA slots of the target |

**A species is a pattern.** Click an organism. Between age and health, its **species ID** spells out its eight action types in order, for example `S-14211425`. Click the ID to highlight every member, even if the species is too rare for **Patterns**. Click again to clear.

Each species has the same [colour swatch](docs/index.html#viewer-dna) in every view and across runs. Colours can repeat; the ID is exact. Members can have different directions, brains and behaviour.

For GP8 and GP16, **New simulation…** has two independent options, off by default. Restrict neural communication to the same species, or give each action a directional **Check species** sensor instead of the original gene-sum check, or use both. See the [switches](docs/index.html#settings-species) and [worked example](docs/index.html#signals-species).

## Realism and the old defaults

The viewer starts on **Realism**. Each founder carries 10 reserves and each cell starts with 6 food. Upkeep is 2 every ninth season, while one cell regrows only 1 every eighth season. Mutation no longer heals and actions no longer turn back age. The preset changes numbers, not the learning rule or the random founder repertoire.

Use **New simulation… → Starting template → Random defaults** for the classic economy. **Restore defaults** selects Realism. Expand **Survival numbers** to edit the [15 controls](docs/index.html#settings-survival), including attack damage, gathering and birth costs. [How to compare](docs/index.html#settings-realism). In code `Realism.Create(seed)` gives the viewer preset; `new SimulationRunOptions()` retains the classic settings.

## The viewer

The viewer runs in Godot and only watches: looking around never changes the world.

- Four views: Habitat, Habitat from the top, Original 2D and **Full 3D**
- Click an organism to follow its life, its DNA and its last actions
- **Full view** (key H) hides all panels, so the board fills the window
- Charts for population, food, births, deaths and actions
- Run, pause, step a single season, or restart the same world from its seed
- Your own starting conditions: density, food, regrowth, reserves, and different rules for learning, health and attacks
- Experimental: small brains that children inherit, with memory and lights that neighbours can see ([GP8](docs/GP8.md))
- Experimental: the same brains with signals that organisms send, hear and pass on, also from a distance ([GP16](docs/GP16.md))

In Full 3D every organism is a flat, branching mat with eight small organs, one for each DNA slot. When a slot acts, its organ moves.

| Room to live | Crowded |
| --- | --- |
| ![A few organisms of different colours on grass](docs/images/close.jpg) | ![A board filled by one red population with a few others in between](docs/images/crowded.jpg) |

## Getting started

You need Windows and the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0). Run the commands in a terminal, from the folder of this repository.

1. Download [Godot 4.8 .NET for Windows x64](https://github.com/godotengine/godot-builds/releases/download/4.8-stable/Godot_v4.8-stable_mono_win64.zip).
2. Unpack it so that `Godot_v4.8-stable_mono_win64.exe` and the folder `GodotSharp` are directly in `.tools\godot\4.8`.
3. Build: `dotnet build Fistnet.Genepool.slnx -c Debug`
4. Double click `Genepool.exe` in the folder of this repository. The build puts it there.

To start it from the desktop, make a shortcut to `Genepool.exe`. A copy in another folder does not work.

**Two ways to start from a terminal.** After the same Debug build, run `.\Genepool.exe --wait` or `dotnet .\bin\Genepool.dll --wait` from the repository folder. The second command opens the same viewer without using the native `Genepool.exe` host. For a sandboxed run, issue the command **inside** the sandbox. The folder alone does not provide isolation. [Launch options and troubleshooting](docs/index.html#engineering-start).

**Speed:** the normal Debug build now optimizes the simulation. Start with `Genepool.exe` and choose **Fastest** to see how quickly your world can run. The starting target is still 15 seasons/s. Larger populations and extra signal comparisons cost more. See [measure speed](docs/index.html#tests-speed) for a repeatable check.

You can also open `Fistnet.Genepool.slnx` in Visual Studio 2026. The [viewer guide](Fistnet.Genepool.Godot/README.md) explains that, all controls and the views in detail.

## Optional: keep a moment or show it to an agent

The **[Observatory](docs/index.html#observatory)** is off by default. It writes observations to a folder you choose, not a save game. You can read it with a text editor and image viewer, even after Genepool closes.

After the Debug build, choose a **new, dedicated folder** where the viewer can write and your reader can look. Let setup create it. This example puts it next to the repository. Run from the repository folder:

```powershell
dotnet .\bin\Genepool.dll --observatory setup "..\My Genepool observations"
dotnet .\bin\Genepool.dll --observatory status
.\Genepool.exe
```

Look for **OBSERVATORY · F8 pin** beside the title. Pause, select an organism, **Step season**, wait for the inspector to update and press **F8**. When the label says **Pinned**, look in `pinned/` for the new folder. Start with `manifest.json`: it lists the data and the viewer picture, if available. For a brain decision, select **before** the turn in a GP8 or GP16 world.

Give an agent the **observations folder** and ask it to start with the [reader guide](Observatory/README.md) copied there as `README.md`. It can follow a running viewer or read a pin without launching Genepool. History is sampled; ordinary captures can expire. [Request a capture, move the folder or change the limits](docs/index.html#observatory-agents).

To stop recording on **future launches**, run `dotnet .\bin\Genepool.dll --observatory off`. Close any viewers still recording. This does not erase the observations.

## Projects

| Project | Content |
| --- | --- |
| `Fistnet.Genepool.Launcher` | `Genepool.exe`, which starts the viewer |
| `Fistnet.Genepool.Dna` | Organisms, DNA, actions and learning |
| `Fistnet.Genepool.Control` | The board, the seasons and the simulation worker |
| `Fistnet.Genepool.Godot` | The viewer |
| `Fistnet.Genepool.Tests` | Tests, comparison runs and measurements |

## Tests

```powershell
dotnet run --project Fistnet.Genepool.Tests -- --all
```

With the same version, settings and seed, the tests can replay a world exactly in deterministic reference mode, and so notice any change in the simulation. The viewer uses Production mode, where the same seed may give a different result on another computer. More in the [test guide](Fistnet.Genepool.Tests/README.md).

---

The viewer uses [Godot Engine](https://godotengine.org), available under the [MIT license](https://godotengine.org/license/).
