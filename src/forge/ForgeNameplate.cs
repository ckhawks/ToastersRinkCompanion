using System;
using PuckForge;
using TMPro;
using ToastersRinkCompanion.collectibles;
using UnityEngine;

namespace ToastersRinkCompanion.forge;

/// <summary>
/// The floating name over a dropped collectible.
///
/// Built from Companion's own `collectiblenamecanvas` prefab and coloured from its own rarity
/// palette, so a dropped item reads exactly like a shown one — because it is literally the
/// same prefab and the same colours. Duplicating the look would have meant two things to keep
/// in step every time the palette moved.
///
/// Where it differs from CollectibleRenderer is what it is attached to. A shown item sits on
/// a display that never moves, so that code positions its text in world space relative to the
/// ground. A dropped item is a physics object that can be shot across the rink, so the plate
/// is PARENTED to it and only its rotation is per-frame. That also means it cannot be left
/// behind when the piece despawns.
/// </summary>
public static class ForgeNameplate
{
    /// <summary>The child Forge parents a plate under, and how it finds one already there.</summary>
    private const string ChildName = "ForgeNameplate";

    /// <summary>Matches the scale CollectibleRenderer draws its billboard at.</summary>
    private const float TextScale = 0.006f;

    /// <summary>The smaller line, relative to the main one.</summary>
    private const float SubLineScale = 0.5f;

    private const float LineSpacing = 4f;

    /// <summary>
    /// Give a piece a nameplate, update the one it has, or take it away.
    ///
    /// Called from the descriptor pass, which runs whenever anything anywhere changes — so
    /// the common cases (no plate wanted, plate already correct) have to cost nothing.
    /// </summary>
    public static void Apply(GameObject piece, string label, string sublabel, string rarity)
    {
        if (piece == null) return;

        Transform existing = piece.transform.Find(ChildName);

        if (string.IsNullOrEmpty(label))
        {
            if (existing != null) UnityEngine.Object.Destroy(existing.gameObject);
            return;
        }

        var plate = existing != null ? existing.GetComponent<ForgeNameplateBillboard>() : null;

        // Already saying the right thing. This is the path taken on almost every call.
        if (plate != null && plate.Matches(label, sublabel, rarity)) return;

        if (existing != null) UnityEngine.Object.Destroy(existing.gameObject);

        try
        {
            Build(piece, label, sublabel, rarity);
        }
        catch (Exception e)
        {
            // A piece with no nameplate is a great deal better than a piece that threw on
            // every descriptor broadcast.
            Plugin.LogError($"ForgeNameplate: could not label '{label}': {e.Message}");
        }
    }

    private static void Build(GameObject piece, string label, string sublabel, string rarity)
    {
        GameObject prefab = CollectiblePrefabs.billboardTextPrefab;
        if (prefab == null) return;

        var holder = new GameObject(ChildName);
        holder.transform.SetParent(piece.transform, false);

        // Forge's own decoration, not geometry. Without this the material picker repaints the
        // nameplate along with the piece.
        holder.AddComponent<ForgeOverlay>();

        GameObject billboard = UnityEngine.Object.Instantiate(prefab, holder.transform);
        billboard.transform.localPosition = Vector3.zero;

        TMP_Text main = billboard.GetComponentInChildren<TMP_Text>();
        if (main == null)
        {
            UnityEngine.Object.Destroy(holder);
            return;
        }

        TMP_Text sub = null;
        if (!string.IsNullOrEmpty(sublabel))
        {
            GameObject clone = UnityEngine.Object.Instantiate(main.gameObject, billboard.transform);
            sub = clone.GetComponent<TMP_Text>();
        }

        // Stack them from a shared top edge, the way CollectibleRenderer does, so the two
        // lines sit together rather than overlapping.
        RectTransform mainRect = main.rectTransform;
        mainRect.pivot = new Vector2(0.5f, 1f);
        mainRect.anchorMin = new Vector2(0.5f, 1f);
        mainRect.anchorMax = new Vector2(0.5f, 1f);
        mainRect.anchoredPosition = Vector2.zero;

        main.enableAutoSizing = false;
        main.alignment = TextAlignmentOptions.Center;
        main.text = label;
        main.color = CollectiblesConstants.GetColor(rarity);
        main.ForceMeshUpdate();

        if (sub != null)
        {
            RectTransform subRect = sub.rectTransform;
            subRect.pivot = new Vector2(0.5f, 1f);
            subRect.anchorMin = new Vector2(0.5f, 1f);
            subRect.anchorMax = new Vector2(0.5f, 1f);
            subRect.sizeDelta = mainRect.sizeDelta;
            subRect.anchoredPosition = new Vector2(0f, -main.preferredHeight - LineSpacing);

            sub.enableAutoSizing = false;
            sub.alignment = TextAlignmentOptions.Center;
            sub.fontSize = main.fontSize * SubLineScale;
            sub.text = sublabel;
            sub.color = Color.white;
        }

        var driver = holder.AddComponent<ForgeNameplateBillboard>();
        driver.Remember(label, sublabel, rarity);
        driver.Billboard = billboard.transform;
        driver.Piece = piece.transform;
        driver.Scale = TextScale;
    }
}

/// <summary>
/// Keeps a nameplate above its piece and facing the camera.
///
/// The scale is undone every frame against the piece's own. A plate is parented to the piece
/// so it follows it, but that also means it inherits the piece's scale — and a collectible's
/// size is a descriptor field, so without this the text on a big item would be enormous and
/// the text on a small one unreadable. Dividing it back out keeps every plate the same size
/// on screen, which is what a label is for.
/// </summary>
public class ForgeNameplateBillboard : MonoBehaviour
{
    public Transform Billboard;
    public Transform Piece;
    public float Scale = 0.006f;

    private string label;
    private string sublabel;
    private string rarity;

    public void Remember(string newLabel, string newSublabel, string newRarity)
    {
        label = newLabel;
        sublabel = newSublabel;
        rarity = newRarity;
    }

    public bool Matches(string otherLabel, string otherSublabel, string otherRarity) =>
        label == otherLabel && sublabel == otherSublabel && rarity == otherRarity;

    private void LateUpdate()
    {
        if (Billboard == null || Piece == null) return;

        Camera camera = Camera.main;
        if (camera == null) return;

        Vector3 pieceScale = Piece.lossyScale;

        // Sit above the piece's top. Scale-aware, because the piece's height IS its scale for
        // a primitive, and a collectible's scale varies with the item.
        float top = Mathf.Max(0.05f, pieceScale.y * 0.5f);
        transform.localPosition = new Vector3(0f, top + Clearance / Mathf.Max(0.01f, pieceScale.y), 0f);

        // Undo the inherited scale so every plate reads the same size.
        Billboard.localScale = new Vector3(
            Scale / Mathf.Max(0.01f, pieceScale.x),
            Scale / Mathf.Max(0.01f, pieceScale.y),
            Scale / Mathf.Max(0.01f, pieceScale.z));

        // Face the camera, in world space, ignoring however the piece is tumbling.
        Billboard.rotation = camera.transform.rotation;
    }

    private const float Clearance = 0.35f;
}
