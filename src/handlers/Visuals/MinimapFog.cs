using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Fog of war (Suite's "fogofwar" modifier): the minimap only shows what you can see yourself. Players,
/// sticks and pucks outside your view are gone, teammates included, and the unseen part of the map is
/// shaded. A puck that slips out of view leaves a mark where you last saw it, which fades.
///
/// <see cref="ArenaMinimap"/> owns the minimap patch and asks this what to hide.
/// </summary>
public static class MinimapFog
{
    // Fixed rather than the player's own field of view, so the FOV setting is no advantage.
    private const float ViewDegrees = 120f;
    private const float LastSeenSeconds = 3f;
    private const float LastSeenOpacity = 0.55f;
    private const string ShadeName = "ToastersRinkFogOfWar";

    // Longer than any rink, so the shade always reaches past the edge of the map.
    private const float ShadeReach = 300f;
    private const int ShadeSteps = 24;
    private static readonly Color ShadeColor = new(0.05f, 0.08f, 0.12f, 0.4f);

    private delegate Vector2 MinimapOffset(UIMinimap minimap, Vector3 worldPosition, PlayerTeam localTeam);

    private static readonly MinimapOffset GetOffset = AccessTools.MethodDelegate<MinimapOffset>(
        AccessTools.Method(typeof(UIMinimap), "GetMinimapOffset"));

    private static readonly FieldInfo ContentField = AccessTools.Field(typeof(UIMinimap), "content");

    private struct Sighting
    {
        public Vector3 Position;
        public float At;
    }

    private static readonly Dictionary<Puck, Sighting> _lastSeen = new();

    private static bool _enabled;
    private static VisualElement _shade;
    private static UIMinimap _minimap;
    private static Vector3 _eye;
    private static float _lookYaw;

    /// <summary>Whether fog applies right now: the modifier is on and you are on the ice.</summary>
    public static bool Active { get; private set; }

    public static void SetEnabled(bool enabled)
    {
        if (_enabled == enabled) return;
        _enabled = enabled;
        _lastSeen.Clear();
    }

    /// <summary>Works out this update's view. Call before <see cref="Hides"/>.</summary>
    public static void Refresh(UIMinimap minimap)
    {
        Player local = PlayerRegistry.LocalPlayer;
        // Replays and spectating show everything: there is no one place you are looking from.
        Active = _enabled && MessagingHandler.connectedToToastersRink && local && local.PlayerBody && local.PlayerInput;

        if (Active)
        {
            Transform body = local.PlayerBody.transform;
            _eye = body.position;
            _lookYaw = body.eulerAngles.y + local.PlayerInput.LookAngleInput.ClientValue.y;
        }

        ShowShade(minimap);
    }

    /// <summary>Whether something at this point in the rink is outside your view.</summary>
    public static bool Hides(Vector3 position)
    {
        if (!Active) return false;
        Vector3 to = position - _eye;
        float yaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
        return Mathf.Abs(Mathf.DeltaAngle(_lookYaw, yaw)) > ViewDegrees / 2f;
    }

    /// <summary>
    /// Pucks in view are left as the game drew them. Out of view, one stays where it was last seen and
    /// fades out. Runs after the game's own update, which rewrites position and opacity but never display.
    /// </summary>
    public static void ApplyToPuck(UIMinimap minimap, Puck puck, VisualElement marker)
    {
        if (!Active)
        {
            marker.style.display = DisplayStyle.Flex;
            return;
        }

        Vector3 position = puck.transform.position;
        if (!Hides(position))
        {
            _lastSeen[puck] = new Sighting { Position = position, At = Time.time };
            marker.style.display = DisplayStyle.Flex;
            return;
        }

        float left = _lastSeen.TryGetValue(puck, out Sighting seen) ? 1f - (Time.time - seen.At) / LastSeenSeconds : 0f;
        if (left <= 0f)
        {
            marker.style.display = DisplayStyle.None;
            return;
        }

        Vector2 offset = GetOffset(minimap, seen.Position, LocalTeam);
        marker.style.display = DisplayStyle.Flex;
        marker.style.translate = new Translate(offset.x, offset.y);
        marker.style.opacity = LastSeenOpacity * left;
    }

    /// <summary>Drops sightings of pucks that no longer exist.</summary>
    public static void Forget()
    {
        if (_lastSeen.Count == 0) return;
        foreach (Puck gone in _lastSeen.Keys.Where(puck => puck == null).ToList()) _lastSeen.Remove(gone);
    }

    /// <summary>Plugin disable. ArenaMinimap puts the markers themselves back.</summary>
    public static void Teardown()
    {
        _enabled = false;
        Active = false;
        _lastSeen.Clear();
        _shade?.RemoveFromHierarchy();
        _shade = null;
        _minimap = null;
    }

    private static PlayerTeam LocalTeam =>
        PlayerRegistry.LocalPlayer ? PlayerRegistry.LocalPlayer.Team : PlayerTeam.None;

    // ------------------------------------------------------------------ shade

    private static void ShowShade(UIMinimap minimap)
    {
        if (!Active)
        {
            if (_shade != null) _shade.style.display = DisplayStyle.None;
            return;
        }

        if (ContentField?.GetValue(minimap) is not VisualElement content) return;

        // The minimap is rebuilt when the UI reloads, which takes the shade with it.
        if (_shade == null || _shade.parent != content)
        {
            _shade?.RemoveFromHierarchy();
            _shade = new VisualElement { name = ShadeName, pickingMode = PickingMode.Ignore };
            _shade.style.position = Position.Absolute;
            _shade.style.overflow = Overflow.Hidden;

            // Painted on a child, because an element's own drawing isn't clipped by its overflow.
            var paint = new VisualElement { pickingMode = PickingMode.Ignore };
            paint.style.position = Position.Absolute;
            paint.style.left = 0;
            paint.style.top = 0;
            paint.style.right = 0;
            paint.style.bottom = 0;
            paint.generateVisualContent = DrawShade;
            _shade.Add(paint);
            content.Add(_shade);
        }

        _minimap = minimap;
        _shade.style.display = DisplayStyle.Flex;
        CoverRink(content);
        // New player and stick markers go in at the back, which would leave them under the shade.
        if (content.IndexOf(_shade) != 0) _shade.SendToBack();
        _shade[0].MarkDirtyRepaint();
    }

    /// <summary>Over the rink as drawn: all of the map, or the part a shorter one takes up (<see cref="MinimapArt"/>).</summary>
    private static void CoverRink(VisualElement content)
    {
        RinkPlan rink = RinkSize.Plan;
        float width = content.resolvedStyle.width;
        float height = content.resolvedStyle.height;
        float scale = Mathf.Min(width / (2f * rink.halfX), height / (2f * rink.halfZ));
        if (float.IsNaN(scale) || scale <= 0f) return;

        float side = (width - 2f * rink.halfX * scale) / 2f;
        float end = (height - 2f * rink.halfZ * scale) / 2f;
        _shade.style.left = side;
        _shade.style.right = side;
        _shade.style.top = end;
        _shade.style.bottom = end;
        RoundCorners(rink.corner * scale);
    }

    private static void RoundCorners(float radius)
    {
        if (float.IsNaN(radius) || Mathf.Approximately(_shade.resolvedStyle.borderTopLeftRadius, radius)) return;
        _shade.style.borderTopLeftRadius = radius;
        _shade.style.borderTopRightRadius = radius;
        _shade.style.borderBottomLeftRadius = radius;
        _shade.style.borderBottomRightRadius = radius;
    }

    /// <summary>A fan from you round everything you are not looking at.</summary>
    private static void DrawShade(MeshGenerationContext context)
    {
        if (!Active || _minimap == null) return;
        Rect rect = context.visualElement.contentRect;
        if (rect.width <= 0f || rect.height <= 0f) return;

        // Marker offsets are measured from the middle of the map.
        PlayerTeam team = LocalTeam;
        Vector2 OnMap(Vector3 world) => rect.center + GetOffset(_minimap, world, team);

        Painter2D painter = context.painter2D;
        painter.fillColor = ShadeColor;
        painter.BeginPath();
        painter.MoveTo(OnMap(_eye));
        for (int i = 0; i <= ShadeSteps; i++)
        {
            float yaw = _lookYaw + ViewDegrees / 2f + (360f - ViewDegrees) * i / ShadeSteps;
            painter.LineTo(OnMap(_eye + Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * ShadeReach));
        }
        painter.ClosePath();
        painter.Fill();
    }
}
