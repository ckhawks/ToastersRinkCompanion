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

    /// <summary>
    /// Gap between the two lines, in the billboard canvas's own units.
    ///
    /// 0.15, matching CollectibleRenderer. It was 4, which is enormous in this space — the
    /// owner line was flung so far below the name that it went through the floor.
    /// </summary>
    private const float LineSpacing = 0.15f;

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
/// Keeps a nameplate where Companion's collectible plates live: low, in front, facing you.
///
/// =========================================================================
///  Why nothing here is a local transform
/// =========================================================================
///
/// The plate is a CHILD of the piece, purely so it dies with it — a dropped item can be shot
/// into a wall and despawned, and a plate parented to nothing would be left floating. But
/// being a child means inheriting position, rotation and scale, and all three are wrong:
///
///   - Rotation. A dropped collectible is a physics object and it TUMBLES. An inherited
///     rotation put the text on its side and then upside down as the item rolled.
///   - Scale. A collectible's size is a descriptor field, so an inherited scale made the text
///     on a big item enormous and on a small one unreadable.
///   - Position. Sitting on top of the object is not where these plates go.
///
/// So every frame this writes WORLD position, WORLD rotation and a compensated local scale,
/// which makes the parenting a lifetime relationship and nothing more.
///
/// The placement matches CollectibleRenderer: taken to the ground under the object, lifted a
/// little, and pushed towards the viewer so the text sits in front of the item rather than
/// inside it. That is what these labels look like everywhere else in the game, and the point
/// of reusing the prefab was to look the same.
/// </summary>
public class ForgeNameplateBillboard : MonoBehaviour
{
    /// <summary>
    /// How far off the ground the text floats. 0.7, the value CollectibleRenderer uses.
    ///
    /// It has to clear the ground by more than it looks like it should, because the text
    /// HANGS from this point rather than sitting on it — both lines are pivoted at their top
    /// edge so they stack downwards. At 0.35 the anchor was above the ice and the writing was
    /// under it.
    /// </summary>
    private const float GroundOffset = 0.7f;

    /// <summary>
    /// How far towards the camera the plate is pushed, before the object's own size.
    ///
    /// Text drawn at the object's own position intersects it — the item is solid and the
    /// letters are flat. Pushing along the ground vector to the camera puts the plate in
    /// front, which is both readable and what Companion already does.
    /// </summary>
    private const float CameraPush = 0.5f;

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

        // The ground under the item, not the item. A tumbling object's origin wanders; the
        // spot beneath it does not.
        Vector3 ground = new Vector3(Piece.position.x, Piece.position.y - pieceScale.y * 0.5f, Piece.position.z);

        Vector3 toCamera = camera.transform.position - ground;
        toCamera.y = 0f;

        Vector3 push = toCamera.sqrMagnitude > 0.001f
            ? toCamera.normalized * (CameraPush + Mathf.Max(pieceScale.x, pieceScale.z) * 0.5f)
            : Vector3.zero;

        // World space throughout, so none of the piece's own transform reaches the text.
        Billboard.position = ground + Vector3.up * GroundOffset + push;
        Billboard.rotation = camera.transform.rotation;

        // Undo the inherited scale so every plate reads the same size on screen, whatever the
        // item's own size is.
        Billboard.localScale = new Vector3(
            Scale / Mathf.Max(0.01f, pieceScale.x),
            Scale / Mathf.Max(0.01f, pieceScale.y),
            Scale / Mathf.Max(0.01f, pieceScale.z));
    }
}
