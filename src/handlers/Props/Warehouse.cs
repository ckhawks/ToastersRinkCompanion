using System;
using System.Collections.Generic;
using System.Linq;
using ToastersRinkCompanion.net;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Warehouse hockey (warehouse, { enabled }): hides the rink's boards, glass and board ads and matches
/// the server's colliders (<see cref="WarehouseColliders"/>). The ice, markings and hangar stay.
/// </summary>
public static class Warehouse
{
    public const string MessageType = "warehouse";

    // Parts of the level's Rink that go.
    private static readonly string[] HiddenRinkParts =
    {
        "Barrier",
        "Board Advertisements",
    };

    private static readonly List<Renderer> _hidden = new();

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<EnabledPayload>(MessageType, (_, p) =>
        {
            // Lets the server send this client positions past the game's rink-sized box.
            if (p.enabled && ChunkSync.SelfTestPassed)
                JsonMessageRouter.SendMessage(ChunkSync.CapableMessageType, 0, new { });
            SetEnabled(p.enabled);
        });
    }

    private static void SetEnabled(bool enabled)
    {
        Clear();
        if (!enabled) return;

        if (!WarehouseColliders.Place())
            Plugin.LogError("Warehouse: the level's board and ice colliders weren't found.");

        var level = GameObject.Find("Level Default");
        var rink = level != null ? level.transform.Find("Rink") : null;
        if (rink == null)
        {
            Plugin.LogError("Warehouse: no rink in the level; the boards stay visible.");
            return;
        }
        foreach (var renderer in rink.GetComponentsInChildren<Renderer>(true))
        {
            if (!renderer.enabled || !IsBoards(renderer.transform, rink)) continue;
            renderer.enabled = false;
            _hidden.Add(renderer);
        }
    }

    private static bool IsBoards(Transform part, Transform rink)
    {
        for (var t = part; t != null && t != rink; t = t.parent)
            if (HiddenRinkParts.Any(p => t.name.StartsWith(p, StringComparison.Ordinal))) return true;
        return false;
    }

    public static void Clear()
    {
        WarehouseColliders.Remove();
        foreach (var renderer in _hidden)
            if (renderer != null) renderer.enabled = true;
        _hidden.Clear();
    }
}
