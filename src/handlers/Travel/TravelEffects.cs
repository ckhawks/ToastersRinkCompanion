using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

public enum TravelEffect
{
    Glow,
    Swirl,
    Tunnel,
}

/// <summary>
/// The screen effect while a portal counts down, drawn with UI Toolkit over the game: progress runs 0 to 1
/// over the countdown and Draw lays the layers out for it. Three looks to choose between (/portalfx):
/// Glow, a purple edge that closes in; Swirl, two counter-turning spirals; Tunnel, rings rushing inward.
/// </summary>
public class TravelEffects
{
    private static readonly Color Purple = new(0.6f, 0.25f, 1f);
    private static readonly Color Magenta = new(0.95f, 0.35f, 1f);

    private static Texture2D _vignette;
    private static Texture2D _spiral;
    private static Texture2D _ring;

    private readonly TravelEffect _effect;
    private readonly VisualElement _container;
    private readonly List<VisualElement> _layers = new();
    private readonly VisualElement _flash;
    private float _spin;

    public TravelEffects(TravelEffect effect, VisualElement container)
    {
        _effect = effect;
        _container = container;

        switch (effect)
        {
            case TravelEffect.Glow:
                AddLayer(Vignette(), Purple);
                AddLayer(Vignette(), Magenta);
                break;
            case TravelEffect.Swirl:
                AddLayer(Vignette(), Purple);
                AddLayer(Spiral(), Purple);
                AddLayer(Spiral(), Magenta);
                break;
            case TravelEffect.Tunnel:
                AddLayer(Vignette(), Purple);
                for (int i = 0; i < 6; i++) AddLayer(Ring(), i % 2 == 0 ? Purple : Magenta);
                break;
        }

        _flash = new VisualElement { pickingMode = PickingMode.Ignore };
        _flash.style.position = Position.Absolute;
        _flash.style.left = 0;
        _flash.style.right = 0;
        _flash.style.top = 0;
        _flash.style.bottom = 0;
        _flash.style.backgroundColor = new Color(0.85f, 0.75f, 1f, 0f);
        _container.Add(_flash);
    }

    /// <summary>progress: 0..1 through the countdown. flash: 0..1 for the white-out once it's done.</summary>
    public void Draw(float progress, float flash, float deltaTime)
    {
        float w = _container.resolvedStyle.width;
        float h = _container.resolvedStyle.height;
        if (float.IsNaN(w) || w <= 0 || float.IsNaN(h) || h <= 0) return;
        float side = Mathf.Max(w, h);
        float p = Mathf.Clamp01(progress);
        float eased = p * p * (3f - 2f * p);

        _spin += deltaTime * (40f + 260f * eased);

        switch (_effect)
        {
            case TravelEffect.Glow:
                Place(_layers[0], w, h, side * Mathf.Lerp(2.2f, 1.05f, eased), 0f, Mathf.Lerp(0.25f, 1f, eased));
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * (4f + 8f * eased));
                Place(_layers[1], w, h, side * Mathf.Lerp(2.6f, 1.2f, eased), 0f, eased * (0.35f + 0.4f * pulse));
                break;

            case TravelEffect.Swirl:
                Place(_layers[0], w, h, side * Mathf.Lerp(2.4f, 1.15f, eased), 0f, Mathf.Lerp(0.2f, 0.9f, eased));
                Place(_layers[1], w, h, side * Mathf.Lerp(3.2f, 1.3f, eased), _spin, Mathf.Lerp(0.15f, 0.9f, eased));
                Place(_layers[2], w, h, side * Mathf.Lerp(3.6f, 1.6f, eased), -_spin * 0.7f, Mathf.Lerp(0.05f, 0.6f, eased));
                break;

            case TravelEffect.Tunnel:
                Place(_layers[0], w, h, side * Mathf.Lerp(2.4f, 1.15f, eased), 0f, Mathf.Lerp(0.2f, 0.85f, eased));
                int rings = _layers.Count - 1;
                float travel = _spin / 180f;
                for (int i = 0; i < rings; i++)
                {
                    float t = Mathf.Repeat(travel + i / (float)rings, 1f);
                    float scale = Mathf.Lerp(3.2f, 0.15f, t);
                    float alpha = Mathf.Sin(t * Mathf.PI) * Mathf.Lerp(0.25f, 0.9f, eased);
                    Place(_layers[i + 1], w, h, side * scale, 0f, alpha);
                }
                break;
        }

        _flash.style.backgroundColor = new Color(0.85f, 0.75f, 1f, Mathf.Clamp01(flash));
    }

    private void AddLayer(Texture2D texture, Color tint)
    {
        var layer = new VisualElement { pickingMode = PickingMode.Ignore };
        layer.style.position = Position.Absolute;
        layer.style.backgroundImage = new StyleBackground(texture);
        layer.style.unityBackgroundImageTintColor = tint;
        layer.style.opacity = 0f;
        _container.Add(layer);
        _layers.Add(layer);
    }

    private static void Place(VisualElement layer, float w, float h, float size, float degrees, float opacity)
    {
        layer.style.width = size;
        layer.style.height = size;
        layer.style.left = (w - size) * 0.5f;
        layer.style.top = (h - size) * 0.5f;
        layer.style.rotate = new Rotate(new Angle(degrees, AngleUnit.Degree));
        layer.style.opacity = Mathf.Clamp01(opacity);
    }

    // ------------------------------------------------------------------ textures

    private const int Size = 256;

    /// <summary>Clear in the middle, solid toward the edges.</summary>
    private static Texture2D Vignette()
    {
        if (_vignette != null) return _vignette;
        _vignette = Make((r, _) =>
        {
            float a = Mathf.Clamp01((r - 0.3f) / 0.45f);
            return a * a;
        });
        return _vignette;
    }

    /// <summary>Five spiral arms that fade out toward the middle.</summary>
    private static Texture2D Spiral()
    {
        if (_spiral != null) return _spiral;
        _spiral = Make((r, theta) =>
        {
            float arms = 0.5f + 0.5f * Mathf.Sin(5f * theta + 9f * r);
            float bands = Mathf.Pow(arms, 3f);
            float fadeIn = Mathf.Clamp01((r - 0.12f) / 0.35f);
            float fadeOut = Mathf.Clamp01((0.75f - r) / 0.1f);
            return bands * fadeIn * fadeOut * 0.85f;
        });
        return _spiral;
    }

    /// <summary>One soft ring near the edge.</summary>
    private static Texture2D Ring()
    {
        if (_ring != null) return _ring;
        _ring = Make((r, _) =>
        {
            float d = (r - 0.42f) / 0.05f;
            return Mathf.Exp(-d * d);
        });
        return _ring;
    }

    /// <summary>A white texture whose alpha is f(radius, angle); radius is 0 in the middle, 0.5 at the edge.</summary>
    private static Texture2D Make(System.Func<float, float, float> alpha)
    {
        var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontUnloadUnusedAsset,
        };
        var pixels = new Color32[Size * Size];
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                float dx = (x + 0.5f) / Size - 0.5f;
                float dy = (y + 0.5f) / Size - 0.5f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float theta = Mathf.Atan2(dy, dx);
                byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha(r, theta)) * 255f);
                pixels[y * Size + x] = new Color32(255, 255, 255, a);
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply(false, true);
        return tex;
    }

    public static void Teardown()
    {
        if (_vignette != null) Object.Destroy(_vignette);
        if (_spiral != null) Object.Destroy(_spiral);
        if (_ring != null) Object.Destroy(_ring);
        _vignette = null;
        _spiral = null;
        _ring = null;
    }
}
