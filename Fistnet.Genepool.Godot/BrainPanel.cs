using Godot;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>The tab "Organism Brain": the short version, 340 pixels wide.</summary>
public sealed partial class BrainPanel : MarginContainer
{
    public Button LargerButton { get; } = Main.MakeButton("LargerBrainButton", "Larger view", () => { });
    public Label Title { get; } = Main.MakeLabel("", 14, Main.Accent);
    public Label Status { get; } = Main.MakeLabel("", 12);
    public Label Note { get; } = Main.MakeLabel("", 12, Main.Warm);
    public ScrollContainer Scroll { get; } = new() { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, VerticalScrollMode = ScrollContainer.ScrollMode.ShowAlways };
    public BrainCanvas[] Canvases { get; } = { new BrainSlots { Name = "TabSlots", Strongest = 3 }, new BrainInputs { Name = "TabInputs", Strongest = 5 }, new BrainLights { Name = "TabLights" }, new BrainHistory { Name = "TabHistory" } };

    public override void _Ready()
    {
        foreach (string side in new[] { "left", "right", "top", "bottom" }) AddThemeConstantOverride("margin_" + side, 10);
        var column = new VBoxContainer(); column.AddThemeConstantOverride("separation", 4); AddChild(column);
        var head = new HBoxContainer(); column.AddChild(head); Title.SizeFlagsHorizontal = SizeFlags.ExpandFill; Title.ClipText = true; Title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis; Title.MouseFilter = MouseFilterEnum.Pass;
        head.AddChild(Title); LargerButton.CustomMinimumSize = new Vector2(0, 26); LargerButton.AddThemeFontSizeOverride("font_size", 12); LargerButton.TooltipText = "All 24 inputs of a neuron, both lights and the history, over the board. The world keeps running."; head.AddChild(LargerButton);
        foreach (Label label in new[] { Status, Note }) { label.AutowrapMode = TextServer.AutowrapMode.WordSmart; column.AddChild(label); }
        column.AddChild(Scroll);
        var body = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill }; body.AddThemeConstantOverride("separation", 8); Scroll.AddChild(body);
        foreach (BrainCanvas canvas in Canvases) body.AddChild(canvas);
    }

    public void ShowScene(BrainScene scene)
    {
        Title.Text = Title.TooltipText = scene.Title; Status.Text = scene.Status; Note.Text = scene.Note; Note.Visible = scene.Note.Length > 0; LargerButton.Visible = scene.HasBrain;
        foreach (BrainCanvas canvas in Canvases) canvas.ShowScene(scene);
    }
}

/// <summary>The same brain over the whole board area, with every number. It takes all clicks, so none reaches the board below.</summary>
public sealed partial class BrainLargePanel : PanelContainer
{
    public Button CloseButton { get; } = Main.MakeButton("CloseBrainButton", "Close (Esc)", () => { });
    public Label Title { get; } = Main.MakeLabel("", 14, Main.Accent);
    public Label Status { get; } = Main.MakeLabel("", 12);
    public Label Note { get; } = Main.MakeLabel("", 12, Main.Warm);
    public ScrollContainer Scroll { get; } = new() { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, VerticalScrollMode = ScrollContainer.ScrollMode.ShowAlways };
    public BrainCanvas[] Canvases { get; } = { new BrainSlots { Name = "LargeSlots" }, new BrainInputs { Name = "LargeInputs" }, new BrainLights { Name = "LargeLights" }, new BrainHistory { Name = "LargeHistory" } };

    private readonly HFlowContainer body = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Stop;
        AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = Main.Surface, ContentMarginLeft = 10, ContentMarginRight = 6, ContentMarginTop = 8, ContentMarginBottom = 6 });
        var column = new VBoxContainer(); column.AddThemeConstantOverride("separation", 4); AddChild(column);
        var head = new HBoxContainer(); head.AddThemeConstantOverride("separation", 10); column.AddChild(head);
        // The panel buttons stay in the corner above this view.
        head.AddChild(new Godot.Control { CustomMinimumSize = new Vector2(228, 26), MouseFilter = MouseFilterEnum.Ignore });
        Title.SizeFlagsHorizontal = SizeFlags.ExpandFill; Title.ClipText = true; Title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis; head.AddChild(Title);
        CloseButton.CustomMinimumSize = new Vector2(0, 26); CloseButton.AddThemeFontSizeOverride("font_size", 12); head.AddChild(CloseButton);
        foreach (Label label in new[] { Status, Note }) { label.AutowrapMode = TextServer.AutowrapMode.WordSmart; column.AddChild(label); }
        column.AddChild(Scroll);
        body.AddThemeConstantOverride("v_separation", 10); Scroll.AddChild(body);
        foreach (BrainCanvas canvas in Canvases) body.AddChild(canvas);
        Scroll.Resized += Arrange; Arrange();
    }

    /// <summary>Side by side as far as the board allows it. The neuron stands between its inputs only where both sides fit.</summary>
    private void Arrange()
    {
        float room = Scroll.Size.X - 14; if (room < 200) return;
        bool wide = room >= 280 + 18 + BrainInputs.WideFrom; float narrow = Math.Min(room, wide ? 280 : 248), inputs = wide ? BrainInputs.WideFrom : Math.Min(room, 326);
        body.AddThemeConstantOverride("h_separation", wide ? 18 : 10); float[] widths = { narrow, inputs, narrow, narrow };
        for (int i = 0; i < Canvases.Length; i++) Canvases[i].CustomMinimumSize = new Vector2(widths[i], Canvases[i].CustomMinimumSize.Y);
    }

    public void ShowScene(BrainScene scene)
    {
        Title.Text = scene.Title; Status.Text = scene.Status; Note.Text = scene.Note; Note.Visible = scene.Note.Length > 0;
        foreach (BrainCanvas canvas in Canvases) canvas.ShowScene(scene);
    }
}
