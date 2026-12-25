using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Hides minimap markers. On arena servers the minimap only shows your own team: enemy players and
/// their sticks are hidden, so the map doesn't give away where they are. With fog of war on, what you
/// can't see goes too (<see cref="MinimapFog"/>).
/// </summary>
public static class ArenaMinimap
{
    private static readonly FieldInfo PlayerRowsField = typeof(UIMinimap)
        .GetField("playerRows", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo StickRowsField = typeof(UIMinimap)
        .GetField("stickRows", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo PuckRowsField = typeof(UIMinimap)
        .GetField("puckRows", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly Dictionary<Type, (PropertyInfo key, PropertyInfo value)> _pairProperties = new();
    private static readonly Dictionary<Type, PropertyInfo> _rowsProperties = new();
    private static PropertyInfo _rowRoot;

    [HarmonyPatch(typeof(UIMinimap), "Update")]
    public static class HideEnemiesPatch
    {
        [HarmonyPostfix]
        public static void Postfix(UIMinimap __instance)
        {
            try
            {
                bool arena = MessagingHandler.connectedToToastersRink && MessagingHandler.module == "arena";
                PlayerTeam localTeam = PlayerRegistry.LocalPlayer ? PlayerRegistry.LocalPlayer.Team : PlayerTeam.None;
                bool hideEnemies = arena && (localTeam == PlayerTeam.Red || localTeam == PlayerTeam.Blue);

                MinimapFog.Refresh(__instance);

                foreach (var (key, value) in Rows(PlayerRowsField?.GetValue(__instance)))
                {
                    var body = key as PlayerBody;
                    var root = RowRoot(value);
                    if (body == null || root == null) continue;

                    bool enemy = body.Player && body.Player.Team != localTeam;
                    bool unseen = !IsLocal(body.Player) && MinimapFog.Hides(body.transform.position);
                    root.style.display = (hideEnemies && enemy) || unseen ? DisplayStyle.None : DisplayStyle.Flex;
                }

                foreach (var (key, value) in Rows(StickRowsField?.GetValue(__instance)))
                {
                    // Vanilla shows or hides each stick marker's parent on every update, so hiding it
                    // here only lasts until the next one and needs no undoing.
                    var stick = key as Stick;
                    var element = value as VisualElement;
                    if (stick == null || element?.parent == null) continue;

                    bool enemy = stick.Player && stick.Player.Team != localTeam;
                    bool unseen = !IsLocal(stick.Player) && MinimapFog.Hides(stick.BladeHandlePosition);
                    if ((hideEnemies && enemy) || unseen) element.parent.style.display = DisplayStyle.None;
                }

                foreach (var (key, value) in Rows(PuckRowsField?.GetValue(__instance)))
                {
                    var puck = key as Puck;
                    if (puck != null && value is VisualElement marker) MinimapFog.ApplyToPuck(__instance, puck, marker);
                }

                MinimapFog.Forget();
            }
            catch (Exception e)
            {
                Plugin.LogError($"ArenaMinimap: {e.Message}");
            }
        }
    }

    private static bool IsLocal(Player player) => player && player == PlayerRegistry.LocalPlayer;

    /// <summary>
    /// Plugin disable: vanilla never sets a player's or puck's display, so drop the inline
    /// values we wrote and anything we hid comes back. Stick markers need nothing (see
    /// the patch). Safe when the minimap was never built.
    /// </summary>
    public static void Teardown()
    {
        try
        {
            var minimap = UiViews.Get<UIMinimap>();
            if (minimap == null) return;

            foreach (var (_, value) in Rows(PlayerRowsField?.GetValue(minimap)))
            {
                var root = RowRoot(value);
                if (root != null) root.style.display = StyleKeyword.Null;
            }

            foreach (var (_, value) in Rows(PuckRowsField?.GetValue(minimap)))
            {
                if (value is VisualElement marker) marker.style.display = StyleKeyword.Null;
            }
        }
        catch (Exception e)
        {
            Plugin.LogError($"ArenaMinimap teardown: {e.Message}");
        }
    }

    /// <summary>The rows of one of the minimap's keyed element lists, as key and value pairs.</summary>
    private static IEnumerable<(object key, object value)> Rows(object list)
    {
        // The list can be used in a foreach but isn't an IEnumerable; the dictionary it wraps is.
        if (list == null) yield break;
        if (!_rowsProperties.TryGetValue(list.GetType(), out var rows))
        {
            rows = list.GetType().GetProperty("Rows");
            _rowsProperties[list.GetType()] = rows;
            if (rows == null) Plugin.LogError($"ArenaMinimap: {list.GetType()} has no Rows; no markers will be hidden.");
        }

        if (rows?.GetValue(list) is not IEnumerable enumerable) yield break;

        foreach (object pair in enumerable)
        {
            if (pair == null) continue;
            var type = pair.GetType();
            if (!_pairProperties.TryGetValue(type, out var props))
            {
                props = (type.GetProperty("Key"), type.GetProperty("Value"));
                _pairProperties[type] = props;
            }

            if (props.key == null || props.value == null) yield break;
            yield return (props.key.GetValue(pair), props.value.GetValue(pair));
        }
    }

    private static VisualElement RowRoot(object row)
    {
        if (row == null) return null;
        _rowRoot ??= row.GetType().GetProperty("Root");
        return _rowRoot?.GetValue(row) as VisualElement;
    }
}
