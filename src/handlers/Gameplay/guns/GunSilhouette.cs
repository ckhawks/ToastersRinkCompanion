using UnityEngine;

namespace ToastersRinkCompanion.handlers.guns;

/// <summary>
/// Flat side-on silhouette of a gun model, for the killfeed. Rasterized in C# straight
/// from the mesh triangles rather than rendered with a camera, so it needs no layer, no
/// render texture and no frame to wait for.
///
/// The view looks down -X at the gun's right side: model +Z (the barrel) runs to the right
/// of the image, +Y up. Drawn at <see cref="Supersample"/> times the size and box-filtered
/// down, which is all the anti-aliasing a white shape needs.
/// </summary>
public static class GunSilhouette
{
    private const int Supersample = 3;
    private const int Padding = 2;

    /// <param name="prototype">Loaded model root; meshes under it, at any depth.</param>
    /// <param name="flipped">Whether the model is drawn turned 180 degrees about Y.</param>
    /// <param name="maxWidth">Output width in pixels; height follows the gun's proportions.</param>
    public static Texture2D Build(GameObject prototype, bool flipped, int maxWidth, int maxHeight)
    {
        var filters = prototype.GetComponentsInChildren<MeshFilter>(true);

        // Split-off parts (the magazine) sit under their own child transform; bring every
        // vertex into the root's space.
        var toRoot = new Matrix4x4[filters.Length];
        for (int i = 0; i < filters.Length; i++)
            toRoot[i] = prototype.transform.worldToLocalMatrix * filters[i].transform.localToWorldMatrix;

        // Bounds of the projected (z, y) points.
        float minU = float.MaxValue;
        float maxU = float.MinValue;
        float minV = float.MaxValue;
        float maxV = float.MinValue;

        for (int f = 0; f < filters.Length; f++)
        {
            var mesh = filters[f].sharedMesh;
            if (mesh == null) continue;

            foreach (var raw in mesh.vertices)
            {
                var p = toRoot[f].MultiplyPoint3x4(raw);
                float u = flipped ? -p.z : p.z;
                minU = Mathf.Min(minU, u);
                maxU = Mathf.Max(maxU, u);
                minV = Mathf.Min(minV, p.y);
                maxV = Mathf.Max(maxV, p.y);
            }
        }

        float spanU = Mathf.Max(0.0001f, maxU - minU);
        float spanV = Mathf.Max(0.0001f, maxV - minV);

        float scale = Mathf.Min((maxWidth - Padding * 2) / spanU, (maxHeight - Padding * 2) / spanV);
        int width = Mathf.Max(4, Mathf.CeilToInt(spanU * scale) + Padding * 2);
        int height = Mathf.Max(4, Mathf.CeilToInt(spanV * scale) + Padding * 2);

        int bigWidth = width * Supersample;
        int bigHeight = height * Supersample;
        float bigScale = scale * Supersample;
        float offset = Padding * Supersample;

        var coverage = new bool[bigWidth * bigHeight];

        for (int f = 0; f < filters.Length; f++)
        {
            var mesh = filters[f].sharedMesh;
            if (mesh == null) continue;

            var vertices = mesh.vertices;
            for (int i = 0; i < vertices.Length; i++) vertices[i] = toRoot[f].MultiplyPoint3x4(vertices[i]);

            var points = new Vector2[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                float u = flipped ? -vertices[i].z : vertices[i].z;
                points[i] = new Vector2((u - minU) * bigScale + offset, (vertices[i].y - minV) * bigScale + offset);
            }

            var triangles = mesh.triangles;
            for (int t = 0; t + 2 < triangles.Length; t += 3)
                Fill(coverage, bigWidth, bigHeight, points[triangles[t]], points[triangles[t + 1]], points[triangles[t + 2]]);
        }

        var pixels = new Color32[width * height];
        int samples = Supersample * Supersample;

        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int covered = 0;
            for (int sy = 0; sy < Supersample; sy++)
            for (int sx = 0; sx < Supersample; sx++)
                if (coverage[(y * Supersample + sy) * bigWidth + x * Supersample + sx]) covered++;

            pixels[y * width + x] = new Color32(255, 255, 255, (byte)(covered * 255 / samples));
        }

        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }

    /// <summary>Marks every sample whose centre is inside the triangle, either winding.</summary>
    private static void Fill(bool[] coverage, int width, int height, Vector2 a, Vector2 b, Vector2 c)
    {
        int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))));
        int maxX = Mathf.Min(width - 1, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))));
        int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))));
        int maxY = Mathf.Min(height - 1, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))));

        float area = Edge(a, b, c);
        if (Mathf.Abs(area) < 1e-6f) return;

        for (int y = minY; y <= maxY; y++)
        for (int x = minX; x <= maxX; x++)
        {
            var p = new Vector2(x + 0.5f, y + 0.5f);
            float w0 = Edge(b, c, p);
            float w1 = Edge(c, a, p);
            float w2 = Edge(a, b, p);

            bool inside = area > 0f
                ? w0 >= 0f && w1 >= 0f && w2 >= 0f
                : w0 <= 0f && w1 <= 0f && w2 <= 0f;

            if (inside) coverage[y * width + x] = true;
        }
    }

    private static float Edge(Vector2 a, Vector2 b, Vector2 p) => (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
}
