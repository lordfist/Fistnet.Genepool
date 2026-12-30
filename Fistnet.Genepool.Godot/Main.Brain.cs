using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Godot;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>The brain of the selected organism: the tab, and the larger view over the board.</summary>
public partial class Main
{
    public const string BrainTitle = "Organism Brain";
    public BrainPanel BrainTab { get; private set; } = null!;
    public BrainLargePanel BrainLarge { get; private set; } = null!;
    public double LastBrainMilliseconds { get; private set; }
    // The slot the user picked, or null to follow the chosen action; and the selection whose answer must have arrived.
    private int? brainSlot;
    // The inference neuron the user picked in a GP16 world, or null to follow the one that counts most for the shown action.
    private int? brainInference;
    private long brainSelection, brainUpdated;
    private (ViewFrame? Frame, long? Id, (int, int)? Cell, bool Answered, int? Slot, bool Tab, bool Large, int? Inference)? brainShown;

    /// <summary>Below the panel buttons, above everything else on the board.</summary>
    private void BuildBrainLarge()
    {
        BrainLarge = new BrainLargePanel { Name = "BrainLarge", Visible = false }; boardSurface.AddChild(BrainLarge); BrainLarge.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        BrainLarge.CloseButton.Pressed += () => ShowBrainLarge(false);
        foreach (BrainCanvas canvas in BrainLarge.Canvases) { canvas.SlotClicked += PickBrainSlot; canvas.InferenceClicked += PickBrainInference; }
    }

    private void BuildBrainTab()
    {
        BrainTab = new BrainPanel { Name = BrainTitle }; DetailTabs.AddChild(BrainTab);
        BrainTab.LargerButton.Pressed += () => ShowBrainLarge(!BrainLarge.Visible);
        // The larger view would cover the board that the signals are shown on.
        BrainTab.SignalsButton.Pressed += () => { if (BrainLarge.Visible) ShowBrainLarge(false); ShowSignals(SignalMode.Activity); };
        foreach (BrainCanvas canvas in BrainTab.Canvases) canvas.SlotClicked += PickBrainSlot;
    }

    /// <summary>Four full titles in the same width: slightly smaller letters and less room around them.</summary>
    private void NarrowTabs()
    {
        DetailTabs.AddThemeFontSizeOverride("font_size", 13);
        DetailTabs.AddThemeStyleboxOverride("tab_selected", Box(new Color("23403d"), new Color("466f68"), 7));
        DetailTabs.AddThemeStyleboxOverride("tab_unselected", Box(new Color("172230"), new Color("29394b"), 7));
        DetailTabs.AddThemeStyleboxOverride("tab_hovered", Box(new Color("2a4054"), Accent, 7));
    }

    private void ShowBrainLarge(bool shown) { BrainLarge.Visible = shown; BrainTab.LargerShown(shown); UpdateBrain(); }

    private void PickBrainSlot(int slot) { brainSlot = brainSlot == slot ? null : slot; UpdateBrain(); }
    private void PickBrainInference(int index) { brainInference = brainInference == index ? null : index; UpdateBrain(); }

    /// <summary>A different organism, cell or world: the picked slot and every number of before are gone at once.</summary>
    private void NewBrainSelection(long command) { brainSlot = brainInference = null; brainSelection = command; }

    /// <summary>Builds the texts only when they can be seen, and only for something new.</summary>
    private void UpdateBrain()
    {
        bool tab = BrainTab.IsVisibleInTree(), large = BrainLarge.IsVisibleInTree();
        if (!tab && !large) { brainShown = null; return; }
        var wanted = (DisplayedFrame, selectedId, selectedCell, DisplayedFrame?.AcknowledgedCommand >= brainSelection, brainSlot, tab, large, brainInference);
        if (brainShown == wanted) return;
        // Nobody reads faster than this while seasons fly by. A pause, a step, a selection or a click shows at once, and the history has every season.
        if (brainShown is { } shown && wanted.DisplayedFrame is { IsRunning: true } && shown with { Frame = wanted.DisplayedFrame } == wanted && System.Diagnostics.Stopwatch.GetElapsedTime(brainUpdated).TotalMilliseconds < 250) return;
        long started = System.Diagnostics.Stopwatch.GetTimestamp(); brainShown = wanted; brainUpdated = started; BrainScene scene = BrainScene.From(wanted.DisplayedFrame, selectedId, selectedCell, wanted.Item4, brainSlot, brainInference);
        if (tab) BrainTab.ShowScene(scene);
        if (large) BrainLarge.ShowScene(scene);
        LastBrainMilliseconds = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }
}
