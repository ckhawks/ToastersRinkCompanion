using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The screen effect while a portal counts down, drawn with UI Toolkit over the game in the portal's
/// colour: a glow that closes in from the edges, a hex grid (the hub portals' motif) showing through it,
/// scanlines drifting up and a bright rim that tightens. progress runs 0 to 1 over the countdown; at 1
/// the flash takes over and stays until the join replaces the scene.
/// </summary>
public class TravelEffects
{
    private static Texture2D _vignette;
    private static Texture2D _hex;
    private static Texture2D _rim;
    private static Texture2D _scanlines;

    private readonly VisualElement _container;
    private readonly VisualElement _shade;
    private readonly VisualElement _glow;
    private readonly VisualElement _hexLayer;
    private readonly VisualElement _rimLayer;
    private readonly VisualElement _scan;
    private readonly VisualElement _flash;
    private readonly Color _color;
    private readonly Color _flashColor;
    private float _scroll;

    public TravelEffects(Color color, VisualElement container)
    {
        _container = container;
        _color = color;
        _flashColor = Color.Lerp(color, Color.white, 0.65f);

        // A dark edge under the glow, so it still reads against white ice.
        _shade = AddLayer(Vignette(), new Color(color.r * 0.08f, color.g * 0.12f, color.b * 0.2f));
        _glow = AddLayer(Vignette(), color);
        _hexLayer = AddLayer(Hex(), Color.Lerp(color, Color.white, 0.3f));
        _rimLayer = AddLayer(Rim(), Color.Lerp(color, Color.white, 0.5f));
        _scan = AddLayer(Scanlines(), Color.Lerp(color, Color.white, 0.4f));
        _scan.style.backgroundRepeat = new BackgroundRepeat(Repeat.Repeat, Repeat.Repeat);
        _scan.style.backgroundSize = new BackgroundSize(new Length(8, LengthUnit.Pixel), new Length(ScanTile, LengthUnit.Pixel));

        _flash = new VisualElement { pickingMode = PickingMode.Ignore };
        Fill(_flash);
        _flash.style.backgroundColor = new Color(_flashColor.r, _flashColor.g, _flashColor.b, 0f);
        _container.Add(_flash);
    }

    /// <summary>A darker shade of the colour, for text outlines.</summary>
    public Color Shade => new(_color.r * 0.2f, _color.g * 0.2f, _color.b * 0.25f);

    /// <summary>progress: 0..1 through the countdown. flash: 0..1 for the white-out once it's done.</summary>
    public void Draw(float progress, float flash, float deltaTime)
    {
        float w = _container.resolvedStyle.width;
        float h = _container.resolvedStyle.height;
        if (float.IsNaN(w) || w <= 0 || float.IsNaN(h) || h <= 0) return;
        float side = Mathf.Max(w, h);
        float p = Mathf.Clamp01(progress);
        // Builds fast at first, so the first seconds already show, then keeps climbing to the end.
        float eased = Mathf.Lerp(Mathf.Sqrt(p), p * p * (3f - 2f * p), p);
        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * (3f + 9f * eased));

        // The edge layers follow the screen's shape, so the glow shows on all four sides.
        PlaceFit(_shade, w, h, Mathf.Lerp(1.45f, 1.0f, eased), Mathf.Lerp(0.45f, 0.75f, eased));
        PlaceFit(_glow, w, h, Mathf.Lerp(1.5f, 1.0f, eased), Mathf.Lerp(0.55f, 0.95f, eased));
        Place(_hexLayer, w, h, side * Mathf.Lerp(1.9f, 1.15f, eased), eased * (0.45f + 0.35f * pulse));
        Place(_rimLayer, w, h, side * Mathf.Lerp(2.0f, 0.95f, eased), Mathf.Lerp(0.15f, 0.9f, eased) * (0.7f + 0.3f * pulse));

        // Scanlines: a texture taller than the screen sliding up and wrapping.
        _scroll = Mathf.Repeat(_scroll + deltaTime * (20f + 80f * eased), ScanTile);
        _scan.style.left = 0;
        _scan.style.width = w;
        _scan.style.height = h + ScanTile;
        _scan.style.top = -_scroll;
        _scan.style.opacity = Mathf.Lerp(0.05f, 0.35f, eased);

        _flash.style.backgroundColor = new Color(_flashColor.r, _flashColor.g, _flashColor.b, Mathf.Clamp01(flash));
    }

    private VisualElement AddLayer(Texture2D texture, Color tint)
    {
        var layer = new VisualElement { pickingMode = PickingMode.Ignore };
        layer.style.position = Position.Absolute;
        layer.style.backgroundImage = new StyleBackground(texture);
        layer.style.unityBackgroundImageTintColor = tint;
        layer.style.opacity = 0f;
        _container.Add(layer);
        return layer;
    }

    private static void Fill(VisualElement e)
    {
        e.style.position = Position.Absolute;
        e.style.left = 0;
        e.style.right = 0;
        e.style.top = 0;
        e.style.bottom = 0;
    }

    private static void PlaceFit(VisualElement layer, float w, float h, float scale, float opacity)
    {
        layer.style.width = w * scale;
        layer.style.height = h * scale;
        layer.style.left = w * (1f - scale) * 0.5f;
        layer.style.top = h * (1f - scale) * 0.5f;
        layer.style.opacity = Mathf.Clamp01(opacity);
    }

    private static void Place(VisualElement layer, float w, float h, float size, float opacity)
    {
        layer.style.width = size;
        layer.style.height = size;
        layer.style.left = (w - size) * 0.5f;
        layer.style.top = (h - size) * 0.5f;
        layer.style.opacity = Mathf.Clamp01(opacity);
    }

    // ------------------------------------------------------------------ textures

    /// <summary>Clear in the middle, solid toward the edges.</summary>
    private static Texture2D Vignette()
    {
        if (_vignette != null) return _vignette;
        _vignette = Radial(256, (r, _, _) =>
        {
            float a = Mathf.Clamp01((r - 0.28f) / 0.45f);
            return a * a;
        });
        return _vignette;
    }

    /// <summary>Hexagon outlines, clear in the middle and strongest toward the edges.</summary>
    private static Texture2D Hex()
    {
        if (_hex != null) return _hex;
        const float cell = 0.035f;
        _hex = Radial(1024, (r, x, y) =>
        {
            float edge = HexEdge(x / cell, y / cell);
            float line = Mathf.Clamp01(1f - edge / 0.07f);
            float mask = Mathf.Clamp01((r - 0.22f) / 0.25f);
            return line * mask * 0.8f;
        });
        return _hex;
    }

    /// <summary>One thin bright ring with a soft halo.</summary>
    private static Texture2D Rim()
    {
        if (_rim != null) return _rim;
        _rim = Radial(512, (r, _, _) =>
        {
            float d = (r - 0.4f) / 0.006f;
            float halo = (r - 0.4f) / 0.04f;
            return Mathf.Exp(-d * d) + 0.35f * Mathf.Exp(-halo * halo);
        });
        return _rim;
    }

    /// <summary>Screen pixels one scanline tile covers: four lines, 8 px apart.</summary>
    private const float ScanTile = 32f;

    /// <summary>Four horizontal lines; the layer tiles it across the screen.</summary>
    private static Texture2D Scanlines()
    {
        if (_scanlines != null) return _scanlines;
        const int width = 4;
        const int height = 16;
        _scanlines = NewTexture(width, height, TextureWrapMode.Repeat, FilterMode.Point);
        var pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
        {
            byte a = (byte)(y % 4 == 0 ? 200 : y % 4 == 1 ? 60 : 0);
            for (int x = 0; x < width; x++) pixels[y * width + x] = new Color32(255, 255, 255, a);
        }
        _scanlines.SetPixels32(pixels);
        _scanlines.Apply(false, true);
        return _scanlines;
    }

    /// <summary>Distance to the nearest edge of a pointy-top hexagon grid with unit cell size, in cells.</summary>
    private static float HexEdge(float x, float y)
    {
        const float sqrt3 = 1.7320508f;
        // Two offset rectangular lattices; the nearer centre is the cell we're in.
        Vector2 a = new(Mod(x, sqrt3) - sqrt3 * 0.5f, Mod(y, 3f) - 1.5f);
        Vector2 b = new(Mod(x - sqrt3 * 0.5f, sqrt3) - sqrt3 * 0.5f, Mod(y - 1.5f, 3f) - 1.5f);
        Vector2 q = a.sqrMagnitude < b.sqrMagnitude ? a : b;
        q = new Vector2(Mathf.Abs(q.x), Mathf.Abs(q.y));
        // Hexagon of circumradius 1: the larger of the three edge distances.
        float d = Mathf.Max(q.x * 2f / sqrt3, (q.x / sqrt3) + q.y);
        return 1f - d;
    }

    private static float Mod(float v, float m) => v - m * Mathf.Floor(v / m);

    /// <summary>A white texture whose alpha is f(radius, x, y); x and y run -0.5..0.5, radius is 0.5 at the edge.</summary>
    private static Texture2D Radial(int size, System.Func<float, float, float, float> alpha)
    {
        var tex = NewTexture(size, size, TextureWrapMode.Clamp, FilterMode.Bilinear);
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size - 0.5f;
                float dy = (y + 0.5f) / size - 0.5f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha(r, dx, dy)) * 255f);
                pixels[y * size + x] = new Color32(255, 255, 255, a);
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply(false, true);
        return tex;
    }

    private static Texture2D NewTexture(int width, int height, TextureWrapMode wrap, FilterMode filter)
    {
        return new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            wrapMode = wrap,
            filterMode = filter,
            hideFlags = HideFlags.DontUnloadUnusedAsset,
        };
    }

    public static void Teardown()
    {
        if (_vignette != null) Object.Destroy(_vignette);
        if (_hex != null) Object.Destroy(_hex);
        if (_rim != null) Object.Destroy(_rim);
        if (_scanlines != null) Object.Destroy(_scanlines);
        _vignette = null;
        _hex = null;
        _rim = null;
        _scanlines = null;
    }
}
