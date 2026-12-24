using System.Collections.Generic;
using ToastersRinkCompanion.compat;
using ToastersRinkCompanion.modifiers;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers.equipment;

/// <summary>
/// The equipment wheel. Hold the wheel bind (G by default) to open it, point the mouse toward an
/// item and let go to equip it; a click picks too, and Escape or letting go in the middle cancels.
/// Everyone owns the stick and empty hands, so it opens for anyone while equipment is on.
///
/// The cursor is freed while it is open (like any game menu), so you coast rather than skate. The
/// pick goes by the direction of the cursor from the middle of the screen, where the cursor starts,
/// so it works the same at any resolution or UI scale.
/// </summary>
public static class EquipmentWheel
{
    private const float WheelSize = 340f;
    private const float SliceRadius = 112f;
    private const float SliceWidth = 120f;
    private const float SliceHeight = 46f;

    /// <summary>Cursor distance from the middle, at 1080p, before anything counts as pointed at.</summary>
    private const float DeadZone = 28f;

    private static readonly Color WheelBg = new(0.08f, 0.08f, 0.08f, 0.72f);
    private static readonly Color SliceBg = new(0.14f, 0.14f, 0.14f, 0.92f);
    private static readonly Color SliceHover = new(0.24f, 0.24f, 0.24f, 0.97f);

    private static VisualElement _root;
    private static Label _centre;
    private static readonly List<VisualElement> _slices = new();
    private static readonly List<string> _items = new();
    private static int _hovered = -1;
    private static bool _visible;

    public static bool IsVisible => _visible;

    /// <summary>Called every frame by the equipment runner.</summary>
    public static void Tick()
    {
        var action = Plugin.equipWheelAction;

        if (_visible)
        {
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            {
                Hide();
                return;
            }

            UpdateHover();

            var mouse = Mouse.current;
            bool clicked = mouse != null && mouse.leftButton.wasPressedThisFrame;
            bool released = action == null || !action.IsPressed();
            if (clicked || released)
            {
                int pick = _hovered;
                Hide();
                if (pick >= 0 && _items[pick] != Equipment.LocalItem) Equipment.Request(_items[pick]);
            }

            return;
        }

        if (action == null || !action.WasPressedThisFrame()) return;
        if (!Equipment.FeatureEnabled || Equipment.Owned.Count < 2) return;
        if (!MessagingHandler.connectedToToastersRink) return;
        if (ChatCompat.IsChatFocused || ModifierPanelUI.IsVisible) return;
        if (GlobalStateManager.UIState.IsMouseRequired) return;

        Show();
    }

    private static void Show()
    {
        var ui = GameSingleton<UIManager>.Instance?.RootVisualElement;
        if (ui == null) return;

        _items.Clear();
        _items.AddRange(Equipment.Owned);
        Build(ui);
        _visible = true;
        ModInputCapture.Acquire(typeof(EquipmentWheel));

        // The cursor comes back wherever it was last freed; start it in the middle.
        Mouse.current?.WarpCursorPosition(new Vector2(Screen.width * 0.5f, Screen.height * 0.5f));
    }

    public static void Hide()
    {
        _root?.RemoveFromHierarchy();
        _root = null;
        _centre = null;
        _slices.Clear();
        _hovered = -1;

        if (!_visible) return;
        _visible = false;
        ModInputCapture.Release(typeof(EquipmentWheel));
    }

    public static void Teardown()
    {
        Hide();
    }

    /// <summary>Slice i's direction: the first straight up, the rest clockwise.</summary>
    private static float SliceAngle(int i)
    {
        return Mathf.PI * 0.5f - i * Mathf.PI * 2f / _items.Count;
    }

    private static void UpdateHover()
    {
        var mouse = Mouse.current;
        if (mouse == null) return;

        // Screen space, y up, like the slice angles.
        Vector2 offset = mouse.position.ReadValue() - new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        float deadZone = DeadZone * Screen.height / 1080f;

        int hovered = -1;
        if (offset.magnitude > deadZone)
        {
            float angle = Mathf.Atan2(offset.y, offset.x);
            float best = float.MaxValue;
            for (int i = 0; i < _items.Count; i++)
            {
                float diff = Mathf.Abs(Mathf.DeltaAngle(angle * Mathf.Rad2Deg, SliceAngle(i) * Mathf.Rad2Deg));
                if (diff < best)
                {
                    best = diff;
                    hovered = i;
                }
            }
        }

        if (hovered == _hovered) return;
        _hovered = hovered;

        string held = Equipment.LocalItem;
        for (int i = 0; i < _slices.Count; i++)
        {
            bool on = i == _hovered;
            _slices[i].style.backgroundColor = on ? SliceHover : SliceBg;
            if (_items[i] != held) UIHelpers.SetBorder(_slices[i], on ? 2f : 1f, on ? UIHelpers.AccentBlue : UIHelpers.BorderDark);
        }

        if (_centre != null) _centre.text = _hovered >= 0 ? Equipment.DisplayName(_items[_hovered]) : "";
    }

    // ------------------------------------------------------------------ build

    private static void Build(VisualElement ui)
    {
        _root = new VisualElement { name = "TRC_EquipmentWheel", pickingMode = PickingMode.Ignore };
        _root.style.position = Position.Absolute;
        _root.style.left = 0;
        _root.style.right = 0;
        _root.style.top = 0;
        _root.style.bottom = 0;
        _root.style.alignItems = Align.Center;
        _root.style.justifyContent = Justify.Center;

        var wheel = new VisualElement { pickingMode = PickingMode.Ignore };
        wheel.style.width = WheelSize;
        wheel.style.height = WheelSize;
        wheel.style.backgroundColor = WheelBg;
        SetRadius(wheel, WheelSize * 0.5f);
        _root.Add(wheel);

        _centre = new Label("") { pickingMode = PickingMode.Ignore };
        _centre.style.position = Position.Absolute;
        _centre.style.left = 0;
        _centre.style.right = 0;
        _centre.style.top = WheelSize * 0.5f - 14f;
        _centre.style.fontSize = 18;
        _centre.style.unityFontStyleAndWeight = FontStyle.Bold;
        _centre.style.color = UIHelpers.TextPrimary;
        _centre.style.unityTextAlign = TextAnchor.MiddleCenter;
        wheel.Add(_centre);

        string held = Equipment.LocalItem;
        float middle = WheelSize * 0.5f;
        for (int i = 0; i < _items.Count; i++)
        {
            float angle = SliceAngle(i);
            var slice = new VisualElement { pickingMode = PickingMode.Ignore };
            slice.style.position = Position.Absolute;
            slice.style.width = SliceWidth;
            slice.style.height = SliceHeight;
            slice.style.left = middle + SliceRadius * Mathf.Cos(angle) - SliceWidth * 0.5f;
            slice.style.top = middle - SliceRadius * Mathf.Sin(angle) - SliceHeight * 0.5f;
            slice.style.backgroundColor = SliceBg;
            slice.style.alignItems = Align.Center;
            slice.style.justifyContent = Justify.Center;
            SetRadius(slice, 6f);

            bool equipped = _items[i] == held;
            UIHelpers.SetBorder(slice, equipped ? 2f : 1f, equipped ? UIHelpers.ActiveGreen : UIHelpers.BorderDark);

            var label = new Label(Equipment.DisplayName(_items[i])) { pickingMode = PickingMode.Ignore };
            label.style.fontSize = 16;
            label.style.color = UIHelpers.TextPrimary;
            label.style.unityTextAlign = TextAnchor.MiddleCenter;
            slice.Add(label);

            wheel.Add(slice);
            _slices.Add(slice);
        }

        ui.Add(_root);
    }

    private static void SetRadius(VisualElement element, float radius)
    {
        element.style.borderTopLeftRadius = radius;
        element.style.borderTopRightRadius = radius;
        element.style.borderBottomLeftRadius = radius;
        element.style.borderBottomRightRadius = radius;
    }
}
