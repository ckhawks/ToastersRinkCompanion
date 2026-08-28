using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

using PuckForge;

namespace ToastersRinkCompanion.forge;

/// <summary>
/// What Forge can see that nobody else can: an outline round the selected object, and a disc
/// marking where the cursor meets the world.
///
/// Entirely local. None of this is networked, because none of it is world state — it is the
/// editor's own furniture, and drawing it server-side would put one player's cursor on
/// everyone's screen.
///
/// The outline is an inverted hull, the same trick as the grab highlight: a copy of the mesh
/// scaled slightly up with front faces culled, so only the rim past the object's own
/// silhouette shows. A different colour from the grab outline, since the two mean different
/// things and can both be on screen.
/// </summary>
public class ForgeVisuals : MonoBehaviour
{
    private static readonly Color SelectionColor = new Color(0.35f, 0.95f, 1f, 1f);
    private static readonly Color CursorColor = new Color(1f, 0.85f, 0.3f, 0.55f);

    private const float HullExpansion = 1.06f;
    private const float CursorSize = 0.45f;

    /// <summary>
    /// One hull per selected object, pooled by index.
    ///
    /// Pooled rather than created and destroyed per change: a hull builds a mesh copy for
    /// every renderer it finds, so churning them as a box selection grows would rebuild
    /// dozens of meshes a frame. Hulls past the end of the selection are told to show
    /// nothing and kept for next time.
    ///
    /// Index-pooled only works because the selection order is stable. If it were re-sorted
    /// each frame every hull would be reassigned to a different object and rebuild anyway.
    /// </summary>
    private readonly List<OutlineHull> outlines = new List<OutlineHull>();

    private GameObject cursor;

    private void Awake()
    {
        BuildCursor();
    }

    private void OnDestroy()
    {
        foreach (OutlineHull outline in outlines)
            outline?.Destroy();

        outlines.Clear();

        if (cursor != null) Destroy(cursor);
    }

    /// <summary>
    /// The bounds box has to be re-fitted every frame: unlike a parented hull it does not
    /// follow its target on its own, and a skating player changes shape as well as position.
    /// </summary>
    private void LateUpdate()
    {
        foreach (OutlineHull outline in outlines)
            outline?.Tick();
    }

    /// <summary>
    /// Outline these objects, or clear with null or an empty list. Uses the same hull as the
    /// grab highlight so the two look identical, rather than two implementations drifting.
    /// </summary>
    public void SetSelection(IReadOnlyList<Transform> targets)
    {
        int count = targets?.Count ?? 0;

        while (outlines.Count < count)
            outlines.Add(new OutlineHull(SelectionColor, HullExpansion));

        for (int i = 0; i < outlines.Count; i++)
            outlines[i].Show(i < count ? targets[i] : null);
    }

    /// <summary>Put the cursor disc on a surface, or hide it.</summary>
    public void SetCursor(bool visible, Vector3 point, Vector3 normal)
    {
        if (cursor == null) return;

        cursor.SetActive(visible);
        if (!visible) return;

        // Lifted a little off the surface it landed on, or it z-fights with the ice.
        cursor.transform.position = point + normal * 0.02f;
        cursor.transform.rotation = Quaternion.FromToRotation(Vector3.up, normal);
    }

    private void BuildCursor()
    {
        cursor = new GameObject("ForgeCursor");
        cursor.AddComponent<MeshFilter>().mesh = PieceVisuals.GetMesh(PieceShape.Cylinder);

        var renderer = cursor.AddComponent<MeshRenderer>();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.material = MakeMaterial(CursorColor, cullFront: false, transparent: true);

        // A flat disc rather than a sphere: it lies on whatever surface it lands on, which
        // reads as a cursor rather than as another object floating in the scene.
        cursor.transform.localScale = new Vector3(CursorSize, 0.01f, CursorSize);
        cursor.SetActive(false);
    }

    private static Material MakeMaterial(Color color, bool cullFront, bool transparent)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
                     ?? Shader.Find("Unlit/Color")
                     ?? Shader.Find("Universal Render Pipeline/Lit");

        if (shader == null) return null;

        var material = new Material(shader);
        material.color = color;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);

        if (cullFront)
            material.SetFloat("_Cull", (float)CullMode.Front);

        if (transparent)
        {
            // The standard URP transparent setup. Without it a URP shader ignores alpha
            // entirely and the cursor renders as a solid disc.
            if (material.HasProperty("_Surface")) material.SetFloat("_Surface", 1f);
            if (material.HasProperty("_SrcBlend")) material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (material.HasProperty("_DstBlend")) material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (material.HasProperty("_ZWrite")) material.SetFloat("_ZWrite", 0f);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = (int)RenderQueue.Transparent;
        }

        return material;
    }
}
