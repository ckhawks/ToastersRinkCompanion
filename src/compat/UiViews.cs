using System;
using System.Collections.Generic;
using UnityEngine;

namespace ToastersRinkCompanion.compat;

/// b1494 removed UIManager.Instance.Chat / .Hud / .Scoreboard / ... .
/// Every view is a component on the UIManager GameObject; find it once and cache it.
/// The component survives UI reloads (only its View element is rebuilt), so the cache
/// is only refreshed when the component itself is destroyed.
public static class UiViews
{
    private static readonly Dictionary<Type, UIView> Cache = new();

    public static T Get<T>() where T : UIView
    {
        if (Cache.TryGetValue(typeof(T), out var cached) && cached)
            return (T)cached;

        var found = UnityEngine.Object.FindAnyObjectByType<T>();
        if (found) Cache[typeof(T)] = found;
        else Cache.Remove(typeof(T));
        return found;
    }

    /// Drop the cached view lookups. Called on plugin disable.
    public static void Clear()
    {
        Cache.Clear();
    }

    /// The UIManager's root element, or null before the first UI load.
    public static UnityEngine.UIElements.VisualElement Root
    {
        get
        {
            var uiManager = GameSingleton<UIManager>.Instance;
            return uiManager != null ? uiManager.RootVisualElement : null;
        }
    }
}
