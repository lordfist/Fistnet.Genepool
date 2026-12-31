using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Godot;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>The controls for signals on the Original 2D board.</summary>
public partial class Main
{
    private const string LinksTooltip = "Where the selected organism read signals for its last watched decision. The arrows end where it decided; a diamond marks that place when it has moved since.\n" +
        "Line width: four channels from a neighbour, two or one from the distant place (dashed). A ring or cross: nobody was there, or it lies outside the board.";
    private const string LayersReplacedTooltip = "The board shows signals instead of food and species colors. Choose \"Signals: off\" to use these layers again.";
    /// <summary>In the order of <see cref="SignalMode"/>. Visible on the Original 2D board of a GP16 world.</summary>
    public OptionButton SignalBox { get; private set; } = null!;
    public CheckBox LinksToggle { get; private set; } = null!;
    private HBoxContainer foodLegend = null!, signalLegend = null!;
    private (SignalMode Mode, bool Compared) legendShown;
    // What the simulation was last asked for, and in which world.
    private bool comparisonAsked;
    private long comparisonRun;

    private SignalMode ChosenSignal => (SignalMode)SignalBox.Selected;
    private bool SignalsAvailable => CurrentView == ViewMode.Original2D && DisplayedFrame?.Gp16 != null;

    private void BuildSignalControls(Container row)
    {
        SignalBox = MakeOptions("SignalBox", Enum.GetValues<SignalMode>().Select(SignalPresentation.Name).ToArray());
        SignalBox.Select(0); SignalBox.Visible = false; row.AddChild(SignalBox);
        SignalBox.ItemSelected += index => ShowSignals((SignalMode)index);
        LinksToggle = new CheckBox { Name = "LinksToggle", Text = "Signal links", ButtonPressed = true, Visible = false }; row.AddChild(LinksToggle);
        LinksToggle.Toggled += value => BoardView.ShowLinks = value;
    }

    private void BuildSignalLegend(Container row)
    {
        signalLegend = new HBoxContainer { Name = "SignalLegend", Visible = false }; signalLegend.AddThemeConstantOverride("separation", 4); row.AddChild(signalLegend);
    }

    /// <summary>Goes to Original 2D and shows this. Used by the brain tab.</summary>
    public void ShowSignals(SignalMode mode)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        SignalBox.Select((int)mode); BoardView.Signal = mode;
        SetViewMode(ViewMode.Original2D);
    }

    /// <summary>After every new frame, view or selection.</summary>
    private void UpdateSignals()
    {
        SignalMode mode = ChosenSignal;
        bool available = SignalsAvailable, active = available && mode != SignalMode.Off;
        BoardView.Signal = mode;
        SignalBox.Visible = LinksToggle.Visible = available;
        SignalBox.TooltipText = SignalPresentation.Explanation(mode);
        LinksToggle.TooltipText = LinksTooltip + (DisplayedFrame is { Options.Policy.SameSpeciesOnly: true } ? "\nSame species only: a place with another species has no link, because nothing arrives from there." : "");
        LayerBox.Disabled = active; LayerBox.TooltipText = active ? LayersReplacedTooltip : "";
        foodLegend.Visible = !active; signalLegend.Visible = active;
        if (active) ShowSignalLegend(mode, DisplayedFrame!.Gp16.Influence != null);
        AskForComparison(available && mode == SignalMode.Influence);
    }

    /// <summary>Twelve times, or less when the distant place of a shown link would lie outside the view. Links exist only in a GP16 world.</summary>
    private float SelectionZoom((int X, int Y) cell)
    {
        const float closest = 12;
        if (DisplayedFrame is not { } frame || BoardView.Links.FirstOrDefault(link => link.Distant) is not { } far || !BoardPresentation.ContainsCell(far.Source.X, far.Source.Y, frame.Width, frame.Height)) return closest;
        float cells = Math.Max(Math.Abs(far.Source.X - cell.X), Math.Abs(far.Source.Y - cell.Y)) + 1.2f;
        return Math.Min(closest, Math.Max(frame.Width, frame.Height) / (2 * cells));
    }

    private void ShowSignalLegend(SignalMode mode, bool compared)
    {
        // Only Influence looks different without a comparison.
        compared |= mode != SignalMode.Influence;
        if (legendShown == (mode, compared)) return;
        legendShown = (mode, compared);
        foreach (Node child in signalLegend.GetChildren()) { signalLegend.RemoveChild(child); child.QueueFree(); }
        signalLegend.TooltipText = SignalPresentation.Explanation(mode);
        foreach (SignalLegendEntry entry in SignalPresentation.Legend(mode, compared))
        {
            signalLegend.AddChild(new ColorRect
            {
                Color = Color.Color8((byte)(entry.Argb >> 16), (byte)(entry.Argb >> 8), (byte)entry.Argb), CustomMinimumSize = new Vector2(12, 12),
                SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore
            });
            signalLegend.AddChild(MakeLabel(entry.Text + " ", 12, Muted));
        }
    }

    /// <summary>The comparison costs time in every season, so the simulation makes it only while it can be seen. Asked again for a new world.</summary>
    private void AskForComparison(bool wanted)
    {
        long run = DisplayedFrame?.RunId ?? 0;
        if (PassiveMode || wanted == comparisonAsked && (!wanted || run == comparisonRun)) return;
        if (!TryCommand(() => simulation!.CompareInfluence(wanted), out _)) return;
        comparisonAsked = wanted; comparisonRun = run;
    }
}
