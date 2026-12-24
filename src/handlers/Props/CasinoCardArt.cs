using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The Toaster's Rink deck: casino/cards.png (made by casino/make_cards.py), 13 columns by 5 rows.
/// Rows are clubs, diamonds, hearts, spades; columns are ranks 2..A; the back is row 4, column 0.
/// Gives each card as a Sprite (for the panel) and as UV offsets into the atlas (for cards on the felt).
/// Null when the file is missing, and callers fall back to drawing the card themselves.
/// </summary>
public static class CasinoCardArt
{
    private const int Cols = 13;
    private const int Rows = 5;
    private const string Suits = "cdhs";
    private const string Ranks = "23456789TJQKA";

    private static Texture2D _atlas;
    private static bool _tried;
    private static readonly Dictionary<string, Sprite> _sprites = new();

    public static Texture2D Atlas
    {
        get
        {
            if (_tried) return _atlas;
            _tried = true;
            try
            {
                string path = Path.Combine(PrefabHelper.PluginDataDirectory, "casino", "cards.png");
                if (!File.Exists(path))
                {
                    Plugin.LogWarning($"Casino cards: no deck at {path}; drawing plain cards.");
                    return null;
                }
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "CasinoCards", anisoLevel = 4 };
                tex.LoadImage(File.ReadAllBytes(path));
                tex.wrapMode = TextureWrapMode.Clamp;
                _atlas = tex;
            }
            catch (Exception e)
            {
                Plugin.LogError($"Casino cards: could not load the deck: {e.Message}");
            }
            return _atlas;
        }
    }

    /// <summary>Column and row of a card code ("As", "Td"); "??" or anything unknown is the back.</summary>
    private static (int col, int row) Cell(string code)
    {
        if (code == null || code.Length < 2) return (0, 4);
        int col = Ranks.IndexOf(char.ToUpperInvariant(code[0]));
        int row = Suits.IndexOf(char.ToLowerInvariant(code[1]));
        return col < 0 || row < 0 ? (0, 4) : (col, row);
    }

    public static Sprite Sprite(string code)
    {
        var atlas = Atlas;
        if (atlas == null) return null;
        var (col, row) = Cell(code);
        string key = col + "_" + row;
        if (_sprites.TryGetValue(key, out var s) && s != null) return s;
        float w = atlas.width / (float)Cols;
        float h = atlas.height / (float)Rows;
        // Texture rows count up from the bottom; the atlas's row 0 is its top.
        var rect = new Rect(col * w, atlas.height - (row + 1) * h, w, h);
        s = UnityEngine.Sprite.Create(atlas, rect, new Vector2(0.5f, 0.5f), 100f);
        _sprites[key] = s;
        return s;
    }

    /// <summary>The atlas scale and offset (_BaseMap_ST / _MainTex_ST) that shows one card on a quad.</summary>
    public static Vector4 ScaleOffset(string code)
    {
        var (col, row) = Cell(code);
        float sx = 1f / Cols;
        float sy = 1f / Rows;
        return new Vector4(sx, sy, col * sx, 1f - (row + 1) * sy);
    }
}
