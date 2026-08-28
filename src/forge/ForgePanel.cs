using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UIElements;

using PuckForge;

namespace ToastersRinkCompanion.forge;

/// <summary>
/// Builds and updates Forge's panels.
///
/// Built once and then UPDATED, rather than rebuilt every frame the way the IMGUI version
/// was. That is the shape UI Toolkit wants: elements persist, keep their own focus and hover
/// state, and only their values change. It is also what makes typing work without a
/// hand-rolled text buffer — a FloatField owns its text until it commits, so the only rule
/// left is to not write into a field that currently has focus.
///
/// The one exception is the pieces list, which is genuinely a list of things that come and go
/// and so has to be rebuilt. It rebuilds on a timer rather than per frame, because rebuilding
/// under the pointer makes every row a moving target.
/// </summary>
public static class ForgePanel
{
    private static readonly Color32[] Swatches =
    {
        new Color32(214, 68, 58, 255),
        new Color32(232, 138, 46, 255),
        new Color32(238, 202, 68, 255),
        new Color32(96, 186, 96, 255),
        new Color32(58, 132, 214, 255),
        new Color32(146, 96, 204, 255),
        new Color32(238, 238, 238, 255),
        new Color32(52, 56, 62, 255),
    };

    private static readonly (PieceKind Kind, string Label)[] Spawnable =
    {
        (PieceKind.Piece, "Piece"),
        (PieceKind.RevolvingDoor, "Revolve"),
        (PieceKind.GamePuck, "Puck"),
    };

    private static readonly (PieceShape Shape, string Label)[] Shapes =
    {
        (PieceShape.Cube, "Cube"),
        (PieceShape.Sphere, "Ball"),
        (PieceShape.Capsule, "Cap"),
        (PieceShape.Cylinder, "Cyl"),
    };

    /// <summary>Wide enough for the longest systems caption, so none of them clip to a letter.</summary>
    private const float SystemsLabelWidth = 78f;

    private static VisualElement surfaceSection;
    private static Dictionary<PieceSurface, Button> surfaceButtons;

    private static ForgeEdit editor;
    private static bool built;
    private static bool writing;

    private static Label objectLabel;
    private static VisualElement transformSection;
    private static VisualElement editableSection;
    private static Label moveOnlyNote;
    private static Label builtByLabel;
    private static Label groupNote;

    // Piece-specific controls, above the generic ones.
    private static VisualElement doorSection;
    private static ForgeUI.AxisControl doorSpeed;

    private static ForgeUI.AxisControl posX, posY, posZ;
    private static ForgeUI.AxisControl rotX, rotY, rotZ;
    private static ForgeUI.AxisControl scaleX, scaleY, scaleZ;

    private static ForgeUI.CheckControl freezePosition;
    private static ForgeUI.CheckControl freezeRotation;
    private static ForgeUI.CheckControl gravity;
    private static ForgeUI.CheckControl staticPiece;
    private static VisualElement materialSection;
    private static int materialCount = -1;

    private static Button spawnBarButton;
    private static Button systemsBarButton;
    private static Button controlsBarButton;
    private static Button piecesBarButton;
    private static Button libraryBarButton;

    private static VisualElement propertiesPanel;
    private static VisualElement controlsPanel;
    private static VisualElement spawnPanel;
    private static VisualElement systemsPanel;
    private static VisualElement libraryPanel;
    private static VisualElement worldList;
    private static VisualElement blueprintList;
    private static TextField saveNameField;
    private static string librarySignature;
    private static VisualElement piecesPanel;
    private static VisualElement piecesList;

    private static readonly Dictionary<PieceKind, Button> spawnButtons = new Dictionary<PieceKind, Button>();
    private static readonly Dictionary<PieceShape, Button> shapeButtons = new Dictionary<PieceShape, Button>();

    // Systems controls, kept so the server's snapshot can be pushed into them.
    private static VisualElement spawnShapeSection;
    private static ForgeUI.CheckControl stickCollision;
    private static ForgeUI.CheckControl physgunCarry;
    private static ForgeUI.CheckControl netBlockersOn;
    private static ForgeUI.AxisControl netCover;
    private static ForgeUI.AxisControl netSpeed;
    private static ForgeUI.AxisControl barSpeed;
    private static Label barCountLabel;

    private static float nextPiecesRefresh;
    private static ulong lastSelectedId;

    /// <summary>
    /// What the pieces list was last built from.
    ///
    /// Rebuilding on a timer replaced every row roughly once a second, which is long enough
    /// to land between a button's press and its release — so clicks were swallowed and the
    /// row under the cursor kept re-entering and re-playing the hover sound. Rebuilding only
    /// when the contents actually differ means a settled list is never touched at all.
    /// </summary>
    private static string piecesSignature;

    /// <summary>
    /// What each element was last set to, so an unchanged value is never written again.
    ///
    /// The panels are updated from LateUpdate, which meant re-writing display, colour and
    /// text on a few dozen elements every frame. UI Toolkit treats any inline style write as
    /// a change: it dirties the element, re-runs layout, and re-evaluates which element is
    /// under the pointer — so every frame produced a fresh round of enter and leave events.
    /// That is what fired the hover sound continuously and what lost clicks, since a Button
    /// needs its press and release to land on an element that stayed put in between.
    /// </summary>
    private static readonly Dictionary<VisualElement, bool> displayState = new Dictionary<VisualElement, bool>();
    private static string objectLabelText;

    /// <summary>Show or hide, but only write the style when it actually changes.</summary>
    private static void SetDisplay(VisualElement element, bool visible)
    {
        if (element == null) return;

        if (displayState.TryGetValue(element, out bool previous) && previous == visible) return;

        displayState[element] = visible;
        element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
    }

    public static bool PointerOverUI => ForgeUI.PointerOverUI;

    public static void Show(ForgeEdit owner)
    {
        editor = owner;

        if (!ForgeUI.TryAttach()) return;

        Build();
        ForgeUI.SetVisible(true);
    }

    public static void Hide() => ForgeUI.SetVisible(false);

    public static void Teardown()
    {
        ForgeUI.Detach();
        built = false;
        spawnButtons.Clear();
        shapeButtons.Clear();
        displayState.Clear();
        librarySignature = null;
        materialCount = -1;
        objectLabelText = null;
        piecesSignature = null;
        piecesList = null;
        surfaceSection = null;
        surfaceButtons = null;
    }

    // =========
    //  Build
    // =========

    private static void Build()
    {
        if (built) return;
        built = true;

        BuildProperties();
        BuildSpawn();
        BuildSystems();
        BuildProps();
        BuildLibrary();
        BuildHints();
    }

    private static void BuildProperties()
    {
        VisualElement body = ForgeUI.PanelCentredRight("PROPERTIES", 16f, 310f, out propertiesPanel);
        if (body == null) return;

        objectLabel = ForgeUI.Text(body, "Nothing selected — click one.", muted: true);

        // Piece-specific first, generic below. What is special about the thing you clicked is
        // what you opened the panel for; position and scale are the same nine rows on every
        // object and can wait their turn at the bottom of the scroll.
        doorSection = new VisualElement();
        body.Add(doorSection);

        ForgeUI.Header(doorSection, "Door");
        doorSpeed = ForgeUI.Axis(doorSection, "Speed", 0f, 240f, 40f, v => editor?.RequestDoorSpeed(v), 46f);
        ForgeUI.Text(doorSection, "0 stops this door. Others unaffected.", muted: true);

        transformSection = new VisualElement();
        body.Add(transformSection);

        // Ranges sized to the rink: x is the width, z runs goal to goal at +/-39.7, y is
        // head height and then some.
        ForgeUI.Header(transformSection, "Position");
        posX = ForgeUI.Axis(transformSection, "X", -30f, 30f, 0f, v => SetPositionAxis(0, v));
        posY = ForgeUI.Axis(transformSection, "Y", 0f, 20f, 0f, v => SetPositionAxis(1, v));
        posZ = ForgeUI.Axis(transformSection, "Z", -50f, 50f, 0f, v => SetPositionAxis(2, v));

        VisualElement heightRow = ForgeUI.Row(transformSection);
        ForgeUI.Action(heightRow, "-0.5", () => Nudge(-0.5f));
        ForgeUI.Action(heightRow, "Floor", DropToFloor);
        ForgeUI.Action(heightRow, "+0.5", () => Nudge(0.5f));

        moveOnlyNote = ForgeUI.Text(transformSection, "Move only — not one of ours.", muted: true);

        // Under the header rather than buried at the bottom. Once several people can build
        // at once, "who put that there" is asked about the thing you have just clicked, and
        // an answer you have to scroll for is one nobody reads.
        builtByLabel = ForgeUI.Text(body, string.Empty, muted: true);

        groupNote = ForgeUI.Text(transformSection, "Position moves the whole group together.", muted: true);

        editableSection = new VisualElement();
        body.Add(editableSection);

        ForgeUI.Header(editableSection, "Scale");
        scaleX = ForgeUI.Axis(editableSection, "X", 0.05f, 10f, 1f, v => SetScaleAxis(0, v));
        scaleY = ForgeUI.Axis(editableSection, "Y", 0.05f, 10f, 1f, v => SetScaleAxis(1, v));
        scaleZ = ForgeUI.Axis(editableSection, "Z", 0.05f, 10f, 1f, v => SetScaleAxis(2, v));

        VisualElement scaleButtons = ForgeUI.Row(editableSection);
        ForgeUI.Action(scaleButtons, "-", () => Rescale(0.85f));
        ForgeUI.Action(scaleButtons, "Reset", () => editor?.RequestScale(Vector3.one));
        ForgeUI.Action(scaleButtons, "+", () => Rescale(1.15f));

        // All three axes, absolute. Yaw alone could not tip a ramp or lay a bar on its side,
        // and relative nudges can never agree with a slider that claims to show the angle.
        ForgeUI.Header(editableSection, "Rotate");
        rotX = ForgeUI.Axis(editableSection, "X", 0f, 360f, 0f, v => SetRotationAxis(0, v));
        rotY = ForgeUI.Axis(editableSection, "Y", 0f, 360f, 0f, v => SetRotationAxis(1, v));
        rotZ = ForgeUI.Axis(editableSection, "Z", 0f, 360f, 0f, v => SetRotationAxis(2, v));

        VisualElement rotateRow = ForgeUI.Row(editableSection);
        ForgeUI.Action(rotateRow, "< 90", () => editor?.RequestRotate(-90f));
        ForgeUI.Action(rotateRow, "< 15", () => editor?.RequestRotate(-15f));
        ForgeUI.Action(rotateRow, "15 >", () => editor?.RequestRotate(15f));
        ForgeUI.Action(rotateRow, "90 >", () => editor?.RequestRotate(90f));

        ForgeUI.Header(editableSection, "Shape");
        VisualElement shapeRow = ForgeUI.Row(editableSection);
        foreach (var entry in Shapes)
        {
            PieceShape shape = entry.Shape;
            ForgeUI.Action(shapeRow, entry.Label, () => editor?.RequestShape(shape));
        }

        // Freezing and weightlessness are different questions, so they are different boxes: a
        // frozen piece cannot move at all, a weightless one moves freely and does not fall.
        ForgeUI.Header(editableSection, "Physics");
        VisualElement freezeRow = ForgeUI.Row(editableSection);
        freezePosition = ForgeUI.Check(freezeRow, "Freeze pos", false, _ => PushFreeze());
        freezeRotation = ForgeUI.Check(freezeRow, "Freeze rot", false, _ => PushFreeze());

        VisualElement gravityRow = ForgeUI.Row(editableSection);
        gravity = ForgeUI.Check(gravityRow, "Gravity", true, v => editor?.RequestGravity(v));

        // Above the freeze boxes in importance, if not in order: this is the one that turns
        // a piece into part of the rink rather than a thing sitting on it.
        VisualElement staticRow = ForgeUI.Row(editableSection);
        staticPiece = ForgeUI.Check(staticRow, "Static (scenery)", false, v => editor?.RequestStatic(v));

        ForgeUI.Text(editableSection, "Static: solid, unmovable, free to sync. For floors and walls.", muted: true);

        // Only meaningful once a piece is scenery, so it is shown and hidden with Static
        // rather than sitting there greyed out.
        surfaceSection = new VisualElement();
        editableSection.Add(surfaceSection);

        ForgeUI.Header(surfaceSection, "Surface");
        VisualElement surfaceRow = ForgeUI.Row(surfaceSection);

        surfaceButtons = new Dictionary<PieceSurface, Button>();
        foreach (PieceSurface surface in new[] { PieceSurface.Piece, PieceSurface.Ice, PieceSurface.Boards })
        {
            PieceSurface captured = surface;
            surfaceButtons[captured] = ForgeUI.Action(
                surfaceRow, PieceSurfaces.Describe(captured), () => editor?.RequestSurface(captured));
        }

        ForgeUI.Text(surfaceSection, "What the skater treats this as underfoot.", muted: true);

        // Filled in later. The palette comes out of asset bundles that are opened during
        // startup, so it is not known when the panel is first built - and rebuilding it every
        // frame to find out would be the churn that costs clicks.
        materialSection = new VisualElement();
        editableSection.Add(materialSection);

        ForgeUI.Header(editableSection, "Colour");
        VisualElement swatchRow = null;
        for (int i = 0; i < Swatches.Length; i++)
        {
            if (i % 4 == 0) swatchRow = ForgeUI.Row(editableSection);

            Color32 swatch = Swatches[i];
            ForgeUI.Swatch(swatchRow, swatch, () => editor?.RequestColor(swatch));
        }

        // Swatches for the common cases, sliders for everything else. The read comes off the
        // object's own material, so the sliders always show what is actually on screen.
        ForgeUI.ColorSliders(editableSection, ReadSelectedColor, c => editor?.RequestColor(c));

        ForgeUI.Separator(editableSection);
        ForgeUI.Action(ForgeUI.Row(editableSection), "Delete", () => editor?.RequestDelete());
    }

    private static void BuildSpawn()
    {
        // Lifted clear of the menu bar below it.
        VisualElement body = ForgeUI.PanelBottomCentre("SPAWN", 62f, 420f, out spawnPanel);
        if (body == null) return;

        VisualElement row = ForgeUI.Row(body);
        foreach (var entry in Spawnable)
        {
            PieceKind kind = entry.Kind;
            spawnButtons[kind] = ForgeUI.Action(row, entry.Label, () => editor?.ArmSpawn(kind));
        }

        // The rink's own props, borrowed from TRS's bundles. Wrapped across two rows because
        // seven of them in one line squeezes the labels to nothing.
        ForgeUI.Header(body, "Rink props");

        VisualElement propRow = null;
        for (int i = 0; i < BundlePiece.All.Length; i++)
        {
            if (i % 4 == 0) propRow = ForgeUI.Row(body);

            PieceKind kind = BundlePiece.All[i].Kind;
            spawnButtons[kind] = ForgeUI.Action(propRow, BundlePiece.All[i].Label, () => editor?.ArmSpawn(kind));
        }

        // Chosen before placing rather than corrected afterwards. Spawning a cube and then
        // turning it into a sphere works, but it is two steps for something that was always
        // going to be a decision made up front.
        //
        // Hidden unless a generic piece is armed: a door has no shape to pick and a puck is
        // the game's own object, so offering four buttons that do nothing is worse than
        // offering none.
        spawnShapeSection = new VisualElement();
        body.Add(spawnShapeSection);

        ForgeUI.Header(spawnShapeSection, "Shape");
        VisualElement shapeRow = ForgeUI.Row(spawnShapeSection);
        foreach (var entry in Shapes)
        {
            PieceShape shape = entry.Shape;
            shapeButtons[shape] = ForgeUI.Action(shapeRow, entry.Label, () => editor?.SetSpawnShape(shape));
        }

        ForgeUI.Text(body, "Pick a type, then click the world.", muted: true);
    }

    private static void BuildSystems()
    {
        VisualElement body = ForgeUI.Modal("SYSTEMS", 420f, () => editor?.SetSystemsOpen(false), out VisualElement backdrop);
        if (body == null) return;

        systemsPanel = backdrop;

        // A checkbox rather than an On/Off pair. Two buttons are the only honest control for
        // state you cannot read back; now that the server sends a snapshot, the control can
        // say which way things are instead of only offering to change them.
        ForgeUI.Header(body, "Net blockers");
        netBlockersOn = ForgeUI.Check(body, "Enabled", false, v => Command("/forge", "net", v ? "on" : "off"));

        netCover = ForgeUI.AxisDeferred(body, "Coverage", 0.1f, 1f, 0.4f,
            v => Command("/forge", "net", "cover", v.ToString("F2")), SystemsLabelWidth);
        netSpeed = ForgeUI.AxisDeferred(body, "Speed", 0.5f, 12f, 3.5f,
            v => Command("/forge", "net", "speed", v.ToString("F1")), SystemsLabelWidth);

        ForgeUI.Header(body, "Sweep bars");
        barCountLabel = ForgeUI.Text(body, "None placed.", muted: true);

        VisualElement barRow = ForgeUI.Row(body);
        ForgeUI.Action(barRow, "Add", () => Command("/forge", "bar", "add"));
        ForgeUI.Action(barRow, "Clear", () => Command("/forge", "bar", "off"));
        ForgeUI.Action(barRow, "Flip", () => Command("/forge", "bar", "flip"));

        barSpeed = ForgeUI.AxisDeferred(body, "Speed", 1f, 20f, 6f,
            v => Command("/forge", "bar", "speed", v.ToString("F1")), SystemsLabelWidth);

        ForgeUI.Header(body, "Pieces");

        // /propstick is already a toggle, so a button that says "Sticks" only tells you it
        // will change something. The checkbox says which way it currently is, and the
        // snapshot that comes back after the command keeps it honest.
        // Both of these are about how handling a piece FEELS, not about the match - which
        // is why they live here rather than becoming votable modifiers. Nobody wants to hold
        // a vote on whether carrying a crate should be springy.
        stickCollision = ForgeUI.Check(body, "Stick collision", true, _ => Command("/forge", "stick"));
        physgunCarry = ForgeUI.Check(body, "Physgun carry", true, _ => Command("/forge", "carry"));
        ForgeUI.Text(body, "Physgun: springy, collides while held. Off: pinned, passes through.", muted: true);

        VisualElement propRow = ForgeUI.Row(body);
        ForgeUI.Action(propRow, "Clear all", () => Command("/forge", "clear"));
    }

    /// <summary>
    /// Everything in the level, so an object can be found without flying round looking for
    /// it — which matters most for the objects it is hardest to find: something dropped
    /// through the ice, or scaled down to a speck.
    /// </summary>
    private static void BuildProps()
    {
        VisualElement body = ForgeUI.Panel("PROPS", 16f, 16f, null, null, 300f, out piecesPanel);
        if (body == null) return;

        piecesList = new VisualElement();
        body.Add(piecesList);
    }

    /// <summary>
    /// Saved worlds and blueprints, and the two things you do with them.
    ///
    /// One panel rather than two, because they are the same question asked at two scales —
    /// "put something I made earlier onto the rink" — and splitting them would mean two
    /// task bar entries for one habit.
    /// </summary>
    private static void BuildLibrary()
    {
        VisualElement body = ForgeUI.PanelCentredRight("LIBRARY", 340f, 300f, out libraryPanel);
        if (body == null) return;

        ForgeUI.Header(body, "Save");
        saveNameField = ForgeUI.TextInput(body, "Name");

        VisualElement saveRow = ForgeUI.Row(body);
        ForgeUI.Action(saveRow, "World", () => editor?.RequestSaveWorld(SaveName()));
        ForgeUI.Action(saveRow, "Selection", () => editor?.RequestSaveBlueprint(SaveName()));

        ForgeUI.Text(body, "World is the whole rink. Selection is a blueprint.", muted: true);

        ForgeUI.Header(body, "Worlds");
        worldList = new VisualElement();
        body.Add(worldList);

        ForgeUI.Header(body, "Blueprints");
        blueprintList = new VisualElement();
        body.Add(blueprintList);

        ForgeUI.Text(body, "Place arms a stamp — then click the rink.", muted: true);
    }

    private static string SaveName()
    {
        string typed = saveNameField?.value;
        return string.IsNullOrWhiteSpace(typed) ? "unnamed" : typed.Trim();
    }

    /// <summary>Rebuild the two lists when the server says what it has.</summary>
    public static void OnLibraryChanged()
    {
        if (!built || editor == null || worldList == null || blueprintList == null) return;

        // Same guard as the pieces list: rebuilding replaces every row, so a settled library
        // is left alone rather than torn out from under a click.
        string signature = string.Join("|", editor.Worlds) + "//" + string.Join("|", editor.Blueprints);
        if (signature == librarySignature) return;

        librarySignature = signature;

        worldList.Clear();
        blueprintList.Clear();

        if (editor.Worlds.Count == 0)
            ForgeUI.Text(worldList, "None saved.", muted: true);

        foreach (string world in editor.Worlds)
        {
            string name = world;

            VisualElement row = ForgeUI.ListRow(worldList, name, out _);

            // Load replaces, Add appends. Both offered because a world is usually the whole
            // rink but is sometimes a wing of a bigger thing.
            ForgeUI.Action(row, "Load", () => editor?.RequestLoadWorld(name, append: false), 46f);
            ForgeUI.Action(row, "Add", () => editor?.RequestLoadWorld(name, append: true), 42f);
        }

        if (editor.Blueprints.Count == 0)
            ForgeUI.Text(blueprintList, "None saved.", muted: true);

        foreach (string blueprint in editor.Blueprints)
        {
            string name = blueprint;

            VisualElement row = ForgeUI.ListRow(blueprintList, name, out _);
            ForgeUI.Action(row, "Place", () => editor?.ArmBlueprint(name), 52f);
        }
    }

    public static void SetLibraryVisible(bool visible)
    {
        SetDisplay(libraryPanel, visible);
        Highlight(libraryBarButton, visible);
    }

    private static void BuildHints()
    {
        // Lifted clear of the task bar, same as the spawn menu.
        VisualElement body = ForgeUI.Panel("CONTROLS", 16f, null, null, 62f, 290f, out controlsPanel);
        if (body != null)
        {
            ForgeUI.Text(body, "Drag to move        Wheel height", muted: true);
            ForgeUI.Text(body, "Z X rotate          R F scale", muted: true);
            ForgeUI.Text(body, "Del delete        Ctrl+Z undo", muted: true);
            ForgeUI.Text(body, "Drag empty space to box select", muted: true);
        ForgeUI.Text(body, "K library — save and place", muted: true);
            ForgeUI.Text(body, "Shift click to add or remove", muted: true);
        }

        VisualElement bar = ForgeUI.MenuBar(0f);
        if (bar == null) return;

        spawnBarButton = ForgeUI.BarButton(bar, "Spawn", "G", () => editor?.ToggleSpawn());
        systemsBarButton = ForgeUI.BarButton(bar, "Systems", "H", () => editor?.ToggleSystems());
        piecesBarButton = ForgeUI.BarButton(bar, "Pieces", "J", () => editor?.TogglePieces());
        libraryBarButton = ForgeUI.BarButton(bar, "Library", "K", () => editor?.ToggleLibrary());
        // No key: a reference card you open once and close is not worth a binding, and every
        // letter spent here is one the game or another mod might want.
        controlsBarButton = ForgeUI.BarButton(bar, "Controls", string.Empty, () => editor?.ToggleControls());
        ForgeUI.BarButton(bar, "Leave", "F9", () => editor?.LeaveForge());
    }

    // =========
    //  Update
    // =========

    /// <summary>
    /// Push live values into the fields, skipping whichever one has focus so typing is never
    /// overwritten mid-entry.
    /// </summary>
    public static void UpdateValues(Transform selected, ulong selectedId, int selectionCount, bool fullyEditable, PieceKind armed, bool hasArmed)
    {
        if (!built || objectLabel == null) return;

        bool has = selected != null;
        PieceKind? kind = has ? PieceKindTag.Of(selected.gameObject) : null;

        // Nothing selected means nothing to show. A panel of controls that all refuse to do
        // anything is just a large empty rectangle sitting over the rink.
        SetDisplay(propertiesPanel, has);

        SetDisplay(transformSection, has);
        SetDisplay(editableSection, has && fullyEditable);
        SetDisplay(moveOnlyNote, has && !fullyEditable);
        SetDisplay(groupNote, selectionCount > 1);
        SetDisplay(doorSection, kind == PieceKind.RevolvingDoor);

        // With several selected the values shown are the PRIMARY's, and the header says how
        // many will actually be affected. Showing one object's numbers while acting on
        // twenty is the part that has to be stated rather than inferred.
        string label;
        if (!has)
            label = "Nothing selected — click one.";
        else if (selectionCount > 1)
            label = $"{selectionCount} selected — showing {selectedId}";
        else if (kind.HasValue)
            label = $"{PieceKindTag.Describe(kind.Value)} {selectedId}";
        else
            label = $"Object {selectedId}";

        if (label != objectLabelText)
        {
            objectLabelText = label;
            objectLabel.text = label;
        }

        if (has)
        {
            writing = true;

            Vector3 position = selected.position;
            posX.Set(position.x);
            posY.Set(position.y);
            posZ.Set(position.z);

            Vector3 euler = selected.eulerAngles;
            rotX.Set(euler.x);
            rotY.Set(euler.y);
            rotZ.Set(euler.z);

            Vector3 scale = selected.localScale;
            scaleX.Set(scale.x);
            scaleY.Set(scale.y);
            scaleZ.Set(scale.z);

            // The colour can change from a swatch, or from another Forge, so the sliders
            // follow it rather than only ever driving it.
            // Scaled to match the sliders, which read 0-255. Pushing raw 0-1 floats into
            // them drove every channel to the bottom of its range each frame, which is why
            // the rows still looked like 0-1 and why a slider snapped back mid-drag.
            if (ForgeUI.ColorControls != null && fullyEditable)
            {
                Color current = ReadSelectedColor();
                ForgeUI.ColorControls[0].Set(current.r * 255f);
                ForgeUI.ColorControls[1].Set(current.g * 255f);
                ForgeUI.ColorControls[2].Set(current.b * 255f);
            }

            ApplyPhysicsState(selectedId);
            BuildMaterialsIfNeeded();

            // Only on a change of selection: a door's speed is not readable off the client
            // at all, so the slider is an input that would fight anyone dragging it if it
            // were rewritten every frame.
            if (selectedId != lastSelectedId && kind == PieceKind.RevolvingDoor && editor != null && editor.HasState)
                doorSpeed.Set(editor.State.DoorSpeed);

            writing = false;
        }

        UpdateBuiltBy(has);

        lastSelectedId = selectedId;

        foreach (var entry in spawnButtons)
        {
            bool active = hasArmed && entry.Key == armed;
            Highlight(entry.Value, active);
        }

        SetDisplay(spawnShapeSection, hasArmed && armed == PieceKind.Piece);

        PieceShape armedShape = editor != null ? editor.ArmedShape : PieceShape.Cube;
        foreach (var entry in shapeButtons)
            Highlight(entry.Value, entry.Key == armedShape);

        RefreshPieces();
    }

    /// <summary>
    /// Show the freeze and gravity state the server actually holds.
    ///
    /// It arrives in the descriptor table alongside shape and colour rather than over a
    /// channel of its own. None of it means anything to a client — client pieces are
    /// kinematic and never simulated — but a checkbox that shows what it was last clicked to
    /// rather than what is set is worse than no checkbox, and this was already a table of
    /// "things about an object that do not replicate".
    /// </summary>
    private static void ApplyPhysicsState(ulong selectedId)
    {
        PieceDescriptor? descriptor = PieceSync.GetClientDescriptor(selectedId);
        if (!descriptor.HasValue) return;

        staticPiece.Set(descriptor.Value.Static);

        // The surface only means anything on scenery, and the server will refuse it anyway.
        bool isStatic = descriptor.Value.Static;
        SetDisplay(surfaceSection, isStatic);

        if (isStatic && surfaceButtons != null)
        {
            foreach (var entry in surfaceButtons)
                ForgeUI.SetActive(entry.Value, entry.Key == descriptor.Value.Surface);
        }
        freezePosition.Set(descriptor.Value.FreezePosition);
        freezeRotation.Set(descriptor.Value.FreezeRotation);
        gravity.Set(!descriptor.Value.NoGravity);
    }

    /// <summary>
    /// Show who built the selection, once the server has answered.
    ///
    /// Hidden entirely when there is nothing to say. A row reading "Built by —" is worse
    /// than no row: it looks like a missing value rather than a piece that predates
    /// attribution.
    /// </summary>
    private static void UpdateBuiltBy(bool has)
    {
        if (builtByLabel == null) return;

        string placed = editor?.InfoPlacedBy ?? string.Empty;
        string edited = editor?.InfoEditedBy ?? string.Empty;

        if (!has || string.IsNullOrEmpty(placed))
        {
            SetDisplay(builtByLabel, false);
            return;
        }

        SetDisplay(builtByLabel, true);

        string text = string.IsNullOrEmpty(edited) || edited == placed
            ? $"Built by {placed}"
            : $"Built by {placed}, last edited by {edited}";

        if (builtByLabel.text != text) builtByLabel.text = text;
    }

    /// <summary>
    /// Build the material palette once it exists.
    ///
    /// Once, and only when the count changes. These are plain buttons, so rebuilding them
    /// per frame would tear them out from under a click for the same reason the pieces list
    /// had to stop doing it.
    /// </summary>
    private static void BuildMaterialsIfNeeded()
    {
        if (materialSection == null) return;

        int count = PieceMaterials.Names.Count;
        if (count == materialCount) return;

        materialCount = count;
        materialSection.Clear();

        ForgeUI.Header(materialSection, "Material");

        if (count == 0)
        {
            ForgeUI.Text(materialSection, "None loaded.", muted: true);
            return;
        }

        // Default first, because getting back to the piece's own look is the one thing you
        // are certain to want and the one thing a grid of textures cannot show you.
        ForgeUI.Action(ForgeUI.Row(materialSection), "Default", () => editor?.RequestMaterial(string.Empty));

        VisualElement row = null;
        for (int i = 0; i < count; i++)
        {
            if (i % 2 == 0) row = ForgeUI.Row(materialSection);

            string id = PieceMaterials.Names[i];
            ForgeUI.Action(row, ShortMaterialName(id), () => editor?.RequestMaterial(id));
        }
    }

    /// <summary>
    /// The readable half of a material id.
    ///
    /// Ids are "bundle/material" so they cannot collide, but the bundle half is the same for
    /// every material in a row and the useful part is usually at the end.
    /// </summary>
    private static string ShortMaterialName(string id)
    {
        int slash = id.LastIndexOf('/');
        string name = slash >= 0 ? id.Substring(slash + 1) : id;

        return name.Length <= 14 ? name : name.Substring(0, 14);
    }

    /// <summary>Push a fresh systems snapshot into the controls that show it.</summary>
    public static void OnStateChanged()
    {
        if (!built || editor == null || !editor.HasState) return;

        ForgeState state = editor.State;

        stickCollision?.Set(state.StickCollision);
        physgunCarry?.Set(state.PhysgunCarry);
        netBlockersOn?.Set(state.NetBlockersOn);
        netCover?.Set(state.NetCover);
        netSpeed?.Set(state.NetSpeed);
        barSpeed?.Set(state.BarSpeed);

        if (barCountLabel != null)
            barCountLabel.text = state.BarCount == 0 ? "None placed." : $"{state.BarCount} placed.";
    }

    /// <summary>
    /// Rebuild the pieces list, but only while it is open and only when its contents changed.
    ///
    /// A list of live objects cannot be built once and left alone — things spawn and despawn
    /// — but rebuilding it on a timer destroys and recreates every row, which swallows any
    /// click whose press and release straddle a rebuild and re-fires the hover sound each
    /// time a row reappears under the cursor. Comparing a signature first means a settled
    /// list is left completely alone, and a click always lands on the row it started on.
    /// </summary>
    private static void RefreshPieces()
    {
        if (piecesList == null || piecesPanel == null) return;
        if (!displayState.TryGetValue(piecesPanel, out bool open) || !open) return;
        if (Time.unscaledTime < nextPiecesRefresh) return;

        nextPiecesRefresh = Time.unscaledTime + 0.5f;

        var nm = NetworkManager.Singleton;
        if (nm?.SpawnManager == null)
        {
            if (piecesSignature == "offline") return;

            piecesSignature = "offline";
            piecesList.Clear();
            ForgeUI.Text(piecesList, "Not connected.", muted: true);
            return;
        }

        var found = new List<KeyValuePair<ulong, string>>();
        foreach (var entry in nm.SpawnManager.SpawnedObjects)
        {
            if (entry.Value == null) continue;

            PieceKind? kind = PieceKindTag.Of(entry.Value.gameObject);
            if (!kind.HasValue) continue;

            // Ghosts are other players in Forge, not level furniture. Listing them invites
            // dragging someone's camera avatar around, which does nothing useful.
            if (kind.Value == PieceKind.GhostAvatar) continue;

            found.Add(new KeyValuePair<ulong, string>(entry.Key, DescribeListed(entry.Key, kind.Value)));
        }

        // By id, which is spawn order — so the list does not reshuffle itself between
        // rebuilds and the row you were reaching for stays where it was.
        found.Sort((a, b) => a.Key.CompareTo(b.Key));

        var signature = new System.Text.StringBuilder();
        foreach (var entry in found)
            signature.Append(entry.Key).Append(entry.Value).Append(';');

        string current = signature.ToString();
        if (current == piecesSignature) return;

        // Rebuilding replaces every row, so a click in progress would be torn out from under
        // the pointer. Anything that changed can wait until the pointer is elsewhere.
        if (ForgeUI.PointerOverUI) return;

        piecesSignature = current;
        piecesList.Clear();

        if (found.Count == 0)
        {
            ForgeUI.Text(piecesList, "Nothing placed yet.", muted: true);
            return;
        }

        foreach (var entry in found)
        {
            ulong id = entry.Key;

            VisualElement row = ForgeUI.ListRow(piecesList, entry.Value, out _);
            ForgeUI.Action(row, "Sel", () => editor?.SelectById(id), 40f);
            ForgeUI.Action(row, "Go", () =>
            {
                editor?.SelectById(id);
                editor?.FrameSelected();
            }, 36f);
        }
    }

    /// <summary>
    /// A row label. Generic pieces say which shape they are, since "Piece" describes every one
    /// of them and the id alone is not something anyone recognises on sight.
    /// </summary>
    private static string DescribeListed(ulong id, PieceKind kind)
    {
        if (kind != PieceKind.Piece) return $"{PieceKindTag.Describe(kind)} {id}";

        PieceDescriptor? descriptor = PieceSync.GetClientDescriptor(id);
        return descriptor.HasValue
            ? $"{ShapeName(descriptor.Value.Shape)} {id}"
            : $"Piece {id}";
    }

    private static string ShapeName(PieceShape shape)
    {
        foreach (var entry in Shapes)
        {
            if (entry.Shape == shape) return entry.Label;
        }
        return "Piece";
    }

    public static void SetSpawnVisible(bool visible)
    {
        SetDisplay(spawnPanel, visible);
        Highlight(spawnBarButton, visible);
    }

    public static void SetSystemsVisible(bool visible)
    {
        SetDisplay(systemsPanel, visible);
        Highlight(systemsBarButton, visible);
    }

    public static void SetControlsVisible(bool visible)
    {
        SetDisplay(controlsPanel, visible);
        Highlight(controlsBarButton, visible);
    }

    public static void SetPiecesVisible(bool visible)
    {
        bool changed = !displayState.TryGetValue(piecesPanel, out bool previous) || previous != visible;

        SetDisplay(piecesPanel, visible);

        // Opening it should show the level as it is now, not as it was a second ago.
        if (visible && changed)
        {
            nextPiecesRefresh = 0f;
            piecesSignature = null;
        }

        Highlight(piecesBarButton, visible);
    }

    /// <summary>
    /// Light whichever bar button is open, so the bar shows state as well as offering it.
    ///
    /// Delegated rather than written here: hover is the other half of the same colour, and
    /// two places writing the background is how an armed spawn button went grey as soon as
    /// the pointer moved off it.
    /// </summary>
    private static void Highlight(Button button, bool active) => ForgeUI.SetActive(button, active);

    /// <summary>True while a number box has keyboard focus, so hotkeys stand down.</summary>
    public static bool IsTypingInField()
    {
        // The name box first. It is the only free-text field in Forge, so without it typing
        // a world called "door" toggles the spawn menu, the systems panel and the library on
        // the way through.
        if (saveNameField?.panel?.focusController?.focusedElement == saveNameField) return true;

        ForgeUI.AxisControl[] controls =
        {
            posX, posY, posZ,
            rotX, rotY, rotZ,
            scaleX, scaleY, scaleZ,
            doorSpeed, netCover, netSpeed, barSpeed,
        };

        foreach (ForgeUI.AxisControl control in controls)
        {
            FloatField field = control?.Field;
            if (field?.panel?.focusController?.focusedElement == field) return true;
        }
        return false;
    }

    // =========
    //  Actions
    // =========

    private static void SetPositionAxis(int axis, float value)
    {
        if (writing || editor == null) return;

        Transform selected = editor.SelectedTransform;
        if (selected == null) return;

        Vector3 position = selected.position;
        position[axis] = value;
        editor.RequestPosition(position);
    }

    private static void SetRotationAxis(int axis, float value)
    {
        if (writing || editor == null) return;

        Transform selected = editor.SelectedTransform;
        if (selected == null) return;

        Vector3 euler = selected.eulerAngles;
        euler[axis] = value;
        editor.RequestRotation(Quaternion.Euler(euler));
    }

    private static void SetScaleAxis(int axis, float value)
    {
        if (writing || editor == null) return;

        Transform selected = editor.SelectedTransform;
        if (selected == null) return;

        Vector3 scale = selected.localScale;
        scale[axis] = Mathf.Max(0.05f, value);
        editor.RequestScale(scale);
    }

    private static void Nudge(float delta)
    {
        Transform selected = editor?.SelectedTransform;
        if (selected == null) return;

        editor.RequestHeight(Mathf.Max(0f, selected.position.y + delta));
    }

    private static void DropToFloor()
    {
        Transform selected = editor?.SelectedTransform;
        if (selected == null) return;

        editor.RequestHeight(selected.localScale.y * 0.5f);
    }

    private static void Rescale(float factor)
    {
        Transform selected = editor?.SelectedTransform;
        if (selected == null) return;

        editor.RequestScale(selected.localScale * factor);
    }

    /// <summary>The colour the selected object is actually rendering, for the sliders.</summary>
    private static Color ReadSelectedColor()
    {
        Transform selected = editor?.SelectedTransform;
        if (selected == null) return Color.white;

        var renderer = selected.GetComponent<MeshRenderer>() ?? selected.GetComponentInChildren<MeshRenderer>();
        if (renderer == null || renderer.material == null) return Color.white;

        Material material = renderer.material;
        return material.HasProperty("_BaseColor") ? material.GetColor("_BaseColor") : material.color;
    }

    private static void PushFreeze()
    {
        if (writing) return;

        editor?.RequestFreeze(
            freezePosition?.Value ?? false,
            freezeRotation?.Value ?? false
        );
    }

    private static void Command(string command, params string[] args) =>
        editor?.RequestCommand(command, args);
}
