using Godot;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>
/// One drawn part of the brain view. Texts, tooltips and click areas are laid out once per new scene or width and then only
/// drawn, so an unchanged picture costs nothing and the checks can read exactly what is written.
/// </summary>
public abstract partial class BrainCanvas : Godot.Control
{
    public sealed record Item(Rect2 Area, string Text, int Size, Color Color, HorizontalAlignment Align);

    protected static readonly Color Plus = Main.Accent, Minus = new("ff8b95"), Gold = Main.Warm, Focused = new("7fb2ff"),
        LightA = new("5cc8ff"), LightB = new("d99bff"), Line = new("35485d"), Faint = new("7388a0"), Cell = new("0f1721");
    private readonly List<Item> items = new();
    private readonly List<Action> shapes = new();
    private readonly List<(Rect2 Area, string Text)> tips = new();
    private readonly List<(Rect2 Area, Action Act)> clicks = new();
    private float builtWidth;

    public event Action<int>? SlotClicked;
    /// <summary>An inference neuron of a GP16 brain, from 0.</summary>
    public event Action<int>? InferenceClicked;
    public BrainScene? Scene { get; private set; }
    public IReadOnlyList<Item> Items => items;
    public IReadOnlyList<(Rect2 Area, string Text)> Tips => tips;
    public int BuildCount { get; private set; }
    public int DrawCount { get; private set; }
    public double LastDrawMilliseconds { get; private set; }
    /// <summary>Texts that would not fit into their place.</summary>
    public IEnumerable<string> Clipped => items.Where(item => TextWidth(item.Text, item.Size) > item.Area.Size.X + .5f || item.Area.Position.X < -.5f || item.Area.End.X > Size.X + .5f || item.Area.End.Y > Size.Y + .5f).Select(item => item.Text);

    public override void _Ready()
    {
        // Pass, so that the wheel still scrolls what is around it.
        // Most words and many numbers come again in every season; the font keeps them ready instead of only the last 128.
        GetThemeDefaultFont().SetCacheCapacity(2048, 128);
        MouseFilter = MouseFilterEnum.Pass; SizeFlagsHorizontal = SizeFlags.ExpandFill;
        Resized += () => { if (Scene != null && Size.X != builtWidth) Rebuild(); };
    }

    public void ShowScene(BrainScene scene) { Scene = scene; Visible = Applies(scene); Rebuild(); }

    /// <summary>This part has something to say about the scene.</summary>
    protected virtual bool Applies(BrainScene scene) => scene.HasBrain;

    private void Rebuild()
    {
        items.Clear(); shapes.Clear(); tips.Clear(); clicks.Clear(); builtWidth = Size.X;
        if (Scene is { } scene && Applies(scene) && Size.X >= 200)
        {
            BuildCount++; float height = Build(scene, Size.X);
            CustomMinimumSize = new Vector2(CustomMinimumSize.X, MathF.Ceiling(height));
        }
        QueueRedraw();
    }

    /// <summary>Lays out everything for this width and returns the height it needs.</summary>
    protected abstract float Build(BrainScene scene, float width);

    public override void _Draw()
    {
        DrawCount++; long started = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (Action shape in shapes) shape();
        Font font = GetThemeDefaultFont();
        foreach (Item item in items)
        {
            float baseline = item.Area.Position.Y + (item.Area.Size.Y + font.GetAscent(item.Size) - font.GetDescent(item.Size)) / 2;
            DrawString(font, new Vector2(item.Area.Position.X, baseline), item.Text, item.Align, item.Area.Size.X, item.Size, item.Color);
        }
        LastDrawMilliseconds = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }

    public override string _GetTooltip(Vector2 atPosition)
    {
        for (int i = tips.Count - 1; i >= 0; i--) if (tips[i].Area.HasPoint(atPosition)) return tips[i].Text;
        return "";
    }

    public override void _GuiInput(InputEvent input)
    {
        if (input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } button) return;
        for (int i = clicks.Count - 1; i >= 0; i--) if (clicks[i].Area.HasPoint(button.Position)) { AcceptEvent(); clicks[i].Act(); return; }
    }

    // ---- What Build uses ----

    protected float TextWidth(string text, int size) => GetThemeDefaultFont().GetStringSize(text, HorizontalAlignment.Left, -1, size).X;
    protected void Shape(Action draw) => shapes.Add(draw);
    protected void Tip(Rect2 area, string text) => tips.Add((area, text));
    protected void ClickSlot(Rect2 area, int slot) => clicks.Add((area, () => SlotClicked?.Invoke(slot)));
    protected void ClickInference(Rect2 area, int index) => clicks.Add((area, () => InferenceClicked?.Invoke(index)));
    protected void Text(float x, float y, float width, float height, string text, int size, Color color, HorizontalAlignment align = HorizontalAlignment.Left) =>
        items.Add(new Item(new Rect2(x, y, width, height), text, size, color, align));

    /// <summary>A number in its column; one with more digits than usual gets smaller letters instead of losing some.</summary>
    protected void Number(float x, float y, float width, float height, string text, Color color, HorizontalAlignment align = HorizontalAlignment.Right, int size = 12)
    {
        while (size > 8 && TextWidth(text, size) > width) size--;
        Text(x, y, width, height, text, size, color, align);
    }

    protected float Heading(float y, float width, string text, string? tip = null)
    {
        Text(0, y, width, 20, text, 12, Main.Accent); if (tip != null) Tip(new Rect2(0, y, width, 20), tip);
        return y + 22;
    }

    /// <summary>Text over as many lines as it needs; returns where it ends.</summary>
    protected float Wrapped(float x, float y, float width, string text, int size, Color color)
    {
        float line = size + 5; string current = "";
        foreach (string word in text.Split(' '))
        {
            string longer = current.Length == 0 ? word : current + " " + word;
            if (current.Length > 0 && TextWidth(longer, size) > width) { Text(x, y, width, line, current, size, color); y += line; current = word; }
            else current = longer;
        }
        Text(x, y, width, line, current, size, color); return y + line;
    }

    /// <summary>A light by letter, colour and filling: filled is on, a ring is off.</summary>
    protected void Badge(Vector2 middle, float radius, bool second, bool on, bool faded = false)
    {
        Color color = second ? LightB : LightA; if (faded) color = new Color(color, .45f);
        Shape(() => Round(middle, radius, on ? 0 : 1, on ? color : new Color(Faint, .8f)));
        Text(middle.X - radius, middle.Y - radius, radius * 2, radius * 2, second ? "B" : "A", (int)MathF.Round(radius * 1.35f), on ? Main.Background : Faint, HorizontalAlignment.Center);
    }

    /// <summary>Slanted lines over a place where nothing can be. Only while drawing.</summary>
    protected void Hatch(Rect2 area, float step, Color color)
    {
        for (float d = step; d < area.Size.X + area.Size.Y; d += step) DrawLine(area.Position + new Vector2(Math.Max(0, d - area.Size.Y), Math.Min(d, area.Size.Y)), area.Position + new Vector2(Math.Min(d, area.Size.X), Math.Max(0, d - area.Size.X)), color);
    }

    // Every circle and arc of Godot is a mesh of its own. There are a hundred of them here, so each size is painted once and then only stamped.
    private static readonly Dictionary<(float, float), ImageTexture> rounds = new();

    /// <summary>A disc, or a ring of this width that ends at the radius.</summary>
    protected void Round(Vector2 middle, float radius, float ring, Color color)
    {
        if (!rounds.TryGetValue((radius, ring), out ImageTexture? texture))
        {
            // Twice the size, so that it stays round between two pixels.
            int size = 2 * ((int)MathF.Ceiling(radius * 2) + 2); using Image image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
            {
                float away = new Vector2(x + .5f - size / 2f, y + .5f - size / 2f).Length() / 2, cover = Math.Clamp(radius - away + .5f, 0, 1); if (ring > 0) cover = Math.Min(cover, Math.Clamp(away - radius + ring + .5f, 0, 1));
                image.SetPixel(x, y, new Color(1, 1, 1, cover));
            }
            rounds[(radius, ring)] = texture = ImageTexture.CreateFromImage(image);
        }
        Vector2 half = texture.GetSize() / 4; DrawTextureRect(texture, new Rect2(middle - half, half * 2), false, color);
    }

    /// <summary>A connection: colour is the sign, thickness the size of the contribution.</summary>
    protected void Wire(Vector2 from, Vector2 to, float value, float largest)
    {
        if (value == 0 || largest <= 0) return;
        var points = new Vector2[17]; float reach = (to.X - from.X) * .5f;
        for (int i = 0; i < points.Length; i++) points[i] = from.BezierInterpolate(from + new Vector2(reach, 0), to - new Vector2(reach, 0), to, i / 16f);
        Color color = new(value > 0 ? Plus : Minus, .85f); float thickness = 1 + 4 * MathF.Min(1, MathF.Abs(value) / largest);
        Shape(() => DrawPolyline(points, color, thickness, true));
    }

    protected static Color SignColor(float value) => value > 0 ? Plus : value < 0 ? Minus : Faint;
    /// <summary>Dimmed, but still comfortable to read.</summary>
    protected static Color DimText(Color color, bool dim) => dim ? new Color(color, .74f) : color;
    protected static Color Dim(Color color, bool dim) => dim ? new Color(color, .5f) : color;
}
