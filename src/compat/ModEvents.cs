using System;
using System.Collections.Generic;

namespace ToastersRinkCompanion.compat;

/// Thin layer over the b1494 typed event bus (Puck.Core EventManager).
/// Subscribe is idempotent per handler (many modules re-register on every reconnect), and
/// everything subscribed here is dropped by UnsubscribeAll on plugin disable. Pass method
/// groups, not lambdas: delegate equality is what makes the re-subscribe a no-op.
public static class ModEvents
{
    private static readonly Dictionary<Delegate, Action> Unsubscribers = new();

    public static void Subscribe<T>(Action<T> handler)
    {
        EventManager.Unsubscribe(handler);
        EventManager.Subscribe(handler);
        Unsubscribers[handler] = () => EventManager.Unsubscribe(handler);
    }

    public static void Unsubscribe<T>(Action<T> handler)
    {
        EventManager.Unsubscribe(handler);
        Unsubscribers.Remove(handler);
    }

    public static void UnsubscribeAll()
    {
        foreach (var unsubscribe in Unsubscribers.Values)
        {
            try { unsubscribe(); }
            catch (Exception e) { Plugin.LogError($"ModEvents: unsubscribe failed: {e.Message}"); }
        }
        Unsubscribers.Clear();
    }
}
