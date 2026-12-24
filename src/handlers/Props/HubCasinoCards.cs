using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The casino's cards on the felt, for everyone in the room: each table's casino_table (HubCasino)
/// redrawn as flat cards in front of each seat's chip stack, the dealer's (blackjack) or the board
/// (poker) in the middle. Poker hole cards are face down unless they are yours or shown.
///
/// Places come from the room's props (rooms/casino.py): Cas_Chips_BJ&lt;n&gt;_&lt;m&gt; and Cas_Chips_P_&lt;m&gt; sit on
/// the felt in front of each stool, Toy_Blackjack_&lt;n&gt;_Dealer marks where the dealer stands and
/// Cas_Poker_0 is the poker table's middle.
/// </summary>
public static class HubCasinoCards
{
    /// <summary>A card on the felt, a little over real size so it reads from a stool.</summary>
    private const float CardW = 0.11f;
    private const float CardH = 0.154f;
    /// <summary>
    /// Above the chip stacks' base, which is the felt. 2.5 cm looked like floating in game (2026-12-24); the
    /// table's collider is 2 cm over the felt, so it can't be used to find it.
    /// </summary>
    private const float Lift = 0.007f;

    private class Spot
    {
        public Vector3 Pos;
        /// <summary>Flat direction a card's top points (away from whoever reads it).</summary>
        public Vector3 Up;
    }

    private class Table
    {
        public Transform Root;
        public readonly Dictionary<int, Spot> Seats = new();
        public Spot Middle;
        /// <summary>Where dealt cards come from: the shoe (blackjack) or the dealer's spot (poker).</summary>
        public Vector3 Shoe;
        public readonly List<GameObject> Cards = new();
        /// <summary>Cards already laid this hand, by seat/hand/index/code: only new ones fly in.</summary>
        public readonly HashSet<string> Seen = new();
    }

    private class Flight
    {
        public Transform Card;
        public Vector3 From;
        public Vector3 To;
        public float Start;
    }

    private const float FlightTime = 0.32f;
    private const float FlightStagger = 0.26f;
    private static readonly List<Flight> _flights = new();
    private static int _flightOrder;

    private static readonly Dictionary<string, Table> _tables = new();
    private static Material _face;
    private static Material _back;
    private static Material _deck;
    private static TMP_FontAsset _font;
    private static bool _suitGlyphs;

    public static void Attach(GameObject hall)
    {
        Detach();
        if (hall == null) return;
        var marks = new Dictionary<string, Transform>();
        foreach (var t in hall.GetComponentsInChildren<Transform>(true)) marks[t.name] = t;

        for (int n = 0; n < 8; n++)
        {
            if (!marks.TryGetValue($"Toy_Blackjack_{n}_Dealer", out var dealer)) continue;
            if (!marks.TryGetValue($"Cas_Chips_BJ{n}_2", out var middleStack)) continue;
            var table = new Table { Root = new GameObject($"CasinoCards_bj{n}").transform };
            // The stacks sit on an arc 0.85 m round the flat edge's middle; the dealer stands 0.5 m behind it.
            Vector3 toDealer = Flat(dealer.position - middleStack.position);
            Vector3 centre = middleStack.position + toDealer.normalized * 0.85f;
            table.Middle = new Spot { Pos = centre - toDealer.normalized * 0.3f + Vector3.up * Lift, Up = toDealer.normalized };
            for (int m = 0; m < 5; m++)
            {
                if (!marks.TryGetValue($"Cas_Chips_BJ{n}_{m}", out var stack)) continue;
                Vector3 inward = Flat(centre - stack.position).normalized;
                table.Seats[m] = new Spot { Pos = stack.position + inward * 0.2f + Vector3.up * Lift, Up = inward };
            }
            table.Shoe = marks.TryGetValue($"Cas_Shoe_{n}", out var shoe) ? shoe.position + Vector3.up * 0.08f : table.Middle.Pos + Vector3.up * 0.1f;
            _tables[$"bj{n}"] = table;
        }

        if (marks.TryGetValue("Cas_Poker_0", out var poker) && marks.TryGetValue("Cas_Chips_P_0", out var p0))
        {
            var table = new Table { Root = new GameObject("CasinoCards_poker0").transform };
            Vector3 centre = new(poker.position.x, p0.position.y, poker.position.z);
            Vector3 up = marks.TryGetValue("Toy_Poker_0_Dealer", out var pd) ? Flat(pd.position - centre).normalized : Vector3.forward;
            table.Middle = new Spot { Pos = centre + Vector3.up * Lift, Up = up };
            for (int m = 0; m < 8; m++)
            {
                if (!marks.TryGetValue($"Cas_Chips_P_{m}", out var stack)) continue;
                Vector3 inward = Flat(centre - stack.position).normalized;
                table.Seats[m] = new Spot { Pos = stack.position + inward * 0.2f + Vector3.up * Lift, Up = inward };
            }
            table.Shoe = pd != null ? new Vector3(pd.position.x, centre.y + 0.1f, pd.position.z) : centre + Vector3.up * 0.1f;
            _tables["poker0"] = table;
        }

        if (_tables.Count > 0) Plugin.Log($"Casino cards: {_tables.Count} tables.");
    }

    /// <summary>Moves cards in flight: a low arc from the shoe, landing flat.</summary>
    internal static void Tick()
    {
        if (_flights.Count == 0) return;
        float now = Time.time;
        for (int i = _flights.Count - 1; i >= 0; i--)
        {
            var f = _flights[i];
            if (f.Card == null)
            {
                _flights.RemoveAt(i);
                continue;
            }
            float t = Mathf.Clamp01((now - f.Start) / FlightTime);
            float ease = 1f - (1f - t) * (1f - t);
            f.Card.position = Vector3.Lerp(f.From, f.To, ease) + Vector3.up * (0.06f * Mathf.Sin(t * Mathf.PI));
            if (t >= 1f) _flights.RemoveAt(i);
        }
    }

    public static void Detach()
    {
        _flights.Clear();
        foreach (var t in _tables.Values)
            if (t.Root != null) UnityEngine.Object.Destroy(t.Root.gameObject);
        _tables.Clear();
    }

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 1e-6f ? v : Vector3.forward;
    }

    public static void Show(HubCasino.TableView v)
    {
        if (!_tables.TryGetValue(v.id, out var table) || table.Root == null) return;
        foreach (var c in table.Cards)
            if (c != null) UnityEngine.Object.Destroy(c);
        table.Cards.Clear();
        _flights.RemoveAll(f => f.Card == null);
        EnsureAssets();
        _flightOrder = 0;
        bool anyCards = (v.dealer?.Length ?? 0) + (v.board?.Length ?? 0) > 0
            || (v.seats ?? Array.Empty<HubCasino.SeatView>()).Any(x => x != null && ((x.cards?.Length ?? 0) > 0 || (x.hands?.Length ?? 0) > 0));
        if (!anyCards) table.Seen.Clear();

        if (v.kind == "poker")
        {
            Lay(table, "B", table.Middle, v.board, 0f, 1.15f);
        }
        else
        {
            Lay(table, "D", table.Middle, v.dealer, 0f, 0.55f);
        }

        if (v.seats == null) return;
        for (int i = 0; i < v.seats.Length; i++)
        {
            var s = v.seats[i];
            if (s == null || !table.Seats.TryGetValue(i, out var spot)) continue;
            if (v.kind == "poker")
            {
                Lay(table, $"S{i}", spot, s.cards, 0f, 0.6f);
                continue;
            }
            if (s.hands == null) continue;
            // Split hands sit side by side.
            for (int h = 0; h < s.hands.Length; h++)
            {
                float across = s.hands.Length > 1 ? (h - 0.5f) * 0.2f : 0f;
                Lay(table, $"S{i}H{h}", spot, s.hands[h].cards, across, 0.35f);
            }
        }
    }

    /// <summary>Cards in a row across the spot (overlapping when overlap &lt; 1), shifted along it by across metres.</summary>
    private static void Lay(Table table, string who, Spot spot, string[] cards, float across, float overlap)
    {
        if (cards == null || cards.Length == 0) return;
        Vector3 right = Vector3.Cross(Vector3.up, spot.Up).normalized;
        float step = CardW * overlap;
        float start = -step * (cards.Length - 1) / 2f + across;
        for (int i = 0; i < cards.Length; i++)
        {
            Vector3 pos = spot.Pos + right * (start + step * i) + Vector3.up * (0.0008f * i);
            var go = MakeCard(table.Root, cards[i], pos, spot.Up);
            table.Cards.Add(go);
            // A new card flies from the shoe to its place, one after another; a known one is just there.
            if (table.Seen.Add($"{who}|{i}|{cards[i]}"))
            {
                go.transform.position = table.Shoe;
                _flights.Add(new Flight { Card = go.transform, From = table.Shoe, To = pos, Start = Time.time + _flightOrder++ * FlightStagger });
            }
        }
    }

    private static GameObject MakeCard(Transform parent, string code, Vector3 pos, Vector3 up)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = "Card_" + code;
        UnityEngine.Object.Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        // A quad faces -Z: lay it face up with its top toward `up`.
        go.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(Vector3.down, up));
        go.transform.localScale = new Vector3(CardW, CardH, 1f);
        bool down = code == null || code.Length < 2 || code == "??";
        var renderer = go.GetComponent<MeshRenderer>();
        if (_deck != null)
        {
            // The Toaster's Rink deck: one material, each card picking its cell of the atlas.
            renderer.sharedMaterial = _deck;
            var block = new MaterialPropertyBlock();
            Vector4 st = CasinoCardArt.ScaleOffset(down ? "??" : code);
            block.SetVector("_BaseMap_ST", st);
            block.SetVector("_MainTex_ST", st);
            renderer.SetPropertyBlock(block);
            return go;
        }
        renderer.sharedMaterial = down ? _back : _face;
        if (down) return go;

        char suit = code[1];
        bool red = suit == 'h' || suit == 'd';
        string rank = code[0] == 'T' ? "10" : code[0].ToString();
        string glyph = _suitGlyphs ? HubCasino.SuitGlyph(suit) : suit.ToString().ToUpperInvariant();

        var textGo = new GameObject("Face");
        textGo.transform.SetParent(go.transform, false);
        textGo.transform.localPosition = new Vector3(0f, 0f, -0.002f);
        // Undo the quad's non-uniform scale so the text keeps its shape.
        textGo.transform.localScale = new Vector3(1f / CardW, 1f / CardH, 1f) * 0.01f;
        var tmp = textGo.AddComponent<TextMeshPro>();
        if (_font != null) tmp.font = _font;
        tmp.rectTransform.sizeDelta = new Vector2(CardW * 100f, CardH * 100f);
        tmp.text = $"{rank}\n<size=120%>{glyph}</size>";
        // Fit to the card rather than guessing a size.
        tmp.enableAutoSizing = true;
        tmp.fontSizeMin = 1f;
        tmp.fontSizeMax = 60f;
        tmp.margin = new Vector4(0.6f, 0.6f, 0.6f, 0.6f);
        tmp.lineSpacing = -30f;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.fontStyle = FontStyles.Bold;
        tmp.color = red ? new Color(0.8f, 0.05f, 0.08f) : new Color(0.06f, 0.06f, 0.06f);
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        return go;
    }

    private static void EnsureAssets()
    {
        if (_face != null) return;
        var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        var atlas = CasinoCardArt.Atlas;
        if (atlas != null)
        {
            _deck = new Material(shader) { name = "CasinoDeck" };
            if (_deck.HasProperty("_BaseMap")) _deck.SetTexture("_BaseMap", atlas);
            _deck.mainTexture = atlas;
            _deck.color = Color.white;
            if (_deck.HasProperty("_Smoothness")) _deck.SetFloat("_Smoothness", 0.3f);
            // A little of the card's own picture as glow, so faces read as white in the dim casino
            // (lit only, they came out grey in game).
            if (_deck.HasProperty("_EmissionMap"))
            {
                _deck.SetTexture("_EmissionMap", atlas);
                _deck.SetColor("_EmissionColor", Color.white * 0.45f);
                _deck.EnableKeyword("_EMISSION");
                _deck.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }
            // Cut out the rounded corners.
            if (_deck.HasProperty("_AlphaClip"))
            {
                _deck.SetFloat("_AlphaClip", 1f);
                _deck.SetFloat("_Cutoff", 0.5f);
                _deck.EnableKeyword("_ALPHATEST_ON");
            }
        }
        _face = new Material(shader) { name = "CasinoCardFace" };
        _face.color = new Color(0.95f, 0.94f, 0.9f);
        if (_face.HasProperty("_Smoothness")) _face.SetFloat("_Smoothness", 0.35f);
        _back = new Material(shader) { name = "CasinoCardBack" };
        _back.color = new Color(0.45f, 0.05f, 0.08f);
        if (_back.HasProperty("_Smoothness")) _back.SetFloat("_Smoothness", 0.35f);

        _font = TMP_Settings.defaultFontAsset;
        try
        {
            collectibles.CollectiblePrefabs.InitializeTextPrefab();
            var prefab = collectibles.CollectiblePrefabs.billboardTextPrefab;
            var source = prefab != null ? prefab.GetComponentInChildren<TMP_Text>(true) : null;
            if (source != null && source.font != null) _font = source.font;
        }
        catch (Exception e)
        {
            Plugin.LogError($"Casino cards: could not load the collectibles font: {e.Message}");
        }
        _suitGlyphs = _font != null && _font.HasCharacter('♠', true, true) && _font.HasCharacter('♥', true, true);
        Plugin.Log($"Casino cards: font {(_font != null ? _font.name : "none")}, suit glyphs {_suitGlyphs}.");
    }
}
