using System;
using ToastersRinkCompanion.modifiers;
using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.collectibles;

public static class ConfirmationDialog
{
    private static VisualElement _overlay;
    private static Action _pendingConfirm;
    private static float _confirmReadyAt;

    public static bool IsOpen => _overlay != null;

    private static bool IsConfirmReady => Time.realtimeSinceStartup >= _confirmReadyAt;

    // Also reached by Enter (SpawnPuckKeybind), so the delay is enforced here and not
    // only on the button.
    public static void Confirm()
    {
        if (!IsConfirmReady) return;
        var cb = _pendingConfirm;
        Hide();
        cb?.Invoke();
    }

    public static void Show(string title, string message, string confirmText, Color confirmColor, Action onConfirm)
        => Show(title, message, confirmText, confirmColor, onConfirm, null, 0f);

    // body: optional content shown between the message and the buttons.
    // confirmDelaySeconds: the confirm button (and Enter) stays disabled this long,
    // counting down on the button, so a big action cannot be clicked through.
    public static void Show(
        string title,
        string message,
        string confirmText,
        Color confirmColor,
        Action onConfirm,
        VisualElement body,
        float confirmDelaySeconds)
    {
        Hide(); // Clear any existing dialog
        _pendingConfirm = onConfirm;
        _confirmReadyAt = Time.realtimeSinceStartup + Mathf.Max(0f, confirmDelaySeconds);

        var root = ModifierPanelUI.GetPanelRoot();
        if (root == null) return;

        // Overlay
        _overlay = new VisualElement();
        _overlay.style.position = Position.Absolute;
        _overlay.style.top = 0;
        _overlay.style.bottom = 0;
        _overlay.style.left = 0;
        _overlay.style.right = 0;
        _overlay.style.backgroundColor = new StyleColor(new Color(0, 0, 0, 0.6f));
        _overlay.style.justifyContent = Justify.Center;
        _overlay.style.alignItems = Align.Center;

        // Click overlay to cancel
        _overlay.RegisterCallback<ClickEvent>(evt =>
        {
            if (evt.target == _overlay) Hide();
        });

        // Dialog card
        var card = new VisualElement();
        card.style.backgroundColor = new StyleColor(new Color(0.14f, 0.14f, 0.14f));
        card.style.width = Length.Percent(body != null ? 85 : 60);
        card.style.maxWidth = body != null ? 520 : 400;
        card.style.maxHeight = Length.Percent(90);
        card.style.paddingTop = 16;
        card.style.paddingBottom = 16;
        card.style.paddingLeft = 20;
        card.style.paddingRight = 20;
        card.style.borderTopLeftRadius = 6;
        card.style.borderTopRightRadius = 6;
        card.style.borderBottomLeftRadius = 6;
        card.style.borderBottomRightRadius = 6;
        UIHelpers.SetBorder(card, 1, UIHelpers.BorderGray);
        _overlay.Add(card);

        // Title
        var titleLabel = new Label(title);
        titleLabel.style.fontSize = 18;
        titleLabel.style.color = UIHelpers.TextPrimary;
        titleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
        titleLabel.style.marginBottom = 10;
        titleLabel.style.flexShrink = 0;
        card.Add(titleLabel);

        // Message
        var messageLabel = new Label(message);
        messageLabel.style.fontSize = 14;
        messageLabel.style.color = UIHelpers.TextSecondary;
        messageLabel.style.whiteSpace = WhiteSpace.Normal;
        // The card has a maxHeight, so without this the message is squeezed to
        // one line and its wrapped text gets clipped by the body below it.
        messageLabel.style.flexShrink = 0;
        messageLabel.style.marginBottom = body != null ? 10 : 16;
        card.Add(messageLabel);

        if (body != null)
        {
            body.style.marginBottom = 16;
            card.Add(body);
        }

        // Button row
        var buttonRow = new VisualElement();
        buttonRow.style.flexDirection = FlexDirection.Row;
        buttonRow.style.justifyContent = Justify.FlexEnd;
        buttonRow.style.flexShrink = 0;
        card.Add(buttonRow);

        // Cancel button
        var cancelBtn = new Button(() => Hide());
        cancelBtn.text = "Cancel";
        cancelBtn.style.backgroundColor = new StyleColor(UIHelpers.BgButton);
        cancelBtn.style.color = UIHelpers.TextSecondary;
        cancelBtn.style.fontSize = 14;
        cancelBtn.style.paddingTop = 6;
        cancelBtn.style.paddingBottom = 6;
        cancelBtn.style.paddingLeft = 16;
        cancelBtn.style.paddingRight = 16;
        cancelBtn.style.marginLeft = 0;
        cancelBtn.style.marginRight = 8;
        cancelBtn.style.flexShrink = 0;
        cancelBtn.style.whiteSpace = WhiteSpace.NoWrap;
        cancelBtn.style.borderTopLeftRadius = 4;
        cancelBtn.style.borderTopRightRadius = 4;
        cancelBtn.style.borderBottomLeftRadius = 4;
        cancelBtn.style.borderBottomRightRadius = 4;
        UIHelpers.SetBorder(cancelBtn, 1, UIHelpers.BorderGray);
        buttonRow.Add(cancelBtn);

        // Confirm button
        var confirmBtn = new Button(Confirm);
        confirmBtn.text = confirmText;
        confirmBtn.style.backgroundColor = new StyleColor(new Color(confirmColor.r, confirmColor.g, confirmColor.b, 0.2f));
        confirmBtn.style.color = new StyleColor(confirmColor);
        confirmBtn.style.fontSize = 14;
        confirmBtn.style.unityFontStyleAndWeight = FontStyle.Bold;
        confirmBtn.style.paddingTop = 6;
        confirmBtn.style.paddingBottom = 6;
        confirmBtn.style.paddingLeft = 16;
        confirmBtn.style.paddingRight = 16;
        confirmBtn.style.marginLeft = 0;
        confirmBtn.style.marginRight = 0;
        confirmBtn.style.flexShrink = 0;
        confirmBtn.style.whiteSpace = WhiteSpace.NoWrap;
        confirmBtn.style.unityTextAlign = TextAnchor.MiddleCenter;
        // Room for the "(3)" countdown suffix, so the button does not shrink
        // and shift sideways when the countdown ends.
        if (confirmDelaySeconds > 0f)
            confirmBtn.style.minWidth = 110;
        confirmBtn.style.borderTopLeftRadius = 4;
        confirmBtn.style.borderTopRightRadius = 4;
        confirmBtn.style.borderBottomLeftRadius = 4;
        confirmBtn.style.borderBottomRightRadius = 4;
        UIHelpers.SetBorder(confirmBtn, 1, confirmColor);
        buttonRow.Add(confirmBtn);

        if (!IsConfirmReady)
        {
            void UpdateConfirmBtn()
            {
                bool ready = IsConfirmReady;
                float remaining = _confirmReadyAt - Time.realtimeSinceStartup;
                confirmBtn.SetEnabled(ready);
                confirmBtn.text = ready ? confirmText : $"{confirmText} ({Mathf.CeilToInt(remaining)})";
                confirmBtn.style.opacity = ready ? 1f : 0.5f;
            }
            UpdateConfirmBtn();
            confirmBtn.schedule.Execute(UpdateConfirmBtn).Every(100).Until(() => IsConfirmReady && confirmBtn.enabledSelf);
        }

        root.Add(_overlay);

        // Blur whatever element triggered the dialog (Buy/Sell button) so that
        // a subsequent Enter press doesn't re-click it via UIToolkit's nav system,
        // which would re-open the dialog right after we close it.
        var focusController = root.focusController;
        if (focusController?.focusedElement is VisualElement focused)
            focused.Blur();
    }

    public static void Hide()
    {
        _overlay?.RemoveFromHierarchy();
        _overlay = null;
        _pendingConfirm = null;
    }
}
