using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Presentation;
using Godot;

namespace Fistnet.Genepool.GodotViewer;

public partial class Full3DView
{
    private const float FieldOfViewDegrees = 35;
    /// <summary>Tallest body without organs, for the two distant tiers.</summary>
    internal const float BodyHeight = .16f;
    /// <summary>Width of a cell from which organisms have organs and the ground has grass.</summary>
    private const float NearPixels = 32;
    private Full3DPreset preset;
    private float elevation = Mathf.DegToRad(55), distance = 100;
    private bool fitted = true, dragging;
    private Vector2 focus = new(50, 50);
    private Vector2? dragAnchor;
    private Vector2I lastViewportSize;
    private (Vector2 Size, Vector2 Board, float Elevation)? wholeBoardKey;
    private (float Distance, Vector2 Focus) wholeBoard;
    // Native camera planes, normals outward. They are the only source of visibility and the minimap outline.
    private Plane[] frustum = System.Array.Empty<Plane>();
    private Vector3 cameraPosition, cameraForward = Vector3.Forward;
    private Vector2[] visiblePolygon = System.Array.Empty<Vector2>();

    public Full3DPreset Preset => preset;
    public float ElevationDegrees => Mathf.RadToDeg(elevation);
    public float Distance => distance;
    public Vector2 Focus => focus;
    public float Zoom => FitDistance() / distance;
    /// <summary>Width in pixels of a cell at the camera focus.</summary>
    public float ProjectedCellSize => FocalPixels / distance;
    public int DetailLevel => ProjectedCellSize < 12 ? 1 : ProjectedCellSize < 32 ? 2 : ProjectedCellSize < 72 ? 3 : 4;
    /// <summary>The part of the board's ground inside the camera frustum. Finite even when the horizon is in view.</summary>
    public IReadOnlyList<Vector2> VisiblePolygon => visiblePolygon;
    public Rect2 VisibleArea { get; private set; }
    public bool SelectionIsHistorical => selectedOrganismId.HasValue && frame != null && SelectedPosition() is { Alive: false };

    /// <summary>Width in pixels of a cell at a point in front of the camera.</summary>
    internal float CellPixelsAt(Vector3 point) => FocalPixels / Math.Max(.01f, (point - cameraPosition).Dot(cameraForward));
    private float FocalPixels => Math.Max(1, Size.Y) / (2 * MathF.Tan(Mathf.DegToRad(FieldOfViewDegrees) / 2));
    private Vector2 BoardSize => new(frame?.Width ?? 100, frame?.Height ?? 100);
    /// <summary>Close enough to inspect one organism, but always above the tallest tissue.</summary>
    private float MinimumDistance => Math.Max(3.2f, (Full3DShapes.MaximumHeight + .25f) / MathF.Sin(elevation));

    /// <summary>The closest camera that shows the whole board, and the ground point it looks at to centre it.</summary>
    private (float Distance, Vector2 Focus) WholeBoard()
    {
        var key = (Size, BoardSize, elevation);
        if (wholeBoardKey == key) return wholeBoard;
        const float margin = 14;
        float focal = FocalPixels, sin = MathF.Sin(elevation), cos = MathF.Cos(elevation);
        float usableX = Math.Max(1, Size.X / 2 - margin), usableY = Math.Max(1, Size.Y / 2 - margin);
        Vector2 half = BoardSize / 2;
        // Screen height of a ground point z cells in front of the focus; perspective puts the middle of the board above it.
        float Row(float z, float away) => z * sin * focal / Math.Max(.01f, away - z * cos);
        float Shift(float away)
        {
            float low = -half.Y, high = half.Y;
            for (int i = 0; i < 30; i++)
            {
                float middle = (low + high) / 2;
                if (Row(half.Y - middle, away) + Row(-half.Y - middle, away) > 0) low = middle; else high = middle;
            }
            return (low + high) / 2;
        }
        float near = MinimumDistance, far = 20 * (half.X + half.Y) + MinimumDistance;
        for (int i = 0; i < 40; i++)
        {
            float away = (near + far) / 2, shift = Shift(away), depth = away - (half.Y - shift) * cos;
            bool fits = depth > .1f && Row(half.Y - shift, away) <= usableY && half.X * focal / depth <= usableX;
            if (fits) far = away; else near = away;
        }
        wholeBoardKey = key;
        return wholeBoard = (far, half + new Vector2(0, Shift(far)));
    }

    private float FitDistance() => WholeBoard().Distance;
    public void SetPreset(Full3DPreset value)
    {
        if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
        preset = value;
        elevation = Mathf.DegToRad(value switch { Full3DPreset.Fit => 55, Full3DPreset.Oblique => 35, _ => 12 });
        fitted = value == Full3DPreset.Fit;
        if (!fitted)
        {
            // Closer presets look at the selected life when there is one, otherwise at the current place.
            if (SelectedPosition() is { } selected) focus = new Vector2(selected.X + .5f, selected.Y + .5f);
            distance = FocalPixels / (value == Full3DPreset.Oblique ? 44 : 115);
        }
        UpdateCamera(); ViewChanged?.Invoke();
    }

    public void Fit() => SetPreset(Full3DPreset.Fit);

    public void SetDetailLevel(int value)
    {
        if (value < 1 || value > 4) throw new ArgumentOutOfRangeException(nameof(value));
        if (value == 1) { Fit(); return; }
        fitted = false; distance = FocalPixels / (value == 2 ? 24 : value == 3 ? 48 : 110);
        UpdateCamera(); ViewChanged?.Invoke();
    }

    public void FocusSelection()
    {
        if (SelectedPosition() is not { } selected) return;
        focus = new Vector2(selected.X + .5f, selected.Y + .5f);
        SetDetailLevel(4);
    }

    public void CenterOn(float x, float y)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y)) return;
        focus = new Vector2(x, y); UpdateCamera(); ViewChanged?.Invoke();
    }

    public void ZoomBy(float factor) => ZoomAt(factor, Size / 2);

    public void ZoomAt(float factor, Vector2 local)
    {
        if (!float.IsFinite(factor) || factor <= 0) return;
        Vector2? held = GroundAt(local);
        float next = Math.Clamp(distance / factor, MinimumDistance, FitDistance());
        if (next == distance) return;
        distance = next; fitted = next >= FitDistance() * .9999f;
        UpdateCamera();
        // Keep the ground under the cursor. Above the horizon or off the board there is nothing to hold.
        if (!fitted && held is { } before && new Rect2(Vector2.Zero, BoardSize).HasPoint(before) && GroundAt(local) is { } after)
        { focus += before - after; UpdateCamera(); }
        ViewChanged?.Invoke();
    }

    private void DragTo(Vector2 local)
    {
        if (dragAnchor is not { } anchor || GroundAt(local) is not { } now) return;
        // Near the horizon one pixel spans many cells; bound the step so the camera cannot fly away.
        focus += (anchor - now).LimitLength(distance);
        UpdateCamera(); ViewChanged?.Invoke();
    }

    private void UpdateCamera()
    {
        cameraStale = organismsStale = true;
        if (camera == null || viewport == null || !IsVisibleInTree()) return;
        cameraStale = false;
        Vector2 board = BoardSize;
        float fit = FitDistance();
        if (fitted) (distance, focus) = WholeBoard();
        distance = Math.Clamp(distance, MinimumDistance, Math.Max(MinimumDistance, fit));
        focus = new Vector2(Math.Clamp(focus.X, 0, board.X), Math.Clamp(focus.Y, 0, board.Y));
        float sin = MathF.Sin(elevation), cos = MathF.Cos(elevation);
        var back = new Vector3(0, sin, cos);
        cameraPosition = new Vector3(focus.X, 0, focus.Y) + back * distance; cameraForward = -back;
        // Nothing drawn can be nearer than where the lowest view ray meets the top of the tissue.
        float half = Mathf.DegToRad(FieldOfViewDegrees) / 2;
        float Nearest(float top) => .9f * (cameraPosition.Y - top) / (sin + cos * MathF.Tan(half));
        // Grown organs are higher, but they only exist where cells are small, so they never come close to the camera.
        float near = Math.Max(.05f, Math.Min(Nearest(MovingHeight), Math.Max(Nearest(GrownHeight), .9f * FocalPixels / GrowingPixels - GrownReach)));
        float far = near + 1;
        foreach (float z in new[] { -1f, board.Y + 1 })
            far = Math.Max(far, (new Vector3(focus.X, 0, z) - cameraPosition).Dot(cameraForward) + 2);
        camera.SetPerspective(FieldOfViewDegrees, near, far);
        camera.Transform = new Transform3D(new Basis(Vector3.Right, back.Cross(Vector3.Right), back), cameraPosition);
        lastViewportSize = viewport.Size;
        frustum = camera.GetFrustum().ToArray();
        UpdateFootprint(board);
        Invalidate(); QueueRedraw();
    }

    /// <summary>Clips the board rectangle by the camera planes, so no ray ever has to reach a far-away ground point.</summary>
    private void UpdateFootprint(Vector2 board)
    {
        var points = new List<Vector2> { Vector2.Zero, new(board.X, 0), board, new(0, board.Y) };
        foreach (Plane plane in frustum)
        {
            var clipped = new List<Vector2>(points.Count + 1);
            for (int i = 0; i < points.Count; i++)
            {
                Vector2 current = points[i], previous = points[(i + points.Count - 1) % points.Count];
                float here = plane.DistanceTo(new Vector3(current.X, 0, current.Y)), there = plane.DistanceTo(new Vector3(previous.X, 0, previous.Y));
                if (here <= 0 != there <= 0) clipped.Add(previous.Lerp(current, there / (there - here)));
                if (here <= 0) clipped.Add(current);
            }
            points = clipped;
        }
        visiblePolygon = points.ToArray();
        if (points.Count == 0) { VisibleArea = new Rect2(focus, Vector2.Zero); return; }
        Vector2 low = points[0], high = points[0];
        foreach (Vector2 point in points) { low = low.Min(point); high = high.Max(point); }
        VisibleArea = new Rect2(low, high - low);
    }

    /// <summary>The detail tier an organism in this cell needs, or 0 when none of its tissue can be in view, on its way included.</summary>
    private byte VisibleTier(int x, int y, Motion motion)
    {
        float depth = (new Vector3(x + .5f, 0, y + .5f) - cameraPosition).Dot(cameraForward);
        float pixels = depth > .01f ? FocalPixels / depth : float.MaxValue;
        byte tier = (byte)(pixels < 12 ? 1 : pixels < NearPixels ? 2 : 3);
        bool acts = tier == 3 && motion.Acts;
        // The shader measures at the root of the organ, a little beside the cell centre used here.
        bool grown = acts && pixels < GrowingPixels * 1.2f;
        float height = grown ? GrownHeight : acts ? MovingHeight : tier == 3 ? Full3DShapes.MaximumHeight : BodyHeight;
        float side = grown ? GrownReach : acts ? MovingReach : Full3DShapes.Reach;
        // A glide needs the whole way from the source cell.
        Vector2 half = motion.Glide / 2; float sideX = side + MathF.Abs(half.X), sideZ = side + MathF.Abs(half.Y);
        var center = new Vector3(x + .5f + half.X, height / 2, y + .5f + half.Y);
        foreach (Plane plane in frustum)
        {
            float reach = MathF.Abs(plane.Normal.X) * sideX + MathF.Abs(plane.Normal.Z) * sideZ + MathF.Abs(plane.Normal.Y) * height / 2;
            if (plane.DistanceTo(center) > reach) return 0;
        }
        return tier;
    }

    /// <summary>Whether anything that belongs to a row of cells can be in view. It leaves room for every glide and movement.</summary>
    private bool RowInView(int y)
    {
        const float over = GrownReach + 1.5f;
        var center = new Vector3(frame!.Width / 2f, GrownHeight / 2, y + .5f); var half = new Vector3(frame.Width / 2f + over, GrownHeight / 2, over);
        foreach (Plane plane in frustum)
            if (plane.DistanceTo(center) > plane.Normal.Abs().Dot(half)) return false;
        return true;
    }

    /// <summary>Whether a cell without tissue is large enough for grass and any of it can be in view.</summary>
    private bool OpenCellIsNear(int x, int y)
    {
        var center = new Vector3(x + .5f, Full3DShapes.GrassHeight / 2, y + .5f); float depth = (center - cameraPosition).Dot(cameraForward);
        if (depth <= .01f || FocalPixels / depth < NearPixels) return false;
        foreach (Plane plane in frustum)
            if (plane.DistanceTo(center) > (MathF.Abs(plane.Normal.X) + MathF.Abs(plane.Normal.Z)) * .5f + MathF.Abs(plane.Normal.Y) * Full3DShapes.GrassHeight / 2) return false;
        return true;
    }

    /// <summary>
    /// The tier an organism has in the frame that this camera draws. Upload and picking both use it, so they always agree at rest.
    /// Picking leaves out the motion on purpose: it tests the resting shape at the organism's own cell.
    /// </summary>
    private byte CurrentTier(int index, Motion motion = default) =>
        layer != BoardLayer.Food && occupied[index] ? VisibleTier(index % frame!.Width, index / frame.Width, motion) : (byte)0;

    /// <summary>The tier last drawn for a cell: 0 none, 1 low body, 2 body, 3 body with organs.</summary>
    public int DrawnTier(int x, int y) => frame != null && BoardPresentation.ContainsCell(x, y, frame.Width, frame.Height) &&
        drawnTiers.Length > 0 ? drawnTiers[y * frame.Width + x] : 0;

    private Vector2 ToViewport(Vector2 local) => new(local.X * viewport!.Size.X / Math.Max(1, Size.X), local.Y * viewport.Size.Y / Math.Max(1, Size.Y));
    private Vector2 ToLocal(Vector2 pixel) => new(pixel.X * Size.X / Math.Max(1, viewport!.Size.X), pixel.Y * Size.Y / Math.Max(1, viewport.Size.Y));

    /// <summary>Projects a world point to local pixels, or null when it lies behind the camera.</summary>
    public Vector2? Project(Vector3 point) => camera == null || camera.IsPositionBehind(point) ? null : ToLocal(camera.UnprojectPosition(point));

    /// <summary>The ground point under a local pixel, or null above the horizon.</summary>
    public Vector2? GroundAt(Vector2 local)
    {
        if (camera == null) return null;
        Vector2 pixel = ToViewport(local);
        Vector3 origin = camera.ProjectRayOrigin(pixel), direction = camera.ProjectRayNormal(pixel);
        if (direction.Y > -.0001f) return null;
        Vector3 hit = origin - direction * (origin.Y / direction.Y);
        return new Vector2(hit.X, hit.Z);
    }

    /// <summary>
    /// The cell a click selects: the nearest organism triangle or blade of grass on the ray, otherwise the ground cell behind it.
    /// While something glides, grows or moves an organ, this still tests its resting shape at its own cell.
    /// </summary>
    public (int X, int Y)? CellAt(Vector2 local)
    {
        if (frame == null || camera == null || !new Rect2(Vector2.Zero, Size).HasPoint(local)) return null;
        Vector2 pixel = ToViewport(local);
        Vector3 origin = camera.ProjectRayOrigin(pixel), direction = camera.ProjectRayNormal(pixel);
        float ground = direction.Y < -.0001f ? -origin.Y / direction.Y : float.PositiveInfinity;
        if (PickDrawn(origin, direction, ground) is { } drawn) return drawn;
        if (float.IsInfinity(ground)) return null;
        Vector3 hit = origin + direction * ground;
        int x = (int)MathF.Floor(hit.X), y = (int)MathF.Floor(hit.Z);
        return BoardPresentation.ContainsCell(x, y, frame.Width, frame.Height) ? (x, y) : null;
    }

    private (int X, int Y)? PickDrawn(Vector3 origin, Vector3 direction, float ground)
    {
        // Only the part of the ray inside the tissue layer over the board can hit anything.
        float start = 0, end = ground;
        const float reach = Full3DShapes.Reach, top = Full3DShapes.MaximumHeight;
        bool Clip(float position, float slope, float low, float high)
        {
            if (MathF.Abs(slope) < 1e-7f) return position >= low && position <= high;
            float a = (low - position) / slope, b = (high - position) / slope;
            start = MathF.Max(start, MathF.Min(a, b)); end = MathF.Min(end, MathF.Max(a, b));
            return start <= end;
        }
        if (!Clip(origin.Y, direction.Y, 0, top) || !Clip(origin.X, direction.X, -reach, frame!.Width + reach) ||
            !Clip(origin.Z, direction.Z, -reach, frame.Height + reach)) return null;
        Vector3 first = origin + direction * start, last = origin + direction * end;
        // Walk the rows the segment crosses; in each row test the cells whose tissue could reach the ray.
        int fromRow = Math.Max(0, (int)MathF.Floor(MathF.Min(first.Z, last.Z) - reach - .5f));
        int toRow = Math.Min(frame.Height - 1, (int)MathF.Ceiling(MathF.Max(first.Z, last.Z) + reach - .5f));
        float nearest = end; (int X, int Y)? result = null;
        for (int y = fromRow; y <= toRow; y++)
        {
            float a = 0, b = 1, along = last.Z - first.Z;
            if (MathF.Abs(along) > 1e-6f)
            {
                float enter = (y + .5f - reach - first.Z) / along, leave = (y + .5f + reach - first.Z) / along;
                a = Math.Clamp(MathF.Min(enter, leave), 0, 1); b = Math.Clamp(MathF.Max(enter, leave), 0, 1);
            }
            float left = Mathf.Lerp(first.X, last.X, a), right = Mathf.Lerp(first.X, last.X, b);
            int fromColumn = Math.Max(0, (int)MathF.Floor(MathF.Min(left, right) - reach - .5f));
            int toColumn = Math.Min(frame.Width - 1, (int)MathF.Ceiling(MathF.Max(left, right) + reach - .5f));
            for (int x = fromColumn; x <= toColumn; x++)
            {
                byte tier = CurrentTier(y * frame.Width + x);
                if (GrassAt(y * frame.Width + x, tier) is { } grass && Intersect(grass, origin, direction, nearest) is { } blade) { nearest = blade; result = (x, y); }
                if (tier == 0) continue;
                PlaceOrganism(frame.Cells[y * frame.Width + x], tier);
                foreach (Part part in parts)
                    if (Intersect(part, origin, direction, nearest) is { } hit) { nearest = hit; result = (x, y); }
            }
        }
        return result;
    }

    /// <summary>Distance to the first triangle nearer than the limit. Tissue under the ground is hidden and never counts.</summary>
    private static float? Intersect(Part part, Vector3 origin, Vector3 direction, float limit)
    {
        // An affine map keeps the ray parameter, so distances in shape space and in the world agree.
        Transform3D inverse = part.Transform.AffineInverse();
        Vector3 from = inverse * origin, along = inverse.Basis * direction;
        Aabb bounds = part.Shape.Bounds;
        float enter = 0, leave = limit;
        for (int axis = 0; axis < 3; axis++)
        {
            float low = bounds.Position[axis] - .0001f, high = bounds.End[axis] + .0001f;
            if (MathF.Abs(along[axis]) < 1e-9f) { if (from[axis] < low || from[axis] > high) return null; continue; }
            float a = (low - from[axis]) / along[axis], b = (high - from[axis]) / along[axis];
            enter = MathF.Max(enter, MathF.Min(a, b)); leave = MathF.Min(leave, MathF.Max(a, b));
            if (enter > leave) return null;
        }
        float? nearest = null;
        Vector3[] vertices = part.Shape.Vertices; int[] indices = part.Shape.Indices;
        for (int i = 0; i < indices.Length; i += 3)
        {
            Vector3 corner = vertices[indices[i]], first = vertices[indices[i + 1]] - corner, second = vertices[indices[i + 2]] - corner;
            Vector3 cross = along.Cross(second);
            float determinant = first.Dot(cross);
            if (MathF.Abs(determinant) < 1e-12f) continue;
            Vector3 offset = from - corner;
            float u = offset.Dot(cross) / determinant;
            if (u < 0 || u > 1) continue;
            Vector3 other = offset.Cross(first);
            float v = along.Dot(other) / determinant;
            if (v < 0 || u + v > 1) continue;
            float t = second.Dot(other) / determinant;
            if (t > 0 && t < limit) { limit = t; nearest = t; }
        }
        return nearest;
    }

    /// <summary>Where the selected life is, or where it ended. A later occupant of that cell is somebody else.</summary>
    private (int X, int Y, bool Alive)? SelectedPosition()
    {
        if (frame == null) return null;
        if (!selectedOrganismId.HasValue) return selectedCell is { } cell ? (cell.X, cell.Y, true) : null;
        foreach (ViewCell candidate in frame.Cells)
            if (candidate.OrganismId == selectedOrganismId) return (candidate.X, candidate.Y, true);
        if (frame.Selected != null && frame.Selected.Id == selectedOrganismId) return (frame.Selected.X, frame.Selected.Y, false);
        return selectedCell is { } last ? (last.X, last.Y, false) : null;
    }
}
