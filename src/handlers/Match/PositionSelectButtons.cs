using System.Linq;
using HarmonyLib;
using ToastersRinkCompanion.modifiers;
using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Injects quick-join buttons into the game's position select screen (UIPositionSelect).
/// Adds "Blue Skater", "Blue Goalie", "Red Skater", "Red Goalie" buttons that send
/// chat commands to join the corresponding team/position.
/// </summary>
public static class PositionSelectButtons
{
    private static VisualElement _buttonContainer;
    private static bool _injected;
    private static IVisualElementScheduledItem _pendingInject;

    private static bool IsMMOActive()
    {
        return ModifierRegistry.ActiveModifiers.Any(m => m.key == "mmo");
    }

    private static readonly Color BlueColor = new(0.2f, 0.4f, 0.8f);
    private static readonly Color BlueDarkColor = new(0.15f, 0.3f, 0.6f);
    private static readonly Color RedColor = new(0.8f, 0.15f, 0.15f);
    private static readonly Color RedDarkColor = new(0.6f, 0.1f, 0.1f);

    /// <summary>
    /// b1494 views have no Show/Hide; each one flips IsVisible inside the internal
    /// UIView.ApplyVisibility (once per view per frame, so keep this cheap). UIPositionSelect
    /// does not override HandleShown/HandleHidden, so watch the IsVisible edge here.
    /// </summary>
    [HarmonyPatch(typeof(UIView), "ApplyVisibility")]
    public static class UIViewVisibilityPatch
    {
        [HarmonyPrefix]
        public static void Prefix(UIView __instance, out bool __state)
        {
            __state = __instance is UIPositionSelect && __instance.IsVisible;
        }

        [HarmonyPostfix]
        public static void Postfix(UIView __instance, bool __state)
        {
            if (__instance is not UIPositionSelect) return;
            if (__state == __instance.IsVisible) return;

            if (!__instance.IsVisible)
            {
                RemoveButtons();
                return;
            }

            if (!MessagingHandler.connectedToToastersRink) return;
            if (!MessagingHandler.IsHockey) return;
            if (!IsMMOActive()) return;

            // Inject after a short delay to let the game finish building its UI
            var root = GameSingleton<UIManager>.Instance?.RootVisualElement;
            if (root == null) return;

            _pendingInject?.Pause();
            _pendingInject = root.schedule.Execute(() => InjectButtons(root));
            _pendingInject.ExecuteLater(50);
        }
    }

    private static void InjectButtons(VisualElement root)
    {
        // Remove old container if it exists
        RemoveButtons();

        _buttonContainer = new VisualElement();
        _buttonContainer.name = "QuickJoinButtons";
        _buttonContainer.style.position = Position.Absolute;
        _buttonContainer.style.bottom = 80;
        _buttonContainer.style.left = 0;
        _buttonContainer.style.right = 0;
        _buttonContainer.style.flexDirection = FlexDirection.Row;
        _buttonContainer.style.justifyContent = Justify.Center;
        _buttonContainer.style.alignItems = Align.Center;
        root.Add(_buttonContainer);

        BuildJoinButton("Blue Skater", BlueColor, "/blue");
        BuildJoinButton("Blue Goalie", BlueDarkColor, "/blue g");
        BuildJoinButton("Red Skater", RedColor, "/red");
        BuildJoinButton("Red Goalie", RedDarkColor, "/red g");

        _injected = true;
    }

    private static void BuildJoinButton(string label, Color bgColor, string command)
    {
        var btn = new Button(() =>
        {
            ChatCompat.Send(command);
        });
        btn.text = label;
        btn.style.fontSize = 14;
        btn.style.backgroundColor = new StyleColor(bgColor);
        btn.style.color = Color.white;
        btn.style.paddingLeft = 20;
        btn.style.paddingRight = 20;
        btn.style.paddingTop = 10;
        btn.style.paddingBottom = 10;
        btn.style.marginLeft = 6;
        btn.style.marginRight = 6;
        btn.style.borderTopLeftRadius = 0;
        btn.style.borderTopRightRadius = 0;
        btn.style.borderBottomLeftRadius = 0;
        btn.style.borderBottomRightRadius = 0;
        btn.style.borderTopWidth = 1;
        btn.style.borderBottomWidth = 1;
        btn.style.borderLeftWidth = 1;
        btn.style.borderRightWidth = 1;
        btn.style.borderTopColor = new StyleColor(new Color(1f, 1f, 1f, 0.15f));
        btn.style.borderBottomColor = new StyleColor(new Color(1f, 1f, 1f, 0.15f));
        btn.style.borderLeftColor = new StyleColor(new Color(1f, 1f, 1f, 0.15f));
        btn.style.borderRightColor = new StyleColor(new Color(1f, 1f, 1f, 0.15f));
        _buttonContainer.Add(btn);
    }

    /// <summary>
    /// Plugin disable: cancel a pending injection and remove the buttons from the
    /// game's root. Safe to call repeatedly.
    /// </summary>
    public static void Teardown()
    {
        _pendingInject?.Pause();
        _pendingInject = null;
        RemoveButtons();
    }

    private static void RemoveButtons()
    {
        if (_buttonContainer != null)
        {
            _buttonContainer.RemoveFromHierarchy();
            _buttonContainer = null;
        }
        _injected = false;
    }
}
