using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The arena's big centred announcements (double kill, killing spree, match start and result),
/// sent by the server as arena_announce. A new one replaces the one on screen, so a fast chain of
/// kills shows its latest step.
/// </summary>
public static class ArenaAnnouncer
{
    public const string MessageType = "arena_announce";

    private const long ShowMs = 2200;
    private const long FadeMs = 400;

    [Serializable]
    public class AnnouncePayload
    {
        public string title;
        public string subtitle;
        public string kind;
    }

    private static VisualElement _container;
    private static Label _title;
    private static Label _subtitle;
    private static int _shown;

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<AnnouncePayload>(MessageType, (_, payload) => Show(payload));
    }

    private static void Show(AnnouncePayload payload)
    {
        Ensure();
        if (_container == null) return;

        _title.text = payload.title ?? "";
        _subtitle.text = payload.subtitle ?? "";
        _subtitle.style.display = string.IsNullOrEmpty(payload.subtitle) ? DisplayStyle.None : DisplayStyle.Flex;
        _title.style.color = payload.kind switch
        {
            "multikill" => new Color(1f, 0.78f, 0.2f),
            "streak" => new Color(1f, 0.42f, 0.3f),
            _ => Color.white,
        };

        _container.style.opacity = 1f;
        _container.style.display = DisplayStyle.Flex;

        int shown = ++_shown;
        _container.schedule.Execute(() =>
        {
            if (shown != _shown || _container == null) return;
            _container.style.opacity = 0f;
        }).ExecuteLater(ShowMs);
        _container.schedule.Execute(() =>
        {
            if (shown != _shown || _container == null) return;
            _container.style.display = DisplayStyle.None;
        }).ExecuteLater(ShowMs + FadeMs);
    }

    public static void Hide()
    {
        if (_container != null) _container.RemoveFromHierarchy();
        _container = null;
        _title = null;
        _subtitle = null;
    }

    private static void Ensure()
    {
        if (_container != null) return;

        var root = GameSingleton<UIManager>.Instance?.RootVisualElement;
        if (root == null) return;

        _container = new VisualElement { name = "ArenaAnnouncer" };
        _container.style.position = Position.Absolute;
        _container.style.top = Length.Percent(22);
        _container.style.left = 0;
        _container.style.right = 0;
        _container.style.alignItems = Align.Center;
        _container.style.transitionProperty = new StyleList<StylePropertyName>(new System.Collections.Generic.List<StylePropertyName> { new StylePropertyName("opacity") });
        _container.style.transitionDuration = new StyleList<TimeValue>(new System.Collections.Generic.List<TimeValue> { new TimeValue(FadeMs, TimeUnit.Millisecond) });
        _container.pickingMode = PickingMode.Ignore;

        _title = new Label();
        _title.style.fontSize = 44;
        _title.style.unityFontStyleAndWeight = FontStyle.Bold;
        _title.style.unityTextAlign = TextAnchor.MiddleCenter;
        _title.style.textShadow = new TextShadow { offset = new Vector2(2, 2), blurRadius = 4, color = new Color(0, 0, 0, 0.8f) };
        _title.pickingMode = PickingMode.Ignore;
        _container.Add(_title);

        _subtitle = new Label();
        _subtitle.style.fontSize = 20;
        _subtitle.style.color = new Color(0.92f, 0.92f, 0.92f);
        _subtitle.style.unityTextAlign = TextAnchor.MiddleCenter;
        _subtitle.style.textShadow = new TextShadow { offset = new Vector2(1, 1), blurRadius = 3, color = new Color(0, 0, 0, 0.8f) };
        _subtitle.pickingMode = PickingMode.Ignore;
        _container.Add(_subtitle);

        root.Add(_container);
    }
}
