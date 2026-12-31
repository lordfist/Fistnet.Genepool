using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Godot;

namespace Fistnet.Genepool.GodotViewer;

/// <summary>Signals of a GP16 world on the flat board: activity, single channels, influence, and the links of the followed decision.</summary>
public partial class BoardView2D
{
    private static readonly Color NeighbourLink = new("eef3ff"), DistantLink = new("e59cff"), LinkEdge = new("0b111ab0");
    private SignalMode signal;
    private bool showLinks = true;

    /// <summary>What fills the cells instead of food and species colours. Without effect in a world without GP16.</summary>
    public SignalMode Signal
    {
        get => signal;
        set
        {
            if (signal == value) return;
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
            signal = value; UploadFrame();
        }
    }
    /// <summary>The links of the followed organism's last watched decision, in every mode of a GP16 world.</summary>
    public bool ShowLinks
    {
        get => showLinks;
        set { if (showLinks == value) return; showLinks = value; overlay?.QueueRedraw(); }
    }
    /// <summary>The links of the last drawn overlay.</summary>
    public IReadOnlyList<SignalLink> Links { get; private set; } = Array.Empty<SignalLink>();
    /// <summary>Organisms coloured by a channel or by activity, or influence marks. 0 with signals off, or without a comparison.</summary>
    public int SignalCellCount { get; private set; }

    /// <summary>Fills the same two batches as food and organisms do: the dark ground, and what the mode shows.</summary>
    private void WriteSignals(ViewFrame shown, ViewGp16Frame signals, ref int groundCount, ref int markCount)
    {
        bool influence = signal == SignalMode.Influence, compared = influence && signals.Influence != null;
        for (int index = 0; index < shown.Cells.Count && groundCount < capacity; index++)
        {
            ViewCell cell = shown.Cells[index];
            if (!BoardPresentation.ContainsCell(cell.X, cell.Y, shown.Width, shown.Height)) continue;
            BoardPresentation.WriteInstance(foodBuffer, groundCount++, cell.X + .5f, cell.Y + .5f, 1, BoardPresentation.OrganismsBackgroundArgb);
            float side = 1; int color;
            if (compared)
            {
                // The mark belongs to the decision made here. Whoever stands here now may have come from elsewhere, so organisms and their pattern stay out.
                var mark = (ViewInfluence)(byte)SignalPresentation.Value(signals, cell.Y * shown.Width + cell.X, signal);
                if (mark == ViewInfluence.None) continue;
                side = SignalPresentation.InfluenceSide(mark); color = SignalPresentation.InfluenceArgb(mark);
            }
            else
            {
                if (!cell.OrganismId.HasValue) continue;
                color = influence ? SignalPresentation.QuietOrganismArgb : SignalPresentation.CellArgb(signal, SignalPresentation.Value(signals, index, signal));
                color = BoardPresentation.TintArgb(color, cell.PatternKey, highlightedPattern);
                side = Highlight(cell, side);
            }
            BoardPresentation.WriteInstance(organismBuffer, markCount++, cell.X + .5f, cell.Y + .5f, side, color);
        }
        SignalCellCount = influence && !compared ? 0 : markCount;
    }

    // Lines here are not smoothed: the soft edge would be wider than the thin lines, and 4, 2 and 1 pixels must stay apart.
    private void DrawLinks(ViewFrame shown, float hairline)
    {
        Links = showLinks && shown.Gp16 != null ? SignalPresentation.Links(shown, selectedOrganismId) : Array.Empty<SignalLink>();
        foreach (SignalLink link in Links)
        {
            if (!BoardPresentation.ContainsCell(link.X, link.Y, shown.Width, shown.Height)) continue;
            if (link.Width > 0) DrawArrow(link, hairline); else DrawUnanswered(link, shown, hairline);
        }
        if (Links.Count == 0 || shown.Selected == null || shown.Selected.X == Links[0].X && shown.Selected.Y == Links[0].Y) return;
        // The organism has moved on: a diamond stays where it decided, unlike the square around the selection.
        var origin = new Vector2(Links[0].X + .5f, Links[0].Y + .5f);
        float radius = Math.Max(5 * hairline, LinkGap);
        var diamond = new[] { origin + new Vector2(0, -radius), origin + new Vector2(radius, 0), origin + new Vector2(0, radius), origin + new Vector2(-radius, 0), origin + new Vector2(0, -radius) };
        overlay!.DrawPolyline(diamond, LinkEdge, 4 * hairline);
        overlay.DrawPolyline(diamond, NeighbourLink, 2 * hairline);
    }

    // How far from the middle of the origin the arrows end, in cells: around the diamond.
    private const float LinkGap = .3f;

    private void DrawArrow(SignalLink link, float hairline)
    {
        Vector2 source = new(link.Source.X + .5f, link.Source.Y + .5f), origin = new(link.X + .5f, link.Y + .5f);
        // Neighbours are one cell away: their lines must not fill it when the cells are small.
        float distance = source.DistanceTo(origin), width = link.Distant ? link.Width * hairline : Math.Min(link.Width * hairline, .24f);
        if (distance <= LinkGap) return;
        Vector2 direction = (origin - source) / distance, tip = origin - direction * LinkGap;
        // On a small board the head gives way, so that a line stays visible behind it.
        float head = Math.Min((6 + 1.5f * link.Width) * hairline, (distance - LinkGap) * .45f);
        Vector2 neck = tip - direction * head, side = new(-direction.Y, direction.X), across = side * Math.Max(head * .55f, width * .9f);
        Color color = link.Distant ? DistantLink : NeighbourLink;
        // The dark edge first, so that light arrows can be seen on bright cells.
        float edge = Math.Min(1.5f * hairline, .1f);
        overlay!.DrawLine(source, neck, LinkEdge, width + 2 * edge);
        Triangle(tip + direction * edge, neck - direction * edge, across + side * 1.6f * edge, LinkEdge);
        if (link.Distant) overlay.DrawDashedLine(source, neck, color, width, 7 * hairline);
        else overlay.DrawLine(source, neck, color, width);
        Triangle(tip, neck, across, color);
        void Triangle(Vector2 top, Vector2 foot, Vector2 half, Color fill) => overlay!.DrawPrimitive(new[] { top, foot + half, foot - half }, new[] { fill, fill, fill }, Array.Empty<Vector2>());
    }

    /// <summary>The distant place without anybody: a ring on an empty cell, a cross at the edge for a place outside the board.</summary>
    private void DrawUnanswered(SignalLink link, ViewFrame shown, float hairline)
    {
        float radius = Math.Max(4 * hairline, .3f);
        var point = SignalPresentation.LinkEnd(link, shown.Width, shown.Height, Math.Min(radius, .45f));
        Vector2 end = new(point.X, point.Y), origin = new(link.X + .5f, link.Y + .5f);
        var color = new Color(DistantLink, .6f);
        bool outside = link.Source.Place == ViewPlace.Outside;
        float distance = end.DistanceTo(origin), skipped = outside ? 0 : radius;
        if (distance > skipped) overlay!.DrawDashedLine(end + (origin - end) / distance * skipped, origin, color, hairline, 4 * hairline);
        if (outside)
        {
            overlay!.DrawLine(end - new Vector2(radius, radius), end + new Vector2(radius, radius), color, 1.5f * hairline);
            overlay.DrawLine(end + new Vector2(radius, -radius), end + new Vector2(-radius, radius), color, 1.5f * hairline);
        }
        else overlay!.DrawArc(end, radius, 0, Mathf.Tau, 24, color, 1.5f * hairline);
    }
}
