using Fistnet.Genepool.Control;
using Fistnet.Genepool.Dna;
using Godot;

namespace Fistnet.Genepool.GodotViewer.Verification;

public partial class VerificationRunner
{
    private static readonly Vector2I BrainWindow = new(1440, 900), SmallWindow = new(1024, 640);

    private async Task BrainChecks()
    {
        viewer!.QueueFree(); await Frames(2);
        await BrainCaptures();
    }

    private async Task<Main> BrainWorld(LearningPolicy learning, int seasons)
    {
        Main main = GD.Load<PackedScene>("res://Scenes/Main.tscn").Instantiate<Main>();
        main.InitialOptions = new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, Seed = 29, Policy = new SimulationPolicy { Learning = learning } };
        viewer = main; AddChild(main);
        await WaitFor(() => main.DisplayedFrame is { Season: 0, Status: "Paused" }, "brain world", 20);
        main.SpeedBox.Select(5); main.SpeedBox.EmitSignal(OptionButton.SignalName.ItemSelected, 5L);
        while (main.DisplayedFrame!.Season < seasons) await BrainStep(main, 8);
        return main;
    }

    private async Task BrainStep(Main main, int seasons = 1)
    {
        int season = main.DisplayedFrame!.Season + seasons;
        (seasons == 8 ? main.CycleButton : main.StepButton).EmitSignal(Button.SignalName.Pressed);
        await WaitFor(() => main.DisplayedFrame is { Status: "Paused" } frame && frame.Season == season && main.PendingCommand == 0, "brain step", 60); await Frames(1);
    }

    private async Task BrainPick(Main main, ViewCell cell)
    {
        main.SelectCell(cell.X, cell.Y);
        await WaitFor(() => main.DisplayedFrame!.Selected?.Id == cell.OrganismId && main.DisplayedFrame.AcknowledgedCommand >= main.SelectionCommand, "brain selection"); await Frames(3);
    }

    private async Task BrainCapture(Main main, string name)
    {
        // Two frames for wrapped texts and scroll ranges, one for the picture.
        await Frames(4); if (!gpu) return;
        // The season above the board is written at most twice a second.
        await Delay(.6);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = new Vector2(4, 4), GlobalPosition = new Vector2(4, 4) }); await Frames(2);
        using Image image = GetViewport().GetTexture().GetImage(); string path = Path.Combine(Path.GetDirectoryName(output)!, $"brain_{name}.png");
        string clipped = string.Join(" | ", main.BrainTab.Canvases.Concat(main.BrainLarge.Canvases).Where(canvas => canvas.IsVisibleInTree()).SelectMany(canvas => canvas.Clipped.Select(text => canvas.Name + ": " + text)));
        Check("brain capture " + name, image.SavePng(path) == Error.Ok && clipped.Length == 0, clipped, false);
    }

    private async Task BrainCaptures()
    {
        GetTree().Root.Size = BrainWindow; Main main = await BrainWorld(LearningPolicy.Gp8, gpu ? 504 : 40); TabContainer tabs = Control<TabContainer>("DetailTabs");
        main.SetViewMode(ViewMode.Full3D); tabs.CurrentTab = 1; await BrainCapture(main, "nothing");
        ViewFrame frame = main.DisplayedFrame!; int Near(ViewCell cell) => Enumerable.Range(-1, 3).Sum(y => Enumerable.Range(-1, 3).Count(x => frame.Cells[(cell.Y + y) * 100 + cell.X + x].OrganismId.HasValue));
        ViewCell[] choice = frame.Cells.Where(cell => cell.OrganismId.HasValue && cell.X is > 10 and < 90 && cell.Y is > 10 and < 90).OrderByDescending(cell => Math.Min(Near(cell), 7)).Take(12).ToArray();
        foreach (ViewCell cell in choice)
        {
            await BrainPick(main, cell); if (cell == choice[0]) await BrainCapture(main, "before_first_turn");
            for (int i = 0; i < 12 && main.DisplayedFrame!.Selected!.IsAlive; i++)
            {
                await BrainStep(main);
                if (main.DisplayedFrame.Selected.Brain.LastTurn.Kind == ViewTurnKind.Aging && main.DisplayedFrame.Selected.Brain.LastLook != null) await BrainCapture(main, "aging");
            }
            if (main.DisplayedFrame!.Selected!.IsAlive && main.DisplayedFrame.Selected.Brain.LastTurn.Kind == ViewTurnKind.Decision) break;
        }
        ScrollContainer scroll = main.BrainTab.Scroll; main.FullView.SetPreset(Full3DPreset.Oblique);
        foreach (var (size, window) in new[] { ("1440x900", BrainWindow), ("1024x640", SmallWindow) })
        {
            GetTree().Root.Size = window; scroll.ScrollVertical = 0; await BrainCapture(main, "tab_" + size);
            for (int page = 2; scroll.ScrollVertical + scroll.Size.Y < scroll.GetVScrollBar().MaxValue - 1; page++) { scroll.ScrollVertical += (int)scroll.Size.Y - 20; await BrainCapture(main, $"tab_{size}_scrolled{page}"); if (page > 6) break; }
            main.BrainTab.LargerButton.EmitSignal(Button.SignalName.Pressed); scroll.ScrollVertical = 0; await BrainCapture(main, "large_" + size);
            Key(Godot.Key.H); await BrainCapture(main, $"large_{size}_panels_hidden"); Key(Godot.Key.H); await Frames(2);
            Key(Godot.Key.Escape); await Frames(2); Check("Escape closes the larger view", !main.BrainLarge.Visible, null, false);
        }
        await main.StopSimulationAsync(); main.QueueFree(); await Frames(2);
        GetTree().Root.Size = BrainWindow; main = await BrainWorld(LearningPolicy.RepairedLegacy, 8); Control<TabContainer>("DetailTabs").CurrentTab = 1;
        await BrainPick(main, main.DisplayedFrame!.Cells.First(cell => cell.OrganismId.HasValue)); await BrainCapture(main, "legacy");
    }
}
