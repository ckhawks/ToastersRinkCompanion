using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Goals the server has moved (<see cref="FuckGoals"/>), on the minimap: the net from the game's own minimap
/// art, where and how the goal really stands. The art has its nets painted in at the usual spots, so while
/// goals are moved the map is drawn without them (<see cref="RinkMinimap"/>).
///
/// A net away from its team's usual spot also gets a goal line and a little of the team's color, as nothing
/// around it says whose it is.
/// </summary>
public static class MinimapGoals
{
    // As in the art, on a goal of the usual size. The goal's origin is between its goal line and its back.
    private const float Width = 3.5f;
    private const float LineToOrigin = 1.1f;
    private const float OriginToBack = 0.8f;
    private const float BackCorner = 0.9f;
    private const float LineWidth = 0.18f;
    private const float ThinnestLine = 1.2f;
    private const float AwayMeters = 0.5f;
    private const float AwayDegrees = 5f;
    private const float TintStrength = 0.4f;
    private static readonly Color GoalLine = new Color32(175, 0, 40, 255);

    private delegate Vector2 MinimapOffset(UIMinimap minimap, Vector3 worldPosition, PlayerTeam localTeam);

    private static readonly MinimapOffset GetOffset = AccessTools.MethodDelegate<MinimapOffset>(
        AccessTools.Method(typeof(UIMinimap), "GetMinimapOffset"));

    private static readonly FieldInfo ContentField = AccessTools.Field(typeof(UIMinimap), "content");

    private class Net
    {
        public Goal Goal;
        public PlayerTeam Team;
        public VisualElement Element;
        public Vector2 Size;
        public float PixelsPerMeter;
        public bool Away;
    }

    private static readonly List<Net> _nets = new();
    private static bool _failed;

    /// <summary>The server moved the goals, or put them back.</summary>
    public static void OnGoalsMoved()
    {
        Clear();
        if (!FuckGoals.GoalsAreNonDefault) return;
        foreach (Goal goal in UnityEngine.Object.FindObjectsByType<Goal>(FindObjectsSortMode.None))
        {
            var net = new Net
            {
                Goal = goal,
                Team = goal.gameObject.name.Contains("Red") ? PlayerTeam.Red : PlayerTeam.Blue,
                Element = new VisualElement { name = "MinimapGoal", pickingMode = PickingMode.Ignore },
            };
            net.Element.style.position = Position.Absolute;
            net.Element.generateVisualContent = context => Draw(context, net);
            _nets.Add(net);
        }
    }

    public static void Clear()
    {
        foreach (Net net in _nets) net.Element.RemoveFromHierarchy();
        _nets.Clear();
        _failed = false;
    }

    [HarmonyPatch(typeof(UIMinimap), "Update")]
    public static class UpdatePatch
    {
        [HarmonyPostfix]
        public static void Postfix(UIMinimap __instance)
        {
            if (_nets.Count == 0 || _failed) return;
            try
            {
                if (ContentField.GetValue(__instance) is not VisualElement content) return;
                PlayerTeam team = PlayerRegistry.LocalPlayer ? PlayerRegistry.LocalPlayer.Team : PlayerTeam.None;
                foreach (Net net in _nets) Place(__instance, content, net, team);
            }
            catch (Exception e)
            {
                Plugin.LogError($"MinimapGoals: {e}");
                Clear();
                _failed = true;
            }
        }
    }

    private static void Place(UIMinimap minimap, VisualElement content, Net net, PlayerTeam localTeam)
    {
        if (net.Goal == null) return;
        // The minimap is rebuilt when the UI reloads, and players' markers go in at the back.
        if (net.Element.parent != content) content.Add(net.Element);
        if (content.IndexOf(net.Element) >= _nets.Count) net.Element.SendToBack();

        Transform goal = net.Goal.transform;
        Vector3 scale = goal.localScale;
        Vector3 open = OpenSide(goal);
        float front = LineToOrigin * scale.z;
        float back = OriginToBack * scale.z;
        Vector3 middle = goal.position + open * ((front - back) / 2f);

        Vector2 at = GetOffset(minimap, middle, localTeam);
        Vector2 toOpen = GetOffset(minimap, middle + open, localTeam) - at;
        float pixelsPerMeter = toOpen.magnitude;
        var size = new Vector2(Width * scale.x, front + back) * pixelsPerMeter;
        bool away = IsAway(net, open);

        net.Element.style.translate = new Translate(at.x, at.y);
        // Drawn with its open side up.
        net.Element.style.rotate = new Rotate(Mathf.Atan2(toOpen.x, -toOpen.y) * Mathf.Rad2Deg);
        if ((size - net.Size).sqrMagnitude < 0.01f && away == net.Away) return;
        net.Size = size;
        net.PixelsPerMeter = pixelsPerMeter;
        net.Away = away;
        net.Element.style.width = size.x;
        net.Element.style.height = size.y;
        net.Element.MarkDirtyRepaint();
    }

    /// <summary>The way out of the net. One turned upside down (High Goals, Basketball Hoops) faces center ice.</summary>
    private static Vector3 OpenSide(Transform goal)
    {
        Vector3 open = goal.up.y < 0f ? new Vector3(0f, 0f, -goal.position.z) : -goal.forward;
        open.y = 0f;
        return open.sqrMagnitude > 0.0001f ? open.normalized : Vector3.forward;
    }

    private static bool IsAway(Net net, Vector3 open)
    {
        float end = net.Team == PlayerTeam.Red ? -1f : 1f;
        Vector3 off = net.Goal.transform.position - RinkSize.Plan.GoalAt(end);
        off.y = 0f;
        return off.magnitude > AwayMeters || Vector3.Angle(open, Vector3.forward * -end) > AwayDegrees;
    }

    private static void Draw(MeshGenerationContext context, Net net)
    {
        Rect rect = context.visualElement.contentRect;
        if (rect.width <= 0f || rect.height <= 0f) return;

        Painter2D painter = context.painter2D;
        painter.lineWidth = Mathf.Max(ThinnestLine, LineWidth * net.PixelsPerMeter);
        float corner = Mathf.Min(BackCorner * net.PixelsPerMeter, rect.width * 0.45f, rect.height * 0.9f);

        void Path()
        {
            painter.BeginPath();
            painter.MoveTo(new Vector2(rect.xMin, rect.yMin));
            painter.ArcTo(new Vector2(rect.xMin, rect.yMax), new Vector2(rect.center.x, rect.yMax), corner);
            painter.ArcTo(new Vector2(rect.xMax, rect.yMax), new Vector2(rect.xMax, rect.yMin), corner);
            painter.LineTo(new Vector2(rect.xMax, rect.yMin));
        }

        if (net.Away)
        {
            Color tint = MinimapObjects.GetTeamColor(net.Team == PlayerTeam.Red);
            tint.a = TintStrength;
            painter.fillColor = tint;
            Path();
            painter.ClosePath();
            painter.Fill();
        }

        painter.strokeColor = Color.black;
        Path();
        painter.Stroke();

        if (!net.Away) return;
        painter.strokeColor = GoalLine;
        painter.BeginPath();
        painter.MoveTo(new Vector2(rect.xMin, rect.yMin));
        painter.LineTo(new Vector2(rect.xMax, rect.yMin));
        painter.Stroke();
    }
}
