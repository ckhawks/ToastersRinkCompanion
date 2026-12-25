using System.Collections.Generic;
using ToastersRinkCompanion.modifiers;
using UnityEngine;
using UnityEngine.Rendering;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The "AI Goalie Shape" modifier: draws the AI goalies as a toaster, a windmill and so on, and hides
/// the player underneath. The server moves the same player body either way, and the whole pose of the
/// blocker is read back out of that body (BlockerModels.cs, the same file as the Suite's).
/// </summary>
public static class GoalieShapes
{
    private const string ModifierKey = "aigoalieshape";
    private const string BotNamePrefix = "TotBot";

    private static readonly Color Red = new(0.78f, 0.12f, 0.12f);
    private static readonly Color Blue = new(0.12f, 0.3f, 0.8f);

    /// <summary>Null while the goalies look like goalies.</summary>
    private static BlockerModel _model;

    public static void Setup() => ModEvents.Subscribe<PlayerBodySpawned>(message => Dress(message.PlayerBody));

    /// <summary>Called whenever the active modifiers change, and with none on leaving a server.</summary>
    public static void OnModifiersChanged(List<ActiveModifierEntry> active)
    {
        string shape = null;
        ActiveModifierEntry entry = active.Find(m => m.key == ModifierKey);
        entry?.parameters?.TryGetValue("shape", out shape);
        BlockerModel model = shape == null ? null : BlockerModel.Find(shape);
        if (model == _model) return;

        _model = model;
        foreach (Costume costume in Object.FindObjectsByType<Costume>(FindObjectsSortMode.None)) costume.TakeOff();
        if (_model == null) return;
        foreach (PlayerBody body in Object.FindObjectsByType<PlayerBody>(FindObjectsSortMode.None)) Dress(body);
    }

    private static void Dress(PlayerBody body)
    {
        if (_model == null || body == null || body.Player == null) return;
        // Replay copies keep the name, so they get the blocker too.
        if (!body.Player.Username.ToString().StartsWith(BotNamePrefix)) return;
        if (body.GetComponent<Costume>() != null) return;
        body.gameObject.AddComponent<Costume>().PutOn(body, _model);
    }

    private class Costume : MonoBehaviour
    {
        // Headgear, jerseys and the stick arrive after the body, so it keeps looking for more to hide.
        private const float LookAgainSeconds = 0.25f;

        private PlayerBody _body;
        private BlockerModel _model;
        private GameObject _root;
        private float _nextLook;
        private bool? _red;
        private readonly List<Piece> _pieces = new();
        private readonly HashSet<Renderer> _hidden = new();

        private class Piece
        {
            public BlockerPart Part;
            public Transform At;
            public Material Material;

            /// <summary>The mesh already has its size, so it isn't scaled.</summary>
            public bool Sized;
        }

        public void PutOn(PlayerBody body, BlockerModel model)
        {
            _body = body;
            _model = model;
            // Not under the body: that is what gets hidden, and some modifiers resize it.
            _root = new GameObject($"Goalie Shape {model.Name}");

            foreach (BlockerPart part in model.Parts)
            {
                var made = new GameObject(part.Shape.ToString());
                made.transform.SetParent(_root.transform, false);
                Material material = BlockerLook.MaterialFor(part);
                made.AddComponent<MeshFilter>().sharedMesh = BlockerLook.MeshFor(part);
                var renderer = made.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                if (part.Glow != null) renderer.shadowCastingMode = ShadowCastingMode.Off;
                _pieces.Add(new Piece { Part = part, At = made.transform, Material = material, Sized = part.Rounding > 0f });
            }
        }

        public void TakeOff()
        {
            foreach (Renderer renderer in _hidden)
                if (renderer != null) renderer.enabled = true;
            _hidden.Clear();
            // Now, not at the end of the frame: the next shape goes on in the same call.
            DestroyImmediate(this);
        }

        private void LateUpdate()
        {
            if (_body == null || _body.Player == null) return;

            // A replay copy's team can arrive after its body; the bot's name says it from the start.
            bool red = _body.Player.Username.ToString().Contains("Red");
            if (red != _red)
            {
                _red = red;
                foreach (Piece piece in _pieces)
                    if (piece.Part.TeamColor) piece.Material.color = red ? Red : Blue;
            }

            BlockerPose pose = _model.Read(_body.transform.position, _body.transform.rotation);
            foreach (Piece piece in _pieces)
            {
                piece.Part.Place(pose, out Vector3 position, out Quaternion rotation, out Vector3 size);
                piece.At.SetPositionAndRotation(position, rotation);
                if (!piece.Sized) piece.At.localScale = size;
                if (piece.Part.Brick) BlockerLook.LayBricks(piece.Material, Quaternion.Inverse(pose.Facing) * (position - pose.Position), pose.Position.y, size);
                if (piece.Part.Glow != null) piece.Material.color = BlockerLook.Lit(piece.Part.Color, piece.Part.Glow(pose));
            }

            if (Time.time >= _nextLook)
            {
                _nextLook = Time.time + LookAgainSeconds;
                Hide(_body.gameObject);
                if (_body.Player.Stick != null) Hide(_body.Player.Stick.gameObject);
            }

            foreach (Renderer renderer in _hidden)
                if (renderer != null && renderer.enabled) renderer.enabled = false;
        }

        private void Hide(GameObject from)
        {
            foreach (Renderer renderer in from.GetComponentsInChildren<Renderer>(true))
                if (renderer.enabled) _hidden.Add(renderer);
        }

        private void OnDestroy()
        {
            Destroy(_root);
            foreach (Piece piece in _pieces) Destroy(piece.Material);
        }
    }
}
