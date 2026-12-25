using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Puts other art in the minimap in place of the rink's: the hub's floor plan (<see cref="HubMinimap"/>)
/// or a rink of another size (<see cref="RinkMinimap"/>). It is fitted into the same box, and the vanilla
/// minimap keeps drawing the players over the part of the world the art covers.
///
/// The vanilla minimap maps a world position to content-relative pixels through its Bounds; this widens
/// Bounds to the box's shape round the art and centres it. For the red team vanilla flips every position,
/// which is the art turned half a turn, so the art turns too.
///
/// Art is drawn as the blue team sees it: +x to the left, +z down.
/// </summary>
public static class MinimapArt
{
    private class Art
    {
        public object Owner;
        public Rect Area; // world x and z
        public VisualElement Fill;
        public VisualElement Lines;
    }

    private static Art _art;

    /// <summary>
    /// Shows this art until its owner hides it. The area is the world x and z it covers. The fill follows
    /// the minimap background opacity setting; the lines are always at full strength.
    /// </summary>
    public static void Show(object owner, Rect area, VisualElement fill, VisualElement lines)
    {
        RestoreMinimap();
        _failed = false;
        _art = new Art
        {
            Owner = owner,
            Area = area,
            Fill = fill,
            Lines = lines,
        };
    }

    /// <summary>Puts the rink's own art back, unless someone else's is up by now.</summary>
    public static void Hide(object owner)
    {
        if (_art == null || !Equals(_art.Owner, owner)) return;
        RestoreMinimap();
        _art = null;
    }

    private static readonly FieldInfo BackgroundField = AccessTools.Field(typeof(UIMinimap), "background");
    private static readonly FieldInfo ForegroundField = AccessTools.Field(typeof(UIMinimap), "foreground");
    private static readonly FieldInfo ContentField = AccessTools.Field(typeof(UIMinimap), "content");

    private class Saved
    {
        public UIMinimap Minimap;
        public Bounds Bounds;
        public VisualElement Background;
        public StyleBackground BackgroundImage;
        public StyleColor BackgroundColor;
        public VisualElement Foreground;
        public StyleBackground ForegroundImage;
        public StyleColor ForegroundColor;
        public readonly List<(VisualElement element, StyleEnum<DisplayStyle> display)> Hidden = new();
        public VisualElement Fill;
        public VisualElement Lines;
    }

    private static Saved _saved;
    // Set when the swap throws, so a broken minimap is left vanilla rather than retried every frame.
    private static bool _failed;

    /// <summary>Swaps the rink's art for ours, the first time the minimap updates while it's needed.</summary>
    private static void ApplyMinimap(UIMinimap minimap)
    {
        RestoreMinimap();
        var background = BackgroundField?.GetValue(minimap) as VisualElement;
        var foreground = ForegroundField?.GetValue(minimap) as VisualElement;
        if (background == null) return;

        var saved = new Saved
        {
            Minimap = minimap,
            Bounds = minimap.Bounds,
            Background = background,
            BackgroundImage = background.style.backgroundImage,
            BackgroundColor = background.style.backgroundColor,
            Foreground = foreground,
        };

        // The fill goes inside the background, so the background opacity setting dims it as it does the
        // rink art, and the lines inside the foreground (where the rink's lines were), which that setting
        // leaves alone. Anything that turns the minimap's layers (TRL's rotation) carries both. The rink
        // art itself goes.
        ClearLayer(background, saved);
        saved.Fill = AddLayer(background, _art.Fill);
        if (foreground != null)
        {
            saved.ForegroundImage = foreground.style.backgroundImage;
            saved.ForegroundColor = foreground.style.backgroundColor;
            ClearLayer(foreground, saved);
        }
        saved.Lines = AddLayer(foreground ?? background, _art.Lines);

        _saved = saved;
    }

    private static void ClearLayer(VisualElement layer, Saved saved)
    {
        layer.style.backgroundImage = new StyleBackground(StyleKeyword.None);
        layer.style.backgroundColor = new StyleColor(Color.clear);
        foreach (var child in layer.Children().ToList())
        {
            saved.Hidden.Add((child, child.style.display));
            child.style.display = DisplayStyle.None;
        }
    }

    private static VisualElement AddLayer(VisualElement layer, VisualElement art)
    {
        art.pickingMode = PickingMode.Ignore;
        art.style.position = Position.Absolute;
        layer.Add(art);
        return art;
    }

    private static void RestoreMinimap()
    {
        var saved = _saved;
        _saved = null;
        if (saved == null) return;
        try
        {
            saved.Fill?.RemoveFromHierarchy();
            saved.Lines?.RemoveFromHierarchy();
            if (saved.Background != null)
            {
                saved.Background.style.backgroundImage = saved.BackgroundImage;
                saved.Background.style.backgroundColor = saved.BackgroundColor;
            }
            if (saved.Foreground != null)
            {
                saved.Foreground.style.backgroundImage = saved.ForegroundImage;
                saved.Foreground.style.backgroundColor = saved.ForegroundColor;
            }
            foreach (var (element, display) in saved.Hidden)
                if (element != null) element.style.display = display;
            if (saved.Minimap != null) saved.Minimap.Bounds = saved.Bounds;
        }
        catch (Exception e)
        {
            Plugin.LogError($"MinimapArt restore: {e.Message}");
        }
    }

    /// <summary>
    /// Fits the art into the content box: one scale for both axes, so it keeps its shape, and the
    /// vanilla Bounds widened to match so the players land on it.
    /// </summary>
    private static void Fit(UIMinimap minimap)
    {
        var content = ContentField?.GetValue(minimap) as VisualElement;
        var saved = _saved;
        if (content == null || saved?.Fill == null) return;

        float cw = content.resolvedStyle.width;
        float ch = content.resolvedStyle.height;
        if (float.IsNaN(cw) || float.IsNaN(ch) || cw <= 0f || ch <= 0f) return;

        float scale = Mathf.Min(cw / _art.Area.width, ch / _art.Area.height);
        var centre = _art.Area.center;
        var team = PlayerRegistry.LocalPlayer ? PlayerRegistry.LocalPlayer.Team : PlayerTeam.None;
        bool blue = team == PlayerTeam.Blue;

        // Vanilla: offset = size * (position + Bounds.center) / Bounds.size, the position negated for
        // anyone not on blue. Centring the area means Bounds.center is minus its centre for blue, plus it
        // otherwise.
        var c = blue ? new Vector3(-centre.x, 0f, -centre.y) : new Vector3(centre.x, 0f, centre.y);
        minimap.Bounds = new Bounds(c, new Vector3(cw / scale, saved.Bounds.size.y, ch / scale));

        float pw = _art.Area.width * scale;
        float ph = _art.Area.height * scale;
        Place(saved.Fill, content, cw, ch, pw, ph, blue);
        Place(saved.Lines, content, cw, ch, pw, ph, blue);
    }

    /// <summary>Centres a layer of art on the content box, in the space of the layer it sits in.</summary>
    private static void Place(VisualElement image, VisualElement content, float cw, float ch, float pw, float ph, bool blue)
    {
        if (image?.parent == null) return;
        // Content's corner, in the layer's space. The layers are normally siblings of one size.
        var layer = image.parent;
        Vector2 offset = Vector2.zero;
        if (content.parent == layer) offset = content.layout.position;
        else if (content.parent == layer.parent) offset = content.layout.position - layer.layout.position;

        image.style.left = offset.x + (cw - pw) / 2f;
        image.style.top = offset.y + (ch - ph) / 2f;
        image.style.width = pw;
        image.style.height = ph;
        image.style.rotate = new Rotate(blue ? 0f : 180f);
    }

    [HarmonyPatch(typeof(UIMinimap), "Update")]
    public static class UpdatePatch
    {
        [HarmonyPrefix]
        public static void Prefix(UIMinimap __instance)
        {
            try
            {
                if (_art != null && !_failed)
                {
                    if (_saved == null || _saved.Minimap != __instance) ApplyMinimap(__instance);
                    Fit(__instance);
                }
                else if (_saved != null)
                {
                    RestoreMinimap();
                }
            }
            catch (Exception e)
            {
                Plugin.LogError($"MinimapArt: {e.Message}");
                _failed = true;
                RestoreMinimap();
            }
        }
    }
}
