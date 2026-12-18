using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers.guns;

/// <summary>
/// Top-right killfeed: one row per kill, "killer [gun silhouette] victim", names in team
/// colours. Rows you are part of get a light outline. Rows fade after a few seconds and the
/// feed keeps only the newest few.
/// </summary>
public static class GunKillfeed
{
    private const int MaxRows = 6;
    private const float RowLife = 7f;
    private const float FadeTime = 0.6f;
    private const float IconHeight = 22f;

    private class Row
    {
        public VisualElement Element;
        public float Born;
    }

    private static VisualElement _container;
    private static readonly List<Row> _rows = new();

    public static void Add(string killer, bool killerRed, string victim, bool victimRed, Texture2D icon, string gunName,
        string localName)
    {
        Ensure();
        if (_container == null) return;

        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;
        row.style.alignSelf = Align.FlexEnd;
        row.style.marginBottom = 4;
        row.style.paddingLeft = 8;
        row.style.paddingRight = 8;
        row.style.paddingTop = 3;
        row.style.paddingBottom = 3;
        row.style.backgroundColor = new Color(0f, 0f, 0f, 0.55f);
        row.pickingMode = PickingMode.Ignore;

        bool involvesYou = localName != null && (killer == localName || victim == localName);
        if (involvesYou) modifiers.UIHelpers.SetBorder(row, 1f, new Color(1f, 1f, 1f, 0.7f));

        row.Add(Name(killer, killerRed));

        if (icon != null)
        {
            var image = new Image { image = icon, scaleMode = ScaleMode.ScaleToFit };
            image.style.height = IconHeight;
            image.style.width = IconHeight * icon.width / Mathf.Max(1f, icon.height);
            image.style.marginLeft = 8;
            image.style.marginRight = 8;
            image.tintColor = new Color(0.95f, 0.95f, 0.95f);
            image.pickingMode = PickingMode.Ignore;
            row.Add(image);
        }
        else
        {
            var fallback = new Label($"[{gunName}]");
            fallback.style.fontSize = 13;
            fallback.style.color = new Color(0.85f, 0.85f, 0.85f);
            fallback.style.marginLeft = 8;
            fallback.style.marginRight = 8;
            fallback.pickingMode = PickingMode.Ignore;
            row.Add(fallback);
        }

        row.Add(Name(victim, victimRed));

        _container.Add(row);
        _rows.Add(new Row
        {
            Element = row,
            Born = Time.time,
        });

        while (_rows.Count > MaxRows)
        {
            _rows[0].Element.RemoveFromHierarchy();
            _rows.RemoveAt(0);
        }
    }

    private static Label Name(string text, bool red)
    {
        var label = new Label(text ?? "?");
        label.style.fontSize = 15;
        label.style.unityFontStyleAndWeight = FontStyle.Bold;
        label.style.color = red ? TeamColorAccess.RedTeamColor : TeamColorAccess.BlueTeamColor;
        label.pickingMode = PickingMode.Ignore;
        return label;
    }

    /// <summary>Called every frame by the gun runner.</summary>
    public static void Tick()
    {
        for (int i = _rows.Count - 1; i >= 0; i--)
        {
            float age = Time.time - _rows[i].Born;
            if (age >= RowLife)
            {
                _rows[i].Element.RemoveFromHierarchy();
                _rows.RemoveAt(i);
                continue;
            }

            float fade = Mathf.Clamp01((RowLife - age) / FadeTime);
            _rows[i].Element.style.opacity = fade;
        }
    }

    public static void Hide()
    {
        foreach (var row in _rows) row.Element.RemoveFromHierarchy();
        _rows.Clear();

        if (_container != null) _container.RemoveFromHierarchy();
        _container = null;
    }

    private static void Ensure()
    {
        if (_container != null) return;

        var root = GameSingleton<UIManager>.Instance?.RootVisualElement;
        if (root == null) return;

        _container = new VisualElement { name = "GunKillfeed" };
        _container.style.position = Position.Absolute;
        _container.style.top = 80;
        _container.style.right = 20;
        _container.style.flexDirection = FlexDirection.Column;
        _container.style.alignItems = Align.FlexEnd;
        _container.pickingMode = PickingMode.Ignore;

        root.Add(_container);
    }
}
