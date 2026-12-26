using Fistnet.Genepool.Control;
using Godot;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>The brain of the selected organism: the tab, and the larger view over the board.</summary>
public partial class Main
{
    public const string BrainTitle = "Organism Brain";
    public BrainPanel BrainTab { get; private set; } = null!;
    public BrainLargePanel BrainLarge { get; private set; } = null!;
    // The slot the user picked, or null to follow the chosen action; and the selection whose answer must have arrived.
    private int? brainSlot;
    private long brainSelection;
    private (ViewFrame? Frame, long? Id, (int, int)? Cell, bool Answered, int? Slot, bool Tab, bool Large)? brainShown;

    /// <summary>Below the panel buttons, above everything else on the board.</summary>
    private void BuildBrainLarge()
    {
        BrainLarge = new BrainLargePanel { Name = "BrainLarge", Visible = false }; boardSurface.AddChild(BrainLarge); BrainLarge.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        BrainLarge.CloseButton.Pressed += () => ShowBrainLarge(false);
        foreach (BrainCanvas canvas in BrainLarge.Canvases) canvas.SlotClicked += PickBrainSlot;
    }

    private void BuildBrainTab()
    {
        BrainTab = new BrainPanel { Name = BrainTitle }; DetailTabs.AddChild(BrainTab);
        BrainTab.LargerButton.Pressed += () => ShowBrainLarge(!BrainLarge.Visible);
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

    private void ShowBrainLarge(bool shown) { BrainLarge.Visible = shown; BrainTab.LargerButton.Text = shown ? "Close larger" : "Larger view"; UpdateBrain(); }

    private void PickBrainSlot(int slot) { brainSlot = brainSlot == slot ? null : slot; UpdateBrain(); }

    /// <summary>A different organism, cell or world: the picked slot and every number of before are gone at once.</summary>
    private void NewBrainSelection(long command) { brainSlot = null; brainSelection = command; }

    /// <summary>Builds the texts only when they can be seen, and only for something new.</summary>
    private void UpdateBrain()
    {
        bool tab = BrainTab.IsVisibleInTree(), large = BrainLarge.IsVisibleInTree();
        if (!tab && !large) { brainShown = null; return; }
        var wanted = (DisplayedFrame, selectedId, selectedCell, DisplayedFrame?.AcknowledgedCommand >= brainSelection, brainSlot, tab, large);
        if (brainShown == wanted) return;
        brainShown = wanted; BrainScene scene = BrainScene.From(wanted.DisplayedFrame, selectedId, selectedCell, wanted.Item4, brainSlot);
        if (tab) BrainTab.ShowScene(scene);
        if (large) BrainLarge.ShowScene(scene);
    }
}
