using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Godot;
using System.Runtime.InteropServices;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>What the marks need to know about the board under them. Points and sizes are those of the view's own camera.</summary>
internal interface IMarkedBoard
{
    bool InWorld(int x, int y);
    /// <summary>The centre of a cell in viewport pixels.</summary>
    Vector2 MarkPoint(int x, int y);
    /// <summary>The width of a cell at a ground point, in local pixels.</summary>
    float MarkCellSize(Vector2 ground);
    bool ShowsTrail(ViewAction action);
    bool ShowsMark(ViewAction action);
}

/// <summary>Draws the recorded outcomes of a season and the selected trail over a board. Habitat and Full 3D share it.</summary>
internal sealed class ActionMarks
{
    private readonly IMarkedBoard board;
    private readonly Dictionary<Color, List<Vector2>> batches = new();
    private bool batching;
    private Node2D canvas = null!;
    private Vector2I picture;
    private float deviceScale;

    /// <summary>Share of the usual opacity for muted marks. The full marks of the selected organism ignore it.</summary>
    internal float MutedStrength { get; init; } = 1;

    internal ActionMarks(IMarkedBoard board) => this.board = board;

    internal void Begin(Node2D surface, Vector2I pictureSize, float scale) { canvas = surface; picture = pictureSize; deviceScale = scale; batching = false; }

    internal void DrawTrail(ViewFrame frame, float width)
    {
        foreach (ViewAction action in BoardPresentation.MovementTrail(frame.Selected, frame.Width, frame.Height))
            if (board.ShowsTrail(action)) canvas.DrawLine(board.MarkPoint(action.SourceX, action.SourceY),
                board.MarkPoint(action.DestinationX, action.DestinationY), new Color("e9d9a74c"), width, true);
    }

    /// <summary>Marks the displayed season: muted for everybody, or in full for the selected organism only. Returns how many were drawn.</summary>
    internal int DrawSeason(ViewFrame frame, bool focused, long? selectedOrganismId)
    {
        int count = 0;
        batching = !focused;
        if (batching)
            foreach (List<Vector2> lines in batches.Values) lines.Clear();
        foreach (ViewObservedAction observation in frame.SeasonActions)
        {
            ViewAction action = observation.Action;
            if (action.Season != frame.Season || focused && observation.OrganismId != selectedOrganismId || !board.ShowsMark(action)) continue;
            Draw(action, focused);
            count++;
        }
        if (batching)
            foreach (var batch in batches)
                if (batch.Value.Count > 0)
                    canvas.DrawMultiline(CollectionsMarshal.AsSpan(batch.Value), batch.Key, 1.15f * deviceScale, true);
        batching = false;
        return count;
    }

    private void Draw(ViewAction action, bool focused)
    {
        float emphasis = focused ? 1 : .40f * MutedStrength;
        Vector2 cueCell = board.InWorld(action.TargetX, action.TargetY) ? new Vector2(action.TargetX + .5f, action.TargetY + .5f) :
            new Vector2(action.DestinationX + .5f, action.DestinationY + .5f);
        float size = Math.Clamp(board.MarkCellSize(cueCell) * (focused ? .15f : .11f), 3, focused ? 12 : 6) * deviceScale;
        float lineWidth = (focused ? 2 : 1.15f) * deviceScale;
        Vector2 source = board.InWorld(action.SourceX, action.SourceY) ? board.MarkPoint(action.SourceX, action.SourceY) :
            board.MarkPoint(action.DestinationX, action.DestinationY);
        Vector2 destination = board.InWorld(action.DestinationX, action.DestinationY) ? board.MarkPoint(action.DestinationX, action.DestinationY) : source;
        Vector2 target = board.InWorld(action.TargetX, action.TargetY) ? board.MarkPoint(action.TargetX, action.TargetY) : source;
        Color gold = new(1, .83f, .36f, emphasis);
        bool effect = false;

        if (action.Moved && board.InWorld(action.SourceX, action.SourceY) && board.InWorld(action.DestinationX, action.DestinationY) && source.DistanceTo(destination) > 1)
        {
            // The body is in the completed snapshot's destination. Its old location is an outline, never a second body.
            ActionRing(source, size * 1.5f, new Color(.87f, .95f, .92f, emphasis * .64f), lineWidth, 18);
            Arrow(source, destination, gold, lineWidth, size);
            effect = true;
        }
        if (action.BirthPlaced)
        {
            Color birth = new(.62f, 1, .66f, emphasis);
            Vector2 child = action.BirthOrganismId > 0 && board.InWorld(action.BirthX, action.BirthY) ? board.MarkPoint(action.BirthX, action.BirthY) : source;
            ActionRing(child, size * 2, birth, lineWidth, 22);
            if (child != source) Arrow(source, child, birth, lineWidth, size);
            effect = true;
        }
        if (action.Damage > 0)
        {
            Color attack = new(1, .42f, .32f, emphasis);
            Arrow(source, target, attack, lineWidth, size);
            // Outcomes refer to the target cell at action time. The completed frame can contain another occupant.
            Cross(target + new Vector2(size * 1.8f, -size * 1.8f), size * .55f, attack, lineWidth); effect = true;
        }
        if (action.FoodGathered > 0)
        {
            Color gather = new(.81f, .94f, .38f, emphasis);
            Vector2 offset = new(-size * 1.7f, size * 1.1f);
            if (batching) ActionRing(target + offset, size * .30f, gather, lineWidth, 6);
            else canvas.DrawCircle(target + offset, size * .30f, gather);
            Arrow(target + offset, target, gather, lineWidth, size * .5f);
            if (focused && target.DistanceTo(source) > 1) Arrow(source, target, gather, lineWidth, size);
            effect = true;
        }
        if (action.FoodTransferred > 0)
        {
            Color transfer = new(1, .71f, .34f, emphasis);
            Arrow(target, destination, transfer, lineWidth, size * .7f); effect = true;
        }
        if (action.FoodSpent > 0 && action.Action.Contains("Eat", StringComparison.OrdinalIgnoreCase))
        {
            Color carried = new(.96f, .80f, .45f, emphasis);
            Vector2 p = destination + new Vector2(-size * 1.5f, -size * 1.3f);
            ActionSquare(p, size * .4f, carried, lineWidth);
            Arrow(p, destination, carried, lineWidth, size * .5f);
            effect = true;
        }
        if (action.Healing > 0)
        {
            Color heal = new(.62f, 1, .72f, emphasis);
            Vector2 p = target + new Vector2(size * 1.4f, -size);
            ActionLine(p - Vector2.Right * size * .6f, p + Vector2.Right * size * .6f, heal, lineWidth);
            ActionLine(p - Vector2.Down * size * .6f, p + Vector2.Down * size * .6f, heal, lineWidth);
            if (focused && target.DistanceTo(source) > 1) Arrow(source, target, heal, lineWidth, size);
            effect = true;
        }
        if (action.Mutations > 0)
        {
            Color mutation = new(.83f, .65f, 1, emphasis);
            Vector2 p = target + new Vector2(size * 1.2f, -size);
            ActionLine(p + Vector2.Left * size, p + Vector2.Up * size, mutation, lineWidth);
            ActionLine(p + Vector2.Up * size, p + Vector2.Right * size, mutation, lineWidth);
            ActionLine(p + Vector2.Right * size, p + Vector2.Down * size, mutation, lineWidth);
            ActionLine(p + Vector2.Down * size, p + Vector2.Left * size, mutation, lineWidth);
            effect = true;
        }
        if (!effect)
        {
            string kind = BoardView3D.ClassifyActionCue(action);
            bool wait = kind == "wait";
            bool consumed = kind == "consume";
            Color quiet = consumed ? new Color(.96f, .80f, .45f, emphasis) : new Color(.90f, .89f, .80f, emphasis * .84f);
            Vector2 p = destination + new Vector2(size * 1.25f, -size * 1.15f);
            if (wait || consumed)
                ActionRing(p, size * .55f, quiet, lineWidth, 12);
            else
            {
                if (source.DistanceTo(target) > 1) DashedLine(source, target, quiet, lineWidth, size);
                Cross(p, size * .45f, quiet, lineWidth);
            }
        }

        if (focused)
        {
            string quantity = BoardView3D.ClassifyActionCue(action) == "consume" ? $"ate {action.FoodSpent} · healed {action.Healing}" :
                action.Mutations > 0 ? $"DNA changes {action.Mutations}" + (action.Healing > 0 ? $" · healed {action.Healing}" : "") :
                action.Moved ? "moved" : action.BirthPlaced ? "child placed" :
                action.Damage > 0 ? $"damage {action.Damage}" : action.Healing > 0 ? $"healed {action.Healing}" :
                action.FoodGathered > 0 ? $"gathered {action.FoodGathered}" : action.Result;
            string slot = action.Slot < 0 ? "No chosen slot" : $"Slot {action.Slot + 1}";
            string text = $"{slot} · {action.Action} · {quantity}";
            if (board.InWorld(action.TargetX, action.TargetY) &&
                (action.TargetX != action.SourceX || action.TargetY != action.SourceY))
                text += $" · target ({action.TargetX}, {action.TargetY}) at action";
            Vector2 p = destination + new Vector2(size * 1.4f, -size * 2.2f);
            int fontSize = Math.Max(12, (int)(13 * deviceScale));
            float textWidth = ThemeDB.FallbackFont.GetStringSize(text, HorizontalAlignment.Left, -1, fontSize).X;
            p.X = Math.Clamp(p.X, 6, Math.Max(6, picture.X - textWidth - 6));
            p.Y = Math.Clamp(p.Y, fontSize + 6, Math.Max(fontSize + 6, picture.Y - 6));
            canvas.DrawRect(new Rect2(p - new Vector2(5, fontSize), new Vector2(textWidth + 10, fontSize + 6)), new Color(.04f, .07f, .09f, .88f));
            canvas.DrawString(ThemeDB.FallbackFont, p, text, HorizontalAlignment.Left, -1, fontSize, new Color("fff2c4"));
        }
    }

    internal void Cross(Vector2 position, float size, Color color, float width)
    {
        ActionLine(position - new Vector2(size, size), position + new Vector2(size, size), color, width);
        ActionLine(position + new Vector2(size, -size), position + new Vector2(-size, size), color, width);
    }
    private void Arrow(Vector2 source, Vector2 target, Color color, float width, float size)
    {
        Vector2 direction = target - source;
        if (direction.LengthSquared() < 1) return;
        direction = direction.Normalized();
        Vector2 end = target - direction * size;
        ActionLine(source + direction * size, end, color, width);
        Vector2 side = new(-direction.Y, direction.X);
        ActionLine(end, end - direction * size + side * size * .52f, color, width);
        ActionLine(end, end - direction * size - side * size * .52f, color, width);
    }
    private void DashedLine(Vector2 source, Vector2 target, Color color, float width, float size)
    {
        Vector2 line = target - source;
        float length = line.Length();
        if (length < 1) return;
        Vector2 direction = line / length;
        float dash = Math.Max(2, size * .7f);
        for (float start = size; start < length - size; start += dash * 2)
            ActionLine(source + direction * start, source + direction * Math.Min(start + dash, length - size), color, width);
    }

    private void ActionLine(Vector2 from, Vector2 to, Color color, float width)
    {
        if (!batching) { canvas.DrawLine(from, to, color, width, true); return; }
        if (!batches.TryGetValue(color, out List<Vector2>? lines))
            batches.Add(color, lines = new List<Vector2>(256));
        lines.Add(from); lines.Add(to);
    }

    private void ActionRing(Vector2 centerPoint, float radius, Color color, float width, int segments)
    {
        if (!batching) { canvas.DrawArc(centerPoint, radius, 0, Mathf.Tau, segments, color, width, true); return; }
        segments = Math.Min(8, segments);
        Vector2 previous = centerPoint + Vector2.Right * radius;
        for (int i = 1; i <= segments; i++)
        {
            float angle = i * Mathf.Tau / segments;
            Vector2 next = centerPoint + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
            ActionLine(previous, next, color, width); previous = next;
        }
    }

    private void ActionSquare(Vector2 centerPoint, float halfSize, Color color, float width)
    {
        if (!batching)
        { canvas.DrawRect(new Rect2(centerPoint - Vector2.One * halfSize, Vector2.One * halfSize * 2), color, false, width); return; }
        Vector2 a = centerPoint + new Vector2(-halfSize, -halfSize), b = centerPoint + new Vector2(halfSize, -halfSize);
        Vector2 c = centerPoint + new Vector2(halfSize, halfSize), d = centerPoint + new Vector2(-halfSize, halfSize);
        ActionLine(a, b, color, width); ActionLine(b, c, color, width);
        ActionLine(c, d, color, width); ActionLine(d, a, color, width);
    }
}
