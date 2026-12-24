using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The screen effect while a portal counts down, drawn with UI Toolkit over the game in the portal's
/// colour: a soft glow that closes in from the edges and sparkles drifting in from them. Draw takes the
/// progress (0..1, and it can go back down when the player steps out) and how far the screen has gone
/// to black for the join.
/// </summary>
public class TravelEffects
{
    private const int MaxSparkles = 70;

    private static Texture2D _vignette;
    private static Texture2D _dot;

    private class Sparkle
    {
        public VisualElement Element;
        public Vector2 Position;
        public Vector2 Velocity;
        public float Age;
        public float Life;
        public float Size;
        public float Twinkle;
    }

    private readonly VisualElement _container;
    private readonly VisualElement _glow;
    private readonly VisualElement _sparkleLayer;
    private readonly VisualElement _black;
    private readonly Color _color;
    private readonly List<Sparkle> _sparkles = new();
    private readonly System.Random _random = new();
    private float _spawnDebt;

    public TravelEffects(Color color, VisualElement container)
    {
        _container = container;
        _color = color;

        _glow = new VisualElement { pickingMode = PickingMode.Ignore };
        _glow.style.position = Position.Absolute;
        _glow.style.backgroundImage = new StyleBackground(Vignette());
        _glow.style.unityBackgroundImageTintColor = color;
        _glow.style.opacity = 0f;
        _container.Add(_glow);

        _sparkleLayer = new VisualElement { pickingMode = PickingMode.Ignore };
        Fill(_sparkleLayer);
        _container.Add(_sparkleLayer);

        _black = new VisualElement { pickingMode = PickingMode.Ignore };
        Fill(_black);
        _black.style.backgroundColor = new Color(0f, 0f, 0f, 0f);
        _container.Add(_black);
    }

    /// <summary>A darker shade of the colour, for text outlines.</summary>
    public Color Shade => new(_color.r * 0.2f, _color.g * 0.2f, _color.b * 0.25f);

    /// <summary>progress: 0..1 through the countdown. black: 0..1 for the fade out before the join.</summary>
    public void Draw(float progress, float black, float deltaTime)
    {
        float w = _container.resolvedStyle.width;
        float h = _container.resolvedStyle.height;
        if (float.IsNaN(w) || w <= 0 || float.IsNaN(h) || h <= 0) return;
        float p = Mathf.Clamp01(progress);
        float eased = Mathf.Lerp(Mathf.Sqrt(p), p * p * (3f - 2f * p), p);
        float breathe = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * (2f + 4f * eased));

        // Never smaller than the screen, so the texture's own edges never show.
        float scale = Mathf.Lerp(1.6f, 1.0f, eased);
        _glow.style.width = w * scale;
        _glow.style.height = h * scale;
        _glow.style.left = w * (1f - scale) * 0.5f;
        _glow.style.top = h * (1f - scale) * 0.5f;
        _glow.style.opacity = p <= 0f ? 0f : Mathf.Lerp(0.35f, 0.85f, eased) * (0.85f + 0.15f * breathe);

        UpdateSparkles(w, h, p, deltaTime);

        _black.style.backgroundColor = new Color(0f, 0f, 0f, Mathf.Clamp01(black));
    }

    // ------------------------------------------------------------------ sparkles

    private void UpdateSparkles(float w, float h, float p, float dt)
    {
        _spawnDebt += dt * Mathf.Lerp(0f, 45f, p);
        while (_spawnDebt >= 1f && _sparkles.Count < MaxSparkles)
        {
            _spawnDebt -= 1f;
            Spawn(w, h);
        }
        if (_sparkles.Count >= MaxSparkles) _spawnDebt = 0f;

        Vector2 centre = new(w * 0.5f, h * 0.5f);
        for (int i = _sparkles.Count - 1; i >= 0; i--)
        {
            var s = _sparkles[i];
            s.Age += dt;
            if (s.Age >= s.Life)
            {
                s.Element.RemoveFromHierarchy();
                _sparkles.RemoveAt(i);
                continue;
            }

            // Drift in toward the middle and up a little, faster as the countdown goes on.
            Vector2 toCentre = (centre - s.Position).normalized;
            s.Velocity += (toCentre * (20f + 60f * p) + Vector2.down * 10f) * dt;
            s.Position += s.Velocity * dt;

            float t = s.Age / s.Life;
            float fade = Mathf.Sin(t * Mathf.PI);
            float twinkle = 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 9f + s.Twinkle);
            float size = s.Size * (0.7f + 0.3f * twinkle);
            s.Element.style.width = size;
            s.Element.style.height = size;
            s.Element.style.left = s.Position.x - size * 0.5f;
            s.Element.style.top = s.Position.y - size * 0.5f;
            // Sparkles left over when the player steps out fade with the rest.
            s.Element.style.opacity = fade * twinkle * Mathf.Clamp01(p * 3f);
        }
    }

    private void Spawn(float w, float h)
    {
        // Somewhere in the outer band of the screen.
        float angle = (float)_random.NextDouble() * Mathf.PI * 2f;
        float radius = Mathf.Lerp(0.22f, 0.48f, (float)_random.NextDouble());
        Vector2 position = new(w * 0.5f + Mathf.Cos(angle) * w * radius, h * 0.5f + Mathf.Sin(angle) * h * radius);

        var element = new VisualElement { pickingMode = PickingMode.Ignore };
        element.style.position = Position.Absolute;
        element.style.backgroundImage = new StyleBackground(Dot());
        element.style.unityBackgroundImageTintColor = Color.Lerp(_color, Color.white, 0.55f + 0.45f * (float)_random.NextDouble());
        element.style.opacity = 0f;
        _sparkleLayer.Add(element);

        _sparkles.Add(new Sparkle
        {
            Element = element,
            Position = position,
            Velocity = new Vector2(((float)_random.NextDouble() - 0.5f) * 30f, -10f - 30f * (float)_random.NextDouble()),
            Life = Mathf.Lerp(1.2f, 2.4f, (float)_random.NextDouble()),
            Size = Mathf.Lerp(18f, 46f, (float)_random.NextDouble()) * h / 1080f,
            Twinkle = (float)_random.NextDouble() * 10f,
        });
    }

    // ------------------------------------------------------------------ textures

    private static void Fill(VisualElement e)
    {
        e.style.position = Position.Absolute;
        e.style.left = 0;
        e.style.right = 0;
        e.style.top = 0;
        e.style.bottom = 0;
    }

    /// <summary>Clear in the middle, solid toward the edges, and solid all along the texture's border.</summary>
    private static Texture2D Vignette()
    {
        if (_vignette != null) return _vignette;
        _vignette = Radial(256, (r, x, y) =>
        {
            // r for an ellipse that fills the texture: 0.5 at the middle of each side.
            float a = Mathf.Clamp01((r - 0.25f) / 0.3f);
            return a * a;
        });
        return _vignette;
    }

    /// <summary>A four-point glint: a bright core, a soft halo and thin rays along the axes.</summary>
    private static Texture2D Dot()
    {
        if (_dot != null) return _dot;
        _dot = Radial(64, (r, x, y) =>
        {
            float core = Mathf.Clamp01(1f - r / 0.1f);
            float halo = Mathf.Clamp01(1f - r / 0.3f);
            float ax = Mathf.Abs(x);
            float ay = Mathf.Abs(y);
            float rays = Mathf.Max(
                Mathf.Exp(-ax / 0.015f) * Mathf.Clamp01(1f - ay / 0.5f),
                Mathf.Exp(-ay / 0.015f) * Mathf.Clamp01(1f - ax / 0.5f));
            return Mathf.Max(core, Mathf.Max(halo * halo * 0.5f, rays));
        });
        return _dot;
    }

    /// <summary>A white texture whose alpha is f(radius, x, y); x and y run -0.5..0.5.</summary>
    private static Texture2D Radial(int size, System.Func<float, float, float, float> alpha)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontUnloadUnusedAsset,
        };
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

    public static void Teardown()
    {
        if (_vignette != null) Object.Destroy(_vignette);
        if (_dot != null) Object.Destroy(_dot);
        _vignette = null;
        _dot = null;
    }
}
