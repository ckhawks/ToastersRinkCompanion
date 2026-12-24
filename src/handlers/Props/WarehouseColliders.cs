using System.Collections.Generic;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The colliders of warehouse hockey: the level's boards go, its ice collider is stretched to the
/// hangar walls (so there are no seams, and whatever looks it up by name still finds it), and the
/// walls and spectator booths become solid. No roof: that is the Roof Collision modifier's.
///
/// Measured from the game's hangar.glb and crowd_booth.glb. Level Default scales the hangar by 1.2, so
/// its walls are at x +/-33.75 and z +/-52.5. The five booths on each side stand end to end: rows
/// climbing 0.5 m per metre from x 28 to a 2 m deck, open toward the rink, with a railing at both
/// ends of every booth.
///
/// Suite's copy (src/modifiers/map/WarehouseColliders.cs) must stay identical apart from the namespace.
/// </summary>
public static class WarehouseColliders
{
    // Flush with the rafter posts, which stand 0.75 m out from the side walls: nothing to snag on.
    private const float WallX = 33f;
    private const float WallZ = 52.4f;
    private const float WallThickness = 5f;
    private const float WallBottom = -5f;
    private const float WallTop = 30f;

    // The level's ice collider reaches x +/-28.5, z +/-51.7.
    private static readonly Vector3 IceStretch = new Vector3(1.3f, 1f, 1.1f);

    private const float BoothLength = 12.72f;
    private const int BoothsPerSide = 5;
    private const float BoothHalfRow = BoothLength * BoothsPerSide / 2f;
    private const float RailingThickness = 0.15f;

    // Cross-sections, x from the rink's centre line and y up. The ramp runs over the step edges.
    private static readonly Vector2[] BoothProfile =
    {
        new Vector2(27f, 0f),
        new Vector2(31f, 2f),
        new Vector2(WallX + 1f, 2f),
        new Vector2(WallX + 1f, -1f),
        new Vector2(27f, -1f),
    };

    private static readonly Vector2[] RailingProfile =
    {
        new Vector2(28f, 0f),
        new Vector2(28f, 1.25f),
        new Vector2(31.5f, 3f),
        new Vector2(WallX + 1f, 3f),
        new Vector2(WallX + 1f, 0f),
    };

    private static GameObject _root;
    private static readonly List<Mesh> _meshes = new List<Mesh>();
    private static readonly List<Collider> _disabledBoards = new List<Collider>();
    private static Transform _ice;
    private static Vector3 _iceScale;

    /// <summary>Swaps the rink's boards for the warehouse. False if the level's colliders aren't there.</summary>
    public static bool Place()
    {
        Remove();

        Collider boards = null;
        Collider ice = null;
        foreach (var collider in UnityEngine.Object.FindObjectsByType<Collider>(FindObjectsSortMode.None))
        {
            if (collider.gameObject.name == "Barrier Collider") boards = collider;
            else if (collider.gameObject.name == "Bottom Collider") ice = collider;
        }
        if (boards == null || ice == null) return false;

        _root = new GameObject("Warehouse Colliders");

        float height = WallTop - WallBottom;
        float middle = (WallTop + WallBottom) / 2f;
        foreach (int side in new[] { -1, 1 })
        {
            AddBox("Warehouse Side Wall", boards,
                new Vector3(side * (WallX + WallThickness / 2f), middle, 0f),
                new Vector3(WallThickness, height, 2f * (WallZ + WallThickness)));
            AddBox("Warehouse End Wall", boards,
                new Vector3(0f, middle, side * (WallZ + WallThickness / 2f)),
                new Vector3(2f * (WallX + WallThickness), height, WallThickness));

            AddPrism("Warehouse Booths", ice, BoothProfile, side, -BoothHalfRow, BoothHalfRow);
            for (int i = 0; i <= BoothsPerSide; i++)
            {
                float z = -BoothHalfRow + i * BoothLength;
                AddPrism("Warehouse Railing", boards, RailingProfile, side, z - RailingThickness / 2f, z + RailingThickness / 2f);
            }
        }

        _ice = ice.transform;
        _iceScale = _ice.localScale;
        _ice.localScale = Vector3.Scale(_iceScale, IceStretch);

        if (boards.enabled)
        {
            boards.enabled = false;
            _disabledBoards.Add(boards);
        }
        Physics.SyncTransforms();
        return true;
    }

    /// <summary>Puts the rink's own colliders back. Safe to call when nothing is placed.</summary>
    public static void Remove()
    {
        if (_root != null)
        {
            // Destroy waits for the end of the frame; stop colliding now.
            _root.SetActive(false);
            UnityEngine.Object.Destroy(_root);
        }
        _root = null;

        foreach (var mesh in _meshes)
            if (mesh != null) UnityEngine.Object.Destroy(mesh);
        _meshes.Clear();

        if (_ice != null) _ice.localScale = _iceScale;
        _ice = null;

        foreach (var collider in _disabledBoards)
            if (collider != null) collider.enabled = true;
        _disabledBoards.Clear();
    }

    private static void AddBox(string name, Collider like, Vector3 center, Vector3 size)
    {
        var box = NewPart(name, like).AddComponent<BoxCollider>();
        box.center = center;
        box.size = size;
        box.sharedMaterial = like.sharedMaterial;
    }

    /// <summary>A convex cross-section run along z, on the +x side or mirrored to the -x side.</summary>
    private static void AddPrism(string name, Collider like, Vector2[] profile, int side, float fromZ, float toZ)
    {
        int n = profile.Length;
        var vertices = new Vector3[n * 2];
        for (int i = 0; i < n; i++)
        {
            vertices[i] = new Vector3(side * profile[i].x, profile[i].y, fromZ);
            vertices[n + i] = new Vector3(side * profile[i].x, profile[i].y, toZ);
        }

        // The collider is the convex hull of the points, so the winding doesn't matter.
        var triangles = new List<int>();
        for (int i = 0; i < n; i++)
        {
            int next = (i + 1) % n;
            triangles.AddRange(new[] { i, next, n + i, next, n + next, n + i });
            if (i > 0 && i < n - 1) triangles.AddRange(new[] { 0, i, i + 1, n, n + i + 1, n + i });
        }

        var mesh = new Mesh
        {
            name = name,
            vertices = vertices,
            triangles = triangles.ToArray(),
        };
        mesh.RecalculateBounds();
        _meshes.Add(mesh);

        var collider = NewPart(name, like).AddComponent<MeshCollider>();
        collider.convex = true;
        collider.sharedMesh = mesh;
        collider.sharedMaterial = like.sharedMaterial;
    }

    /// <summary>On the layer and with the tag of the level collider it stands in for (sticks slide along "Soft Collider").</summary>
    private static GameObject NewPart(string name, Collider like)
    {
        var part = new GameObject(name);
        part.transform.SetParent(_root.transform, false);
        part.layer = like.gameObject.layer;
        part.tag = like.gameObject.tag;
        return part;
    }
}
