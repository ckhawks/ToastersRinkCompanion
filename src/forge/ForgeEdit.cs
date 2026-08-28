using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

using PuckForge;

namespace ToastersRinkCompanion.forge;

/// <summary>
/// The client half of god mode: point at things, drag them, resize them, delete them.
///
/// Deliberately keyboard and mouse rather than gizmos. A runtime translate/rotate gizmo means
/// drawing axis handles, hit-testing them, projecting drags onto the right axis and keeping
/// them a usable size at any distance — several hundred lines of fiddly maths for something
/// that, with a mouse and keyboard already in hand, is not obviously better than dragging on
/// the ground plane and nudging with keys. Gizmos can come later if placement actually feels
/// imprecise.
///
/// Selection and dragging happen locally because they have to be instant. Nothing actually
/// moves until the server agrees — every change is sent as a request and the object only
/// shifts when the authoritative pose comes back through the normal sync. That means edits
/// feel like they lag by a tick, and it is the right trade: the alternative is clients
/// disagreeing about where the world is.
///
/// The selection is a LIST, and everything downstream reads it as one. A single click is the
/// one-element case rather than a separate path, which is what stops move-one and move-many
/// drifting apart the way they would if the box select had been bolted on beside a
/// single-object field.
/// </summary>
public class ForgeEdit : MonoBehaviour
{
    private const float ScrollSpeed = 3f;
    private const float RotateStep = 15f;
    private const float ScaleStep = 1.15f;

    /// <summary>How often a drag reports. No point sending faster than the server ticks.</summary>
    private const float DragSendInterval = 0.02f;

    /// <summary>
    /// How far off the surface a newly spawned object starts. None: it lands exactly where
    /// you clicked.
    ///
    /// This went 0.5 -> 0.05 -> 0. Half a metre put everything in the air to fall back down,
    /// which read as the spawn missing the click; even a five-centimetre lift was visible as
    /// a small settle. A piece's origin is its base, not its centre, so a surface point is
    /// already the right place to put one and no clearance is needed.
    ///
    /// Kept as a named constant along the surface normal rather than deleted, because the one
    /// case that may yet want it is spawning onto a wall.
    /// </summary>
    private const float SpawnLift = 0f;

    /// <summary>
    /// Above this, a box select is refusing rather than obliging.
    ///
    /// Every selected object costs an outline hull, a pose in every drag message and a row
    /// of work per frame. Dragging a box round the whole rink is easy to do by accident, and
    /// silently taking the first two hundred objects is worse than saying no.
    /// </summary>
    private const int MaxSelection = 64;

    /// <summary>How far the pointer must travel, in pixels, before a press becomes a drag.</summary>
    private const float DragThreshold = 4f;

    /// <summary>Below this, a box drag was a click that wobbled. Deselects instead of selecting.</summary>
    private const float MinBoxSize = 6f;

    /// <summary>
    /// Everything currently selected, in the order it was selected.
    ///
    /// The first entry is the primary: the one whose values the panel shows and the one a
    /// drag measures its delta from. Order is stable so the outline hulls, which are pooled
    /// by index, do not get reassigned to different objects every frame.
    /// </summary>
    private readonly List<NetworkObject> selection = new List<NetworkObject>();

    private NetworkObject Primary => selection.Count > 0 ? selection[0] : null;

    /// <summary>
    /// The height the drag plane sits at, fixed when the drag begins.
    ///
    /// Separate from the object's height on purpose. Raising the plane also moves where the
    /// cursor ray crosses it — toward the camera as it rises — so scrolling used to drag the
    /// object closer as well as up. Pinning the plane at its starting height keeps the wheel
    /// purely vertical.
    /// </summary>
    private float dragPlaneHeight;

    private float dragHeight;
    private float nextDragSend;
    private bool dragging;

    /// <summary>
    /// Pressed on an object but not yet moving it.
    ///
    /// A click and a drag start identically, and treating the press itself as a drag meant
    /// selecting anything also nudged it — and snapped it to sit under the cursor, since the
    /// first pose sent was the raw plane point. The press only selects; motion begins once
    /// the pointer has actually travelled.
    /// </summary>
    private bool dragArmed;
    private Vector2 pressScreenPosition;
    private bool heldSent;

    /// <summary>
    /// Where the primary sat relative to the cursor, fixed when the drag begins.
    ///
    /// Without it, grabbing a crate by its corner teleports its centre to the pointer. With
    /// it, the object keeps the offset it was picked up at, which is what dragging anything
    /// anywhere else does.
    /// </summary>
    private Vector3 dragOffset;

    /// <summary>
    /// Where every selected object was when the drag began.
    ///
    /// A group drag moves each object by the same DELTA rather than to the same place. Sent
    /// as absolute poses, because the server takes absolute poses — but computed from these,
    /// so the arrangement the objects were in survives the move.
    /// </summary>
    private readonly List<Vector3> dragStartPositions = new List<Vector3>();

    // Box select.
    private bool boxSelecting;
    private bool boxAdditive;
    private Vector2 boxStart;

    private ForgeVisuals visuals;
    private bool spawnMenuOpen;
    private bool systemsOpen;
    private bool piecesListOpen;
    private bool controlsOpen = true;
    private PieceKind armedKind;
    private PieceShape armedShape = PieceShape.Cube;
    public bool HasArmedSpawn { get; private set; }
    public PieceShape ArmedShape => armedShape;

    /// <summary>
    /// Where this client believes the objects it is editing have got to, and until when.
    ///
    /// Every edit is a request that only takes effect once the server's pose comes back
    /// through the normal sync, which for a drag means watching the thing you are holding
    /// trail a round trip behind the cursor — and because the interpolator is also smoothing
    /// toward a target that moves every message, the trailing reads as rubber-banding rather
    /// than as lag.
    ///
    /// So the local client draws where it asked for, and lets the authoritative pose take
    /// over shortly after it stops asking. Nothing about world state changes: this is a
    /// render-time override on one screen, and if the server refuses the edit the objects
    /// spring back the moment the window lapses.
    /// </summary>
    private readonly List<NetworkObject> predictTargets = new List<NetworkObject>();
    private readonly List<Vector3> predictPositions = new List<Vector3>();
    private readonly List<Quaternion> predictRotations = new List<Quaternion>();
    private float predictUntil;

    /// <summary>Long enough to cover a round trip, short enough that a refused edit is obvious.</summary>
    private const float PredictWindow = 0.35f;

    /// <summary>The systems snapshot the server last sent, for the panel to show.</summary>
    public ForgeState State { get; private set; }
    public bool HasState { get; private set; }

    private bool stateRegistered;
    private bool deletedRegistered;
    private bool infoRegistered;
    private bool libraryRegistered;
    private bool libraryOpen;

    /// <summary>What is saved on the server. Empty until the library is opened and asked for.</summary>
    public readonly List<string> Worlds = new List<string>();
    public readonly List<string> Blueprints = new List<string>();

    /// <summary>
    /// The blueprint waiting to be stamped, if any.
    ///
    /// Armed exactly like a spawn, and for the same reason: placing needs a point in the
    /// world, and the only way to name one is to click it. Sharing the armed-click path
    /// means a blueprint and a piece are placed with the same gesture.
    /// </summary>
    public string ArmedBlueprint { get; private set; }

    /// <summary>
    /// Who placed and last edited the selected piece, once the server has said.
    ///
    /// Asked for on a change of selection and nowhere else. Attribution is only ever wanted
    /// for the piece somebody is looking at, so requesting it per selection costs one small
    /// message per click instead of putting two steam ids per piece into a table that is
    /// rebroadcast to everyone whenever anything changes.
    /// </summary>
    public string InfoPlacedBy { get; private set; } = string.Empty;
    public string InfoEditedBy { get; private set; } = string.Empty;
    public long InfoEditedAtUtc { get; private set; }

    private ulong infoForId;
    private ulong infoRequestedFor;

    /// <summary>
    /// Pieces this client deleted, newest first, so Ctrl+Z can put them back.
    ///
    /// Per-editor and local. A shared stack in a build session would mean your undo takes
    /// back somebody else's placement, which is worse than having no undo — so the server
    /// keeps no history at all and simply hands each deleter the piece it removed.
    ///
    /// Bounded because it is a convenience, not a journal. Twenty covers "I did not mean
    /// that"; anything past it is what worlds and snapshots are for.
    /// </summary>
    private readonly List<DeletedPiece> deleted = new List<DeletedPiece>();

    private const int MaxUndo = 20;

    private struct DeletedPiece
    {
        public PieceKind Kind;
        public Vector3 Position;
        public Quaternion Rotation;
        public PieceDescriptor Descriptor;
    }

    /// <summary>Reused so a per-frame outline update does not allocate a list every frame.</summary>
    private readonly List<Transform> outlineBuffer = new List<Transform>();

    private void Start()
    {
        visuals = gameObject.AddComponent<ForgeVisuals>();
    }

    // =========
    //  Selection
    // =========

    /// <summary>
    /// Whether an object is something Forge may pick up.
    ///
    /// Our own pieces, plus pucks and players — the server allows those to be MOVED though
    /// not resized, recoloured or deleted, so the client offers the same. Everything else,
    /// the ice and the boards included, is scenery.
    /// </summary>
    private static bool IsMovable(NetworkObject netObj)
    {
        if (netObj == null) return false;

        // Ghosts are other people's cameras, not level furniture. They carry the piece marker
        // because they need the descriptor table for their size, so the marker alone lets
        // them through — including your own, which is invisible to you and so gets picked
        // without anything appearing to have been clicked at all.
        if (PieceKindTag.Of(netObj.gameObject) == PieceKind.GhostAvatar) return false;

        return netObj.GetComponent<NetworkPieceMarker>() != null
            || netObj.GetComponent<Puck>() != null
            || netObj.GetComponent<PlayerBody>() != null;
    }

    private static NetworkObject Movable(RaycastHit hit)
    {
        var netObj = hit.collider.GetComponentInParent<NetworkObject>();
        return IsMovable(netObj) ? netObj : null;
    }

    /// <summary>Only our own pieces and pucks take the full property set.</summary>
    private static bool IsFullyEditable(NetworkObject netObj) =>
        netObj != null
        && (netObj.GetComponent<NetworkPieceMarker>() != null || netObj.GetComponent<Puck>() != null);

    /// <summary>The primary's transform, for the panel to read live values from.</summary>
    public Transform SelectedTransform => Primary != null ? Primary.transform : null;

    public int SelectionCount => selection.Count;

    /// <summary>
    /// True only when EVERY selected object takes the full property set.
    ///
    /// All rather than any: the panel's job is to offer controls that will actually do
    /// something, and a Delete button that silently skips the player in the selection is
    /// worse than no button.
    /// </summary>
    public bool SelectedIsFullyEditable
    {
        get
        {
            if (selection.Count == 0) return false;

            foreach (NetworkObject netObj in selection)
            {
                if (!IsFullyEditable(netObj)) return false;
            }
            return true;
        }
    }

    private void SelectOnly(NetworkObject netObj)
    {
        selection.Clear();
        if (netObj != null) selection.Add(netObj);
    }

    private void ClearSelection() => selection.Clear();

    /// <summary>Drop anything that has despawned since it was selected.</summary>
    private void PruneSelection()
    {
        for (int i = selection.Count - 1; i >= 0; i--)
        {
            if (selection[i] == null) selection.RemoveAt(i);
        }
    }

    private void Update()
    {
        if (!IsAvailable())
        {
            ClearSelection();
            dragging = false;
            boxSelecting = false;

            if (visuals != null)
            {
                visuals.SetSelection(null);
                visuals.SetCursor(false, Vector3.zero, Vector3.up);
            }

            ForgeUI.ShowSelectionBox(false, Vector2.zero, Vector2.zero);
            return;
        }

        PruneSelection();
        UpdateOutlines();

        if (!AcceptsInput())
        {
            dragging = false;
            return;
        }

        var mouse = Mouse.current;
        var keyboard = Keyboard.current;
        if (mouse == null || keyboard == null) return;

        UpdateCursor(mouse);

        // G, not Tab: Tab is the in-game scoreboard. Suppressed while typing.
        if (keyboard.gKey.wasPressedThisFrame && !ForgePanel.IsTypingInField())
        {
            spawnMenuOpen = !spawnMenuOpen;
            if (!spawnMenuOpen) HasArmedSpawn = false;
        }

        if (keyboard.hKey.wasPressedThisFrame && !ForgePanel.IsTypingInField())
            ToggleSystems();

        if (keyboard.jKey.wasPressedThisFrame && !ForgePanel.IsTypingInField())
            TogglePieces();

        if (keyboard.kKey.wasPressedThisFrame && !ForgePanel.IsTypingInField())
            ToggleLibrary();

        // Right-mouse is the fly camera's look control, so editing yields to it entirely
        // rather than trying to share the button. It also cancels an armed spawn and any box
        // in progress, since looking around mid-box would drag the box across the world.
        if (mouse.rightButton.isPressed)
        {
            dragging = false;
            HasArmedSpawn = false;
            ArmedBlueprint = null;
            CancelBox();
            return;
        }

        // A click on the panel must not also fire into the world, or every button press
        // would deselect the very object the panel is editing.
        //
        // Two signals, because each covers the other's gap. The remembered enter/leave is
        // right almost always and stale for exactly one click after the window regains
        // focus; the hit test is always right but is only asked on the press, since picking
        // touches the panel's own pointer bookkeeping and doing it every frame is a way to
        // cause the very event churn this is guarding against.
        if (mouse.leftButton.wasPressedThisFrame)
        {
            bool overPanel = ForgePanel.PointerOverUI
                          || ForgeUI.PointerIsOverPanel(mouse.position.ReadValue());

            if (!overPanel) HandlePick(mouse, keyboard);
        }

        // Unconditional: a drag or a box that began in the world must still finish when the
        // button comes up, even if the pointer has since crossed a panel. Nothing starts
        // here that HandlePick did not arm.
        HandleBox(mouse);
        HandleDrag(mouse);

        HandleKeys(keyboard);
    }

    /// <summary>In Forge at all — drives whether the UI and outlines are drawn.</summary>
    private static bool IsAvailable() =>
        ForgeSession.Active
        && ForgeFly.Instance != null
        && ForgeFly.Instance.IsActive;

    /// <summary>
    /// Allowed to read input right now. Separate from IsAvailable so opening the scoreboard
    /// mutes the controls without clearing the selection or hiding the panel.
    /// </summary>
    private static bool AcceptsInput() => ForgeInputGate.AcceptsGameplayInput;

    private void UpdateOutlines()
    {
        if (visuals == null) return;

        outlineBuffer.Clear();
        foreach (NetworkObject netObj in selection)
        {
            if (netObj != null) outlineBuffer.Add(netObj.transform);
        }

        visuals.SetSelection(outlineBuffer);
    }

    /// <summary>Put the world cursor wherever the pointer meets geometry.</summary>
    private void UpdateCursor(Mouse mouse)
    {
        if (visuals == null) return;

        // Unmasked, so the disc lands on the ice and the boards too. The point is to show
        // where you are aiming, not only when you happen to be aiming at a piece.
        if (Physics.Raycast(ScreenRay(mouse), out RaycastHit hit, ForgeProtocol.RayDistance))
            visuals.SetCursor(true, hit.point, hit.normal);
        else
            visuals.SetCursor(false, Vector3.zero, Vector3.up);
    }

    private void HandlePick(Mouse mouse, Keyboard keyboard)
    {
        // An armed blueprint or spawn consumes the click instead of selecting.
        if (ArmedBlueprint != null)
        {
            StampAtCursor(mouse);
            return;
        }

        if (HasArmedSpawn)
        {
            SpawnAtCursor(mouse, armedKind);
            return;
        }

        bool additive = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
        pressScreenPosition = mouse.position.ReadValue();

        NetworkObject hitObject = TryRaycast(mouse, out RaycastHit hit) ? Movable(hit) : null;

        if (hitObject == null)
        {
            // Empty space starts a box rather than clearing at once. Clearing happens on
            // release, and only if the box turned out to be a click.
            boxSelecting = true;
            boxAdditive = additive;
            boxStart = pressScreenPosition;
            return;
        }

        if (additive)
        {
            // Shift toggles, so a mis-boxed object can be taken back out without starting
            // the whole selection again.
            if (selection.Contains(hitObject)) selection.Remove(hitObject);
            else if (selection.Count < MaxSelection) selection.Insert(0, hitObject);
        }
        else if (!selection.Contains(hitObject))
        {
            SelectOnly(hitObject);
        }
        // Already selected and no shift: keep the group. Pressing on one member of a
        // selection to drag the whole thing is the point of having made the selection.

        if (Primary == null) return;

        Vector3 position = Primary.transform.position;
        dragHeight = position.y;
        dragPlaneHeight = position.y;

        // Armed, not dragging. Nothing is sent and nothing moves until the pointer travels.
        dragArmed = true;
        dragging = false;
        heldSent = false;

        dragOffset = TryPlanePoint(mouse, dragPlaneHeight, out Vector3 grabPoint)
            ? position - grabPoint
            : Vector3.zero;

        // Only x and z. Height is the wheel's business, and folding it into the offset would
        // make every scroll fight the plane.
        dragOffset.y = 0f;
    }

    // =========
    //  Box select
    // =========

    private void HandleBox(Mouse mouse)
    {
        if (!boxSelecting) return;

        Vector2 current = mouse.position.ReadValue();

        if (mouse.leftButton.isPressed)
        {
            ForgeUI.ShowSelectionBox(true, boxStart, current);
            return;
        }

        boxSelecting = false;
        ForgeUI.ShowSelectionBox(false, Vector2.zero, Vector2.zero);

        // A box that never opened is a click on nothing, which means deselect.
        if (Mathf.Abs(current.x - boxStart.x) < MinBoxSize && Mathf.Abs(current.y - boxStart.y) < MinBoxSize)
        {
            if (!boxAdditive) ClearSelection();
            return;
        }

        SelectInBox(boxStart, current, boxAdditive);
    }

    private void CancelBox()
    {
        if (!boxSelecting) return;

        boxSelecting = false;
        ForgeUI.ShowSelectionBox(false, Vector2.zero, Vector2.zero);
    }

    /// <summary>
    /// Select everything whose origin projects inside the box.
    ///
    /// By origin rather than by screen bounds. Bounds would be more forgiving at the edges,
    /// but it needs every candidate's colliders gathered and projected each time, and a
    /// centre point is both cheap and predictable — you learn quickly that the box catches
    /// what its middle is over.
    /// </summary>
    private void SelectInBox(Vector2 a, Vector2 b, bool additive)
    {
        Camera camera = ForgeCamera();
        if (camera == null) return;

        var nm = NetworkManager.Singleton;
        if (nm?.SpawnManager == null) return;

        var rect = new Rect(
            Mathf.Min(a.x, b.x),
            Mathf.Min(a.y, b.y),
            Mathf.Abs(a.x - b.x),
            Mathf.Abs(a.y - b.y)
        );

        if (!additive) ClearSelection();

        int added = 0;
        bool full = false;

        foreach (var entry in nm.SpawnManager.SpawnedObjects)
        {
            NetworkObject netObj = entry.Value;
            if (netObj == null || !IsMovable(netObj)) continue;
            if (selection.Contains(netObj)) continue;

            Vector3 screen = camera.WorldToScreenPoint(netObj.transform.position);

            // Behind the camera projects to a point in front of it, mirrored — so without
            // this a box drawn on the ice also catches everything at your back.
            if (screen.z <= 0f) continue;
            if (!rect.Contains(new Vector2(screen.x, screen.y))) continue;

            if (selection.Count >= MaxSelection)
            {
                full = true;
                break;
            }

            selection.Add(netObj);
            added++;
        }

        if (full)
            Plugin.Log($"Forge: selection capped at {MaxSelection}; box matched more.");
        else
            Plugin.Log($"Forge: {added} selected ({selection.Count} total).");
    }

    // =========
    //  Dragging
    // =========

    private void HandleDrag(Mouse mouse)
    {
        if (Primary == null || (!dragArmed && !dragging)) return;

        if (!mouse.leftButton.isPressed)
        {
            // A press that never became a drag is a plain selection, and never told the
            // server anything — so there is nothing to release.
            if (heldSent) SendHeldAll(false);

            // Stop predicting at once. Holding the last predicted pose past the release is
            // what made a dropped piece hang in the air for a third of a second before
            // remembering gravity — the server had already handed it back to physics while
            // the client was still drawing it where the cursor left it.
            ClearPrediction();

            dragArmed = false;
            dragging = false;
            heldSent = false;
            return;
        }

        if (!dragging)
        {
            if (Vector2.Distance(mouse.position.ReadValue(), pressScreenPosition) < DragThreshold) return;

            dragging = true;

            dragStartPositions.Clear();
            foreach (NetworkObject netObj in selection)
                dragStartPositions.Add(netObj != null ? netObj.transform.position : Vector3.zero);

            // Freeze them for the duration. Without this a piece keeps falling between
            // position updates and the drag becomes a fight with gravity.
            SendHeldAll(true);
            heldSent = true;
        }

        // The plane stays where the drag started; only x and z come from it. Height is the
        // wheel's business alone, so the two never fight.
        if (!TryPlanePoint(mouse, dragPlaneHeight, out Vector3 point)) return;

        point += dragOffset;
        point.y = dragHeight;

        // Everything moves by the same delta the primary moved, so the shape of the group
        // survives the drag.
        Vector3 delta = dragStartPositions.Count > 0 ? point - dragStartPositions[0] : Vector3.zero;

        predictTargets.Clear();
        predictPositions.Clear();
        predictRotations.Clear();

        for (int i = 0; i < selection.Count && i < dragStartPositions.Count; i++)
        {
            NetworkObject netObj = selection[i];
            if (netObj == null) continue;

            predictTargets.Add(netObj);
            predictPositions.Add(dragStartPositions[i] + delta);
            predictRotations.Add(netObj.transform.rotation);
        }

        // Drawn every frame, sent at the tick rate. Predicting only when a message went out
        // meant the object stepped along at the send rate instead of the frame rate, which
        // is most of what "still not smooth" was — the prediction was right and stale.
        predictUntil = Time.unscaledTime + PredictWindow;

        if (Time.unscaledTime < nextDragSend) return;
        nextDragSend = Time.unscaledTime + DragSendInterval;

        SendPoseBatch(predictTargets, predictPositions, predictRotations);
    }

    private void HandleKeys(Keyboard keyboard)
    {
        // A typed "R" belongs in the text field, not to the scale hotkey.
        if (ForgePanel.IsTypingInField()) return;

        bool ctrl = keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed;

        // Before the selection guard, because undo is the one hotkey that has to work with
        // nothing selected — it is exactly what you press after deleting what you had
        // selected. It also has to come before the plain Z rotate below, or an undo would
        // turn whatever is selected fifteen degrees on the way.
        if (ctrl && keyboard.zKey.wasPressedThisFrame)
        {
            Undo();
            return;
        }

        var mouse = Mouse.current;
        if (Primary == null) return;

        // Only mid-drag. Otherwise the wheel moved whatever happened to be selected while
        // you were trying to do something else entirely with it.
        float scroll = dragging && mouse != null ? mouse.scroll.ReadValue().y : 0f;
        if (Mathf.Abs(scroll) > 0.01f)
        {
            // Only the plane height changes; HandleDrag turns that into a pose for every
            // selected object on the next frame. Sending one here as well would move the
            // primary alone and tear the group apart.
            dragHeight = Mathf.Max(0f, dragHeight + Mathf.Sign(scroll) * ScrollSpeed * Time.unscaledDeltaTime * 20f);
        }

        // Z and X rather than Q and E: E is the interact key, and a god who opens doors by
        // accident while rotating a crate is not much of a god.
        if (!ctrl && keyboard.zKey.wasPressedThisFrame) RequestRotate(-RotateStep);
        if (!ctrl && keyboard.xKey.wasPressedThisFrame) RequestRotate(RotateStep);

        if (keyboard.rKey.wasPressedThisFrame) Scale(ScaleStep);
        if (keyboard.fKey.wasPressedThisFrame) Scale(1f / ScaleStep);

        if (keyboard.deleteKey.wasPressedThisFrame || keyboard.backspaceKey.wasPressedThisFrame)
            RequestDelete();
    }

    // =========
    //  Panel actions
    // =========

    public void ArmSpawn(PieceKind kind)
    {
        armedKind = kind;
        HasArmedSpawn = true;

        // One armed thing at a time. Both consume the next world click, and leaving the
        // other set means the click does something nobody asked for.
        ArmedBlueprint = null;
    }

    public void ArmBlueprint(string name)
    {
        ArmedBlueprint = string.IsNullOrEmpty(name) ? null : name;
        if (ArmedBlueprint != null) HasArmedSpawn = false;
    }

    public void ToggleLibrary()
    {
        libraryOpen = !libraryOpen;

        // Asked for on opening rather than kept in step continuously. The list changes only
        // when somebody saves, and only matters while somebody is looking at it.
        if (libraryOpen) RequestLibrary();
    }

    public void RequestLibrary() => Send(ForgeOp.RequestLibrary, 0, writer => { });

    public void RequestSaveWorld(string name) =>
        Send(ForgeOp.SaveWorld, 0, writer => writer.WriteValueSafe(name));

    public void RequestLoadWorld(string name, bool append) =>
        Send(ForgeOp.LoadWorld, 0, writer =>
        {
            writer.WriteValueSafe(name);
            writer.WriteValueSafe((byte)(append ? 1 : 0));
        });

    /// <summary>Save the current selection as a blueprint. The ids are the whole point.</summary>
    public void RequestSaveBlueprint(string name)
    {
        if (selection.Count == 0)
        {
            Plugin.Log("Forge: nothing selected to save.");
            return;
        }

        Send(ForgeOp.SaveBlueprint, 0, writer =>
        {
            writer.WriteValueSafe(name);
            writer.WriteValueSafe((byte)Mathf.Min(selection.Count, 255));

            foreach (NetworkObject netObj in selection)
            {
                if (netObj != null) writer.WriteValueSafe(netObj.NetworkObjectId);
            }
        });
    }

    /// <summary>Which shape a spawned generic piece comes out as. Ignored by the other kinds.</summary>
    public void SetSpawnShape(PieceShape shape) => armedShape = shape;

    /// <summary>
    /// Put the primary at an exact position, and everything else by the same offset.
    ///
    /// A typed coordinate is about the object whose numbers are on screen. Moving the rest of
    /// the selection ON TOP of it would collapse the group into a heap, which is never what
    /// anyone means by nudging an X value.
    /// </summary>
    public void RequestPosition(Vector3 position)
    {
        if (Primary == null) return;

        dragHeight = position.y;
        dragPlaneHeight = position.y;

        MoveBy(position - Primary.transform.position);
    }

    /// <summary>Put the primary at an exact height, keeping x and z, and take the rest with it.</summary>
    public void RequestHeight(float height)
    {
        if (Primary == null) return;

        float target = Mathf.Max(0f, height);
        dragHeight = target;
        dragPlaneHeight = target;

        MoveBy(new Vector3(0f, target - Primary.transform.position.y, 0f));
    }

    private void MoveBy(Vector3 delta)
    {
        predictTargets.Clear();
        predictPositions.Clear();
        predictRotations.Clear();

        foreach (NetworkObject netObj in selection)
        {
            if (netObj == null) continue;

            predictTargets.Add(netObj);
            predictPositions.Add(netObj.transform.position + delta);
            predictRotations.Add(netObj.transform.rotation);
        }

        predictUntil = Time.unscaledTime + PredictWindow;
        SendPoseBatch(predictTargets, predictPositions, predictRotations);
    }

    /// <summary>Ask the server to run one of the piece commands, as if typed in chat.</summary>
    public void RequestCommand(string command, params string[] args)
    {
        Send(ForgeOp.Command, 0, writer =>
        {
            writer.WriteValueSafe(command);
            writer.WriteValueSafe((byte)args.Length);
            foreach (string arg in args)
                writer.WriteValueSafe(arg);
        });
    }

    public void ToggleSpawn()
    {
        spawnMenuOpen = !spawnMenuOpen;
        if (!spawnMenuOpen) HasArmedSpawn = false;
    }

    public void ToggleSystems()
    {
        systemsOpen = !systemsOpen;

        // Opening it is the moment its contents have to be right, so that is when the
        // snapshot is asked for rather than on a timer nobody benefits from.
        if (systemsOpen) RequestState();
    }

    public void ToggleControls() => controlsOpen = !controlsOpen;

    public void TogglePieces() => piecesListOpen = !piecesListOpen;

    public void SetSystemsOpen(bool open) => systemsOpen = open;

    public void SetPiecesOpen(bool open) => piecesListOpen = open;

    /// <summary>Leave fly mode from the menu bar rather than the key.</summary>
    public void LeaveForge() => ForgeFly.Instance?.RequestExit();

    public void RequestShape(PieceShape shape) =>
        ForEachSelected(id => Send(ForgeOp.SetShape, id, writer => writer.WriteValueSafe((byte)shape)));

    public void RequestFreeze(bool position, bool rotation) =>
        ForEachSelected(id => Send(ForgeOp.SetFrozen, id, writer =>
        {
            writer.WriteValueSafe((byte)(position ? 1 : 0));
            writer.WriteValueSafe((byte)(rotation ? 1 : 0));
        }));

    public void RequestSkin(string skinId) =>
        ForEachSelected(id => Send(ForgeOp.SetSkin, id, writer => writer.WriteValueSafe(skinId ?? string.Empty)));

    public void RequestTraits(PieceTraits traits) =>
        ForEachSelected(id => Send(ForgeOp.SetTraits, id, writer => writer.WriteValueSafe((ushort)traits)));

    /// <summary>The traits on the primary, so the panel's checkboxes can show them.</summary>
    public PieceTraits SelectedTraits
    {
        get
        {
            if (Primary == null) return PieceTraits.None;

            PieceDescriptor? descriptor = PieceSync.GetClientDescriptor(Primary.NetworkObjectId);
            return descriptor?.Traits ?? PieceTraits.None;
        }
    }

    /// <summary>Dress the selection as a collectible, or strip it with an empty id.</summary>
    public void RequestModel(string modelId) =>
        ForEachSelected(id => Send(ForgeOp.SetModel, id, writer => writer.WriteValueSafe(modelId ?? string.Empty)));

    /// <summary>Paint the selection, or clear back to its own material with an empty id.</summary>
    public void RequestMaterial(string materialId) =>
        ForEachSelected(id => Send(ForgeOp.SetMaterial, id, writer => writer.WriteValueSafe(materialId ?? string.Empty)));

    /// <summary>Scenery, or an object.</summary>
    public void RequestStatic(bool isStatic) =>
        ForEachSelected(id => Send(ForgeOp.SetStatic, id, writer => writer.WriteValueSafe((byte)(isStatic ? 1 : 0))));

    /// <summary>
    /// Which physics surface the selected static pieces count as.
    ///
    /// The server refuses this for a loose piece, so the panel only offers it once Static is
    /// ticked — the check exists on both sides because the panel is not the only caller and
    /// the server is not allowed to trust one.
    /// </summary>
    public void RequestSurface(PieceSurface surface) =>
        ForEachSelected(id => Send(ForgeOp.SetSurface, id, writer => writer.WriteValueSafe((byte)surface)));

    /// <summary>Gravity on or off, independently of the freeze constraints.</summary>
    public void RequestGravity(bool gravity) =>
        ForEachSelected(id => Send(ForgeOp.SetGravity, id, writer => writer.WriteValueSafe((byte)(gravity ? 1 : 0))));

    /// <summary>Speed for the selected doors alone, leaving the others as they are.</summary>
    public void RequestDoorSpeed(float degreesPerSecond) =>
        ForEachSelected(id => Send(ForgeOp.SetDoorSpeed, id, writer => writer.WriteValueSafe(degreesPerSecond)));

    /// <summary>
    /// Put back the last piece this client deleted.
    ///
    /// Popped whether or not the server honours it. A failed restore that stayed on the
    /// stack would be retried forever by anyone pressing Ctrl+Z twice, and the server
    /// already refuses kinds it cannot rebuild.
    /// </summary>
    public void Undo()
    {
        if (deleted.Count == 0)
        {
            Plugin.Log("Forge: nothing to undo.");
            return;
        }

        DeletedPiece record = deleted[deleted.Count - 1];
        deleted.RemoveAt(deleted.Count - 1);

        Send(ForgeOp.Restore, 0, writer =>
            ForgeProtocol.WriteRecord(writer, record.Kind, record.Position, record.Rotation, record.Descriptor));
    }

    /// <summary>Ask the server what the systems are set to.</summary>
    public void RequestState() => Send(ForgeOp.RequestState, 0, writer => { });

    /// <summary>Select an object by id, for the pieces list.</summary>
    public void SelectById(ulong networkObjectId)
    {
        var nm = NetworkManager.Singleton;
        if (nm?.SpawnManager == null) return;

        if (!nm.SpawnManager.SpawnedObjects.TryGetValue(networkObjectId, out NetworkObject netObj)) return;

        SelectOnly(netObj);
        dragging = false;
        dragArmed = false;
    }

    /// <summary>
    /// Fly to the selection and frame it.
    ///
    /// The radius comes from colliders rather than renderers: a puck's renderer bounds take
    /// in its elevation indicator, which is most of a rink tall, and framing on that put the
    /// camera in the next county.
    /// </summary>
    public void FrameSelected()
    {
        if (selection.Count == 0 || ForgeFly.Instance == null) return;

        Bounds? combined = null;

        foreach (NetworkObject netObj in selection)
        {
            if (netObj == null) continue;

            foreach (Collider collider in netObj.GetComponentsInChildren<Collider>())
            {
                if (collider == null || !collider.enabled || collider.isTrigger) continue;

                if (combined.HasValue)
                {
                    Bounds grown = combined.Value;
                    grown.Encapsulate(collider.bounds);
                    combined = grown;
                }
                else
                {
                    combined = collider.bounds;
                }
            }
        }

        Vector3 centre = combined?.center ?? (Primary != null ? Primary.transform.position : Vector3.zero);
        float radius = combined.HasValue ? combined.Value.extents.magnitude : 1f;

        ForgeFly.Instance.FrameOn(centre, radius);
    }

    /// <summary>Set an absolute orientation on everything selected.</summary>
    public void RequestRotation(Quaternion rotation)
    {
        predictTargets.Clear();
        predictPositions.Clear();
        predictRotations.Clear();

        foreach (NetworkObject netObj in selection)
        {
            if (netObj == null) continue;

            predictTargets.Add(netObj);
            predictPositions.Add(netObj.transform.position);
            predictRotations.Add(rotation);
        }

        predictUntil = Time.unscaledTime + PredictWindow;
        SendPoseBatch(predictTargets, predictPositions, predictRotations);
    }

    /// <summary>An absolute size, applied to every selected object.</summary>
    public void RequestScale(Vector3 scale) =>
        ForEachSelected(id => Send(ForgeOp.SetScale, id, writer => writer.WriteValueSafe(scale)));

    /// <summary>
    /// Turn every selected object by the same amount, each about its own axis.
    ///
    /// Not about the group's centre. Orbiting a selection is a different and much less often
    /// wanted operation, and doing it by accident scatters carefully placed objects across
    /// the rink.
    /// </summary>
    public void RequestRotate(float degrees)
    {
        predictTargets.Clear();
        predictPositions.Clear();
        predictRotations.Clear();

        foreach (NetworkObject netObj in selection)
        {
            if (netObj == null) continue;

            predictTargets.Add(netObj);
            predictPositions.Add(netObj.transform.position);
            predictRotations.Add(netObj.transform.rotation * Quaternion.Euler(0f, degrees, 0f));
        }

        predictUntil = Time.unscaledTime + PredictWindow;
        SendPoseBatch(predictTargets, predictPositions, predictRotations);
    }

    private float nextColorSend;

    public void RequestColor(Color32 color)
    {
        if (selection.Count == 0) return;

        // A dragged slider changes every frame. Reliable messages at 60 Hz for something
        // this cosmetic is waste, and the eye cannot tell 20 Hz from 60 on a colour fade.
        if (Time.unscaledTime < nextColorSend) return;
        nextColorSend = Time.unscaledTime + 0.05f;

        ForEachSelected(id => Send(ForgeOp.SetColor, id, writer =>
        {
            writer.WriteValueSafe(color.r);
            writer.WriteValueSafe(color.g);
            writer.WriteValueSafe(color.b);
        }));
    }

    public void RequestDelete()
    {
        ForEachSelected(id => Send(ForgeOp.Delete, id, writer => { }));

        ClearSelection();
        ClearPrediction();
    }

    /// <summary>Each object scaled by a factor of its OWN size, so a mixed group stays mixed.</summary>
    private void Scale(float factor)
    {
        foreach (NetworkObject netObj in selection)
        {
            if (netObj == null) continue;

            Vector3 scaled = netObj.transform.localScale * factor;
            Send(ForgeOp.SetScale, netObj.NetworkObjectId, writer => writer.WriteValueSafe(scaled));
        }
    }

    private void ForEachSelected(System.Action<ulong> action)
    {
        foreach (NetworkObject netObj in selection)
        {
            if (netObj != null) action(netObj.NetworkObjectId);
        }
    }

    /// <summary>
    /// Stamp the armed blueprint where the cursor meets the world.
    ///
    /// No lift: a blueprint's origin is already its own lowest point, so the stamp sits on
    /// whatever it lands on. Yaw is zero rather than the camera's — a stamp that came out
    /// facing wherever you happened to be looking would never land the same way twice.
    /// </summary>
    private void StampAtCursor(Mouse mouse)
    {
        if (mouse == null || ArmedBlueprint == null) return;

        Ray ray = ScreenRay(mouse);
        Vector3 point = Physics.Raycast(ray, out RaycastHit hit, ForgeProtocol.RayDistance)
            ? hit.point
            : ray.origin + ray.direction * 10f;

        string name = ArmedBlueprint;

        Send(ForgeOp.PlaceBlueprint, 0, writer =>
        {
            writer.WriteValueSafe(name);
            writer.WriteValueSafe(point);
            writer.WriteValueSafe(0f);
        });
    }

    private void SpawnAtCursor(Mouse mouse, PieceKind kind)
    {
        if (mouse == null) return;

        // Spawn where the world is, not where pieces are — so aim at the ice, not at another
        // piece's collider, which is why this raycast is unmasked.
        Ray ray = ScreenRay(mouse);
        Vector3 point = Physics.Raycast(ray, out RaycastHit hit, ForgeProtocol.RayDistance)
            ? hit.point + hit.normal * SpawnLift
            : ray.origin + ray.direction * 10f;

        Send(ForgeOp.Spawn, 0, writer =>
        {
            writer.WriteValueSafe((uint)kind);
            writer.WriteValueSafe(point);
            writer.WriteValueSafe((byte)armedShape);
        });
    }

    // =========
    //  Picking
    // =========

    /// <summary>
    /// Unmasked, then filtered by what came back. Masking to the piece layer was fine while
    /// pieces were the only thing Forge could touch, but pucks and players live on their own
    /// layers — so the filter has to be about what a thing IS, not where it sits.
    /// </summary>
    private bool TryRaycast(Mouse mouse, out RaycastHit hit)
    {
        hit = default;
        return Physics.Raycast(ScreenRay(mouse), out hit, ForgeProtocol.RayDistance);
    }

    /// <summary>Where the cursor ray crosses a horizontal plane at the given height.</summary>
    private bool TryPlanePoint(Mouse mouse, float height, out Vector3 point)
    {
        point = Vector3.zero;

        Ray ray = ScreenRay(mouse);
        var plane = new Plane(Vector3.up, new Vector3(0f, height, 0f));

        if (!plane.Raycast(ray, out float distance)) return false;

        point = ray.GetPoint(distance);
        return true;
    }

    /// <summary>
    /// The camera Forge is actually looking through.
    ///
    /// The fly camera is not Camera.main — it is a private camera rendered on top — so this
    /// finds whichever is enabled rather than assuming.
    /// </summary>
    private static Camera ForgeCamera()
    {
        foreach (Camera candidate in Camera.allCameras)
        {
            if (candidate != null && candidate.name == "ForgeFlyCam") return candidate;
        }
        return Camera.main;
    }

    private static Ray ScreenRay(Mouse mouse)
    {
        Camera camera = ForgeCamera();
        if (camera == null) return new Ray(Vector3.zero, Vector3.forward);

        return camera.ScreenPointToRay(mouse.position.ReadValue());
    }

    // =========
    //  Prediction
    // =========

    private void ClearPrediction()
    {
        predictUntil = 0f;
        predictTargets.Clear();
        predictPositions.Clear();
        predictRotations.Clear();
    }

    /// <summary>
    /// Hold the predicted poses over whatever the interpolator wrote this frame.
    ///
    /// In LateUpdate on purpose. SynchronizedObject applies its interpolated pose from a
    /// plain Update, so writing after it is what makes this an override rather than a race.
    /// </summary>
    private void ApplyPrediction()
    {
        if (Time.unscaledTime >= predictUntil) return;

        for (int i = 0; i < predictTargets.Count; i++)
        {
            NetworkObject netObj = predictTargets[i];

            // Only ever objects still selected. A prediction that outlived its selection
            // would pin some other piece in place for a third of a second.
            if (netObj == null || !selection.Contains(netObj)) continue;

            netObj.transform.SetPositionAndRotation(predictPositions[i], predictRotations[i]);
        }
    }

    // =========
    //  Sending
    // =========

    private void SendHeldAll(bool held) =>
        ForEachSelected(id => Send(ForgeOp.SetHeld, id, writer => writer.WriteValueSafe((byte)(held ? 1 : 0))));

    /// <summary>
    /// Every dragged pose in one message.
    ///
    /// One message per object per tick would be sixty-four reliable messages every 20ms for
    /// a full selection, which is a lot of overhead to carry 36 bytes of payload each. The
    /// batch is the same information with one header.
    /// </summary>
    private static void SendPoseBatch(List<NetworkObject> targets, List<Vector3> positions, List<Quaternion> rotations)
    {
        if (targets.Count == 0) return;
        if (!ForgeSession.Active) return;

        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsConnectedClient) return;

        var cmm = nm.CustomMessagingManager;
        if (cmm == null) return;

        int count = Mathf.Min(targets.Count, MaxSelection);
        int size = 1 + 8 + 1 + count * (8 + 12 + 16) + 32;

        using var writer = new FastBufferWriter(size, Allocator.Temp);
        writer.WriteValueSafe((byte)ForgeOp.SetPoseBatch);
        writer.WriteValueSafe(0UL);
        writer.WriteValueSafe((byte)count);

        for (int i = 0; i < count; i++)
        {
            writer.WriteValueSafe(targets[i].NetworkObjectId);
            writer.WriteValueSafe(positions[i]);
            writer.WriteValueSafe(rotations[i]);
        }

        cmm.SendNamedMessage(ForgeProtocol.EditMessage, NetworkManager.ServerClientId, writer, NetworkDelivery.Reliable);
    }

    private delegate void WritePayload(FastBufferWriter writer);

    private static void Send(ForgeOp op, ulong targetId, WritePayload payload)
    {
        if (!ForgeSession.Active) return;

        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsConnectedClient) return;

        var cmm = nm.CustomMessagingManager;
        if (cmm == null) return;

        using var writer = new FastBufferWriter(128, Allocator.Temp);
        writer.WriteValueSafe((byte)op);
        writer.WriteValueSafe(targetId);
        payload(writer);

        cmm.SendNamedMessage(ForgeProtocol.EditMessage, NetworkManager.ServerClientId, writer, NetworkDelivery.Reliable);
    }

    // =========
    //  Panels
    // =========

    /// <summary>
    /// Panels are built once and updated, not redrawn — so this pushes values rather than
    /// describing a frame. OnGUI is gone entirely.
    /// </summary>
    private void LateUpdate()
    {
        if (!IsAvailable())
        {
            ForgePanel.Hide();
            return;
        }

        EnsureStateHandler();
        EnsureDeletedHandler();
        EnsureInfoHandler();
        EnsureLibraryHandler();
        RequestInfoIfSelectionChanged();
        ApplyPrediction();

        ForgePanel.Show(this);
        ForgePanel.SetSpawnVisible(spawnMenuOpen);
        ForgePanel.SetSystemsVisible(systemsOpen);
        ForgePanel.SetControlsVisible(controlsOpen);
        ForgePanel.SetPiecesVisible(piecesListOpen);
        ForgePanel.SetLibraryVisible(libraryOpen);

        ForgePanel.UpdateValues(
            SelectedTransform,
            Primary != null ? Primary.NetworkObjectId : 0,
            selection.Count,
            SelectedIsFullyEditable,
            armedKind,
            HasArmedSpawn
        );
    }

    /// <summary>
    /// Register for the systems snapshot, once there is a NetworkManager to register with.
    ///
    /// Lazily, and re-checked, because Forge can be entered long before or long after the
    /// connection exists — the earlier one-shot version of this pattern in PieceSync
    /// bailed out at startup and never retried, which is exactly the bug worth not
    /// repeating.
    /// </summary>
    private void EnsureStateHandler()
    {
        if (stateRegistered) return;

        var cmm = NetworkManager.Singleton?.CustomMessagingManager;
        if (cmm == null) return;

        try { cmm.UnregisterNamedMessageHandler(ForgeProtocol.StateMessage); }
        catch { }

        cmm.RegisterNamedMessageHandler(ForgeProtocol.StateMessage, OnState);
        stateRegistered = true;

        RequestState();
    }

    /// <summary>Ask who built the selection, once per selection.</summary>
    private void RequestInfoIfSelectionChanged()
    {
        ulong id = Primary != null ? Primary.NetworkObjectId : 0;

        if (id == infoRequestedFor) return;
        infoRequestedFor = id;

        // Cleared rather than left showing the last piece's builder while the new answer is
        // in flight. A stale name is read as this piece's name.
        InfoPlacedBy = string.Empty;
        InfoEditedBy = string.Empty;
        InfoEditedAtUtc = 0;
        infoForId = 0;

        if (id == 0) return;

        Send(ForgeOp.RequestInfo, id, writer => { });
    }

    private void EnsureLibraryHandler()
    {
        if (libraryRegistered) return;

        var cmm = NetworkManager.Singleton?.CustomMessagingManager;
        if (cmm == null) return;

        try { cmm.UnregisterNamedMessageHandler(ForgeProtocol.LibraryMessage); }
        catch { }

        cmm.RegisterNamedMessageHandler(ForgeProtocol.LibraryMessage, OnLibrary);
        libraryRegistered = true;
    }

    private void OnLibrary(ulong senderClientId, FastBufferReader reader)
    {
        try
        {
            Worlds.Clear();
            Blueprints.Clear();

            reader.ReadValueSafe(out ushort worldCount);
            for (int i = 0; i < worldCount; i++)
            {
                reader.ReadValueSafe(out string world);
                Worlds.Add(world);
            }

            reader.ReadValueSafe(out ushort blueprintCount);
            for (int i = 0; i < blueprintCount; i++)
            {
                reader.ReadValueSafe(out string blueprint);
                Blueprints.Add(blueprint);
            }

            ForgePanel.OnLibraryChanged();
        }
        catch (System.Exception e)
        {
            Plugin.LogError($"ForgeEdit: malformed library: {e.Message}");
        }
    }

    private void EnsureInfoHandler()
    {
        if (infoRegistered) return;

        var cmm = NetworkManager.Singleton?.CustomMessagingManager;
        if (cmm == null) return;

        try { cmm.UnregisterNamedMessageHandler(ForgeProtocol.InfoMessage); }
        catch { }

        cmm.RegisterNamedMessageHandler(ForgeProtocol.InfoMessage, OnInfo);
        infoRegistered = true;
    }

    private void OnInfo(ulong senderClientId, FastBufferReader reader)
    {
        try
        {
            reader.ReadValueSafe(out ulong targetId);
            reader.ReadValueSafe(out string placedBy);
            reader.ReadValueSafe(out string editedBy);
            reader.ReadValueSafe(out long editedAt);

            // An answer about something no longer selected is dropped. Clicking quickly
            // through several pieces puts more than one reply in flight, and the last to
            // arrive is not necessarily the one being looked at.
            if (Primary == null || Primary.NetworkObjectId != targetId) return;

            infoForId = targetId;
            InfoPlacedBy = placedBy ?? string.Empty;
            InfoEditedBy = editedBy ?? string.Empty;
            InfoEditedAtUtc = editedAt;
        }
        catch (System.Exception e)
        {
            Plugin.LogError($"ForgeEdit: malformed piece info: {e.Message}");
        }
    }

    private void EnsureDeletedHandler()
    {
        if (deletedRegistered) return;

        var cmm = NetworkManager.Singleton?.CustomMessagingManager;
        if (cmm == null) return;

        try { cmm.UnregisterNamedMessageHandler(ForgeProtocol.DeletedMessage); }
        catch { }

        cmm.RegisterNamedMessageHandler(ForgeProtocol.DeletedMessage, OnDeleted);
        deletedRegistered = true;
    }

    private void OnDeleted(ulong senderClientId, FastBufferReader reader)
    {
        try
        {
            ForgeProtocol.ReadRecord(reader, out PieceKind kind, out Vector3 position,
                                   out Quaternion rotation, out PieceDescriptor descriptor);

            deleted.Add(new DeletedPiece
            {
                Kind = kind,
                Position = position,
                Rotation = rotation,
                Descriptor = descriptor,
            });

            // Oldest off the bottom. The cap is what stops a long session turning the stack
            // into an unbounded record of everything anyone ever removed.
            if (deleted.Count > MaxUndo) deleted.RemoveAt(0);
        }
        catch (System.Exception e)
        {
            Plugin.LogError($"ForgeEdit: malformed delete record: {e.Message}");
        }
    }

    private void OnState(ulong senderClientId, FastBufferReader reader)
    {
        try
        {
            reader.ReadValueSafe(out byte netOn);
            reader.ReadValueSafe(out float netCover);
            reader.ReadValueSafe(out float netSpeed);
            reader.ReadValueSafe(out int barCount);
            reader.ReadValueSafe(out float barSpeed);
            reader.ReadValueSafe(out float doorSpeed);
            reader.ReadValueSafe(out int propCount);
            reader.ReadValueSafe(out byte stickCollision);
            reader.ReadValueSafe(out byte physgunCarry);

            State = new ForgeState
            {
                NetBlockersOn = netOn == 1,
                NetCover = netCover,
                NetSpeed = netSpeed,
                BarCount = barCount,
                BarSpeed = barSpeed,
                DoorSpeed = doorSpeed,
                PieceCount = propCount,
                StickCollision = stickCollision == 1,
                PhysgunCarry = physgunCarry == 1,
            };
            HasState = true;

            ForgePanel.OnStateChanged();
        }
        catch (System.Exception e)
        {
            Plugin.LogError($"ForgeEdit: malformed state: {e.Message}");
        }
    }

    private void OnDestroy()
    {
        if (stateRegistered)
        {
            try { NetworkManager.Singleton?.CustomMessagingManager?.UnregisterNamedMessageHandler(ForgeProtocol.StateMessage); }
            catch { }
            stateRegistered = false;
        }

        if (deletedRegistered)
        {
            try { NetworkManager.Singleton?.CustomMessagingManager?.UnregisterNamedMessageHandler(ForgeProtocol.DeletedMessage); }
            catch { }
            deletedRegistered = false;
        }

        if (infoRegistered)
        {
            try { NetworkManager.Singleton?.CustomMessagingManager?.UnregisterNamedMessageHandler(ForgeProtocol.InfoMessage); }
            catch { }
            infoRegistered = false;
        }

        if (libraryRegistered)
        {
            try { NetworkManager.Singleton?.CustomMessagingManager?.UnregisterNamedMessageHandler(ForgeProtocol.LibraryMessage); }
            catch { }
            libraryRegistered = false;
        }

        ForgePanel.Teardown();
    }
}
