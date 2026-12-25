using System.Collections.Generic;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>Meshes and materials for the goal blockers (GoalieShapes.cs), made in code.</summary>
public static class BlockerLook
{
    private const int DrumSides = 40;
    private const int CornerSteps = 4;

    // One tile of the brick texture: two bricks along, four courses up.
    private const float TileWidth = 0.76f;
    private const float TileHeight = 0.56f;
    private const int TilePixelsWide = 256;
    private const int TilePixelsHigh = 192;

    private static readonly Dictionary<(Vector3, float), Mesh> Boxes = new();
    private static Mesh _drum;
    private static Mesh _ball;
    private static Texture2D _bricks;
    private static Shader _lit;
    private static Shader _unlit;

    public static Mesh MeshFor(BlockerPart part)
    {
        switch (part.Shape)
        {
            case BlockerSolid.Drum:
                return _drum != null ? _drum : _drum = BlockerPart.DrumMesh(DrumSides);
            case BlockerSolid.Ball:
                if (_ball == null)
                {
                    GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    _ball = sphere.GetComponent<MeshFilter>().sharedMesh;
                    Object.Destroy(sphere);
                }

                return _ball;
            default:
                // Rounded ones are made at their size, so the corners stay round. The rest is scaled.
                Vector3 size = part.Rounding > 0f ? part.Size : Vector3.one;
                if (!Boxes.TryGetValue((size, part.Rounding), out Mesh box) || box == null)
                    Boxes[(size, part.Rounding)] = box = BoxMesh(size, part.Rounding);
                return box;
        }
    }

    /// <summary>A material of its own, for whoever draws the part to change and destroy.</summary>
    public static Material MaterialFor(BlockerPart part)
    {
        if (part.Glow != null)
        {
            if (_unlit == null) _unlit = Shader.Find("Universal Render Pipeline/Unlit");
            return new Material(_unlit) { color = part.Color };
        }

        if (_lit == null) _lit = Shader.Find("Universal Render Pipeline/Lit");
        var material = new Material(_lit) { color = part.Color };
        material.SetFloat("_Smoothness", part.Brick ? 0.1f : part.Smoothness);
        if (part.Brick) material.mainTexture = _bricks != null ? _bricks : _bricks = Bricks();
        return material;
    }

    public static Color Lit(Color color, float glow)
    {
        Color lit = glow > 0f ? color * glow : color * 0.18f;
        lit.a = 1f;
        return lit;
    }

    /// <summary>Keeps the bricks where they are on the wall while the pieces of it grow and shrink.</summary>
    public static void LayBricks(Material material, Vector3 fromBody, float bodyHeight, Vector3 size)
    {
        float left = fromBody.x - size.x * 0.5f;
        float bottom = fromBody.y + bodyHeight - size.y * 0.5f;
        material.mainTextureScale = new Vector2(size.x / TileWidth, size.y / TileHeight);
        material.mainTextureOffset = new Vector2(left / TileWidth, bottom / TileHeight);
    }

    private static Texture2D Bricks()
    {
        var random = new System.Random(7);
        const int across = 2, courses = 4, mortar = 4;
        const int brickWide = TilePixelsWide / across, brickHigh = TilePixelsHigh / courses;
        var shades = new float[courses, across];
        for (int row = 0; row < courses; row++)
            for (int brick = 0; brick < across; brick++)
                shades[row, brick] = 0.8f + (float)random.NextDouble() * 0.35f;

        var pixels = new Color[TilePixelsWide * TilePixelsHigh];
        for (int y = 0; y < TilePixelsHigh; y++)
        {
            int row = y / brickHigh;
            for (int x = 0; x < TilePixelsWide; x++)
            {
                int along = (x + (row % 2 == 0 ? 0 : brickWide / 2)) % TilePixelsWide;
                bool joint = y % brickHigh < mortar || along % brickWide < mortar;
                float grain = 0.92f + (float)random.NextDouble() * 0.12f;
                Color color = joint
                    ? new Color(0.72f, 0.7f, 0.66f) * grain
                    : new Color(0.62f, 0.22f, 0.15f) * (shades[row, along / brickWide] * grain);
                color.a = 1f;
                pixels[y * TilePixelsWide + x] = color;
            }
        }

        var texture = new Texture2D(TilePixelsWide, TilePixelsHigh, TextureFormat.RGBA32, true)
        {
            name = "Blocker Bricks",
            wrapMode = TextureWrapMode.Repeat,
            anisoLevel = 4,
        };
        texture.SetPixels(pixels);
        texture.Apply(true);
        return texture;
    }

    /// <summary>
    /// A box with rounded edges: a grid over each face, dense along the edges, pushed out to
    /// <paramref name="rounding"/> from a smaller box inside. Its texture runs left to right and up.
    /// </summary>
    private static Mesh BoxMesh(Vector3 size, float rounding)
    {
        Vector3 half = size * 0.5f;
        float radius = Mathf.Min(rounding, half.x * 0.98f, half.y * 0.98f, half.z * 0.98f);
        Vector3 inner = half - Vector3.one * radius;

        var points = new List<Vector3>();
        var normals = new List<Vector3>();
        var texture = new List<Vector2>();
        var triangles = new List<int>();
        for (int axis = 0; axis < 3; axis++)
        {
            for (int sign = -1; sign <= 1; sign += 2)
            {
                int u = (axis + 1) % 3, v = (axis + 2) % 3;
                List<float> across = Lines(half[u], radius), up = Lines(half[v], radius);
                int first = points.Count;
                foreach (float b in up)
                {
                    foreach (float a in across)
                    {
                        Vector3 onBox = Vector3.zero;
                        onBox[axis] = half[axis] * sign;
                        onBox[u] = a;
                        onBox[v] = b;

                        Vector3 normal = Vector3.zero;
                        normal[axis] = sign;
                        Vector3 point = onBox;
                        if (radius > 0f)
                        {
                            Vector3 core = Vector3.Max(-inner, Vector3.Min(inner, onBox));
                            normal = (onBox - core).normalized;
                            point = core + normal * radius;
                        }

                        points.Add(point);
                        normals.Add(normal);
                        texture.Add(new Vector2(point.x / size.x + 0.5f, point.y / size.y + 0.5f));
                    }
                }

                for (int j = 0; j < up.Count - 1; j++)
                {
                    for (int i = 0; i < across.Count - 1; i++)
                    {
                        int a = first + j * across.Count + i;
                        int b = a + 1, c = a + across.Count, d = c + 1;
                        triangles.AddRange(sign > 0 ? new[] { a, b, d, a, d, c } : new[] { a, d, b, a, c, d });
                    }
                }
            }
        }

        var mesh = new Mesh { name = "Blocker Box" };
        mesh.SetVertices(points);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, texture);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    private static List<float> Lines(float half, float radius)
    {
        if (radius <= 0f) return new List<float> { -half, half };

        var lines = new List<float>();
        for (int i = 0; i <= CornerSteps; i++) lines.Add(-half + radius * i / CornerSteps);
        for (int i = 0; i <= CornerSteps; i++) lines.Add(half - radius + radius * i / CornerSteps);
        return lines;
    }
}
