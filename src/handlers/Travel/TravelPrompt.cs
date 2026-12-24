using System;
using ToastersRinkCompanion.compat;
using ToastersRinkCompanion.modifiers;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// "Join this server?" over normal play, for /hub. Join stays disabled for a moment so a key already
/// held can't click through; Enter joins once it's ready, Escape or a click outside stays.
/// </summary>
public static class TravelPrompt
{
    private const float ArmSeconds = 1.2f;
    private static readonly Color Purple = new(0.62f, 0.32f, 1f);

    private static VisualElement _root;
    private static Button _join;
    private static Action _onJoin;
    private static float _readyAt;
    private static int _hideFrame = -1;

    public static bool IsVisible => _root != null;

    public static bool ShouldBlockPauseAction() => IsVisible || _hideFrame == Time.frameCount;

    public static void Show(string title, string message, string joinText, Action onJoin)
    {
        Hide();
        var ui = GameSingleton<UIManager>.Instance?.RootVisualElement;
        if (ui == null) return;

        _onJoin = onJoin;
        _readyAt = Time.unscaledTime + ArmSeconds;

        _root = new VisualElement { name = "TRC_TravelPrompt" };
        _root.style.position = Position.Absolute;
        _root.style.left = 0;
        _root.style.right = 0;
        _root.style.top = 0;
        _root.style.bottom = 0;
        _root.style.backgroundColor = new Color(0, 0, 0, 0.55f);
        _root.style.alignItems = Align.Center;
        _root.style.justifyContent = Justify.Center;
        _root.RegisterCallback<ClickEvent>(e =>
        {
            if (e.target == _root) Hide();
        });

        var card = new VisualElement();
        card.style.backgroundColor = new Color(0.12f, 0.11f, 0.15f, 0.97f);
        card.style.width = 420;
        card.style.paddingTop = 18;
        card.style.paddingBottom = 18;
        card.style.paddingLeft = 22;
        card.style.paddingRight = 22;
        card.style.borderTopLeftRadius = 8;
        card.style.borderTopRightRadius = 8;
        card.style.borderBottomLeftRadius = 8;
        card.style.borderBottomRightRadius = 8;
        UIHelpers.SetBorder(card, 1, Purple);
        _root.Add(card);

        var titleLabel = new Label(title);
        titleLabel.style.fontSize = 20;
        titleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
        titleLabel.style.color = UIHelpers.TextPrimary;
        titleLabel.style.marginBottom = 8;
        card.Add(titleLabel);

        var body = new Label(message);
        body.style.fontSize = 15;
        body.style.whiteSpace = WhiteSpace.Normal;
        body.style.color = new Color(0.82f, 0.82f, 0.86f);
        body.style.marginBottom = 16;
        card.Add(body);

        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.justifyContent = Justify.FlexEnd;
        card.Add(row);

        var stay = MakeButton("Stay here", UIHelpers.BgButton);
        stay.clicked += Hide;
        row.Add(stay);

        _join = MakeButton(joinText, Purple);
        _join.style.marginLeft = 10;
        _join.clicked += Join;
        row.Add(_join);

        ui.Add(_root);
        ModInputCapture.Acquire(typeof(TravelPrompt));
        TravelRunner.Ensure();
        Refresh();
    }

    public static void Hide()
    {
        if (_root == null) return;
        _root.RemoveFromHierarchy();
        _root = null;
        _join = null;
        _onJoin = null;
        _hideFrame = Time.frameCount;
        ModInputCapture.Release(typeof(TravelPrompt));
    }

    /// <summary>Called every frame by TravelRunner.</summary>
    public static void Tick()
    {
        if (_root == null) return;
        Refresh();

        var keyboard = Keyboard.current;
        if (keyboard == null) return;
        if (keyboard.escapeKey.wasPressedThisFrame) Hide();
        else if (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame) Join();
    }

    private static bool Ready => Time.unscaledTime >= _readyAt;

    private static void Refresh()
    {
        if (_join == null) return;
        _join.SetEnabled(Ready);
        _join.style.opacity = Ready ? 1f : 0.5f;
    }

    private static void Join()
    {
        if (!Ready) return;
        var run = _onJoin;
        Hide();
        run?.Invoke();
    }

    private static Button MakeButton(string text, Color color)
    {
        var button = new Button { text = text };
        button.style.fontSize = 15;
        button.style.paddingTop = 7;
        button.style.paddingBottom = 7;
        button.style.paddingLeft = 16;
        button.style.paddingRight = 16;
        button.style.color = UIHelpers.TextPrimary;
        button.style.backgroundColor = color;
        button.style.borderTopLeftRadius = 5;
        button.style.borderTopRightRadius = 5;
        button.style.borderBottomLeftRadius = 5;
        button.style.borderBottomRightRadius = 5;
        UIHelpers.SetBorder(button, 0, color);
        return button;
    }

    public static void Teardown()
    {
        Hide();
    }
}
