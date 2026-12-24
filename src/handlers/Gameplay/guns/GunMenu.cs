using System.Collections.Generic;
using System.Linq;
using ToastersRinkCompanion.compat;
using ToastersRinkCompanion.modifiers;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers.guns;

/// <summary>
/// The weapon menu: one card per gun with its silhouette and a few stat bars. The weapon menu
/// keybind (G by default) opens and closes it whenever gun mode is on; Escape closes it, and the
/// number keys pick a card. Picking sends <c>gun_select</c>; the server draws the gun now, or on
/// your next respawn if this mode only swaps there (Arena, while you're in a fight).
/// </summary>
public static class GunMenu
{
    private const int SilhouetteWidth = 256;
    private const int SilhouetteHeight = 80;

    private static readonly Color Overlay = new(0f, 0f, 0f, 0.55f);
    private static readonly Color CardBg = new(0.12f, 0.12f, 0.12f, 0.95f);
    private static readonly Color CardHover = new(0.18f, 0.18f, 0.18f, 0.97f);
    private static readonly Color BarTrack = new(1f, 1f, 1f, 0.08f);
    private static readonly Color BarFill = new(0.85f, 0.85f, 0.85f);

    private static VisualElement _root;
    private static bool _visible;
    private static int _hideFrame = -1;

    /// <summary>The gun you picked that the server hasn't drawn yet.</summary>
    private static string _pending;

    public static bool IsVisible => _visible;

    public static bool ShouldBlockPauseAction()
    {
        return _visible || _hideFrame == Time.frameCount;
    }

    /// <summary>Starts drawing a gun's menu silhouette ahead of time.</summary>
    public static void Warm(GunMode.GunPayload gun)
    {
        GunMode.SilhouetteAsync(gun, SilhouetteWidth, SilhouetteHeight, _ => { });
    }

    /// <summary>Called every frame by the gun runner while gun mode is on.</summary>
    public static void Tick()
    {
        string held = GunMode.LocalHeldId;
        if (_pending != null && _pending == held) _pending = null;

        if (_visible)
        {
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            {
                Hide();
                return;
            }

            if (Plugin.gunMenuAction != null && Plugin.gunMenuAction.WasPressedThisFrame())
            {
                Hide();
                return;
            }

            if (keyboard != null) PickByNumber(keyboard);
            return;
        }

        if (!MessagingHandler.connectedToToastersRink) return;
        if (ChatCompat.IsChatFocused || ModifierPanelUI.IsVisible) return;
        if (GlobalStateManager.UIState.IsMouseRequired) return;

        if (Plugin.gunMenuAction != null && Plugin.gunMenuAction.WasPressedThisFrame()) Show();
    }

    private static void PickByNumber(Keyboard keyboard)
    {
        var guns = GunMode.Guns.ToList();
        for (int i = 0; i < guns.Count && i < 9; i++)
        {
            var key = keyboard[Key.Digit1 + i];
            if (key != null && key.wasPressedThisFrame)
            {
                Pick(guns[i]);
                return;
            }
        }
    }

    public static void Show()
    {
        if (_visible) return;

        var ui = GameSingleton<UIManager>.Instance?.RootVisualElement;
        if (ui == null) return;

        Build(ui);
        _visible = true;
        ModInputCapture.Acquire(typeof(GunMenu));
    }

    public static void Hide()
    {
        if (_root != null) _root.RemoveFromHierarchy();
        _root = null;

        if (!_visible) return;

        _visible = false;
        _hideFrame = Time.frameCount;
        ModInputCapture.Release(typeof(GunMenu));
    }

    /// <summary>Plugin disable: closes the menu (releasing the input capture) and forgets the pending pick.</summary>
    public static void Teardown()
    {
        Hide();
        _pending = null;
        _hideFrame = -1;
    }

    private static void Pick(GunMode.GunPayload gun)
    {
        string held = GunMode.LocalHeldId;
        if (gun.id != held) _pending = gun.id;
        else _pending = null;

        GunMode.RequestGun(gun.id);
        Hide();
    }

    // ------------------------------------------------------------------ build

    private static void Build(VisualElement ui)
    {
        _root = new VisualElement { name = "TRC_GunMenu" };
        _root.style.position = Position.Absolute;
        _root.style.left = 0;
        _root.style.right = 0;
        _root.style.top = 0;
        _root.style.bottom = 0;
        _root.style.backgroundColor = Overlay;
        _root.style.alignItems = Align.Center;
        _root.style.justifyContent = Justify.Center;

        // A click on the dim area outside the cards closes the menu.
        _root.RegisterCallback<ClickEvent>(e =>
        {
            if (e.target == _root) Hide();
        });

        var panel = new VisualElement();
        panel.style.maxWidth = 1000;
        panel.style.alignItems = Align.Center;
        _root.Add(panel);

        var title = new Label("Weapons");
        title.style.fontSize = 32;
        title.style.unityFontStyleAndWeight = FontStyle.Bold;
        title.style.color = UIHelpers.TextPrimary;
        title.style.marginBottom = 4;
        panel.Add(title);

        var hint = new Label(HintText());
        hint.style.fontSize = 14;
        hint.style.color = new Color(0.7f, 0.7f, 0.7f);
        hint.style.marginBottom = 18;
        hint.style.unityTextAlign = TextAnchor.MiddleCenter;
        panel.Add(hint);

        var grid = new VisualElement();
        grid.style.flexDirection = FlexDirection.Row;
        grid.style.flexWrap = Wrap.Wrap;
        grid.style.justifyContent = Justify.Center;
        panel.Add(grid);

        var guns = GunMode.Guns.ToList();
        var maxima = Maxima(guns);
        string held = GunMode.LocalHeldId;

        for (int i = 0; i < guns.Count; i++)
            grid.Add(Card(guns[i], i, maxima, guns[i].id == held, guns[i].id == _pending));

        ui.Add(_root);
    }

    private static string HintText()
    {
        string key = KeyName(Plugin.modSettings?.gunMenuKeybind);
        string swap = GunMode.SwapOnRespawn
            ? "Switching takes effect right away while you're dead or spawn protected, otherwise on your next respawn."
            : "Switching takes effect right away.";
        return $"{swap}\nClick a card or press its number. {key} or Escape closes.";
    }

    private static string KeyName(string binding)
    {
        if (string.IsNullOrEmpty(binding)) return "The menu key";
        int slash = binding.LastIndexOf('/');
        string key = slash >= 0 ? binding.Substring(slash + 1) : binding;
        return key.Length == 1 ? key.ToUpperInvariant() : char.ToUpperInvariant(key[0]) + key.Substring(1);
    }

    private class Stats
    {
        public float Damage;
        public float FireRate;
        public float Range;
        public float Magazine;
    }

    private static Stats StatsOf(GunMode.GunPayload gun) => new()
    {
        Damage = gun.damage * Mathf.Max(1, gun.pellets),
        FireRate = gun.fireInterval > 0f ? 1f / gun.fireInterval : 0f,
        Range = gun.range,
        Magazine = gun.magSize,
    };

    private static Stats Maxima(List<GunMode.GunPayload> guns)
    {
        var max = new Stats();
        foreach (var gun in guns)
        {
            var s = StatsOf(gun);
            max.Damage = Mathf.Max(max.Damage, s.Damage);
            max.FireRate = Mathf.Max(max.FireRate, s.FireRate);
            max.Range = Mathf.Max(max.Range, s.Range);
            max.Magazine = Mathf.Max(max.Magazine, s.Magazine);
        }

        return max;
    }

    private static VisualElement Card(GunMode.GunPayload gun, int index, Stats maxima, bool equipped, bool pending)
    {
        var card = new VisualElement();
        card.style.width = 280;
        card.style.marginLeft = 8;
        card.style.marginRight = 8;
        card.style.marginBottom = 16;
        card.style.paddingLeft = 14;
        card.style.paddingRight = 14;
        card.style.paddingTop = 12;
        card.style.paddingBottom = 14;
        card.style.backgroundColor = CardBg;
        SetRadius(card, 6);

        var accent = equipped ? UIHelpers.ActiveGreen : pending ? UIHelpers.AccentBlue : UIHelpers.BorderDark;
        UIHelpers.SetBorder(card, equipped || pending ? 2f : 1f, accent);

        card.RegisterCallback<MouseEnterEvent>(_ =>
        {
            card.style.backgroundColor = CardHover;
            if (!equipped && !pending) UIHelpers.SetBorder(card, 1f, UIHelpers.BorderGray);
        });
        card.RegisterCallback<MouseLeaveEvent>(_ =>
        {
            card.style.backgroundColor = CardBg;
            if (!equipped && !pending) UIHelpers.SetBorder(card, 1f, UIHelpers.BorderDark);
        });
        card.RegisterCallback<ClickEvent>(_ => Pick(gun));

        // Header: number, name, and a tag for the equipped or queued gun.
        var header = new VisualElement();
        header.style.flexDirection = FlexDirection.Row;
        header.style.alignItems = Align.Center;
        card.Add(header);

        var number = new Label((index + 1).ToString());
        number.style.fontSize = 13;
        number.style.color = UIHelpers.TextMuted;
        number.style.marginRight = 8;
        number.style.unityFontStyleAndWeight = FontStyle.Bold;
        header.Add(number);

        var name = new Label(gun.name ?? gun.id);
        name.style.fontSize = 18;
        name.style.unityFontStyleAndWeight = FontStyle.Bold;
        name.style.color = UIHelpers.TextPrimary;
        name.style.flexGrow = 1;
        header.Add(name);

        if (equipped) header.Add(Tag("Equipped", UIHelpers.ActiveGreen));
        else if (pending) header.Add(Tag("Next Spawn", UIHelpers.AccentBlue));

        // Silhouette.
        var art = new VisualElement();
        art.style.height = 84;
        art.style.marginTop = 8;
        art.style.marginBottom = 10;
        art.style.alignItems = Align.Center;
        art.style.justifyContent = Justify.Center;
        card.Add(art);

        // Filled in when the silhouette is ready; usually it already is.
        var image = new Image { scaleMode = ScaleMode.ScaleToFit };
        image.style.width = Length.Percent(100f);
        image.style.height = Length.Percent(100f);
        image.tintColor = equipped ? new Color(0.85f, 1f, 0.88f) : new Color(0.95f, 0.95f, 0.95f);
        image.pickingMode = PickingMode.Ignore;
        art.Add(image);
        GunMode.SilhouetteAsync(gun, SilhouetteWidth, SilhouetteHeight, icon =>
        {
            if (icon != null) image.image = icon;
        });

        var s = StatsOf(gun);
        card.Add(StatRow("Damage", s.Damage, maxima.Damage,
            gun.pellets > 1 ? $"{gun.damage:0}x{gun.pellets}" : $"{s.Damage:0}"));
        card.Add(StatRow("Fire Rate", s.FireRate, maxima.FireRate, $"{s.FireRate * 60f:0} RPM"));
        card.Add(StatRow("Range", s.Range, maxima.Range, $"{s.Range:0} m"));
        card.Add(StatRow("Magazine", s.Magazine, maxima.Magazine, $"{gun.magSize}"));

        var mode = new Label(gun.shellTime > 0f ? "Pump Action" : gun.automatic ? "Fully Automatic" : "Semi Automatic");
        mode.style.fontSize = 12;
        mode.style.color = UIHelpers.TextMuted;
        mode.style.marginTop = 6;
        card.Add(mode);

        foreach (var child in card.Children()) SetIgnore(child);
        return card;
    }

    /// <summary>Only the card itself takes the mouse, so hover doesn't flicker between its children.</summary>
    private static void SetIgnore(VisualElement element)
    {
        element.pickingMode = PickingMode.Ignore;
        foreach (var child in element.Children()) SetIgnore(child);
    }

    private static VisualElement Tag(string text, Color color)
    {
        var tag = new Label(text);
        tag.style.fontSize = 11;
        tag.style.unityFontStyleAndWeight = FontStyle.Bold;
        tag.style.color = color;
        tag.style.paddingLeft = 6;
        tag.style.paddingRight = 6;
        tag.style.paddingTop = 2;
        tag.style.paddingBottom = 2;
        UIHelpers.SetBorder(tag, 1f, color);
        SetRadius(tag, 3);
        return tag;
    }

    private static VisualElement StatRow(string label, float value, float max, string readout)
    {
        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;
        row.style.marginTop = 4;

        var name = new Label(label);
        name.style.width = 74;
        name.style.fontSize = 13;
        name.style.color = new Color(0.75f, 0.75f, 0.75f);
        row.Add(name);

        var track = new VisualElement();
        track.style.flexGrow = 1;
        track.style.height = 6;
        track.style.backgroundColor = BarTrack;
        SetRadius(track, 3);
        row.Add(track);

        var fill = new VisualElement();
        fill.style.height = Length.Percent(100f);
        fill.style.width = Length.Percent(max > 0f ? Mathf.Clamp01(value / max) * 100f : 0f);
        fill.style.backgroundColor = BarFill;
        SetRadius(fill, 3);
        track.Add(fill);

        var number = new Label(readout);
        number.style.width = 66;
        number.style.fontSize = 12;
        number.style.color = UIHelpers.TextPrimary;
        number.style.unityTextAlign = TextAnchor.MiddleRight;
        row.Add(number);

        return row;
    }

    private static void SetRadius(VisualElement element, float radius)
    {
        element.style.borderTopLeftRadius = radius;
        element.style.borderTopRightRadius = radius;
        element.style.borderBottomLeftRadius = radius;
        element.style.borderBottomRightRadius = radius;
    }
}
