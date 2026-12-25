using System.Collections.Generic;
using ToastersRinkCompanion.modifiers;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The "AI Goalie Shape" modifier: draws the AI goalies as a plain box and hides the player under it.
/// The server moves the same player body either way and gives it a box collider of the same size
/// (Suite's GoalieShape.cs, keep the two in step).
/// </summary>
public static class GoalieShapes
{
    private const string ModifierKey = "aigoalieshape";
    private const string BotNamePrefix = "TotBot";

    private static readonly Dictionary<string, Vector3> Sizes = new()
    {
        { "block", new Vector3(1.3f, 1.05f, 0.5f) },
        { "paddle", new Vector3(0.75f, 1.6f, 0.3f) },
    };

    private static readonly Color Red = new(0.78f, 0.12f, 0.12f);
    private static readonly Color Blue = new(0.12f, 0.3f, 0.8f);

    /// <summary>Null while the goalies look like goalies.</summary>
    private static string _shape;

    public static void Setup() => ModEvents.Subscribe<PlayerBodySpawned>(message => Dress(message.PlayerBody));

    /// <summary>Called whenever the active modifiers change, and with none on leaving a server.</summary>
    public static void OnModifiersChanged(List<ActiveModifierEntry> active)
    {
        string shape = null;
        ActiveModifierEntry entry = active.Find(m => m.key == ModifierKey);
        entry?.parameters?.TryGetValue("shape", out shape);
        if (shape != null && !Sizes.ContainsKey(shape)) shape = null;
        if (shape == _shape) return;

        _shape = shape;
        foreach (Costume costume in Object.FindObjectsByType<Costume>(FindObjectsSortMode.None)) costume.TakeOff();
        if (_shape == null) return;
        foreach (PlayerBody body in Object.FindObjectsByType<PlayerBody>(FindObjectsSortMode.None)) Dress(body);
    }

    private static void Dress(PlayerBody body)
    {
        if (_shape == null || body == null || body.Player == null) return;
        // Replay copies keep the name, so they get the box too.
        if (!body.Player.Username.ToString().StartsWith(BotNamePrefix)) return;
        if (body.GetComponent<Costume>() != null) return;
        body.gameObject.AddComponent<Costume>().PutOn(body, Sizes[_shape]);
    }

    private class Costume : MonoBehaviour
    {
        // Headgear, jerseys and the stick arrive after the body, so it keeps looking for more to hide.
        private const float LookAgainSeconds = 0.25f;

        private PlayerBody _body;
        private GameObject _box;
        private Material _material;
        private float _nextLook;
        private readonly HashSet<Renderer> _hidden = new();

        public void PutOn(PlayerBody body, Vector3 size)
        {
            _body = body;
            _box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _box.name = "Goalie Shape";
            Destroy(_box.GetComponent<Collider>());
            _box.transform.SetParent(body.transform, false);
            // The body's origin rides just above the ice.
            _box.transform.localPosition = new Vector3(0f, size.y * 0.5f, 0f);
            _box.transform.localScale = size;

            _material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            _material.SetFloat("_Smoothness", 0.35f);
            _box.GetComponent<Renderer>().sharedMaterial = _material;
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
            _material.color = _body.Player.Username.ToString().Contains("Red") ? Red : Blue;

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
                if (renderer.gameObject != _box && renderer.enabled) _hidden.Add(renderer);
        }

        private void OnDestroy()
        {
            Destroy(_box);
            Destroy(_material);
        }
    }
}
