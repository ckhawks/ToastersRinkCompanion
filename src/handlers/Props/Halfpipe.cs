using UnityEngine;
using UnityEngine.Rendering;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// Draws the puck halfpipe (halfpipe, { enabled }): Suite's curved boards, built from the same shape
/// (<see cref="HalfpipeShape"/>). Only a picture; the server does the colliding.
/// </summary>
public static class Halfpipe
{
    public const string MessageType = "halfpipe";

    // Lines along and up the curve, bending with it, and a color that deepens with height: a plain white
    // curve on white ice has nothing to read its depth from.
    private const int RibsRound = 130;
    private const int LinesUp = 6;
    private const int TextureWidth = 64;
    private const int TextureHeight = 384;
    private static readonly Color FootColor = new(0.80f, 0.89f, 0.96f);
    private static readonly Color TopColor = new(0.16f, 0.36f, 0.62f);
    private static readonly Color LineColor = new(0.05f, 0.16f, 0.34f);
    private static readonly Color FootLineColor = new(0.95f, 0.45f, 0.1f);

    private static GameObject _pipe;
    private static Mesh _mesh;
    private static Material _material;
    private static Texture2D _texture;

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<EnabledPayload>(MessageType, (_, payload) =>
        {
            Clear();
            if (payload.enabled) Build();
        });
    }

    /// <summary>The boards it stands against are somewhere else now.</summary>
    public static void OnRinkChanged()
    {
        if (_pipe == null) return;
        Clear();
        Build();
    }

    private static void Build()
    {
        Collider boards = HalfpipeShape.FindBoards();
        HalfpipeShape shape = boards != null ? HalfpipeShape.Measure(boards) : null;
        if (shape == null)
        {
            Plugin.LogError("Halfpipe: the level's boards weren't found; the pipe is invisible.");
            return;
        }

        _mesh = shape.BuildMesh();
        _material = new Material(Shader.Find("Universal Render Pipeline/Lit"))
        {
            name = "Halfpipe",
            mainTexture = _texture = PaintLines(),
            mainTextureScale = new Vector2(RibsRound, 1f),
        };
        _material.SetFloat("_Smoothness", 0.35f);
        _material.SetFloat("_Metallic", 0f);

        _pipe = new GameObject("Halfpipe");
        _pipe.AddComponent<MeshFilter>().sharedMesh = _mesh;
        var renderer = _pipe.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = _material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
    }

    /// <summary>One rib's width of the curve, foot to top.</summary>
    private static Texture2D PaintLines()
    {
        var pixels = new Color[TextureWidth * TextureHeight];
        for (int y = 0; y < TextureHeight; y++)
        {
            float up = (y + 0.5f) / TextureHeight;
            float toLine = Mathf.Abs(up * LinesUp - Mathf.Round(up * LinesUp)) / LinesUp;
            for (int x = 0; x < TextureWidth; x++)
            {
                Color color = Color.Lerp(FootColor, TopColor, up);
                bool rib = x < 2 || x >= TextureWidth - 2;
                if (rib || toLine < 0.006f) color = Color.Lerp(color, LineColor, 0.55f);
                // Where the ice stops being flat.
                if (up < 0.022f) color = FootLineColor;
                pixels[y * TextureWidth + x] = color;
            }
        }

        var texture = new Texture2D(TextureWidth, TextureHeight, TextureFormat.RGBA32, true)
        {
            name = "Halfpipe Lines",
            wrapModeU = TextureWrapMode.Repeat,
            wrapModeV = TextureWrapMode.Clamp,
            filterMode = FilterMode.Trilinear,
            anisoLevel = 8,
        };
        texture.SetPixels(pixels);
        texture.Apply(true, true);
        return texture;
    }

    public static void Clear()
    {
        if (_pipe != null) Object.Destroy(_pipe);
        if (_mesh != null) Object.Destroy(_mesh);
        if (_material != null) Object.Destroy(_material);
        if (_texture != null) Object.Destroy(_texture);
        _pipe = null;
        _mesh = null;
        _material = null;
        _texture = null;
    }
}
