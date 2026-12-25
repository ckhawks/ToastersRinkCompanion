using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The minimap for a rink of another size (<see cref="RinkSize"/>), in the look of the game's own. Drawn as
/// shapes rather than a picture, so it is sharp at any scale. Also for the usual rink while the server has
/// moved the goals: this has no nets painted in, <see cref="MinimapGoals"/> draws them where they are.
/// </summary>
public static class RinkMinimap
{
    private const float BoardsWidth = 0.36f;
    // Solid, like the other obstacles on the map.
    private static readonly Color PostColor = new(0.25f, 0.25f, 0.25f);
    // Uneven ice is tinted by its height, in squares of this many meters.
    private const float TintStep = 1.5f;
    private static readonly Color LowColor = new(0.62f, 0.80f, 0.95f);
    private static readonly Color HighColor = new(0.98f, 0.87f, 0.68f);

    private static RinkPlan _shown;

    /// <summary>Puts up whichever map the rink and the goals call for now.</summary>
    public static void Refresh()
    {
        RinkPlan wanted = RinkSize.Changed || FuckGoals.GoalsAreNonDefault ? RinkSize.Plan : null;
        if (wanted == _shown) return;
        _shown = wanted;
        if (wanted != null) Show(wanted);
        else MinimapArt.Hide(typeof(RinkMinimap));
    }

    private static void Show(RinkPlan plan)
    {
        var area = new Rect(-plan.halfX, -plan.halfZ, 2f * plan.halfX, 2f * plan.halfZ);
        var fill = new VisualElement { name = "RinkMinimapIce" };
        fill.generateVisualContent = context => DrawIce(new Canvas(context, area), plan);
        var lines = new VisualElement { name = "RinkMinimapLines" };
        lines.generateVisualContent = context => DrawLines(new Canvas(context, area), plan);
        MinimapArt.Show(typeof(RinkMinimap), area, fill, lines);
    }

    private static void DrawIce(Canvas canvas, RinkPlan plan)
    {
        canvas.Painter.fillColor = Color.white;
        canvas.Boards(plan.Shape().Outlines()[0]);
        canvas.Painter.Fill();
        if (plan.HasFloor()) TintFloor(canvas, plan);
    }

    private static void TintFloor(Canvas canvas, RinkPlan plan)
    {
        HalfpipeShape shape = plan.Shape();
        for (float x = -plan.halfX; x < plan.halfX; x += TintStep)
        {
            for (float z = -plan.halfZ; z < plan.halfZ; z += TintStep)
            {
                var middle = new Vector3(x + TintStep / 2f, 0f, z + TintStep / 2f);
                float height = shape.FloorAt(middle.x, middle.z) / plan.floorHeight;
                if (Mathf.Abs(height) < 0.05f || shape.ToBoards(middle, out _) < TintStep / 2f) continue;

                canvas.Painter.fillColor = Color.Lerp(Color.white, height > 0f ? HighColor : LowColor, Mathf.Abs(height));
                canvas.Painter.BeginPath();
                canvas.Painter.MoveTo(canvas.At(x, z));
                canvas.Painter.LineTo(canvas.At(x + TintStep, z));
                canvas.Painter.LineTo(canvas.At(x + TintStep, z + TintStep));
                canvas.Painter.LineTo(canvas.At(x, z + TintStep));
                canvas.Painter.ClosePath();
                canvas.Painter.Fill();
            }
        }
    }

    private static void DrawLines(Canvas canvas, RinkPlan plan)
    {
        RinkLines.Draw(plan, canvas);

        Painter2D painter = canvas.Painter;
        painter.strokeColor = Color.black;
        painter.lineWidth = canvas.Scale * BoardsWidth;
        List<List<(Vector3 board, Vector3 outward)>> outlines = plan.Shape().Outlines();
        for (int i = 0; i < outlines.Count; i++)
        {
            canvas.Boards(outlines[i]);
            painter.fillColor = PostColor;
            if (i > 0) painter.Fill();
            painter.Stroke();
        }
    }

    /// <summary>Draws in the minimap's pixels: +x to the left and +z down, as <see cref="MinimapArt"/> wants it.</summary>
    private class Canvas : RinkLines.ICanvas
    {
        public readonly Painter2D Painter;
        public readonly float Scale;

        private readonly Rect _area;
        private readonly Vector2 _corner;

        public Canvas(MeshGenerationContext context, Rect area)
        {
            Rect rect = context.visualElement.contentRect;
            Painter = context.painter2D;
            Scale = rect.width / area.width;
            _area = area;
            _corner = rect.position;
        }

        public Vector2 At(float x, float z) => _corner + new Vector2(_area.xMax - x, z - _area.yMin) * Scale;

        private Vector2 At(Vector2 world) => At(world.x, world.y);

        public void Line(Vector2 from, Vector2 to, float width, Color color)
        {
            Painter.strokeColor = color;
            Painter.lineWidth = width * Scale;
            Painter.BeginPath();
            Painter.MoveTo(At(from));
            Painter.LineTo(At(to));
            Painter.Stroke();
        }

        public void Arc(Vector2 center, float radius, float fromDegrees, float toDegrees, float width, Color color)
        {
            Painter.strokeColor = color;
            Painter.lineWidth = width * Scale;
            Painter.BeginPath();
            Round(center, radius, fromDegrees, toDegrees);
            Painter.Stroke();
        }

        public void Pie(Vector2 center, float radius, float fromDegrees, float toDegrees, Color color)
        {
            Painter.fillColor = color;
            Painter.BeginPath();
            Round(center, radius, fromDegrees, toDegrees);
            Painter.ClosePath();
            Painter.Fill();
        }

        // +x is to the left here, so the same turn starts on that side and goes the other way.
        private void Round(Vector2 center, float radius, float fromDegrees, float toDegrees) =>
            Painter.Arc(At(center), radius * Scale, 180f - toDegrees, 180f - fromDegrees);

        /// <summary>The path along the middle of the boards' line, whose outer edge is the edge of the ice.</summary>
        public void Boards(List<(Vector3 board, Vector3 outward)> outline)
        {
            Painter.BeginPath();
            for (int i = 0; i < outline.Count; i++)
            {
                Vector3 at = outline[i].board - outline[i].outward * (BoardsWidth / 2f);
                if (i == 0) Painter.MoveTo(At(at.x, at.z));
                else Painter.LineTo(At(at.x, at.z));
            }
            Painter.ClosePath();
        }
    }
}
