using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

using PuckForge;

namespace ToastersRinkCompanion.forge;

/// <summary>
/// Outlines a selected object by inverted hull, one hull per renderer it finds.
///
/// One hull per renderer rather than one for the whole object, each parented to the renderer
/// it copies. That is what makes multi-part objects work: a player is a head, a torso and
/// legs at different transforms, and a door keeps its panel on an offset child. Hulling only
/// the root, or copying a child's mesh and drawing it at the root, is how selecting a player
/// used to produce a giant cyan head floating in the middle of them.
///
/// Skinned renderers are baked every frame. A SkinnedMeshRenderer deforms its mesh from a
/// bone hierarchy and has no static mesh to copy, so BakeMesh snapshots the current pose —
/// which for a skating player has to be re-taken continuously, unlike the ghost head where
/// one snapshot is the whole point.
///
/// A wireframe box is the last resort, for objects with no renderers at all. Edges only: a
/// solid box hides what it is meant to be pointing at.
/// </summary>
public class OutlineHull
{
    /// <summary>Above this, outlining every part costs more than it communicates.</summary>
    private const int MaxParts = 12;

    private readonly float expansion;
    private readonly Color color;

    private class Part
    {
        public GameObject Object;
        public MeshFilter Filter;
        public SkinnedMeshRenderer Source;
        public Mesh Baked;
    }

    private readonly List<Part> parts = new List<Part>();

    private Transform current;
    private GameObject box;
    private bool boxMode;

    /// <summary>
    /// A hash of the meshes the hull was built from, re-checked periodically.
    ///
    /// A hull is a one-time copy of its target's mesh, so changing a piece's shape left the
    /// old silhouette outlining the new object. Show() cannot catch it — the target is the
    /// same Transform throughout — so the hull watches what it copied instead of what it is
    /// attached to. Four times a second, because a shape swap is a deliberate act and
    /// nobody notices a quarter second.
    /// </summary>
    private int meshSignature;
    private float nextSignatureCheck;
    private const float SignatureInterval = 0.25f;

    private static Mesh wireCube;

    public OutlineHull(Color color, float expansion = 1.05f)
    {
        this.color = color;
        this.expansion = expansion;
    }

    public void Show(Transform target)
    {
        if (target == current) return;

        Clear();
        current = target;

        if (target == null) return;

        Rebuild();
    }

    private void Rebuild()
    {
        BuildParts(current);
        meshSignature = Signature();
        nextSignatureCheck = Time.unscaledTime + SignatureInterval;

        // Nothing to copy — a collider with no visual. Box it so the selection still reads.
        if (parts.Count == 0)
        {
            boxMode = true;
            EnsureBox();
            if (box != null) box.SetActive(UpdateBox());
        }
    }

    private int Signature()
    {
        if (current == null) return 0;

        int hash = 17;
        foreach (MeshFilter filter in current.GetComponentsInChildren<MeshFilter>())
        {
            if (filter == null || filter.sharedMesh == null) continue;
            // GetInstanceID is an obsolete-error on b1494's Unity; Object.GetHashCode is the
            // same per-object identity.
            hash = hash * 31 + filter.sharedMesh.GetHashCode();
        }
        return hash;
    }

    /// <summary>
    /// Per-frame upkeep: re-bake skinned parts and re-fit the box. Rigid parts are parented
    /// and need nothing.
    /// </summary>
    public void Tick()
    {
        if (current == null) return;

        if (Time.unscaledTime >= nextSignatureCheck)
        {
            nextSignatureCheck = Time.unscaledTime + SignatureInterval;

            if (Signature() != meshSignature)
            {
                Transform target = current;
                Clear();
                current = target;
                Rebuild();
                return;
            }
        }

        foreach (Part part in parts)
        {
            if (part.Source == null || part.Filter == null) continue;

            part.Source.BakeMesh(part.Baked, true);
            part.Filter.mesh = part.Baked;
        }

        if (boxMode && box != null)
            box.SetActive(UpdateBox());
    }

    private void BuildParts(Transform target)
    {
        foreach (MeshFilter filter in target.GetComponentsInChildren<MeshFilter>())
        {
            if (parts.Count >= MaxParts) return;
            if (filter == null || filter.sharedMesh == null) continue;

            var renderer = filter.GetComponent<MeshRenderer>();
            if (renderer == null || !renderer.enabled) continue;

            AddPart(filter.transform, filter.sharedMesh, null);
        }

        foreach (SkinnedMeshRenderer skinned in target.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            if (parts.Count >= MaxParts) return;
            if (skinned == null || skinned.sharedMesh == null || !skinned.enabled) continue;

            // Baked meshes land in the renderer's local space, so the hull parents there.
            var baked = new Mesh();
            skinned.BakeMesh(baked, true);
            AddPart(skinned.transform, baked, skinned);
        }
    }

    private void AddPart(Transform parent, Mesh mesh, SkinnedMeshRenderer source)
    {
        var go = new GameObject("OutlineHullPart");

        // Forge's own decoration, not part of the piece. Without this the material picker
        // repaints the outline along with the object it is outlining.
        go.AddComponent<ForgeOverlay>();

        var filter = go.AddComponent<MeshFilter>();
        filter.mesh = mesh;

        var renderer = go.AddComponent<MeshRenderer>();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.material = MakeMaterial(cull: true);

        go.transform.SetParent(parent, false);
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one * expansion;

        parts.Add(new Part
        {
            Object = go,
            Filter = filter,
            Source = source,
            Baked = source != null ? mesh : null,
        });
    }

    // =========
    //  Fallback box
    // =========

    private void EnsureBox()
    {
        if (box != null) return;

        box = new GameObject("OutlineBox");
        box.AddComponent<ForgeOverlay>();
        box.AddComponent<MeshFilter>().mesh = WireCube();

        var renderer = box.AddComponent<MeshRenderer>();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.material = MakeMaterial(cull: false);

        box.SetActive(false);
    }

    private bool UpdateBox()
    {
        Bounds? combined = null;

        foreach (Collider collider in current.GetComponentsInChildren<Collider>())
        {
            if (collider == null || !collider.enabled || collider.isTrigger) continue;

            combined = combined.HasValue
                ? Encapsulate(combined.Value, collider.bounds)
                : collider.bounds;
        }

        if (!combined.HasValue) return false;

        box.transform.position = combined.Value.center;
        box.transform.rotation = Quaternion.identity;
        box.transform.localScale = combined.Value.size * expansion;
        return true;
    }

    private static Bounds Encapsulate(Bounds a, Bounds b)
    {
        a.Encapsulate(b);
        return a;
    }

    /// <summary>
    /// A unit cube of twelve lines. MeshTopology.Lines rather than triangles, so it draws as
    /// a cage — a solid box would hide the thing it is pointing at.
    /// </summary>
    private static Mesh WireCube()
    {
        if (wireCube != null) return wireCube;

        var vertices = new Vector3[8];
        for (int i = 0; i < 8; i++)
        {
            vertices[i] = new Vector3(
                (i & 1) == 0 ? -0.5f : 0.5f,
                (i & 2) == 0 ? -0.5f : 0.5f,
                (i & 4) == 0 ? -0.5f : 0.5f
            );
        }

        int[] edges =
        {
            0, 1, 1, 3, 3, 2, 2, 0,
            4, 5, 5, 7, 7, 6, 6, 4,
            0, 4, 1, 5, 2, 6, 3, 7,
        };

        wireCube = new Mesh { name = "OutlineWireCube" };
        wireCube.vertices = vertices;
        wireCube.SetIndices(edges, MeshTopology.Lines, 0);
        wireCube.RecalculateBounds();

        return wireCube;
    }

    // =========
    //  Lifetime
    // =========

    public void Hide() => Clear();

    public void Destroy()
    {
        Clear();

        if (box == null) return;
        Object.Destroy(box);
        box = null;
    }

    private void Clear()
    {
        foreach (Part part in parts)
        {
            if (part.Object != null) Object.Destroy(part.Object);
            if (part.Baked != null) Object.Destroy(part.Baked);
        }
        parts.Clear();

        current = null;
        boxMode = false;

        if (box != null) box.SetActive(false);
    }

    private Material MakeMaterial(bool cull)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
                     ?? Shader.Find("Unlit/Color")
                     ?? Shader.Find("Universal Render Pipeline/Lit");

        if (shader == null) return null;

        var material = new Material(shader);
        material.color = color;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);

        // Front-face culling is what turns a scaled copy into an outline: near faces are
        // discarded, leaving only the far side visible past the target's silhouette. Lines
        // have no facing, so the box must not cull or it disappears.
        if (cull) material.SetFloat("_Cull", (float)CullMode.Front);

        return material;
    }
}
