using System;
using System.Collections.Generic;
using TMPro;
using Unity.Netcode;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The hub arcade, client half (Suite's gamemodes/hub/HubToys.cs runs the toys):
/// - slides the plinko chute (Toy_Plinko_Carriage) between Toy_Plinko_DropA and DropB on the network
///   clock, with the same function the server drops pucks by;
/// - presses a Toy_Button_* cap in when the server says it was hit (hub_toy_press);
/// - draws the toast cannon's pucks as slices of toast (hub_toys lists them);
/// - writes the last plinko drop and each skee-puck lane's round on the screens at the Toy_Screen_*
///   anchors (hub_toy_event).
/// </summary>
public static class HubToys
{
    private const string PoolMessage = "hub_toys";
    private const string EventMessage = "hub_toy_event";
    private const string PressMessage = "hub_toy_press";
    private const string ToastVisualName = "HubToast";

    [Serializable]
    public class PoolPayload
    {
        public ulong[] toast;
        public ulong[] all;
        public float plinkoPeriod;
    }

    [Serializable]
    public class ToyEvent
    {
        public string toy;
        public int lane;
        public string player;
        public int points;
        public int slot;
        public int total;
        public int shots;
        public int of;
        public bool done;
        public int best;
        public string bestName;
    }

    [Serializable]
    public class PressPayload
    {
        public string toy;
    }

    private static readonly HashSet<ulong> _toast = new();
    private static readonly HashSet<ulong> _all = new();
    private static float _plinkoPeriod = 3.4f;
    private static HubToysRunner _runner;

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<PoolPayload>(PoolMessage, (_, p) =>
        {
            _toast.Clear();
            if (p.toast != null) _toast.UnionWith(p.toast);
            _all.Clear();
            if (p.all != null) _all.UnionWith(p.all);
            if (p.plinkoPeriod > 0f) _plinkoPeriod = p.plinkoPeriod;
            if (_runner != null) _runner.SkinPucks();
        });
        JsonMessageRouter.RegisterTypedHandler<ToyEvent>(EventMessage, (_, e) =>
        {
            if (_runner != null) _runner.OnEvent(e);
        });
        JsonMessageRouter.RegisterTypedHandler<PressPayload>(PressMessage, (_, p) =>
        {
            if (_runner != null) _runner.Press(p.toy);
        });
    }

    /// <summary>A hall was shown: find its toys. Destroyed with the hall.</summary>
    public static void Attach(GameObject hall)
    {
        _runner = hall.AddComponent<HubToysRunner>();
        _runner.Find(hall);
    }

    /// <summary>Same function as the server's HubToys.PlinkoPhase.</summary>
    public static float PlinkoPhase(double time) =>
        0.5f - 0.5f * Mathf.Cos((float)(time % _plinkoPeriod / _plinkoPeriod) * Mathf.PI * 2f);

    public static bool IsToast(Puck puck) => puck != null && _toast.Contains(puck.NetworkObjectId);

    public class HubToysRunner : MonoBehaviour
    {
        private Transform _carriage;
        private Vector3 _carriageOffset;
        private Vector3 _dropA;
        private Vector3 _dropB;
        private bool _plinko;
        private readonly Dictionary<string, MemeButtonPress> _buttons = new();
        private readonly List<Vector3> _toastStore = new();
        private readonly List<Transform> _toastSlices = new();
        private readonly Dictionary<string, TextMeshPro> _screens = new();
        private float _nextSkin;
        private Mesh _toastMesh;
        private Material _crust;
        private Material _crumb;

        public void Find(GameObject hall)
        {
            var marks = new Dictionary<string, Transform>();
            foreach (var t in hall.GetComponentsInChildren<Transform>(true)) marks[t.name] = t;
            if (marks.TryGetValue("Toy_Plinko_Carriage", out _carriage) && marks.TryGetValue("Toy_Plinko_DropA", out var a)
                && marks.TryGetValue("Toy_Plinko_DropB", out var b))
            {
                _dropA = a.position;
                _dropB = b.position;
                _carriageOffset = _carriage.position - _dropA;
                _plinko = true;
            }
            foreach (var kv in marks)
            {
                if (kv.Key.StartsWith("Toy_Button_", StringComparison.Ordinal))
                {
                    // The meme board's press: in along the cap's own down, springing back out.
                    var cap = kv.Value;
                    var press = cap.gameObject.AddComponent<MemeButtonPress>();
                    press.Init(cap.parent != null ? cap.parent.InverseTransformVector(Vector3.down * 0.035f) : Vector3.down * 0.035f);
                    _buttons[kv.Key.Substring("Toy_Button_".Length)] = press;
                }
                else if (kv.Key.StartsWith("Toy_Toast_Store_", StringComparison.Ordinal))
                    _toastStore.Add(kv.Value.position);
            }
            var font = ResolveFont();
            foreach (var kv in marks)
            {
                if (!kv.Key.StartsWith("Toy_Screen_", StringComparison.Ordinal) || kv.Key.EndsWith("_Facing", StringComparison.Ordinal)) continue;
                if (!marks.TryGetValue(kv.Key + "_Facing", out var facing)) continue;
                string name = kv.Key.Substring("Toy_Screen_".Length);
                _screens[name] = MakeText(kv.Value, facing, font, name == "plinko");
            }
            SetText("plinko", "<color=#ffcc33>HIT THE BUTTON</color>");
            foreach (var name in _screens.Keys)
                if (name.StartsWith("skee_", StringComparison.Ordinal))
                    SetText(name, "\n<size=70%>SHOOT A PUCK UP THE LANE</size>\n<size=60%><color=#aaaaaa>5 SHOTS A ROUND</color></size>");
            Plugin.Log($"HubToys: plinko {_plinko}, {_buttons.Count} buttons, {_screens.Count} screens.");
            SkinPucks();
        }

        private void Update()
        {
            if (_plinko && _carriage != null && NetworkManager.Singleton != null)
            {
                float f = PlinkoPhase(NetworkManager.Singleton.ServerTime.Time);
                _carriage.position = Vector3.Lerp(_dropA, _dropB, f) + _carriageOffset;
            }
            // Toast waiting inside the toaster is bigger than the toaster's shell: hide it until it flies.
            foreach (var slice in _toastSlices)
            {
                if (slice == null) continue;
                bool parked = false;
                Vector3 p = slice.parent.position;
                foreach (var home in _toastStore)
                {
                    if ((p - home).sqrMagnitude < 0.04f)
                    {
                        parked = true;
                        break;
                    }
                }
                if (slice.gameObject.activeSelf == parked) slice.gameObject.SetActive(!parked);
            }
            if (Time.time >= _nextSkin)
            {
                _nextSkin = Time.time + 0.5f;
                SkinPucks();
            }
        }

        public void Press(string toy)
        {
            if (toy != null && _buttons.TryGetValue(toy, out var press) && press != null) press.Press();
        }

        public void OnEvent(ToyEvent e)
        {
            string who = Escape(string.IsNullOrEmpty(e.player) ? "someone" : e.player);
            if (e.toy == "plinko")
            {
                string colour = e.points >= 100 ? "#ff4433" : e.points >= 50 ? "#ffcc33" : "#ffffff";
                SetText("plinko", $"{who}  <color={colour}>+{e.points}</color>");
                return;
            }
            if (e.toy != "skee") return;
            string shot = e.points > 0 ? $"<color=#ffcc33>+{e.points}</color>" : "<color=#888888>miss</color>";
            string status = e.done ? "<color=#ffcc33>FINAL</color>" : $"SHOT {e.shots}/{e.of}";
            string best = e.best > 0 ? $"HIGH {e.best}  {Escape(e.bestName)}" : "HIGH -";
            SetText("skee_" + e.lane, $"{who}\n<size=130%>{e.total}</size>  {shot}\n<size=60%>{status}   <color=#aaaaaa>{best}</color></size>");
        }

        private void SetText(string screen, string text)
        {
            if (_screens.TryGetValue(screen, out var tmp) && tmp != null) tmp.text = text;
        }

        private static string Escape(string s) => (s ?? "").Replace("<", "").Replace(">", "");

        private static TextMeshPro MakeText(Transform anchor, Transform facing, TMP_FontAsset font, bool strip)
        {
            var go = new GameObject("ToyScreenText");
            go.transform.SetParent(anchor, false);
            go.transform.position = anchor.position;
            // TMP's front faces -Z, so look away from the side it is read from.
            go.transform.rotation = Quaternion.LookRotation(anchor.position - facing.position, Vector3.up);
            var tmp = go.AddComponent<TextMeshPro>();
            if (font != null) tmp.font = font;
            // The plinko strip: the right two thirds (the name sits on the left). A skee screen: under its title bar.
            if (strip)
            {
                tmp.rectTransform.sizeDelta = new Vector2(2.6f, 0.5f);
                go.transform.position += go.transform.right * 0.7f;
            }
            else
            {
                tmp.rectTransform.sizeDelta = new Vector2(1.8f, 0.75f);
                go.transform.position -= Vector3.up * 0.12f;
            }
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Truncate;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 0.1f;
            tmp.fontSizeMax = strip ? 3.2f : 2.2f;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = Color.white;
            tmp.richText = true;
            return tmp;
        }

        private static TMP_FontAsset ResolveFont()
        {
            try
            {
                collectibles.CollectiblePrefabs.InitializeTextPrefab();
                var prefab = collectibles.CollectiblePrefabs.billboardTextPrefab;
                var source = prefab != null ? prefab.GetComponentInChildren<TMP_Text>(true) : null;
                if (source != null && source.font != null) return source.font;
            }
            catch (Exception e)
            {
                Plugin.LogError($"HubToys: could not load the collectibles font: {e.Message}");
            }
            return TMP_Settings.defaultFontAsset;
        }

        // ---------------------------------------------------------------- toast

        /// <summary>
        /// Toy pucks lose the height line (parked ones would trail it out of the toys); every toast puck
        /// gets a slice of toast in place of its own mesh, once.
        /// </summary>
        public void SkinPucks()
        {
            if (_all.Count == 0) return;
            var pucks = PuckRegistry.GetPucks();
            if (pucks == null) return;
            foreach (var puck in pucks)
            {
                if (puck == null || !_all.Contains(puck.NetworkObjectId)) continue;
                foreach (var indicator in puck.GetComponentsInChildren<PuckElevationIndicator>(true))
                    if (indicator.gameObject != puck.gameObject && indicator.gameObject.activeSelf) indicator.gameObject.SetActive(false);
                if (!_toast.Contains(puck.NetworkObjectId)) continue;
                if (puck.transform.Find(ToastVisualName) != null) continue;
                var renderer = PuckVisuals.FindPuckMeshRenderer(puck);
                if (renderer == null) continue;
                renderer.enabled = false;
                var slice = new GameObject(ToastVisualName);
                slice.transform.SetParent(puck.transform, false);
                slice.transform.localPosition = PuckVisuals.GetBodyCenterInRootSpace(puck, renderer);
                Vector3 size = PuckVisuals.GetBodySizeInRootSpace(puck, renderer);
                float width = Mathf.Max(size.x, size.z) * 1.6f;
                slice.transform.localScale = new Vector3(width, width, width);
                slice.AddComponent<MeshFilter>().sharedMesh = ToastMesh();
                slice.AddComponent<MeshRenderer>().sharedMaterials = new[] { _crust, _crumb };
                _toastSlices.Add(slice.transform);
            }
        }

        /// <summary>
        /// A slice of toast one unit across, lying flat like a puck (thickness along Y): a square foot and
        /// a rounded crown, brown crust round the edge, golden crumb on both faces.
        /// </summary>
        private Mesh ToastMesh()
        {
            if (_toastMesh != null) return _toastMesh;
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            _crust = new Material(shader) { color = new Color(0.42f, 0.24f, 0.1f) };
            _crumb = new Material(shader) { color = new Color(0.86f, 0.62f, 0.3f) };

            // The outline in the slice's plane (x across, z up the slice), counter-clockwise.
            var outline = new List<Vector2>
            {
                new(-0.42f, -0.5f),
                new(0.42f, -0.5f),
                new(0.45f, 0.05f),
            };
            for (int i = 0; i <= 12; i++)
            {
                float a = Mathf.PI * i / 12f;
                outline.Add(new Vector2(0.5f * Mathf.Cos(a), 0.12f + 0.38f * Mathf.Sin(a)));
            }
            outline.Add(new Vector2(-0.45f, 0.05f));
            const float half = 0.06f;
            const float inset = 0.88f;

            var verts = new List<Vector3>();
            var crust = new List<int>();
            var crumb = new List<int>();
            int n = outline.Count;
            // Crust: the rim all the way round, and a thin band on each face.
            for (int i = 0; i < n; i++)
            {
                Vector2 p = outline[i];
                Vector2 q = outline[(i + 1) % n];
                int v = verts.Count;
                verts.Add(new Vector3(p.x, -half, p.y));
                verts.Add(new Vector3(q.x, -half, q.y));
                verts.Add(new Vector3(q.x, half, q.y));
                verts.Add(new Vector3(p.x, half, p.y));
                crust.AddRange(new[] { v, v + 2, v + 1, v, v + 3, v + 2 });
            }
            foreach (float y in new[] { half, -half })
            {
                // Face: an outer crust ring and the crumb inside it, fanned from the middle.
                int centre = verts.Count;
                verts.Add(new Vector3(0f, y, 0f));
                int ring = verts.Count;
                for (int i = 0; i < n; i++)
                {
                    Vector2 p = outline[i];
                    verts.Add(new Vector3(p.x, y, p.y));
                    verts.Add(new Vector3(p.x * inset, y, p.y * inset));
                }
                for (int i = 0; i < n; i++)
                {
                    int o0 = ring + i * 2;
                    int i0 = o0 + 1;
                    int o1 = ring + ((i + 1) % n) * 2;
                    int i1 = o1 + 1;
                    if (y > 0f)
                    {
                        crust.AddRange(new[] { o0, i1, o1, o0, i0, i1 });
                        crumb.AddRange(new[] { centre, i1, i0 });
                    }
                    else
                    {
                        crust.AddRange(new[] { o0, o1, i1, o0, i1, i0 });
                        crumb.AddRange(new[] { centre, i0, i1 });
                    }
                }
            }
            _toastMesh = new Mesh { name = "HubToast" };
            _toastMesh.SetVertices(verts);
            _toastMesh.subMeshCount = 2;
            _toastMesh.SetTriangles(crust, 0);
            _toastMesh.SetTriangles(crumb, 1);
            _toastMesh.RecalculateNormals();
            _toastMesh.RecalculateBounds();
            return _toastMesh;
        }
    }
}
