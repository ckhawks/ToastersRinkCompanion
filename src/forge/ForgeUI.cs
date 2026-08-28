using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

using PuckForge;

namespace ToastersRinkCompanion.forge;

/// <summary>
/// Forge's panels, built with UI Toolkit — the same system ToastersRinkCompanion's F3 menu
/// uses, attached to the same UIManager.RootVisualElement.
///
/// The previous version was IMGUI trying to look like this, which it structurally cannot:
/// IMGUI has no border radius, no flexbox, no hover states and no per-element padding, so
/// every pass got closer without ever arriving. Using the actual system means the panels are
/// not approximations of Companion's look, they are built from the same primitives with the
/// same values.
///
/// Unlike Companion's panel this is NOT modal — there is no dimming overlay and no click
/// blocking, because Forge has to keep clicking the world behind it. The root ignores picking
/// entirely and only the panels themselves take input.
/// </summary>
public static class ForgeUI
{
    // Straight from ToastersRinkCompanion/src/modifiers/UIHelpers.cs.
    public static readonly Color ActiveGreen = new Color(0.3f, 0.8f, 0.4f);
    public static readonly Color AccentBlue = new Color(0.4f, 0.7f, 1f);
    public static readonly Color TextPrimary = Color.white;
    public static readonly Color TextSecondary = new Color(0.5f, 0.5f, 0.5f);
    public static readonly Color BgDark = new Color(0.12f, 0.12f, 0.12f);
    public static readonly Color BgHeader = new Color(0.08f, 0.08f, 0.08f);
    public static readonly Color BgRow = new Color(0.15f, 0.15f, 0.15f);
    // Lighter than Companion's 0.2: these panels sit over a bright rink rather than a dimmed
    // backdrop, and 0.2 buttons on a 0.12 body were barely findable.
    public static readonly Color BgButton = new Color(0.28f, 0.28f, 0.3f);
    public static readonly Color BgButtonHover = new Color(0.4f, 0.4f, 0.44f);
    public static readonly Color BorderGray = new Color(0.35f, 0.35f, 0.35f);
    public static readonly Color AccentBlueHover = new Color(0.55f, 0.8f, 1f);

    /// <summary>
    /// Which buttons are lit, and which are under the pointer.
    ///
    /// Both used to write the background directly and the last writer won — so a button
    /// lit as the active choice went grey again the moment the pointer left it. Hover and
    /// active are not two effects to apply in turn, they are two inputs to one colour, and
    /// the only reliable fix is for one function to decide it.
    /// </summary>
    private static readonly HashSet<VisualElement> activeButtons = new HashSet<VisualElement>();
    private static readonly HashSet<VisualElement> hoveredButtons = new HashSet<VisualElement>();

    /// <summary>Light a button as the current choice, or put it back.</summary>
    public static void SetActive(Button button, bool active)
    {
        if (button == null) return;

        if (activeButtons.Contains(button) == active) return;

        if (active) activeButtons.Add(button);
        else activeButtons.Remove(button);

        RepaintButton(button);
    }

    private static void RepaintButton(Button button)
    {
        bool active = activeButtons.Contains(button);
        bool hovered = hoveredButtons.Contains(button);

        Color background = active
            ? (hovered ? AccentBlueHover : AccentBlue)
            : (hovered ? BgButtonHover : BgButton);

        button.style.backgroundColor = new StyleColor(background);
        button.style.color = new StyleColor(active ? Color.black : TextPrimary);
    }

    /// <summary>Wire a button's hover into the one place that decides its colour.</summary>
    private static void TrackHover(Button button)
    {
        button.RegisterCallback<MouseEnterEvent>(_ =>
        {
            hoveredButtons.Add(button);
            RepaintButton(button);
        });

        button.RegisterCallback<MouseLeaveEvent>(_ =>
        {
            hoveredButtons.Remove(button);
            RepaintButton(button);
        });

        button.RegisterCallback<DetachFromPanelEvent>(_ =>
        {
            hoveredButtons.Remove(button);
            activeButtons.Remove(button);
        });
    }

    /// <summary>True while the pointer is over any Forge panel, so world clicks stand down.</summary>
    public static bool PointerOverUI { get; private set; }

    /// <summary>
    /// Whether a screen position actually lands on a Forge panel, asked rather than remembered.
    ///
    /// PointerOverUI is kept by MouseEnter and MouseLeave, which is fine while the window has
    /// focus and wrong the moment it does not: alt-tabbing away sends a leave, and the click
    /// that brings the window back arrives before any enter — so the first click after
    /// tabbing in went straight past the panel into the world and dropped the selection.
    /// Hit-testing the panel at the moment of the click has no such gap.
    /// </summary>
    public static bool PointerIsOverPanel(Vector2 screenPosition)
    {
        if (root?.panel == null) return false;

        VisualElement picked = root.panel.Pick(ToPanel(screenPosition));

        // The root itself ignores picking, so anything returned from inside it is a panel.
        for (VisualElement element = picked; element != null; element = element.parent)
        {
            if (element == root) return true;
        }
        return false;
    }

    /// <summary>
    /// A mouse position in panel space.
    ///
    /// Input reports the pointer with the origin at the BOTTOM left; UI Toolkit puts it at
    /// the top left, and ScreenToPanel does not reconcile the two — it converts scale and
    /// offset only. Handing it a raw mouse position gets the horizontal axis right and the
    /// vertical mirrored, which is what drew the selection box growing the wrong way and
    /// what made the panel hit test answer for the opposite end of the screen.
    /// </summary>
    private static Vector2 ToPanel(Vector2 screenPosition)
    {
        var flipped = new Vector2(screenPosition.x, Screen.height - screenPosition.y);
        return RuntimePanelUtils.ScreenToPanel(root.panel, flipped);
    }

    private static VisualElement root;
    private static readonly List<VisualElement> panels = new List<VisualElement>();

    private static VisualElement selectionBox;
    private static bool selectionBoxVisible;

    /// <summary>
    /// The rubber-band rectangle for a box select.
    ///
    /// Drawn as a UI element rather than in the world, because that is what it is: a region
    /// of the screen, not a region of the rink. Coordinates come in as screen positions and
    /// go through ScreenToPanel, which handles both the y flip and whatever scaling the
    /// panel settings apply.
    /// </summary>
    public static void ShowSelectionBox(bool visible, Vector2 screenA, Vector2 screenB)
    {
        if (root?.panel == null) return;

        if (selectionBox == null)
        {
            selectionBox = new VisualElement { name = "ForgeSelectionBox" };
            selectionBox.style.position = Position.Absolute;

            // Never takes a click. It exists only while the button is already down, and
            // catching the release would end the box on itself.
            selectionBox.pickingMode = PickingMode.Ignore;
            selectionBox.style.backgroundColor = new StyleColor(new Color(0.35f, 0.95f, 1f, 0.12f));
            Border(selectionBox, 1, new Color(0.35f, 0.95f, 1f, 0.9f));
            selectionBox.style.display = DisplayStyle.None;

            root.Add(selectionBox);
        }

        if (!visible)
        {
            if (!selectionBoxVisible) return;

            selectionBoxVisible = false;
            selectionBox.style.display = DisplayStyle.None;
            return;
        }

        Vector2 a = ToPanel(screenA);
        Vector2 b = ToPanel(screenB);

        selectionBox.style.left = Mathf.Min(a.x, b.x);
        selectionBox.style.top = Mathf.Min(a.y, b.y);
        selectionBox.style.width = Mathf.Abs(a.x - b.x);
        selectionBox.style.height = Mathf.Abs(a.y - b.y);

        if (selectionBoxVisible) return;

        selectionBoxVisible = true;
        selectionBox.style.display = DisplayStyle.Flex;
    }

    // =========
    //  Lifetime
    // =========

    /// <summary>Attach to the game's UI root. Returns false until UIManager exists.</summary>
    public static bool TryAttach()
    {
        if (root != null) return true;

        VisualElement gameRoot = MonoBehaviourSingleton<UIManager>.Instance?.RootVisualElement;
        if (gameRoot == null) return false;

        root = new VisualElement { name = "ForgeRoot" };
        root.style.position = Position.Absolute;
        root.style.left = 0;
        root.style.top = 0;
        root.style.right = 0;
        root.style.bottom = 0;

        // The root must never eat a click: Forge is aiming at the world through it. Only the
        // panels added to it take input, and they opt back in individually.
        root.pickingMode = PickingMode.Ignore;
        root.style.display = DisplayStyle.None;

        gameRoot.Add(root);
        return true;
    }

    public static void SetVisible(bool visible)
    {
        if (root == null) return;

        root.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        if (!visible) PointerOverUI = false;
    }

    public static void Detach()
    {
        if (root == null) return;

        root.RemoveFromHierarchy();
        root = null;
        selectionBox = null;
        selectionBoxVisible = false;
        panels.Clear();
        activeButtons.Clear();
        hoveredButtons.Clear();
        PointerOverUI = false;
    }

    // =========
    //  Building blocks
    // =========

    /// <summary>
    /// A floating panel: rounded near-black body, dark header strip, bold title. Anchored by
    /// explicit edges rather than layout, since these sit at screen corners.
    /// </summary>
    public static VisualElement Panel(string title, float? left, float? top, float? right, float? bottom, float width) =>
        Panel(title, left, top, right, bottom, width, out _);

    /// <summary>
    /// The out parameter matters: a ScrollView now sits between the panel and its body, so
    /// body.parent is the scroll view rather than the panel. Positioning helpers that walked
    /// up one level were styling the scroll view — which is why the spawn menu ignored its
    /// anchor, the properties panel gained padding it was never given, and its Delete button
    /// fell off the bottom.
    /// </summary>
    public static VisualElement Panel(string title, float? left, float? top, float? right, float? bottom, float width, out VisualElement panelOut)
    {
        panelOut = null;
        if (root == null) return null;

        var panel = new VisualElement { name = $"Forge{title}" };
        panel.style.position = Position.Absolute;
        panel.style.width = width;

        if (left.HasValue) panel.style.left = left.Value;
        if (top.HasValue) panel.style.top = top.Value;
        if (right.HasValue) panel.style.right = right.Value;
        if (bottom.HasValue) panel.style.bottom = bottom.Value;

        panel.style.backgroundColor = new StyleColor(new Color(BgDark.r, BgDark.g, BgDark.b, 0.97f));
        Radius(panel, 8);
        Border(panel, 1, new Color(0f, 0f, 0f, 0.5f));
        panel.style.overflow = Overflow.Hidden;
        panel.style.flexDirection = FlexDirection.Column;

        // Panels take input; the root does not. Tracking enter and leave is what stops a
        // click on a button from also raycasting into the world and dropping the selection.
        panel.pickingMode = PickingMode.Position;
        panel.RegisterCallback<MouseEnterEvent>(_ => PointerOverUI = true);
        panel.RegisterCallback<MouseLeaveEvent>(_ => PointerOverUI = false);

        var header = new VisualElement();
        header.style.flexDirection = FlexDirection.Row;
        header.style.alignItems = Align.Center;
        header.style.paddingLeft = 14;
        header.style.paddingRight = 12;
        header.style.paddingTop = 8;
        header.style.paddingBottom = 8;
        header.style.backgroundColor = new StyleColor(BgHeader);

        var titleLabel = new Label(title);
        titleLabel.style.fontSize = 15;
        titleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
        titleLabel.style.color = new StyleColor(TextPrimary);
        header.Add(titleLabel);
        panel.Add(header);

        // Capped and scrollable. Nine axis rows plus swatches is taller than a screen once
        // the panel is centred, and content past the edge is not just unreadable — it is
        // unclickable, which is how the colour controls went missing.
        panel.style.maxHeight = new StyleLength(new Length(80, LengthUnit.Percent));

        var scroll = new ScrollView(ScrollViewMode.Vertical);
        scroll.style.flexGrow = 1f;
        scroll.style.paddingTop = 0;
        scroll.style.paddingBottom = 0;
        scroll.contentContainer.style.paddingTop = 0;
        scroll.contentContainer.style.paddingBottom = 0;

        // Vertical mode alone does not stop a horizontal bar appearing: the mode picks which
        // scrollers may show, and content one pixel wider than the viewport still triggers
        // one. The content is pinned to the panel width instead, so rows wrap or clip rather
        // than pushing the panel sideways.
        scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
        scroll.contentContainer.style.width = new StyleLength(new Length(100, LengthUnit.Percent));
        scroll.contentContainer.style.maxWidth = new StyleLength(new Length(100, LengthUnit.Percent));
        panel.Add(scroll);

        var body = new VisualElement { name = "Body" };
        body.style.overflow = Overflow.Hidden;
        body.style.paddingLeft = 14;
        body.style.paddingRight = 14;
        body.style.paddingTop = 10;
        body.style.paddingBottom = 12;
        scroll.Add(body);

        root.Add(panel);
        panels.Add(panel);

        panelOut = panel;
        return body;
    }

    /// <summary>Vertically centred against the right edge, height driven by its content.</summary>
    public static VisualElement PanelCentredRight(string title, float margin, float width) =>
        PanelCentredRight(title, margin, width, out _);

    /// <summary>
    /// Centred by a full-height flex column rather than by offsetting the panel itself.
    ///
    /// The previous version put the panel at top 50% and translated it back up by -50% of
    /// its own size. That reads correctly and does not work: a percentage translate resolves
    /// against the containing block, not the element, so the panel got half the SCREEN
    /// subtracted or nothing at all — which is why it hung from the middle of the screen and
    /// grew downward. A column pinned top to bottom with justifyContent Center has no such
    /// ambiguity, and it re-centres on its own as the panel grows and shrinks with the
    /// selection.
    /// </summary>
    public static VisualElement PanelCentredRight(string title, float margin, float width, out VisualElement panelOut)
    {
        panelOut = null;

        VisualElement body = Panel(title, null, null, null, null, width, out VisualElement panel);
        if (panel == null) return body;

        var column = new VisualElement { name = panel.name + "Centre" };
        column.style.position = Position.Absolute;
        column.style.top = 0;
        column.style.bottom = 0;
        column.style.right = margin;
        column.style.width = width;
        column.style.flexDirection = FlexDirection.Column;
        column.style.justifyContent = Justify.Center;

        // The column spans the whole screen height; only the panel inside it may take a
        // click, or the right-hand strip of the world would stop being selectable.
        column.pickingMode = PickingMode.Ignore;

        panel.RemoveFromHierarchy();
        panel.style.position = Position.Relative;
        column.Add(panel);

        root.Add(column);

        panelOut = panel;
        return body;
    }

    /// <summary>Centred against the bottom edge.</summary>
    public static VisualElement PanelBottomCentre(string title, float margin, float width) =>
        PanelBottomCentre(title, margin, width, out _);

    public static VisualElement PanelBottomCentre(string title, float margin, float width, out VisualElement panelOut)
    {
        VisualElement body = Panel(title, null, null, null, margin, width, out panelOut);
        if (panelOut == null) return body;

        panelOut.style.left = new StyleLength(new Length(50, LengthUnit.Percent));
        panelOut.style.translate = new StyleTranslate(new Translate(new Length(-50, LengthUnit.Percent), 0));

        return body;
    }

    public static Label Header(VisualElement parent, string text)
    {
        var label = new Label(text);
        label.style.fontSize = 12;
        label.style.unityFontStyleAndWeight = FontStyle.Bold;
        label.style.color = new StyleColor(AccentBlue);
        label.style.marginTop = 8;
        label.style.marginBottom = 4;
        parent.Add(label);
        return label;
    }

    public static Label Text(VisualElement parent, string text, bool muted = false)
    {
        var label = new Label(text);
        label.style.fontSize = muted ? 12 : 13;
        label.style.color = new StyleColor(muted ? TextSecondary : TextPrimary);
        label.style.whiteSpace = WhiteSpace.Normal;
        parent.Add(label);
        return label;
    }

    public static VisualElement Row(VisualElement parent)
    {
        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;
        row.style.marginTop = 3;
        parent.Add(row);
        return row;
    }

    public static Button Action(VisualElement parent, string text, Action onClick, float width = 0f)
    {
        var button = new Button(onClick) { text = text };
        button.style.fontSize = 13;
        button.style.height = 26;
        button.style.backgroundColor = new StyleColor(BgButton);
        button.style.color = new StyleColor(TextPrimary);
        button.style.marginLeft = 0;
        button.style.marginRight = 4;
        button.style.marginTop = 0;
        button.style.marginBottom = 0;
        button.style.paddingLeft = 8;
        button.style.paddingRight = 8;
        button.style.flexGrow = width > 0f ? 0f : 1f;
        if (width > 0f) button.style.width = width;

        // Square and borderless, background only, centred text — the TRC F3 button. A border
        // plus a radius reads as a web control; the suite's look is flat blocks.
        Radius(button, 0);
        Border(button, 0, Color.clear);
        button.style.unityTextAlign = TextAnchor.MiddleCenter;

        TrackHover(button);

        parent.Add(button);
        return button;
    }

    /// <summary>A labelled number box that only reports when committed.</summary>
    public static FloatField Number(VisualElement parent, string label, float value, Action<float> onCommit)
    {
        var wrapper = new VisualElement();
        wrapper.style.flexDirection = FlexDirection.Row;
        wrapper.style.alignItems = Align.Center;
        wrapper.style.flexGrow = 1f;
        wrapper.style.marginRight = 4;

        var caption = new Label(label);
        caption.style.fontSize = 12;
        caption.style.color = new StyleColor(TextSecondary);
        caption.style.width = 14;
        wrapper.Add(caption);

        var field = new FloatField { value = value };
        field.style.flexGrow = 1f;
        field.style.marginLeft = 0;
        field.style.marginRight = 0;
        field.style.fontSize = 13;

        // UI Toolkit's FloatField already commits on Enter and on blur rather than per
        // keystroke, which is the behaviour the IMGUI version had to hand-build.
        field.RegisterValueChangedCallback(evt => onCommit(evt.newValue));

        var input = field.Q(className: "unity-base-text-field__input");
        if (input != null)
        {
            input.style.backgroundColor = new StyleColor(BgRow);
            input.style.color = new StyleColor(TextPrimary);
            input.style.paddingLeft = 6;
            input.style.paddingRight = 4;
            Border(input, 1, BorderGray);
            Radius(input, 0);
        }

        wrapper.Add(field);
        parent.Add(wrapper);
        return field;
    }

    public static Slider Slide(VisualElement parent, string label, float min, float max, float value, Action<float> onChange)
    {
        var row = Row(parent);

        var caption = new Label(label);
        caption.style.fontSize = 12;
        caption.style.color = new StyleColor(TextSecondary);
        caption.style.width = 48;
        row.Add(caption);

        var slider = new Slider(min, max) { value = value };
        slider.style.flexGrow = 1f;
        slider.style.marginRight = 4;

        // Explicit height. A Slider in a row with alignItems Center and no height of its own
        // collapses to zero and renders as empty space — which is exactly what the colour
        // sliders were doing.
        slider.style.height = 18;
        slider.RegisterValueChangedCallback(evt => onChange(evt.newValue));

        slider.RegisterCallback<AttachToPanelEvent>(_ => StyleSlider(slider));

        row.Add(slider);
        return slider;
    }

    /// <summary>
    /// One axis of a vector: a label, a slider and a number box that stay in step.
    ///
    /// Both controls for every axis, rather than a slider for the coarse case and buttons for
    /// the fine one. Dragging is how you find a value and typing is how you set it exactly,
    /// and a level editor needs both on the same row.
    /// </summary>
    public class AxisControl
    {
        public Slider Slider;
        public FloatField Field;

        /// <summary>
        /// Ignore incoming values for a moment after the user moves this control.
        ///
        /// Focus alone is not enough of a guard. These are pushed a live value every frame,
        /// and a drag competing with a per-frame write loses in whichever frames focus has
        /// not settled — which is why a slider moved quickly left its number box behind. A
        /// short lockout means the drag owns the control until it is plainly finished.
        /// </summary>
        private float suppressUntil;

        public void Touch() => suppressUntil = Time.unscaledTime + 0.4f;

        /// <summary>Push a live value in without firing the change callbacks back at the server.</summary>
        public void Set(float value)
        {
            if (Time.unscaledTime < suppressUntil) return;

            value = Mathf.Round(value * 100f) / 100f;

            if (Slider != null && !HasFocus(Slider) && !Mathf.Approximately(Slider.value, value))
                Slider.SetValueWithoutNotify(value);

            if (Field != null && !HasFocus(Field) && !Mathf.Approximately(Field.value, value))
                Field.SetValueWithoutNotify(value);
        }

        private static bool HasFocus(VisualElement element) =>
            element.panel?.focusController?.focusedElement == element;
    }

    public static AxisControl Axis(VisualElement parent, string label, float min, float max, float value, Action<float> onChange) =>
        Axis(parent, label, min, max, value, onChange, 14f);

    /// <param name="labelWidth">
    /// Wide enough for the caption. "X" needs 14px; anything that has to say what it
    /// actually controls needs considerably more, and a single-letter column silently
    /// clipping "Coverage" down to "C" is worse than no label at all.
    /// </param>
    public static AxisControl Axis(VisualElement parent, string label, float min, float max, float value, Action<float> onChange, float labelWidth)
    {
        var control = new AxisControl();

        VisualElement row = Row(parent);

        var caption = new Label(label);
        caption.style.fontSize = 12;
        caption.style.color = new StyleColor(TextSecondary);
        caption.style.width = labelWidth;
        caption.style.flexShrink = 0;
        caption.style.overflow = Overflow.Hidden;
        row.Add(caption);

        control.Slider = new Slider(min, max) { value = value };
        control.Slider.style.flexGrow = 1f;
        control.Slider.style.height = 18;
        control.Slider.style.marginLeft = 0;
        control.Slider.style.marginRight = 6;

        control.Field = new FloatField { value = Mathf.Round(value * 100f) / 100f };
        control.Field.style.width = 62;
        control.Field.style.marginLeft = 0;
        control.Field.style.marginRight = 0;
        control.Field.style.fontSize = 13;

        // Each control mirrors the other without notifying, so moving one does not bounce
        // back through the other and send the edit twice.
        control.Slider.RegisterValueChangedCallback(evt =>
        {
            control.Touch();
            control.Field.SetValueWithoutNotify(Mathf.Round(evt.newValue * 100f) / 100f);
            onChange(evt.newValue);
        });

        control.Field.RegisterValueChangedCallback(evt =>
        {
            control.Touch();
            control.Slider.SetValueWithoutNotify(Mathf.Clamp(evt.newValue, min, max));
            onChange(evt.newValue);
        });

        control.Slider.RegisterCallback<AttachToPanelEvent>(_ => StyleSlider(control.Slider));

        var input = control.Field.Q(className: "unity-base-text-field__input");
        if (input != null)
        {
            input.style.backgroundColor = new StyleColor(BgRow);
            input.style.color = new StyleColor(TextPrimary);
            input.style.paddingLeft = 6;
            Border(input, 1, BorderGray);
            Radius(input, 0);
        }

        row.Add(control.Slider);
        row.Add(control.Field);
        return control;
    }

    private const float SliderHeight = 18f;
    private const float DraggerHeight = 14f;
    private const float TrackHeight = 4f;

    /// <summary>
    /// Give a slider its knob and rail, and put them on the same centre line.
    ///
    /// Unity positions both absolutely at top 50% with a negative margin-top of half their
    /// DEFAULT size. Change the heights and leave the margins alone — which is what the
    /// previous version did — and each one sits low by half the difference, so the knob rode
    /// several pixels under the rail it was supposed to be on. Setting both explicitly is
    /// the whole fix, and doing it in one place is why there is no second slider styling
    /// path left to drift.
    /// </summary>
    private static void StyleSlider(Slider slider)
    {
        var input = slider.Q(className: "unity-base-slider__input");
        if (input != null)
        {
            input.style.height = SliderHeight;
            input.style.justifyContent = Justify.Center;
        }

        var dragger = slider.Q("unity-dragger");
        if (dragger != null)
        {
            // White, not the near-black row colour — a dark knob on a dark track is
            // invisible, which is most of why these sliders read as broken.
            dragger.style.backgroundColor = new StyleColor(new Color(0.92f, 0.92f, 0.94f));
            dragger.style.width = 10;
            dragger.style.height = DraggerHeight;
            dragger.style.top = new StyleLength(new Length(50, LengthUnit.Percent));
            dragger.style.marginTop = -DraggerHeight / 2f;
            dragger.style.marginBottom = 0;
            Border(dragger, 0, Color.clear);
            Radius(dragger, 2);
        }

        var tracker = slider.Q("unity-tracker");
        if (tracker != null)
        {
            tracker.style.backgroundColor = new StyleColor(new Color(0.25f, 0.25f, 0.25f));
            tracker.style.height = TrackHeight;
            tracker.style.top = new StyleLength(new Length(50, LengthUnit.Percent));
            tracker.style.marginTop = -TrackHeight / 2f;
            tracker.style.marginBottom = 0;
            Border(tracker, 0, Color.clear);
            Radius(tracker, 0);
        }
    }

    /// <summary>
    /// An axis row whose change only fires when the drag ENDS.
    ///
    /// For anything that answers back — the systems sliders each produce a chat line — a
    /// continuous callback means one message per frame while dragging. The live value still
    /// shows in the number box, so it does not feel unresponsive; only the commit waits.
    /// </summary>
    public static AxisControl AxisDeferred(VisualElement parent, string label, float min, float max, float value, Action<float> onCommit) =>
        AxisDeferred(parent, label, min, max, value, onCommit, 14f);

    public static AxisControl AxisDeferred(VisualElement parent, string label, float min, float max, float value, Action<float> onCommit, float labelWidth)
    {
        float pending = value;

        AxisControl control = Axis(parent, label, min, max, value, v => pending = v, labelWidth);

        control.Slider.RegisterCallback<PointerUpEvent>(_ => onCommit(pending));
        control.Slider.RegisterCallback<MouseCaptureOutEvent>(_ => onCommit(pending));
        control.Field.RegisterValueChangedCallback(evt => onCommit(evt.newValue));

        return control;
    }

    /// <summary>
    /// A labelled checkbox, built from a bordered square rather than a Unity Toggle.
    ///
    /// Toggle draws its tick as a background IMAGE on the checkmark element, and the theme
    /// swaps the whole element's appearance when checked — so styling the box gave an empty
    /// square when off and a bare dot with no box when on, which is exactly what it looked
    /// like. A square that fills with the accent colour is two lines of styling and cannot
    /// be undone by a theme.
    /// </summary>
    public class CheckControl
    {
        public VisualElement Root;
        public VisualElement Box;
        public bool Value;

        private bool applied;
        private bool hasApplied;

        /// <summary>Show a value without reporting it back — for pushing server state in.</summary>
        public void Set(bool value)
        {
            Value = value;
            if (Box == null) return;

            // Only on a change. These are pushed every frame, and a style write is not free
            // even when the value is identical — see the note on ForgePanel.SetDisplay.
            if (hasApplied && applied == value) return;

            applied = value;
            hasApplied = true;
            Box.style.backgroundColor = new StyleColor(value ? AccentBlue : BgRow);
        }
    }

    public static CheckControl Check(VisualElement parent, string label, bool value, Action<bool> onChange)
    {
        var control = new CheckControl();

        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;
        row.style.marginRight = 14;
        row.style.paddingTop = 3;
        row.style.paddingBottom = 3;
        row.pickingMode = PickingMode.Position;

        var box = new VisualElement();
        box.style.width = 14;
        box.style.height = 14;
        box.style.marginRight = 6;
        box.style.flexShrink = 0;
        Border(box, 1, BorderGray);

        // The box and the label are both inert, so a click anywhere on the row reaches the
        // row itself — a 14px target is a fiddly thing to ask anyone to hit.
        box.pickingMode = PickingMode.Ignore;
        row.Add(box);

        var text = new Label(label);
        text.style.fontSize = 12;
        text.style.color = new StyleColor(TextPrimary);
        text.pickingMode = PickingMode.Ignore;
        row.Add(text);

        control.Root = row;
        control.Box = box;
        control.Set(value);

        row.RegisterCallback<ClickEvent>(_ =>
        {
            control.Set(!control.Value);
            onChange?.Invoke(control.Value);
        });

        parent.Add(row);
        return control;
    }

    /// <summary>
    /// A row in a list: a label that takes the space, and buttons that do not.
    ///
    /// Returns the row so the caller adds whatever actions it wants, and the label so it can
    /// be rewritten in place — a list that rebuilds its rows every frame loses hover and
    /// makes clicking a moving target.
    /// </summary>
    public static VisualElement ListRow(VisualElement parent, string text, out Label label)
    {
        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;
        row.style.marginTop = 2;
        row.style.paddingLeft = 6;
        row.style.paddingTop = 2;
        row.style.paddingBottom = 2;
        row.style.backgroundColor = new StyleColor(BgRow);

        label = new Label(text);
        label.style.fontSize = 12;
        label.style.color = new StyleColor(TextPrimary);
        label.style.flexGrow = 1f;
        label.style.overflow = Overflow.Hidden;
        row.Add(label);

        parent.Add(row);
        return row;
    }

    /// <summary>
    /// A single-line text box.
    ///
    /// Its own helper rather than a styled FloatField, because saving needs a NAME and
    /// naming is the one thing in Forge that cannot be done with a slider or a button.
    ///
    /// NOT called Text. There is already a Text(parent, string, bool muted = false) that
    /// draws a label, and an overload taking exactly (parent, string) would quietly win
    /// every two-argument call — turning labels into editable boxes wherever somebody left
    /// the default off.
    /// </summary>
    public static TextField TextInput(VisualElement parent, string placeholder)
    {
        var field = new TextField { value = string.Empty };
        field.style.flexGrow = 1f;
        field.style.marginLeft = 0;
        field.style.marginRight = 4;
        field.style.fontSize = 13;

        var input = field.Q(className: "unity-base-text-field__input");
        if (input != null)
        {
            input.style.backgroundColor = new StyleColor(BgRow);
            input.style.color = new StyleColor(TextPrimary);
            input.style.paddingLeft = 6;
            Border(input, 1, BorderGray);
            Radius(input, 0);
        }

        var hint = new Label(placeholder);
        hint.style.fontSize = 11;
        hint.style.color = new StyleColor(TextSecondary);
        parent.Add(hint);

        parent.Add(field);
        return field;
    }

    /// <summary>A flat colour square, for the swatch grid.</summary>
    /// <summary>
    /// A centred modal panel with a dimming backdrop, for the systems menu.
    ///
    /// Unlike the corner panels this one DOES block clicks — it is a menu you are in rather
    /// than a readout you glance at, and a stray click behind it while reading would move
    /// something you could not see.
    /// </summary>
    public static VisualElement Modal(string title, float width, Action onClose, out VisualElement backdrop)
    {
        backdrop = null;
        if (root == null) return null;

        backdrop = new VisualElement { name = $"Forge{title}Backdrop" };
        backdrop.style.position = Position.Absolute;
        backdrop.style.left = 0;
        backdrop.style.top = 0;
        backdrop.style.right = 0;
        backdrop.style.bottom = 0;
        backdrop.style.alignItems = Align.Center;
        backdrop.style.justifyContent = Justify.Center;
        backdrop.style.backgroundColor = new StyleColor(new Color(0f, 0f, 0f, 0.5f));
        backdrop.pickingMode = PickingMode.Position;

        backdrop.RegisterCallback<MouseEnterEvent>(_ => PointerOverUI = true);
        backdrop.RegisterCallback<MouseLeaveEvent>(_ => PointerOverUI = false);

        // Clicking the dimmed area closes. Guarded on the target, or a click anywhere inside
        // the panel would bubble up and close it too.
        VisualElement captured = backdrop;
        backdrop.RegisterCallback<ClickEvent>(evt =>
        {
            if (evt.target == captured) onClose?.Invoke();
        });

        var panel = new VisualElement();
        panel.style.width = width;
        panel.style.maxHeight = new StyleLength(new Length(76, LengthUnit.Percent));
        panel.style.backgroundColor = new StyleColor(new Color(BgDark.r, BgDark.g, BgDark.b, 0.97f));
        Radius(panel, 8);
        panel.style.overflow = Overflow.Hidden;
        panel.style.flexDirection = FlexDirection.Column;

        var header = new VisualElement();
        header.style.flexDirection = FlexDirection.Row;
        header.style.alignItems = Align.Center;
        header.style.paddingLeft = 16;
        header.style.paddingRight = 12;
        header.style.paddingTop = 10;
        header.style.paddingBottom = 10;
        header.style.backgroundColor = new StyleColor(BgHeader);

        var titleLabel = new Label(title);
        titleLabel.style.fontSize = 20;
        titleLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
        titleLabel.style.color = new StyleColor(TextPrimary);
        titleLabel.style.flexGrow = 1f;
        header.Add(titleLabel);
        header.Add(CloseButton(onClose));
        panel.Add(header);

        var body = new VisualElement();
        body.style.paddingLeft = 16;
        body.style.paddingRight = 16;
        body.style.paddingTop = 12;
        body.style.paddingBottom = 16;
        panel.Add(body);

        backdrop.Add(panel);
        root.Add(backdrop);
        return body;
    }

    private static Button CloseButton(Action onClose)
    {
        var close = new Button(() => onClose?.Invoke()) { text = "X" };
        close.style.width = 28;
        close.style.height = 26;
        close.style.fontSize = 13;
        close.style.marginLeft = 0;
        close.style.marginRight = 0;
        close.style.marginTop = 0;
        close.style.marginBottom = 0;
        close.style.paddingLeft = 0;
        close.style.paddingRight = 0;
        close.style.backgroundColor = new StyleColor(new Color(0.25f, 0.25f, 0.25f));
        close.style.color = new StyleColor(TextPrimary);
        close.style.unityTextAlign = TextAnchor.MiddleCenter;
        Radius(close, 0);
        Border(close, 0, Color.clear);

        close.RegisterCallback<MouseEnterEvent>(_ => close.style.backgroundColor = new StyleColor(new Color(0.7f, 0.2f, 0.2f)));
        close.RegisterCallback<MouseLeaveEvent>(_ => close.style.backgroundColor = new StyleColor(new Color(0.25f, 0.25f, 0.25f)));

        return close;
    }

    /// <summary>
    /// A slim bar of menu buttons along the bottom edge, each labelled with its key.
    ///
    /// Forge has more panels than anyone can be expected to guess at, and a hint list in the
    /// corner is read once and forgotten. A bar you can click is both the discovery mechanism
    /// and the shortcut reminder.
    /// </summary>
    public static VisualElement MenuBar(float bottom)
    {
        if (root == null) return null;

        var bar = new VisualElement { name = "ForgeMenuBar" };
        bar.style.position = Position.Absolute;

        // Flush to the bottom edge, so it reads as a task bar rather than a floating pill.
        bar.style.bottom = 0;
        bar.style.left = new StyleLength(new Length(50, LengthUnit.Percent));
        bar.style.translate = new StyleTranslate(new Translate(new Length(-50, LengthUnit.Percent), 0));
        bar.style.flexDirection = FlexDirection.Row;
        bar.style.alignItems = Align.Center;
        bar.style.paddingLeft = 6;
        bar.style.paddingRight = 6;
        bar.style.paddingTop = 6;
        bar.style.paddingBottom = 6;
        bar.style.backgroundColor = new StyleColor(new Color(BgDark.r, BgDark.g, BgDark.b, 0.97f));

        // Only the top corners: the bottom two would round away from a screen edge they are
        // flush against.
        bar.style.borderTopLeftRadius = 8;
        bar.style.borderTopRightRadius = 8;
        bar.style.borderBottomLeftRadius = 0;
        bar.style.borderBottomRightRadius = 0;

        bar.pickingMode = PickingMode.Position;
        bar.RegisterCallback<MouseEnterEvent>(_ => PointerOverUI = true);
        bar.RegisterCallback<MouseLeaveEvent>(_ => PointerOverUI = false);

        root.Add(bar);
        panels.Add(bar);
        return bar;
    }

    /// <summary>A menu-bar entry: label and key together, so the shortcut teaches itself.</summary>
    public static Button BarButton(VisualElement bar, string text, string key, Action onClick)
    {
        var button = new Button(onClick) { text = string.IsNullOrEmpty(key) ? text : $"{text}   {key}" };
        button.style.fontSize = 13;
        button.style.height = 30;
        button.style.minWidth = 112;
        button.style.marginLeft = 2;
        button.style.marginRight = 2;
        button.style.marginTop = 0;
        button.style.marginBottom = 0;
        button.style.backgroundColor = new StyleColor(BgButton);
        button.style.color = new StyleColor(TextPrimary);
        button.style.unityTextAlign = TextAnchor.MiddleCenter;
        Radius(button, 0);
        Border(button, 0, Color.clear);

        TrackHover(button);

        bar.Add(button);
        return button;
    }

    /// <summary>
    /// Three sliders driving one colour, for the shades a swatch row cannot reach.
    ///
    /// Built on Axis rather than its own slider code. The hand-rolled version had no explicit
    /// height and collapsed to nothing — the reported "empty space to the right of R/G/B" —
    /// while the axis rows beside it rendered fine, because only those had been fixed. Using
    /// the one control that works means there is no second place for this to regress.
    /// </summary>
    public static void ColorSliders(VisualElement parent, Func<Color> read, Action<Color> write)
    {
        Color start = read();

        // 0-255, the numbers anyone reading a colour off a picker or a hex code already has.
        // Unity's 0-1 floats are the engine's business, not the panel's, and typing 0.62 to
        // mean 158 is a conversion nobody should be doing in their head.
        AxisControl r = Axis(parent, "R", 0f, 255f, start.r * 255f, v => Write(read, write, 0, v / 255f));
        AxisControl g = Axis(parent, "G", 0f, 255f, start.g * 255f, v => Write(read, write, 1, v / 255f));
        AxisControl b = Axis(parent, "B", 0f, 255f, start.b * 255f, v => Write(read, write, 2, v / 255f));

        ColorControls = new[] { r, g, b };
    }

    /// <summary>The RGB rows, so the panel can push a live colour back into them.</summary>
    public static AxisControl[] ColorControls { get; private set; }

    private static void Write(Func<Color> read, Action<Color> write, int channel, float value)
    {
        Color color = read();
        color[channel] = Mathf.Clamp01(value);
        write(color);
    }

    public static Button Swatch(VisualElement parent, Color color, Action onClick)
    {
        var button = new Button(onClick) { text = string.Empty };
        button.style.width = 30;
        button.style.height = 24;
        button.style.marginLeft = 0;
        button.style.marginRight = 4;
        button.style.marginTop = 2;
        button.style.marginBottom = 2;
        button.style.backgroundColor = new StyleColor(color);
        Radius(button, 0);
        Border(button, 0, Color.clear);

        // Hover is a white rim, not a change of size. Growing on hover re-runs layout for
        // the whole row, which moves its neighbours under the cursor and starts a cascade of
        // enter and leave events — audible as the hover sound firing over and over.
        button.RegisterCallback<MouseEnterEvent>(_ => Border(button, 1, Color.white));
        button.RegisterCallback<MouseLeaveEvent>(_ => Border(button, 0, Color.clear));

        parent.Add(button);
        return button;
    }

    public static void Separator(VisualElement parent)
    {
        var line = new VisualElement();
        line.style.height = 1;
        line.style.marginTop = 8;
        line.style.marginBottom = 4;
        line.style.backgroundColor = new StyleColor(new Color(0.3f, 0.3f, 0.3f, 0.5f));
        parent.Add(line);
    }

    // =========
    //  Helpers
    // =========

    public static void Border(VisualElement element, float width, Color color)
    {
        element.style.borderTopWidth = width;
        element.style.borderBottomWidth = width;
        element.style.borderLeftWidth = width;
        element.style.borderRightWidth = width;
        element.style.borderTopColor = new StyleColor(color);
        element.style.borderBottomColor = new StyleColor(color);
        element.style.borderLeftColor = new StyleColor(color);
        element.style.borderRightColor = new StyleColor(color);
    }

    public static void Radius(VisualElement element, float radius)
    {
        element.style.borderTopLeftRadius = radius;
        element.style.borderTopRightRadius = radius;
        element.style.borderBottomLeftRadius = radius;
        element.style.borderBottomRightRadius = radius;
    }
}
