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
/// A ring cut into wedges, one per item, each with a live render of the item (your own stick, skin and
/// all; see EquipmentPreviews). The wedge you point at gets a white outline, slides out a little and
/// its item swings; the middle shows it large with its name. What you hold lights up from the wedge's
/// inner edge. Empty hands is a dotted, see-through wedge with a hand in it: putting away, not a thing.
///
/// The cursor is freed while it is open (like any game menu), so you coast rather than skate. The
/// pick goes by the direction of the cursor from the middle of the screen, where the cursor starts,
/// so it works the same at any resolution or UI scale. Picking sends the request at once; the wheel
/// then flashes the wedge and shrinks toward it with input already back.
/// </summary>
public static class EquipmentWheel
{
    private const float Size = 440f;
    private const float Outer = 218f;
    private const float Inner = 120f;
    private const float Gap = 4f;
    private const float Push = 5f;
    private const float SlotWidth = 92f;
    private const float SlotHeight = 60f;
    private const float MiddleWidth = 190f;
    private const float MiddleHeight = 96f;

    private const float OpenSeconds = 0.3f;
    private const float FlashSeconds = 0.1f;
    private const float PickCloseSeconds = 0.3f;
    private const float CancelCloseSeconds = 0.12f;

    /// <summary>Cursor distance from the middle, at 1080p, before anything counts as pointed at.</summary>
    private const float DeadZone = 28f;

    private static readonly Color WedgeFill = new(50f / 255f, 50f / 255f, 50f / 255f, 0.75f);
    private static readonly Color WedgeHover = new(84f / 255f, 88f / 255f, 96f / 255f, 0.82f);
    private static readonly Color HandsFill = new(20f / 255f, 20f / 255f, 22f / 255f, 0.22f);
    private static readonly Color HandsHover = new(60f / 255f, 62f / 255f, 68f / 255f, 0.55f);
    private static readonly Color DashColor = new(1f, 1f, 1f, 0.38f);
    private static readonly Color HandColor = new(0.83f, 0.84f, 0.87f, 1f);

    private sealed class Wedge
    {
        public string Item;
        public VisualElement Drawer;
        public VisualElement Light;
        public VisualElement Slot;
        public float Push;
        public bool Hovered;
        public bool Held;
        public bool Flash;
    }

    private static VisualElement _root;
    private static VisualElement _wheel;
    private static VisualElement _middle;
    private static VisualElement _middleRender;
    private static VisualElement _middleHand;
    private static Label _middleName;
    private static Label _middleHeld;
    private static readonly List<Wedge> _wedges = new();
    private static readonly List<string> _items = new();
    private static EquipmentPreviews _previews;
    private static int _hovered = -1;
    private static int _shownHovered = -2;
    private static float _swapAt;
    private static bool _visible;
    private static float _openT;
    private static bool _closing;
    private static float _closeT;
    private static int _closePick = -1;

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
                Close(-1);
            }
            else
            {
                UpdateHover();

                var mouse = Mouse.current;
                bool clicked = mouse != null && mouse.leftButton.wasPressedThisFrame;
                bool released = action == null || !action.IsPressed();
                if (clicked || released)
                {
                    int pick = _hovered;
                    Close(pick);
                    if (pick >= 0 && _items[pick] != Equipment.LocalItem) Equipment.Request(_items[pick]);
                }
            }
            Animate();
            return;
        }

        if (_root != null) Animate();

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
        Destroy();

        // Stick first, empty hands last, the rest in between as owned.
        _items.Clear();
        _items.Add(Equipment.Stick);
        foreach (var item in Equipment.Owned)
            if (item != Equipment.Stick && item != Equipment.Hands) _items.Add(item);
        foreach (var item in Equipment.Owned)
            if (item == Equipment.Hands) _items.Add(item);

        float scale = Mathf.Max(1f, Screen.height / 1080f);
        _previews = new EquipmentPreviews(
            _items,
            new Vector2Int(Mathf.RoundToInt(SlotWidth * 2f * scale), Mathf.RoundToInt(SlotHeight * 2f * scale)),
            new Vector2Int(Mathf.RoundToInt(MiddleWidth * 2f * scale), Mathf.RoundToInt(MiddleHeight * 2f * scale)));

        Build(ui);
        _visible = true;
        _openT = 0f;
        _closing = false;
        _hovered = -1;
        _shownHovered = -2;
        ModInputCapture.Acquire(typeof(EquipmentWheel));

        // The cursor comes back wherever it was last freed; start it in the middle.
        Mouse.current?.WarpCursorPosition(new Vector2(Screen.width * 0.5f, Screen.height * 0.5f));
    }

    /// <summary>Hands input back now and lets the wheel animate out. pick is a wedge, or -1 to cancel.</summary>
    private static void Close(int pick)
    {
        if (!_visible) return;
        _visible = false;
        ModInputCapture.Release(typeof(EquipmentWheel));
        _closing = true;
        _closeT = 0f;
        _closePick = pick;
        _hovered = pick;
    }

    public static void Hide()
    {
        if (_visible)
        {
            _visible = false;
            ModInputCapture.Release(typeof(EquipmentWheel));
        }
        Destroy();
    }

    public static void Teardown()
    {
        Hide();
    }

    private static void Destroy()
    {
        _root?.RemoveFromHierarchy();
        _root = null;
        _wheel = null;
        _middle = null;
        _wedges.Clear();
        _previews?.Dispose();
        _previews = null;
        _closing = false;
        _hovered = -1;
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
        _hovered = hovered;
    }

    // ------------------------------------------------------------------ animation

    private static float Ease(float t)
    {
        t = Mathf.Clamp01(t);
        return 1f - (1f - t) * (1f - t) * (1f - t);
    }

    private static void Animate()
    {
        if (_root == null || _wheel == null) return;
        float dt = Time.unscaledDeltaTime;
        float now = Time.unscaledTime;
        _openT += dt;

        float scale = 1f;
        float alpha = 1f;
        Vector2 shift = Vector2.zero;
        bool flashing = false;
        if (_closing)
        {
            _closeT += dt;
            if (_closePick >= 0)
            {
                flashing = _closeT < FlashSeconds;
                float k = Ease((_closeT - FlashSeconds) / (PickCloseSeconds - FlashSeconds));
                scale = 1f - 0.16f * k;
                alpha = 1f - k;
                shift = Direction(_closePick) * 24f * k;
                if (_closeT >= PickCloseSeconds)
                {
                    Destroy();
                    return;
                }
            }
            else
            {
                float k = Ease(_closeT / CancelCloseSeconds);
                scale = 1f - 0.06f * k;
                alpha = 1f - k;
                if (_closeT >= CancelCloseSeconds)
                {
                    Destroy();
                    return;
                }
            }
        }
        else
        {
            float k = Ease(_openT / OpenSeconds);
            scale = 0.9f + 0.1f * k;
            alpha = k;
        }
        _wheel.style.scale = new Scale(new Vector3(scale, scale, 1f));
        _wheel.style.translate = new Translate(shift.x, shift.y);
        _wheel.style.opacity = alpha;

        string held = Equipment.LocalItem;
        for (int i = 0; i < _wedges.Count; i++)
        {
            var w = _wedges[i];
            bool hovered = i == _hovered;
            bool isHeld = w.Item == held;
            bool flash = flashing && i == _closePick;
            if (hovered != w.Hovered || isHeld != w.Held || flash != w.Flash)
            {
                w.Hovered = hovered;
                w.Held = isHeld;
                w.Flash = flash;
                w.Drawer.MarkDirtyRepaint();
                w.Light.MarkDirtyRepaint();
            }

            w.Push = Mathf.MoveTowards(w.Push, hovered ? Push : 0f, dt * Push / 0.12f);
            var push = Direction(i) * w.Push;
            w.Drawer.style.translate = new Translate(push.x, push.y);
            float s = hovered ? 1.06f : 1f;
            w.Slot.style.translate = new Translate(push.x, push.y);
            w.Slot.style.scale = new Scale(new Vector3(s, s, 1f));
            float fade = _closing ? 1f : Ease((_openT - i * 0.03f) / 0.14f);
            w.Drawer.style.opacity = fade;
            w.Slot.style.opacity = fade;
        }

        UpdateMiddle(now, held);
        _previews?.Update(_hovered, now);
    }

    private static void UpdateMiddle(float now, string held)
    {
        if (_hovered != _shownHovered)
        {
            _shownHovered = _hovered;
            _swapAt = now;
            if (_hovered >= 0)
            {
                string item = _items[_hovered];
                bool render = _previews != null && _previews.HasRender(_hovered);
                _middleRender.style.display = render ? DisplayStyle.Flex : DisplayStyle.None;
                _middleHand.style.display = item == Equipment.Hands ? DisplayStyle.Flex : DisplayStyle.None;
                _middleName.text = Equipment.DisplayName(item).ToUpperInvariant();
            }
        }
        if (_hovered < 0)
        {
            _middle.style.opacity = 0f;
            return;
        }
        float k = Ease((now - _swapAt) / 0.16f);
        _middle.style.opacity = k;
        _middle.style.translate = new Translate(0f, (1f - k) * 6f);
        _middleHeld.style.display = _items[_hovered] == held ? DisplayStyle.Flex : DisplayStyle.None;
    }

    /// <summary>Slice i's direction in UI space (y down).</summary>
    private static Vector2 Direction(int i)
    {
        float a = i * Mathf.PI * 2f / _items.Count;
        return new Vector2(Mathf.Sin(a), -Mathf.Cos(a));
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

        _wheel = new VisualElement { pickingMode = PickingMode.Ignore };
        _wheel.style.width = Size;
        _wheel.style.height = Size;
        _wheel.style.opacity = 0f;
        _root.Add(_wheel);

        float mid = Size * 0.5f;
        float slotRadius = (Outer + Inner) * 0.5f;
        for (int i = 0; i < _items.Count; i++)
        {
            var w = new Wedge { Item = _items[i] };
            int index = i;

            w.Drawer = new VisualElement { pickingMode = PickingMode.Ignore };
            w.Drawer.style.position = Position.Absolute;
            w.Drawer.style.left = 0;
            w.Drawer.style.top = 0;
            w.Drawer.style.width = Size;
            w.Drawer.style.height = Size;
            w.Drawer.generateVisualContent += ctx => DrawWedge(ctx.painter2D, index, _wedges[index]);
            // A child draws after its parent, so the light always lands on top of the wedge's fill.
            w.Light = new VisualElement { pickingMode = PickingMode.Ignore };
            w.Light.style.position = Position.Absolute;
            w.Light.style.left = 0;
            w.Light.style.top = 0;
            w.Light.style.width = Size;
            w.Light.style.height = Size;
            w.Light.generateVisualContent += ctx =>
            {
                if (_wedges[index].Held) DrawHeldLight(ctx, index);
            };
            w.Drawer.Add(w.Light);
            _wheel.Add(w.Drawer);

            var dir = Direction(i);
            w.Slot = new VisualElement { pickingMode = PickingMode.Ignore };
            w.Slot.style.position = Position.Absolute;
            w.Slot.style.width = SlotWidth;
            w.Slot.style.height = SlotHeight;
            w.Slot.style.left = mid + dir.x * slotRadius - SlotWidth * 0.5f;
            w.Slot.style.top = mid + dir.y * slotRadius - SlotHeight * 0.5f;
            w.Slot.style.alignItems = Align.Center;
            w.Slot.style.justifyContent = Justify.Center;

            var texture = _previews?.SlotTexture(i);
            if (w.Item == Equipment.Hands)
            {
                var hand = HandIcon(40f);
                hand.style.opacity = 0.6f;
                w.Slot.Add(hand);
            }
            else if (texture != null)
            {
                var image = new VisualElement { pickingMode = PickingMode.Ignore };
                image.style.width = SlotWidth;
                image.style.height = SlotHeight;
                image.style.backgroundImage = Background.FromRenderTexture((RenderTexture)texture);
                w.Slot.Add(image);
            }
            else
            {
                w.Slot.Add(HudKeys.Text(Equipment.DisplayName(w.Item).ToUpperInvariant(), 14));
            }
            _wheel.Add(w.Slot);
            _wedges.Add(w);
        }

        // The middle: the hovered item large, its name, and HOLDING when it's what you hold.
        _middle = new VisualElement { pickingMode = PickingMode.Ignore };
        _middle.style.position = Position.Absolute;
        _middle.style.left = mid - MiddleWidth * 0.5f;
        _middle.style.width = MiddleWidth;
        _middle.style.top = mid - (MiddleHeight + 40f) * 0.5f;
        _middle.style.alignItems = Align.Center;
        _middle.style.opacity = 0f;

        var picture = new VisualElement { pickingMode = PickingMode.Ignore };
        picture.style.width = MiddleWidth;
        picture.style.height = MiddleHeight;
        picture.style.alignItems = Align.Center;
        picture.style.justifyContent = Justify.Center;
        _middleRender = new VisualElement { pickingMode = PickingMode.Ignore };
        _middleRender.style.position = Position.Absolute;
        _middleRender.style.left = 0;
        _middleRender.style.top = 0;
        _middleRender.style.width = MiddleWidth;
        _middleRender.style.height = MiddleHeight;
        if (_previews != null) _middleRender.style.backgroundImage = Background.FromRenderTexture((RenderTexture)_previews.MiddleTexture);
        picture.Add(_middleRender);
        _middleHand = HandIcon(50f);
        _middleHand.style.display = DisplayStyle.None;
        picture.Add(_middleHand);
        _middle.Add(picture);

        _middleName = HudKeys.Text("", 20);
        _middleName.style.marginTop = 4;
        _middle.Add(_middleName);
        _middleHeld = HudKeys.Text("HOLDING", 11);
        _middleHeld.style.color = new Color(1f, 1f, 1f, 0.75f);
        _middleHeld.style.letterSpacing = 1f;
        _middle.Add(_middleHeld);
        _wheel.Add(_middle);

        ui.Add(_root);
    }

    // ------------------------------------------------------------------ drawing

    private static void DrawWedge(Painter2D p, int i, Wedge w)
    {
        int n = _items.Count;
        float slice = Mathf.PI * 2f / n;
        float a0 = (i - 0.5f) * slice;
        float a1 = (i + 0.5f) * slice;
        bool hands = w.Item == Equipment.Hands;

        var body = Sector(a0, a1, Outer, Inner);
        Color fill = hands ? (w.Hovered ? HandsHover : HandsFill) : (w.Hovered ? WedgeHover : WedgeFill);
        if (w.Flash) fill = new Color(1f, 1f, 1f, 0.95f);
        FillPolygon(p, body, fill);

        // What you hold: light washing out from the inner edge, and a line along it.
        if (w.Held)
        {
            float gi = Gap * 0.5f / Inner;
            StrokeLine(p, Arc(a0 + gi, a1 - gi, Inner + 2f, 24), Color.white, 3f, false);
        }

        if (w.Hovered && !w.Flash)
            StrokeLine(p, body, Color.white, 2f, true);
        else if (hands)
            Dashed(p, body, DashColor, 1.5f, 6f, 5f);
    }

    /// <summary>
    /// What you hold: light fading out from the wedge's inner edge. One strip of triangles with the
    /// alpha set per vertex, so the GPU blends it smoothly (stacked shapes showed steps).
    /// </summary>
    private static void DrawHeldLight(MeshGenerationContext ctx, int i)
    {
        const int steps = 32;
        const float startAlpha = 0.22f;
        float slice = Mathf.PI * 2f / _items.Count;
        float a0 = (i - 0.5f) * slice;
        float a1 = (i + 0.5f) * slice;
        float reach = Inner + (Outer - Inner) * 0.45f;
        float gi = Gap * 0.5f / Inner;
        float go = Gap * 0.5f / reach;
        var inner = Arc(a0 + gi, a1 - gi, Inner, steps);
        var outer = Arc(a0 + go, a1 - go, reach, steps);

        var mesh = ctx.Allocate((steps + 1) * 2, steps * 6);
        var on = (Color32)new Color(1f, 1f, 1f, startAlpha);
        var off = (Color32)new Color(1f, 1f, 1f, 0f);
        for (int k = 0; k <= steps; k++)
        {
            mesh.SetNextVertex(new Vertex { position = new Vector3(inner[k].x, inner[k].y, Vertex.nearZ), tint = on });
            mesh.SetNextVertex(new Vertex { position = new Vector3(outer[k].x, outer[k].y, Vertex.nearZ), tint = off });
        }
        for (int k = 0; k < steps; k++)
        {
            ushort a = (ushort)(k * 2);
            mesh.SetNextIndex(a);
            mesh.SetNextIndex((ushort)(a + 1));
            mesh.SetNextIndex((ushort)(a + 2));
            mesh.SetNextIndex((ushort)(a + 1));
            mesh.SetNextIndex((ushort)(a + 3));
            mesh.SetNextIndex((ushort)(a + 2));
        }
    }

    /// <summary>A ring sector's outline (clockwise angles from straight up), with half the gap trimmed off each side.</summary>
    private static List<Vector2> Sector(float a0, float a1, float outer, float inner)
    {
        float go = Gap * 0.5f / outer;
        float gi = Gap * 0.5f / inner;
        var points = Arc(a0 + go, a1 - go, outer, 24);
        var back = Arc(a0 + gi, a1 - gi, inner, 16);
        back.Reverse();
        points.AddRange(back);
        return points;
    }

    private static List<Vector2> Arc(float a0, float a1, float radius, int steps)
    {
        float mid = Size * 0.5f;
        var list = new List<Vector2>(steps + 1);
        for (int s = 0; s <= steps; s++)
        {
            float a = Mathf.Lerp(a0, a1, s / (float)steps);
            list.Add(new Vector2(mid + Mathf.Sin(a) * radius, mid - Mathf.Cos(a) * radius));
        }
        return list;
    }

    private static void FillPolygon(Painter2D p, List<Vector2> points, Color color)
    {
        p.fillColor = color;
        p.BeginPath();
        p.MoveTo(points[0]);
        for (int k = 1; k < points.Count; k++) p.LineTo(points[k]);
        p.ClosePath();
        p.Fill();
    }

    private static void StrokeLine(Painter2D p, List<Vector2> points, Color color, float width, bool closed)
    {
        p.strokeColor = color;
        p.lineWidth = width;
        p.lineJoin = LineJoin.Round;
        p.lineCap = LineCap.Round;
        p.BeginPath();
        p.MoveTo(points[0]);
        for (int k = 1; k < points.Count; k++) p.LineTo(points[k]);
        if (closed) p.ClosePath();
        p.Stroke();
    }

    /// <summary>Dashes around a closed outline.</summary>
    private static void Dashed(Painter2D p, List<Vector2> points, Color color, float width, float dash, float gap)
    {
        p.strokeColor = color;
        p.lineWidth = width;
        p.lineCap = LineCap.Butt;
        float period = dash + gap;
        float travelled = 0f;
        int count = points.Count;
        for (int k = 0; k < count; k++)
        {
            Vector2 a = points[k];
            Vector2 b = points[(k + 1) % count];
            float len = Vector2.Distance(a, b);
            float pos = 0f;
            while (pos < len)
            {
                float phase = (travelled + pos) % period;
                float step = Mathf.Min(len - pos, phase < dash ? dash - phase : period - phase);
                if (phase < dash)
                {
                    p.BeginPath();
                    p.MoveTo(Vector2.Lerp(a, b, pos / len));
                    p.LineTo(Vector2.Lerp(a, b, (pos + step) / len));
                    p.Stroke();
                }
                pos += Mathf.Max(step, 0.01f);
            }
            travelled += len;
        }
    }

    /// <summary>The open hand icon (icons/hand.png).</summary>
    private static VisualElement HandIcon(float size)
    {
        return HudKeys.IconElement("hand", size, HandColor);
    }
}
