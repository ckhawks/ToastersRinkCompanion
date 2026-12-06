using HarmonyLib;
using System.Reflection;
using UnityEngine;

namespace ToastersRinkCompanion;

// Thin wrapper over Puck's built-in toast system (UIToasts). The native toasts are
// game-styled and live on the persistent UI document, so they survive a connection
// change (useful during a server migration). Note: the game uppercases toast content
// internally. b1494 made UIToasts.ShowToast private, so it is invoked by reflection.
public static class Toast
{
    private static readonly MethodInfo ShowToastMethod = AccessTools.Method(typeof(UIToasts), "ShowToast");

    public static void Show(string message, float hideDelaySeconds = 4f, string name = "tr-toast")
    {
        if (Application.isBatchMode) return;

        var toasts = UiViews.Get<UIToasts>();
        if (toasts == null || ShowToastMethod == null)
        {
            Plugin.LogError("Cannot show toast, UIToasts or UIToasts.ShowToast is missing.");
            return;
        }

        ShowToastMethod.Invoke(toasts, new object[] { name, message, ToastTone.Info, hideDelaySeconds, null });
    }
}
