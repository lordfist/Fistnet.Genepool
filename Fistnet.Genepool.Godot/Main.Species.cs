using Fistnet.Genepool.Control.Presentation;
using Godot;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>A species in the panels: its ID beside a square in its colour, and the one species that is highlighted.</summary>
public partial class Main
{
    private const int SwatchSide = 16, SwatchOutline = 2;
    private const string SpeciesTooltip = "The eight action types in slot order, one digit each.\nClick to highlight every organism of this species, in all views and on the minimap. Click again to clear.";
    /// <summary>The pattern key of the highlighted species, or null. It stays until it is cleared or another world starts.</summary>
    public string? HighlightedPattern => patternKey;
    /// <summary>Names the highlighted species on the board itself, so it can be cleared from every tab, without panels, and when no such organism is left.</summary>
    public PanelContainer HighlightBar { get; private set; } = null!;
    public Button ClearHighlightButton { get; private set; } = null!;
    /// <summary>The square beside the species ID in the text of the Organism tab.</summary>
    public Texture2D? InspectorSwatch { get; private set; }
    private (int Code, bool Highlighted) inspectorSwatchOf;
    private Panel highlightSwatch = null!;
    private Label highlightLabel = null!;

    /// <summary>Just below the panel buttons, and under the larger brain view, which covers the board and so also this.</summary>
    private void BuildHighlightBar()
    {
        HighlightBar = new PanelContainer { Name = "HighlightBar", MouseFilter = MouseFilterEnum.Stop, Position = new Vector2(8, 40), Visible = false };
        StyleBoxFlat box = Box(Background, Accent, 8); box.ContentMarginTop = box.ContentMarginBottom = 4; HighlightBar.AddThemeStyleboxOverride("panel", box);
        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore }; row.AddThemeConstantOverride("separation", 8); HighlightBar.AddChild(row);
        highlightSwatch = Swatch(0, true); row.AddChild(highlightSwatch);
        highlightLabel = MakeLabel("", 13); highlightLabel.Name = "HighlightLabel"; row.AddChild(highlightLabel);
        ClearHighlightButton = MakeButton("ClearHighlightButton", "Clear", ClearHighlight); ClearHighlightButton.CustomMinimumSize = Vector2.Zero;
        // Without keyboard focus, like the panel buttons above it.
        ClearHighlightButton.FocusMode = FocusModeEnum.None; ClearHighlightButton.TooltipText = "End the highlight. The selected organism stays selected.";
        ClearHighlightButton.AddThemeFontSizeOverride("font_size", 12); row.AddChild(ClearHighlightButton);
        boardSurface.AddChild(HighlightBar);
    }

    /// <summary>Highlights this species, or clears it when it already is the highlighted one. An ID and a row of the list do the same.</summary>
    public void ToggleHighlight(string key) { patternKey = patternKey == key ? null : key; ShowHighlight(); }
    private void ClearHighlight() { patternKey = null; ShowHighlight(); }
    private void ShowHighlight() { ShowSelectionInViews(); UpdateHighlightBar(); UpdateInspector(); UpdatePatterns(); }

    private void ClickSpecies(Variant key)
    {
        // The end of a drag that marked text for copying is no click. One marked letter is only an unsteady hand.
        if (InspectorText.GetSelectedText().Length < 3) ToggleHighlight(key.AsString());
    }

    private void UpdateHighlightBar()
    {
        HighlightBar.Visible = patternKey != null;
        if (patternKey is not { } key) return;
        int living = DisplayedFrame?.Cells.Count(cell => cell.OrganismId.HasValue && cell.PatternKey == key) ?? 0;
        bool known = SpeciesDisplay.TryCode(key, out int code);
        highlightSwatch.Visible = known; if (known) highlightSwatch.AddThemeStyleboxOverride("panel", SwatchBox(code, true));
        highlightLabel.Text = $"{(known ? SpeciesDisplay.Id(code) : "One species")} highlighted   ·   {(living == 0 ? "none living" : $"{living:N0} living")}";
    }

    /// <summary>The line of the Organism tab with the ID, the square and what a click does. Nothing for a key that names no species.</summary>
    private void AppendSpecies(string pattern)
    {
        if (!SpeciesDisplay.TryCode(pattern, out int code)) return;
        bool on = patternKey == pattern;
        if (InspectorSwatch == null || inspectorSwatchOf != (code, on))
        {
            int argb = SpeciesDisplay.Argb(code); var pixels = new byte[SwatchSide * SwatchSide * 3];
            for (int i = 0; i < pixels.Length; i++)
            {
                int x = i / 3 % SwatchSide, y = i / 3 / SwatchSide;
                bool outline = on && (Math.Min(x, y) < SwatchOutline || Math.Max(x, y) >= SwatchSide - SwatchOutline);
                pixels[i] = outline ? (byte)255 : (byte)(argb >> 16 - i % 3 * 8);
            }
            using var image = Image.CreateFromData(SwatchSide, SwatchSide, false, Image.Format.Rgb8, pixels);
            InspectorSwatch = ImageTexture.CreateFromImage(image); inspectorSwatchOf = (code, on);
        }
        Append(InspectorText, "Species  ", Ink);
        InspectorText.PushMeta(pattern, RichTextLabel.MetaUnderline.Always, SpeciesTooltip);
        InspectorText.AddImage(InspectorSwatch, SwatchSide, SwatchSide); Append(InspectorText, " " + SpeciesDisplay.Id(code), Ink, true);
        InspectorText.Pop(); Append(InspectorText, "\n", Ink);
        InspectorText.PushMeta(pattern, RichTextLabel.MetaUnderline.Never, SpeciesTooltip);
        Append(InspectorText, on ? "Highlighted · click again to clear" : "Click to highlight this species", on ? Warm : Muted);
        InspectorText.Pop(); Append(InspectorText, "\n\n", Ink);
    }

    private static Color SpeciesColor(int code)
    {
        int argb = SpeciesDisplay.Argb(code); return Color.Color8((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    }

    /// <summary>A square in the colour of the species on the board; with a white outline, as there, while it is highlighted.</summary>
    private static Panel Swatch(int code, bool highlighted)
    {
        var swatch = new Panel { Name = "Swatch", CustomMinimumSize = new Vector2(SwatchSide, SwatchSide), SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore };
        swatch.AddThemeStyleboxOverride("panel", SwatchBox(code, highlighted)); return swatch;
    }

    private static StyleBoxFlat SwatchBox(int code, bool highlighted)
    {
        var box = new StyleBoxFlat { BgColor = SpeciesColor(code), BorderColor = Colors.White };
        box.SetBorderWidthAll(highlighted ? SwatchOutline : 0); return box;
    }

    // ---- A click needs the same row or text from its beginning to its end ----

    // The row or text that is pressed. Rows and texts are built anew twice a second while seasons run. In the middle of a press that would lose the click,
    // or the text that is being marked. Known from their own events only: where the mouse is meanwhile and what else is pressed does not count.
    private Godot.Control? heldPart;
    private bool PanelHeld => heldPart is { } part && part.IsVisibleInTree();
    private void EndHold() => heldPart = null;

    private void HoldRow(Button row)
    {
        row.ButtonDown += () => heldPart = row;
        row.ButtonUp += () => { if (heldPart == row) heldPart = null; };
    }

    private void HoldText(RichTextLabel text) => text.GuiInput += input =>
    {
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } button) heldPart = button.Pressed ? text : null;
        // The button went up where the text could not hear of it.
        else if (heldPart == text && input is InputEventMouseMotion motion && (motion.ButtonMask & MouseButtonMask.Left) == 0) heldPart = null;
    };
}
