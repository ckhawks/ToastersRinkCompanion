using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Small HUD pieces in the game's own style: the dark chip panel, outline keycaps that show the
/// player's own bind (a drawn mouse for mouse buttons, the game's key name for everything else), and
/// the few icons the hints use. Everything ignores picking, so none of it eats clicks.
/// </summary>
public static class HudKeys
{
    /// <summary>The game's blue (its progress segments use the same).</summary>
    public static readonly Color Blue = new(0.369f, 0.596f, 0.851f);

    public static readonly Color Ink = new(1f, 1f, 1f, 0.94f);
    private static readonly Color Edge = new(1f, 1f, 1f, 0.88f);

    public enum MouseButton
    {
        None,
        Left,
        Right,
        Middle,
        Side,
    }

    /// <summary>The mouse button an action is bound to, or None for keys and modifier combos.</summary>
    public static MouseButton MouseOf(InputAction action)
    {
        if (action == null) return MouseButton.None;
        // The game binds through a modifier composite even with no modifier set, so count every
        // filled-in path: one mouse path and nothing else is a plain mouse button.
        string path = null;
        foreach (var b in action.bindings)
        {
            if (b.isComposite || string.IsNullOrEmpty(b.effectivePath)) continue;
            if (path != null) return MouseButton.None;
            path = b.effectivePath;
        }
        if (path == null || !path.StartsWith("<Mouse>", StringComparison.OrdinalIgnoreCase)) return MouseButton.None;
        if (path.EndsWith("/rightButton", StringComparison.OrdinalIgnoreCase)) return MouseButton.Right;
        if (path.EndsWith("/leftButton", StringComparison.OrdinalIgnoreCase)) return MouseButton.Left;
        if (path.EndsWith("/middleButton", StringComparison.OrdinalIgnoreCase)) return MouseButton.Middle;
        if (path.EndsWith("/backButton", StringComparison.OrdinalIgnoreCase)) return MouseButton.Side;
        if (path.EndsWith("/forwardButton", StringComparison.OrdinalIgnoreCase)) return MouseButton.Side;
        return MouseButton.None;
    }

    /// <summary>The game's own name for an action's bind (upper case, as its settings show it).</summary>
    public static string KeyText(InputAction action, string fallback)
    {
        try
        {
            string s = action != null ? InputManager.GetKeyBindDisplayString(action) : null;
            return string.IsNullOrEmpty(s) ? fallback : s;
        }
        catch
        {
            return fallback;
        }
    }

    private static readonly System.Collections.Generic.Dictionary<string, Texture2D> _icons = new();

    /// <summary>
    /// An embedded icon (src/handlers/Visuals/icons/name.png, white, from the .svg beside it), loaded
    /// once. Null if missing.
    /// </summary>
    public static Texture2D Icon(string name)
    {
        if (_icons.TryGetValue(name, out var cached) && cached != null) return cached;
        string resource = $"ToastersRinkCompanion.icons.{name}.png";
        using var stream = typeof(HudKeys).Assembly.GetManifestResourceStream(resource);
        if (stream == null)
        {
            Plugin.LogError($"HudKeys: missing embedded icon {resource}");
            return null;
        }
        using var buffer = new System.IO.MemoryStream();
        stream.CopyTo(buffer);
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = $"TRC_{name}" };
        if (!tex.LoadImage(buffer.ToArray()))
        {
            UnityEngine.Object.Destroy(tex);
            return null;
        }
        _icons[name] = tex;
        return tex;
    }

    /// <summary>An element showing an embedded icon, tinted.</summary>
    public static VisualElement IconElement(string name, float size, Color tint)
    {
        var el = new VisualElement { pickingMode = PickingMode.Ignore };
        el.style.width = size;
        el.style.height = size;
        el.style.flexShrink = 0;
        var tex = Icon(name);
        if (tex != null) el.style.backgroundImage = tex;
        el.style.unityBackgroundImageTintColor = tint;
        return el;
    }

    /// <summary>The dark, square chip the hints sit in.</summary>
    public static VisualElement Panel()
    {
        var el = new VisualElement { pickingMode = PickingMode.Ignore };
        el.style.flexDirection = FlexDirection.Row;
        el.style.alignItems = Align.Center;
        el.style.backgroundColor = new Color(0f, 0f, 0f, 0.6f);
        el.style.paddingLeft = 10;
        el.style.paddingRight = 10;
        el.style.paddingTop = 5;
        el.style.paddingBottom = 5;
        return el;
    }

    public static Label Text(string text, float size)
    {
        var l = new Label(text) { pickingMode = PickingMode.Ignore };
        l.style.fontSize = size;
        l.style.color = Ink;
        l.style.unityFontStyleAndWeight = FontStyle.Bold;
        l.style.marginLeft = 0;
        l.style.marginRight = 0;
        l.style.marginTop = 0;
        l.style.marginBottom = 0;
        l.style.paddingLeft = 0;
        l.style.paddingRight = 0;
        l.style.paddingTop = 0;
        l.style.paddingBottom = 0;
        return l;
    }

    /// <summary>A gap between row children.</summary>
    public static VisualElement Gap(float width)
    {
        var el = new VisualElement { pickingMode = PickingMode.Ignore };
        el.style.width = width;
        el.style.flexShrink = 0;
        return el;
    }

    /// <summary>A padlock in the game's blue.</summary>
    public static VisualElement Lock(float size)
    {
        var el = new VisualElement { pickingMode = PickingMode.Ignore };
        el.style.width = size;
        el.style.height = size;
        el.style.flexShrink = 0;
        el.generateVisualContent += ctx =>
        {
            var p = ctx.painter2D;
            float s = el.contentRect.width / 12f;
            Vector2 P(float x, float y) => new(x * s, y * s);
            p.fillColor = Blue;
            p.strokeColor = Blue;
            p.lineWidth = 1.4f * s;
            p.BeginPath();
            p.MoveTo(P(3.8f, 5.4f));
            p.LineTo(P(3.8f, 3.8f));
            p.Arc(P(6f, 3.8f), 2.2f * s, Angle.Degrees(180f), Angle.Degrees(360f));
            p.LineTo(P(8.2f, 5.4f));
            p.Stroke();
            p.BeginPath();
            p.MoveTo(P(2f, 5.2f));
            p.LineTo(P(10f, 5.2f));
            p.LineTo(P(10f, 11.2f));
            p.LineTo(P(2f, 11.2f));
            p.ClosePath();
            p.Fill();
        };
        return el;
    }

    /// <summary>
    /// A mouse outline on a 10x15 grid with one part filled: a button, or the wheel in wheelColor.
    /// </summary>
    public static void DrawMouse(Painter2D p, float s, Vector2 origin, MouseButton button, Color ink, Color? wheelColor = null)
    {
        Vector2 P(float x, float y) => origin + new Vector2(x * s, y * s);
        p.strokeColor = ink;
        p.fillColor = ink;
        p.lineWidth = 1.3f * s;

        p.BeginPath();
        p.MoveTo(P(0.7f, 5f));
        p.Arc(P(5f, 5f), 4.3f * s, Angle.Degrees(180f), Angle.Degrees(360f));
        p.LineTo(P(9.3f, 10f));
        p.Arc(P(5f, 10f), 4.3f * s, Angle.Degrees(0f), Angle.Degrees(180f));
        p.ClosePath();
        p.Stroke();

        switch (button)
        {
            case MouseButton.Right:
                p.BeginPath();
                p.MoveTo(P(5f, 0.7f));
                p.Arc(P(5f, 5f), 4.3f * s, Angle.Degrees(270f), Angle.Degrees(360f));
                p.LineTo(P(9.3f, 6.3f));
                p.LineTo(P(5f, 6.3f));
                p.ClosePath();
                p.Fill();
                break;
            case MouseButton.Left:
                p.BeginPath();
                p.MoveTo(P(5f, 0.7f));
                p.Arc(P(5f, 5f), 4.3f * s, Angle.Degrees(270f), Angle.Degrees(180f), ArcDirection.CounterClockwise);
                p.LineTo(P(0.7f, 6.3f));
                p.LineTo(P(5f, 6.3f));
                p.ClosePath();
                p.Fill();
                break;
            case MouseButton.Side:
                Rect(p, P(-0.6f, 6.6f), P(2.2f, 10f), ink);
                break;
        }

        if (button == MouseButton.Middle || wheelColor.HasValue)
            Rect(p, P(3.8f, 2.8f), P(6.2f, 7.4f), wheelColor ?? ink);
    }

    private static void Rect(Painter2D p, Vector2 a, Vector2 b, Color c)
    {
        p.fillColor = c;
        p.BeginPath();
        p.MoveTo(a);
        p.LineTo(new Vector2(b.x, a.y));
        p.LineTo(b);
        p.LineTo(new Vector2(a.x, b.y));
        p.ClosePath();
        p.Fill();
    }

    /// <summary>
    /// An outline keycap showing one action's bind. Call Bind now and then so a rebind shows up.
    /// </summary>
    public sealed class Keycap
    {
        public readonly VisualElement Root;
        private readonly VisualElement _mouse;
        private readonly Label _text;
        private MouseButton _button;

        public Keycap(float height)
        {
            Root = new VisualElement { pickingMode = PickingMode.Ignore };
            Root.style.flexDirection = FlexDirection.Row;
            Root.style.alignItems = Align.Center;
            Root.style.justifyContent = Justify.Center;
            Root.style.flexShrink = 0;
            Root.style.height = height;
            Root.style.minWidth = height;
            Root.style.paddingLeft = 5;
            Root.style.paddingRight = 5;
            float border = Mathf.Max(1.5f, height / 14f);
            Root.style.borderTopWidth = border;
            Root.style.borderBottomWidth = border;
            Root.style.borderLeftWidth = border;
            Root.style.borderRightWidth = border;
            Root.style.borderTopColor = Edge;
            Root.style.borderBottomColor = Edge;
            Root.style.borderLeftColor = Edge;
            Root.style.borderRightColor = Edge;
            Root.style.borderTopLeftRadius = 3;
            Root.style.borderTopRightRadius = 3;
            Root.style.borderBottomLeftRadius = 3;
            Root.style.borderBottomRightRadius = 3;

            _mouse = new VisualElement { pickingMode = PickingMode.Ignore };
            _mouse.style.width = height * 0.5f;
            _mouse.style.height = height * 0.72f;
            _mouse.generateVisualContent += ctx =>
                DrawMouse(ctx.painter2D, _mouse.contentRect.width / 10f, Vector2.zero, _button, Ink);
            Root.Add(_mouse);

            _text = Text("", height * 0.58f);
            Root.Add(_text);
        }

        public void Bind(InputAction action, string fallback)
        {
            var button = MouseOf(action);
            if (button != MouseButton.None)
            {
                if (button != _button) _mouse.MarkDirtyRepaint();
                _button = button;
                _mouse.style.display = DisplayStyle.Flex;
                _text.style.display = DisplayStyle.None;
            }
            else
            {
                _button = MouseButton.None;
                _mouse.style.display = DisplayStyle.None;
                _text.style.display = DisplayStyle.Flex;
                _text.text = KeyText(action, fallback);
            }
        }
    }
}
