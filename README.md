# Genepool

A small artificial-life world for Windows, written in C#. Up to 10,000 organisms share a board of 100 × 100 cells. They gather food, move, fight, heal, reproduce and mutate. Nobody tells them how to live: each one only has its DNA and what it learns along the way.

![The Genepool window: a green board seen from above at an angle, with coloured organisms, details of the selected one on the right and charts below](docs/images/window.jpg)

## How the world works

- **DNA.** Every organism has eight DNA slots. Each slot holds one action and a direction: one of the eight neighbouring cells, or the organism itself.
- **Seasons.** Time passes in seasons. In each season an organism picks one of its eight actions, depending on what is around it and on what worked before. After eight turns it ages, which costs food from its reserves.
- **Food.** Each cell holds 0 to 10 food and slowly grows more. An organism that has no reserves left when it ages loses health instead.
- **Children.** A child gets a mix of its parents' DNA and part of what they learned. Now and then a slot changes by chance.

| Action | What it does |
| --- | --- |
| Gather | Moves food from the ground into the reserves of the target |
| Eat | Turns its own reserves into health |
| Move | Goes to a free neighbouring cell |
| Attack | Damages the target |
| Reproduce | Combines DNA with a partner, or with itself, and places a child on a free cell beside it |
| Mutate | Replaces up to two other slots of its own DNA |
| Heal | Gives health to a target with exactly the same genes, for example itself |
| Infect | Tries to replace up to two DNA slots of the target |

**Colour is DNA.** The eight actions together give the red, green and blue of an organism. The same colour means the same actions in the same order. The directions and the learned behaviour can still differ.

## The viewer

The main viewer runs in Godot and only watches: looking around never changes the world.

- Four views: Habitat, Habitat from the top, Original 2D and **Full 3D**
- Click an organism to follow its life, its DNA and its last actions
- **Full view** (key H) hides all panels, so the board fills the window
- Charts for population, food, births, deaths and actions
- Run, pause, step a single season, or restart the same world from its seed
- Your own starting conditions: density, food, regrowth, reserves, and different rules for learning, health and attacks
- Experimental: small brains that children inherit, with memory and lights that neighbours can see ([how they work](docs/GP8.md))

In Full 3D every organism is a flat, branching mat with eight small organs, one for each DNA slot. When a slot acts, its organ moves.

| Room to live | Crowded |
| --- | --- |
| ![A few organisms of different colours on grass](docs/images/close.jpg) | ![A board filled by one red population with a few others in between](docs/images/crowded.jpg) |

There is also the original Windows Forms viewer. It needs no Godot.

## Getting started

You need Windows and the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0). Run the commands in PowerShell from the folder of this repository.

**Quick look, Windows Forms viewer:**

```powershell
dotnet run --project Fistnet.Genepool.App
```

**Main viewer, Godot:**

1. Download [Godot 4.8 .NET for Windows x64](https://github.com/godotengine/godot-builds/releases/download/4.8-stable/Godot_v4.8-stable_mono_win64.zip).
2. Unpack it so that `Godot_v4.8-stable_mono_win64.exe` and the folder `GodotSharp` are directly in `.tools\godot\4.8`.
3. Set up, build and start:

```powershell
New-Item .tools\godot\4.8\._sc_ -ItemType File -Force   # keeps Godot's settings in this folder
.\Fistnet.Genepool.Godot\tools\Setup.ps1
dotnet build Fistnet.Genepool.slnx
.\Fistnet.Genepool.Godot\tools\Launch.ps1
```

If PowerShell refuses to run the two scripts, allow them for this window only with `Set-ExecutionPolicy -Scope Process RemoteSigned`. The note about missing editor settings only matters if you want to edit the scenes in Godot.

You can also open `Fistnet.Genepool.slnx` in Visual Studio 2026. The [viewer guide](Fistnet.Genepool.Godot/README.md) explains that, all controls and the views in detail.

## Projects

| Project | Content |
| --- | --- |
| `Fistnet.Genepool.Dna` | Organisms, DNA, actions and learning |
| `Fistnet.Genepool.Control` | The board, the seasons and the simulation worker |
| `Fistnet.Genepool.Godot` | The main viewer |
| `Fistnet.Genepool.App`, `Fistnet.Genepool.Visualization` | The Windows Forms viewer and its drawing |
| `Fistnet.Genepool.Tests` | Tests, comparison runs and measurements |

## Tests

```powershell
dotnet run --project Fistnet.Genepool.Tests -- --all
```

A world can be repeated exactly from its seed. The tests use this to notice any change in the simulation. More in the [test guide](Fistnet.Genepool.Tests/README.md).

---

The main viewer uses [Godot Engine](https://godotengine.org), available under the [MIT license](https://godotengine.org/license/).
