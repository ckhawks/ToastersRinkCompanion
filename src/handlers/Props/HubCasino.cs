using System;
using System.Collections.Generic;
using System.Linq;
using ToastersRinkCompanion.compat;
using ToastersRinkCompanion.modifiers;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers;

/// <summary>
/// The casino's card tables, client half (Suite's gamemodes/hub/HubCasino.cs runs the games).
///
/// Sitting on a casino stool (HubSeats) takes a seat at its table. While you hold a seat this panel
/// sits along the bottom of the screen with the cursor free: the dealer's cards or the board, every
/// seat, and your buttons. Leave, or Escape, stands you up, which also leaves the table (and folds a
/// poker hand in play). HubCasinoCards lays the same cards on the felt for everyone to watch.
///
/// The server sends casino_table (the table as this client sees it) on every change, and
/// casino_notice when one of our actions is refused.
/// </summary>
public static class HubCasino
{
    public const string ActMessage = "casino_act";
    public const string TableMessage = "casino_table";
    public const string NoticeMessage = "casino_notice";

    private static readonly Color PanelBg = new(0.05f, 0.06f, 0.055f, 0.93f);
    private static readonly Color Felt = new(0.04f, 0.22f, 0.12f, 0.95f);
    private static readonly Color SeatBg = new(0f, 0f, 0f, 0.35f);
    private static readonly Color TurnColor = new(1f, 0.8f, 0.25f);
    private static readonly Color Gold = new(0.95f, 0.78f, 0.35f);
    private static readonly Color CardRed = new(0.8f, 0.08f, 0.1f);
    private static readonly Color CardBlack = new(0.08f, 0.08f, 0.08f);
    private static readonly Color CardBack = new(0.5f, 0.06f, 0.09f);
    private static readonly Color Muted = new(0.62f, 0.62f, 0.62f);
    private static readonly Color WinGreen = new(0.4f, 0.9f, 0.45f);
    private static readonly Color LoseRed = new(0.95f, 0.4f, 0.35f);

    private static readonly long[] Chips = { 10, 25, 100, 500 };

    [Serializable]
    public class TableView
    {
        public string id;
        public string kind;
        public string title;
        public string phase;
        public float timeLeft;
        public float timeTotal;
        public string message;
        public long minBet;
        public long maxBet;
        public long smallBlind;
        public long bigBlind;
        public long minBuyIn;
        public long maxBuyIn;
        public string[] dealer;
        public string dealerTotal;
        public string[] board;
        public long pot;
        public int button;
        public int turn;
        public SeatView[] seats;
        public int you;
        public string[] actions;
        public long toCall;
        public long minRaiseTo;
        public long maxRaiseTo;
        public long balance;
        public bool testMoney;
    }

    [Serializable]
    public class SeatView
    {
        public int seat;
        public ulong clientId;
        public string name;
        public long stack;
        public long bet;
        public string[] cards;
        public HandView[] hands;
        public string status;
        public long net;
    }

    [Serializable]
    public class HandView
    {
        public string[] cards;
        public string total;
        public long bet;
        public string result;
        public bool active;
    }

    [Serializable]
    public class NoticePayload
    {
        public string table;
        public string text;
    }

    private static readonly Dictionary<string, TableView> _tables = new();
    private static TableView _mine;
    private static float _received;
    private static string _notice;
    private static float _noticeUntil;

    private static VisualElement _root;
    private static Label _timer;
    private static VisualElement _timerFill;
    private static bool _captured;
    private static int _hideFrame = -1;

    /// <summary>The amount the bet or raise buttons will send; reset to a sensible default each time the table changes.</summary>
    private static long _amount;
    private static string _amountFor;

    private static CasinoRunner _runner;

    public static IEnumerable<TableView> Tables => _tables.Values;

    public static bool ShouldBlockPauseAction() => _root != null || _hideFrame == Time.frameCount;

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<TableView>(TableMessage, (_, view) => OnTable(view));
        JsonMessageRouter.RegisterTypedHandler<NoticePayload>(NoticeMessage, (_, n) => OnNotice(n));
    }

    public static void Attach(GameObject hall)
    {
        Detach();
        if (_runner == null)
        {
            _runner = new GameObject("HubCasinoRunner").AddComponent<CasinoRunner>();
            UnityEngine.Object.DontDestroyOnLoad(_runner.gameObject);
        }
        HubCasinoCards.Attach(hall);
        CasinoDealers.Attach(hall);
    }

    public static void Detach()
    {
        _tables.Clear();
        _mine = null;
        HubCasinoCards.Detach();
        CasinoDealers.Detach();
        Hide();
    }

    private static void OnTable(TableView view)
    {
        if (view?.id == null) return;
        _tables[view.id] = view;
        HubCasinoCards.Show(view);
        CasinoDealers.OnView(view);

        if (view.you >= 0)
        {
            _mine = view;
            _received = Time.unscaledTime;
            Show();
        }
        else if (_mine != null && _mine.id == view.id)
        {
            _mine = null;
            Hide();
        }
    }

    private static void OnNotice(NoticePayload n)
    {
        if (string.IsNullOrEmpty(n?.text)) return;
        if (_root == null)
        {
            Plugin.AddLocalChatMessage($"<color=#ffcc66>{n.text}</color>");
            return;
        }
        _notice = n.text;
        _noticeUntil = Time.unscaledTime + 4f;
        Rebuild();
    }

    private static void Send(string act, long amount = 0)
    {
        if (_mine == null) return;
        JsonMessageRouter.SendMessage(ActMessage, 0, new { table = _mine.id, act, amount });
    }

    private static void Leave()
    {
        HubSeats.SendStand();
        _mine = null;
        Hide();
    }

    // ------------------------------------------------------------------ panel

    private static void Show()
    {
        if (!_captured)
        {
            ModInputCapture.Acquire(typeof(HubCasino));
            _captured = true;
        }
        Rebuild();
    }

    private static void Hide()
    {
        if (_root != null)
        {
            _root.RemoveFromHierarchy();
            _root = null;
            _hideFrame = Time.frameCount;
        }
        _timer = null;
        _timerFill = null;
        if (_captured)
        {
            ModInputCapture.Release(typeof(HubCasino));
            _captured = false;
        }
    }

    public static void Teardown()
    {
        Detach();
        if (_runner != null) UnityEngine.Object.Destroy(_runner.gameObject);
        _runner = null;
    }

    /// <summary>Called every frame by the runner: the countdown, the notice running out, Escape.</summary>
    internal static void Tick()
    {
        if (_root == null || _mine == null) return;
        var keyboard = Keyboard.current;
        if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
        {
            Leave();
            return;
        }
        // Holding right mouse looks around, as it does off the table: the game gets its input back (its free look
        // is on that button) until it's let go.
        var mouse = Mouse.current;
        bool look = mouse != null && mouse.rightButton.isPressed;
        if (look && _captured)
        {
            ModInputCapture.Release(typeof(HubCasino));
            _captured = false;
        }
        else if (!look && !_captured)
        {
            ModInputCapture.Acquire(typeof(HubCasino));
            _captured = true;
        }
        if (keyboard != null && !look) CheckKeys(keyboard);
        if (_notice != null && Time.unscaledTime > _noticeUntil)
        {
            _notice = null;
            Rebuild();
        }
        if (_timer != null && _mine.timeTotal > 0f)
        {
            float left = Mathf.Max(0f, _mine.timeLeft - (Time.unscaledTime - _received));
            _timer.text = _mine.timeLeft > 0f ? $"{Mathf.CeilToInt(left)}s" : "";
            if (_timerFill != null) _timerFill.style.width = Length.Percent(100f * Mathf.Clamp01(left / _mine.timeTotal));
        }
    }

    // ------------------------------------------------------------------ the table HUD
    //
    // No panel: a strip of the table's felt and wood rail along the bottom of the screen, curving the way
    // the near rail does from a stool (low in the middle, rising to the sides), your hand big on it, the
    // other seats small either side in their real order, the dealer's cards (or the poker board) near the
    // top, and key pills on the rail. Everything is clickable as well as on keys.

    private static readonly float[] SeatSpacing = { 0f, 0f, 0f, 0f, 0f, 250f, 0f, 0f, 170f };

    private static void Rebuild()
    {
        var ui = GameSingleton<UIManager>.Instance?.RootVisualElement;
        if (ui == null || _mine == null) return;
        _root?.RemoveFromHierarchy();
        var v = _mine;
        bool poker = v.kind == "poker";

        if (_amountFor != v.id + v.phase + v.turn)
        {
            _amountFor = v.id + v.phase + v.turn;
            // Each hand's bet starts at the table minimum (keeping the last hand's chips surprised players).
            _amount = poker ? v.minRaiseTo : v.minBet;
        }

        // A table with no cards out is between hands: the next cards dealt animate in again.
        bool anyCards = (v.dealer?.Length ?? 0) + (v.board?.Length ?? 0) > 0
            || (v.seats ?? Array.Empty<SeatView>()).Any(x => x != null && ((x.cards?.Length ?? 0) > 0 || (x.hands?.Length ?? 0) > 0));
        if (!anyCards) _seenCards.RemoveWhere(k => k.StartsWith(v.id + "|", StringComparison.Ordinal));
        _dealOrder = 0;

        _root = new VisualElement { name = "TRC_Casino", pickingMode = PickingMode.Ignore };
        _root.style.position = Position.Absolute;
        _root.style.left = 0;
        _root.style.right = 0;
        _root.style.top = 0;
        _root.style.bottom = 0;
        _root.style.alignItems = Align.Center;
        _root.style.justifyContent = Justify.FlexEnd;
        // Above the game's speed bar along the very bottom.
        _root.style.paddingBottom = 46;

        // Everything in one block: a mat of the table's felt with its wood rail along the bottom edge.
        var mat = new VisualElement { name = "TRC_CasinoMat" };
        mat.style.width = poker ? 1240 : 1100;
        mat.style.paddingTop = 14;
        mat.style.paddingBottom = 12;
        mat.style.paddingLeft = 24;
        mat.style.paddingRight = 24;
        mat.style.backgroundImage = new StyleBackground(FeltStrip());
        mat.style.borderTopLeftRadius = 36;
        mat.style.borderTopRightRadius = 36;
        mat.style.borderBottomLeftRadius = 18;
        mat.style.borderBottomRightRadius = 18;
        _root.Add(mat);

        // One row for the table: its name, the dealer's cards (or the board), your T$ and the way out. Kept
        // short so the real table stays in view above the mat.
        var head = Row();
        head.style.justifyContent = Justify.SpaceBetween;
        head.style.alignItems = Align.FlexStart;
        head.Add(TableTitle(v));
        head.Add(poker ? Board(v) : DealerHand(v));
        head.Add(TablePill(v));
        mat.Add(head);

        if (_rulesOpen) mat.Add(Rules(v));
        mat.Add(SeatRow(v, poker));

        string line = _hover ?? _notice ?? v.message;
        var msg = Text(string.IsNullOrEmpty(line) ? " " : line, 15, _hover != null ? new Color(1f, 1f, 1f, 0.8f) : _notice != null ? TurnColor : Color.white);
        msg.style.unityTextAlign = TextAnchor.MiddleCenter;
        msg.style.unityFontStyleAndWeight = FontStyle.Bold;
        msg.style.marginTop = 4;
        msg.style.height = 22;
        msg.pickingMode = PickingMode.Ignore;
        _msgLabel = msg;
        mat.Add(msg);

        mat.Add(poker ? PokerKeys(v) : BlackjackKeys(v));
        ui.Add(_root);
        Tick();
    }

    /// <summary>A block in the mat's column.</summary>
    private static VisualElement Block()
    {
        var e = new VisualElement();
        e.style.alignSelf = Align.Stretch;
        return e;
    }

    private static VisualElement TableTitle(TableView v)
    {
        var col = new VisualElement();
        col.style.width = 300;
        var title = Text(v.title, 20, Gold);
        title.style.unityFontStyleAndWeight = FontStyle.Bold;
        col.Add(title);
        string rules = v.kind == "poker" ? $"Blinds {v.smallBlind}/{v.bigBlind}" : $"Bets {v.minBet}–{v.maxBet}  ·  Blackjack pays 3:2";
        col.Add(Text(rules, 12, new Color(1f, 1f, 1f, 0.6f)));
        return col;
    }

    private static VisualElement Pill()
    {
        var p = new VisualElement();
        p.style.flexDirection = FlexDirection.Row;
        p.style.alignItems = Align.Center;
        p.style.height = 32;
        p.style.paddingLeft = 14;
        p.style.paddingRight = 14;
        p.style.backgroundColor = new Color(0f, 0f, 0f, 0.62f);
        Round(p, 3);
        return p;
    }

    /// <summary>Top left: whose turn it is, and the time left on it.</summary>
    private static VisualElement StatusPill(TableView v)
    {
        var box = new VisualElement { pickingMode = PickingMode.Ignore };
        box.style.alignItems = Align.Center;
        var p = Pill();
        string status;
        if (v.you >= 0 && v.turn == v.you) status = "Your turn";
        else if (v.turn >= 0 && v.seats != null && v.turn < v.seats.Length && v.seats[v.turn] != null) status = $"{v.seats[v.turn].name}'s turn";
        else status = v.phase switch
        {
            "betting" => "Taking bets",
            "idle" => "Place a bet",
            "dealer" => "Dealer's turn",
            "results" or "showdown" => "Hand over",
            "waiting" => v.timeLeft > 0 ? "Next hand soon" : "Waiting for players",
            _ => "",
        };
        var label = Text(status, 15, Color.white);
        label.style.unityFontStyleAndWeight = FontStyle.Bold;
        p.Add(label);
        _timer = Text("", 15, TurnColor);
        _timer.style.unityFontStyleAndWeight = FontStyle.Bold;
        _timer.style.marginLeft = 8;
        p.Add(_timer);
        box.Add(p);
        var track = new VisualElement();
        track.style.height = 3;
        track.style.width = 160;
        track.style.marginTop = 4;
        track.style.backgroundColor = new Color(1f, 1f, 1f, 0.12f);
        _timerFill = new VisualElement();
        _timerFill.style.height = 3;
        _timerFill.style.width = 0;
        _timerFill.style.backgroundColor = TurnColor;
        track.Add(_timerFill);
        box.Add(track);
        return box;
    }

    /// <summary>Top right: the table, your T$ and the way out.</summary>
    private static VisualElement TablePill(TableView v)
    {
        var box = new VisualElement();
        box.style.width = 300;
        box.style.flexDirection = FlexDirection.Row;
        box.style.justifyContent = Justify.FlexEnd;
        var p = Pill();
        var bal = Text($"T$ {v.balance:N0}", 15, Color.white);
        bal.style.unityFontStyleAndWeight = FontStyle.Bold;
        p.Add(bal);
        if (v.testMoney)
        {
            var play = Text("  PLAY", 10, Muted);
            p.Add(play);
        }
        box.Add(p);
        var leave = KeyPill("Esc", "Leave", Leave, true, false);
        leave.style.marginLeft = 8;
        box.Add(leave);
        return box;
    }

    /// <summary>Blackjack: the dealer's cards near the top, overlapped like a real deal, with the total.</summary>
    private static VisualElement DealerHand(TableView v)
    {
        var box = new VisualElement();
        box.style.flexDirection = FlexDirection.Row;
        box.style.justifyContent = Justify.Center;
        box.style.alignItems = Align.Center;
        box.style.minHeight = 104;
        box.pickingMode = PickingMode.Ignore;
        var cards = v.dealer ?? Array.Empty<string>();
        for (int i = 0; i < cards.Length; i++)
        {
            var c = Card(cards[i], 72f, 1f);
            // Overlapped like a real deal, so the overlap shadow shows.
            if (i > 0) c.style.marginLeft = -72f * 0.45f;
            DealIn(c, $"{v.id}|D|{i}|{cards[i]}");
            box.Add(c);
        }
        var tag = Pill();
        tag.style.marginLeft = 12;
        var t = Text(cards.Length == 0 ? "Dealer" : $"Dealer  {v.dealerTotal}", 15, Color.white);
        t.style.unityFontStyleAndWeight = FontStyle.Bold;
        tag.Add(t);
        box.Add(tag);
        return box;
    }

    /// <summary>Poker: the five board cards (empty slots until dealt) and the pot.</summary>
    private static VisualElement Board(TableView v)
    {
        var box = new VisualElement();
        box.style.flexDirection = FlexDirection.Row;
        box.style.justifyContent = Justify.Center;
        box.style.alignItems = Align.Center;
        box.style.minHeight = 104;
        box.pickingMode = PickingMode.Ignore;
        var cards = v.board ?? Array.Empty<string>();
        for (int i = 0; i < 5; i++)
        {
            if (i < cards.Length)
            {
                var c = Card(cards[i], 72f, 1f);
                DealIn(c, $"{v.id}|B|{i}|{cards[i]}");
                box.Add(c);
            }
            else
            {
                var slot = new VisualElement();
                slot.style.width = 72;
                slot.style.height = 101;
                slot.style.marginRight = 6;
                Round(slot, 6);
                UIHelpers.SetBorder(slot, 2, new Color(1f, 1f, 1f, 0.18f));
                box.Add(slot);
            }
        }
        if (v.pot > 0)
        {
            var tag = Pill();
            tag.style.marginLeft = 12;
            var t = Text($"Pot  {v.pot:N0}", 15, Gold);
            t.style.unityFontStyleAndWeight = FontStyle.Bold;
            tag.Add(t);
            box.Add(tag);
        }
        return box;
    }

    /// <summary>
    /// Every seat along the felt in its real order around the table, yours in the middle and big. Blackjack's
    /// seat 0 is at the dealer's left, the players' far right, so seats run right to left from your view.
    /// </summary>
    private static VisualElement SeatRow(TableView v, bool poker)
    {
        var row = Block();
        row.style.marginTop = 8;
        row.style.flexDirection = FlexDirection.Row;
        row.style.justifyContent = Justify.Center;
        row.style.alignItems = Align.FlexEnd;
        row.pickingMode = PickingMode.Ignore;
        int n = v.seats?.Length ?? 0;
        if (n == 0) return row;
        int me = v.you >= 0 ? v.you : n / 2;
        float slot = poker ? 150f : 180f;
        if (poker)
        {
            // Round the oval: the seats after yours to your left, the ones before to your right.
            for (int off = -(n - 1) / 2; off <= n / 2; off++)
                row.Add(SeatCell(v, (me + off + n) % n, off == 0, slot, poker));
        }
        else
        {
            // The stools in the order you see them sitting at the table: seat 0 on the left, the last on the
            // right (in game the far-right stool came out on the left when the order was mirrored).
            for (int seat = 0; seat < n; seat++)
                row.Add(SeatCell(v, seat, seat == me, slot, poker));
        }
        return row;
    }

    private static VisualElement SeatCell(TableView v, int seat, bool mine, float slot, bool poker)
    {
        var cell = new VisualElement { pickingMode = PickingMode.Ignore };
        cell.style.width = mine ? 300 : slot;
        cell.style.alignItems = Align.Center;
        var s = v.seats[seat];
        cell.Add(mine ? MyHand(v, s, poker) : OtherSeat(v, seat, s, poker));
        return cell;
    }

    private static VisualElement MyHand(TableView v, SeatView s, bool poker)
    {
        var col = new VisualElement { pickingMode = PickingMode.Ignore };
        col.style.alignItems = Align.Center;
        if (s == null) return col;
        var hands = new VisualElement { pickingMode = PickingMode.Ignore };
        hands.style.flexDirection = FlexDirection.Row;
        hands.style.alignItems = Align.FlexEnd;
        if (poker)
        {
            hands.Add(Fan($"{v.id}|S{v.you}|0", s.cards, 104f, 0.55f));
            hands.Add(TotalBadge($"{s.stack:N0}", v.turn == v.you, small: true));
        }
        else if (s.hands != null && s.hands.Length > 0)
        {
            for (int hi = 0; hi < s.hands.Length; hi++)
            {
                var h = s.hands[hi];
                var one = new VisualElement { pickingMode = PickingMode.Ignore };
                one.style.flexDirection = FlexDirection.Row;
                one.style.alignItems = Align.FlexEnd;
                one.style.marginLeft = 6;
                one.style.marginRight = 6;
                one.Add(Fan($"{v.id}|S{v.you}|{hi}", h.cards, s.hands.Length > 1 ? 86f : 104f, 0.5f));
                one.Add(TotalBadge(h.total, h.active));
                hands.Add(one);
            }
        }
        col.Add(hands);
        var tag = Pill();
        tag.style.marginTop = 6;
        tag.style.height = 26;
        string sub;
        if (poker) sub = s.bet > 0 ? $"bet {s.bet:N0}" : s.status ?? "";
        else if (s.hands != null && s.hands.Length > 0) sub = string.Join("  ", s.hands.Select(h => string.IsNullOrEmpty(h.result) ? $"bet {h.bet}" : h.result.ToUpperInvariant()));
        else sub = s.stack > 0 ? $"bet {s.stack}" : "";
        tag.style.paddingLeft = 4;
        tag.Add(Avatar(s.clientId, s.name, 20));
        var you = Text("You", 13, Gold);
        you.style.unityFontStyleAndWeight = FontStyle.Bold;
        you.style.marginLeft = 6;
        tag.Add(you);
        if (!string.IsNullOrEmpty(sub)) tag.Add(Text("  " + sub, 13, Color.white));
        if (s.net != 0) tag.Add(Net(s.net));
        col.Add(tag);
        return col;
    }

    private static VisualElement OtherSeat(TableView v, int index, SeatView s, bool poker)
    {
        var col = new VisualElement { pickingMode = PickingMode.Ignore };
        col.style.alignItems = Align.Center;
        if (s == null)
        {
            var open = Text("Open seat", 12, new Color(1f, 1f, 1f, 0.35f));
            col.Add(open);
            return col;
        }
        if (poker) col.Add(Fan($"{v.id}|S{index}|0", s.cards, 56f, 0.55f));
        else for (int hi = 0; hi < (s.hands?.Length ?? 0); hi++) col.Add(Fan($"{v.id}|S{index}|{hi}", s.hands[hi].cards, 58f, 0.5f));
        var tag = Pill();
        tag.style.marginTop = 4;
        tag.style.height = 24;
        tag.style.paddingLeft = 10;
        tag.style.paddingRight = 10;
        bool turn = v.turn == index;
        UIHelpers.SetBorder(tag, turn ? 2 : 0, TurnColor);
        tag.style.paddingLeft = 3;
        var face = Avatar(s.clientId, s.name, 18);
        face.style.marginRight = 6;
        tag.Add(face);
        string who = s.name + (v.button == index ? "  D" : "");
        var n = Text(who, 12, turn ? TurnColor : Color.white);
        n.style.unityFontStyleAndWeight = FontStyle.Bold;
        tag.Add(n);
        string sub = poker
            ? $"  {s.stack:N0}{(s.bet > 0 ? $" · {s.bet:N0}" : "")}{(string.IsNullOrEmpty(s.status) ? "" : " · " + s.status)}"
            : s.hands != null && s.hands.Length > 0 ? "  " + string.Join(" ", s.hands.Select(h => string.IsNullOrEmpty(h.result) ? h.total : h.result)) : s.stack > 0 ? $"  bet {s.stack}" : "";
        tag.Add(Text(sub, 12, Muted));
        if (s.net != 0) tag.Add(Net(s.net));
        col.Add(tag);
        return col;
    }

    /// <summary>Cards fanned left to right, each overlapping the last by (1 - step) of a card.</summary>
    private static VisualElement Fan(string id, string[] cards, float width, float step)
    {
        var fan = new VisualElement { pickingMode = PickingMode.Ignore };
        fan.style.flexDirection = FlexDirection.Row;
        if (cards == null) return fan;
        for (int i = 0; i < cards.Length; i++)
        {
            var c = Card(cards[i], width, 1f);
            if (i > 0) c.style.marginLeft = -width * (1f - step);
            DealIn(c, $"{id}|{i}|{cards[i]}");
            fan.Add(c);
        }
        return fan;
    }

    /// <summary>A round badge with the hand's total, gold-ringed while it's this hand's turn.</summary>
    private static VisualElement TotalBadge(string text, bool active, bool small = false)
    {
        var b = new VisualElement { pickingMode = PickingMode.Ignore };
        float size = small ? 52 : 58;
        b.style.width = small ? 72 : size;
        b.style.height = size;
        b.style.marginLeft = 10;
        b.style.marginBottom = 4;
        b.style.alignItems = Align.Center;
        b.style.justifyContent = Justify.Center;
        b.style.backgroundColor = new Color(0f, 0f, 0f, 0.6f);
        Round(b, size / 2f);
        UIHelpers.SetBorder(b, 3, active ? TurnColor : new Color(1f, 1f, 1f, 0.25f));
        var t = Text(text ?? "", small ? 15 : 21, Color.white);
        t.style.unityFontStyleAndWeight = FontStyle.Bold;
        t.style.unityTextAlign = TextAnchor.MiddleCenter;
        b.Add(t);
        return b;
    }

    private static VisualElement KeyRow()
    {
        var row = Block();
        row.style.marginTop = 6;
        row.style.height = 44;
        row.style.flexDirection = FlexDirection.Row;
        row.style.justifyContent = Justify.Center;
        row.style.alignItems = Align.Center;
        row.pickingMode = PickingMode.Ignore;
        row.Add(StatusPill(_mine));
        return row;
    }

    private static VisualElement KeyRowUnused()
    {
        var row = Block();
        row.style.flexDirection = FlexDirection.Row;
        row.style.justifyContent = Justify.Center;
        row.style.alignItems = Align.Center;
        row.pickingMode = PickingMode.Ignore;
        return row;
    }

    /// <summary>
    /// A clickable pill with its key in a keycap: "[H] Hit". The keycap and the words are both centred on the
    /// pill's middle line; main is gold, for the action you most likely want.
    /// </summary>
    private static string _hover;
    private static bool _rulesOpen;

    /// <summary>What each action does, shown under the seats while the pointer is on its pill.</summary>
    private static readonly Dictionary<string, string> Help = new()
    {
        ["Hit"] = "Hit: take another card. Go over 21 and you lose the hand.",
        ["Stand"] = "Stand: keep what you have. The dealer then plays.",
        ["Double"] = "Double: double your bet, take exactly one more card, then stand.",
        ["Split"] = "Split: two cards of the same value become two hands, each with its own bet.",
        ["Bet"] = "Bet: put this many T$ on the next hand. Cards come once everyone seated has bet.",
        ["Fold"] = "Fold: give up this hand and what you have put in.",
        ["Check"] = "Check: bet nothing and pass to the next player.",
        ["Call"] = "Call: match the current bet to stay in.",
        ["Raise"] = "Raise: put in more than the current bet; others must match it or fold.",
        ["All in"] = "All in: put in every chip you have here.",
        ["Leave"] = "Leave: stand up and leave the table.",
        ["Rules"] = "Rules: how this game works.",
    };

    private static VisualElement KeyPill(string key, string label, Action click, bool enabled, bool main)
    {
        var p = new VisualElement();
        p.style.flexDirection = FlexDirection.Row;
        p.style.alignItems = Align.Center;
        p.style.height = 38;
        p.style.paddingLeft = 7;
        p.style.paddingRight = 20;
        p.style.marginLeft = 6;
        p.style.marginRight = 6;
        Round(p, 3);
        Color bg = main ? Gold : new Color(0.07f, 0.07f, 0.07f, 0.85f);
        Color hover = main ? new Color(1f, 0.86f, 0.5f) : new Color(0.2f, 0.2f, 0.2f, 0.92f);
        p.style.backgroundColor = bg;
        UIHelpers.SetBorder(p, 1, main ? Gold : new Color(1f, 1f, 1f, 0.15f));

        var cap = new VisualElement { pickingMode = PickingMode.Ignore };
        cap.style.minWidth = 26;
        cap.style.height = 24;
        cap.style.paddingLeft = 6;
        cap.style.paddingRight = 6;
        cap.style.alignItems = Align.Center;
        cap.style.justifyContent = Justify.Center;
        cap.style.backgroundColor = main ? MainText : new Color(0.95f, 0.95f, 0.95f);
        Round(cap, 2);
        var k = Text(key, 12, main ? Gold : MainText);
        k.style.unityFontStyleAndWeight = FontStyle.Bold;
        k.style.unityTextAlign = TextAnchor.MiddleCenter;
        k.style.paddingTop = 0;
        k.style.paddingBottom = 0;
        k.style.marginTop = 0;
        k.style.marginBottom = 0;
        cap.Add(k);
        p.Add(cap);

        var l = Text(label, 15, main ? MainText : Color.white);
        l.style.unityFontStyleAndWeight = FontStyle.Bold;
        l.style.unityTextAlign = TextAnchor.MiddleCenter;
        l.style.height = 38;
        l.style.marginLeft = 10;
        l.style.marginTop = 0;
        l.style.marginBottom = 0;
        l.style.paddingTop = 0;
        l.style.paddingBottom = 0;
        l.pickingMode = PickingMode.Ignore;
        p.Add(l);

        string helpKey = Help.Keys.FirstOrDefault(k => label.StartsWith(k, StringComparison.Ordinal));
        p.RegisterCallback<MouseEnterEvent>(_ =>
        {
            if (enabled) p.style.backgroundColor = hover;
            if (helpKey != null) SetHover(Help[helpKey]);
        });
        p.RegisterCallback<MouseLeaveEvent>(_ =>
        {
            p.style.backgroundColor = bg;
            if (helpKey != null) SetHover(null);
        });
        if (enabled) p.RegisterCallback<ClickEvent>(_ => click());
        else p.style.opacity = 0.35f;
        return p;
    }

    /// <summary>Shows a pill's help in the message line without rebuilding the whole mat.</summary>
    private static void SetHover(string text)
    {
        _hover = text;
        if (_msgLabel == null || _mine == null) return;
        string line = _hover ?? _notice ?? _mine.message;
        _msgLabel.text = string.IsNullOrEmpty(line) ? " " : line;
        _msgLabel.style.color = _hover != null ? new Color(1f, 1f, 1f, 0.8f) : _notice != null ? TurnColor : Color.white;
    }

    private static Label _msgLabel;

    /// <summary>The rules block, opened with the Rules pill or "?".</summary>
    private static VisualElement Rules(TableView v)
    {
        var box = Block();
        box.style.marginTop = 6;
        box.style.paddingLeft = 16;
        box.style.paddingRight = 16;
        box.style.paddingTop = 8;
        box.style.paddingBottom = 8;
        box.style.backgroundColor = new Color(0f, 0f, 0f, 0.45f);
        Round(box, 10);
        string[] lines = v.kind == "poker"
            ? new[]
            {
                "Texas hold'em. You get two cards only you can see; five shared cards come face up in the middle (3, then 1, then 1).",
                "Your hand is the best five of your two and the five shared. Best to worst: straight flush, four of a kind, full house, flush, straight, three of a kind, two pair, pair, high card.",
                "Between each round of cards everyone bets: fold, check (if nobody has bet), call to match, or raise. Last one in, or the best hand at the end, takes the pot.",
                $"Sitting down buys in up to {v.maxBuyIn:N0} T$; standing up cashes your chips out. The house takes a small cut of pots that see the shared cards.",
            }
            : new[]
            {
                "Blackjack: get closer to 21 than the dealer without going over. Number cards count their number, J Q K count 10, an ace counts 1 or 11.",
                "Bet first. You and the dealer get two cards; one of the dealer's stays face down.",
                "On your turn: Hit for another card, Stand to stop, Double to double your bet for exactly one more card, Split a pair into two hands.",
                "Then the dealer draws until 17 or more. Beat the dealer and you win your bet; ace plus a 10-card as your first two (blackjack) pays 3 to 2; a tie gives your bet back.",
            };
        foreach (var line in lines)
        {
            var l = Text(line, 13, new Color(1f, 1f, 1f, 0.88f));
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.marginBottom = 3;
            box.Add(l);
        }
        return box;
    }

    private static VisualElement RulesPill() => KeyPill("?", _rulesOpen ? "Hide rules" : "Rules", () => { _rulesOpen = !_rulesOpen; Rebuild(); }, true, false);

    private static VisualElement BlackjackKeys(TableView v)
    {
        var row = KeyRow();
        var acts = new HashSet<string>(v.actions ?? Array.Empty<string>());
        if (acts.Contains("hit"))
        {
            row.Add(KeyPill("H", "Hit", () => Send("hit"), true, true));
            row.Add(KeyPill("S", "Stand", () => Send("stand"), true, false));
            row.Add(KeyPill("D", "Double", () => Send("double"), acts.Contains("double"), false));
            row.Add(KeyPill("P", "Split", () => Send("split"), acts.Contains("split"), false));
            row.Add(RulesPill());
            return row;
        }
        if (acts.Contains("bet"))
        {
            row.Add(ChipPicker(v.minBet, v.maxBet));
            row.Add(KeyPill("Space", $"Bet {_amount:N0}", () => Send("bet", _amount), _amount <= v.balance + MyStack(v), true));
            if (acts.Contains("clear")) row.Add(KeyPill("X", "Take back", () => Send("clear"), true, false));
            if (acts.Contains("deal")) row.Add(KeyPill("Enter", "Deal now", () => Send("deal"), true, false));
        }
        row.Add(RulesPill());
        return row;
    }

    private static VisualElement PokerKeys(TableView v)
    {
        var row = KeyRow();
        var acts = new HashSet<string>(v.actions ?? Array.Empty<string>());
        if (acts.Contains("fold"))
        {
            row.Add(KeyPill("F", "Fold", () => Send("fold"), true, false));
            if (acts.Contains("check")) row.Add(KeyPill("C", "Check", () => Send("check"), true, true));
            if (acts.Contains("call")) row.Add(KeyPill("C", $"Call {v.toCall:N0}", () => Send("call"), true, true));
            if (acts.Contains("raise"))
            {
                long step = Math.Max(1, v.bigBlind);
                long half = Math.Max(v.minRaiseTo, v.pot / 2 + v.toCall);
                long full = Math.Max(v.minRaiseTo, v.pot + v.toCall);
                row.Add(AmountStepper(v.minRaiseTo, v.maxRaiseTo, step));
                row.Add(Button("½ pot", () => { _amount = Math.Min(half, v.maxRaiseTo); Rebuild(); }, true, small: true, look: Look.Quiet));
                row.Add(Button("Pot", () => { _amount = Math.Min(full, v.maxRaiseTo); Rebuild(); }, true, small: true, look: Look.Quiet));
                row.Add(KeyPill("R", $"Raise to {_amount:N0}", () => Send("raise", _amount), true, false));
            }
            if (acts.Contains("allin")) row.Add(KeyPill("A", $"All in {v.maxRaiseTo:N0}", () => Send("allin"), true, false));
            row.Add(RulesPill());
            return row;
        }
        if (acts.Contains("rebuy")) row.Add(KeyPill("T", $"Top up to {v.maxBuyIn:N0}", () => Send("rebuy"), true, false));
        row.Add(RulesPill());
        return row;
    }

    /// <summary>The keys the pills show. Only while this table's HUD is up, which holds the game's input.</summary>
    private static void CheckKeys(Keyboard kb)
    {
        var v = _mine;
        if (v == null) return;
        var acts = new HashSet<string>(v.actions ?? Array.Empty<string>());
        bool Pressed(Key k) => kb[k] != null && kb[k].wasPressedThisFrame;
        if (Pressed(Key.Slash))
        {
            _rulesOpen = !_rulesOpen;
            Rebuild();
            return;
        }
        if (v.kind == "poker")
        {
            if (Pressed(Key.F) && acts.Contains("fold")) Send("fold");
            else if (Pressed(Key.C) && acts.Contains("check")) Send("check");
            else if (Pressed(Key.C) && acts.Contains("call")) Send("call");
            else if (Pressed(Key.R) && acts.Contains("raise")) Send("raise", _amount);
            else if (Pressed(Key.A) && acts.Contains("allin")) Send("allin");
            else if (Pressed(Key.T) && acts.Contains("rebuy")) Send("rebuy");
            return;
        }
        if (Pressed(Key.H) && acts.Contains("hit")) Send("hit");
        else if (Pressed(Key.S) && acts.Contains("stand")) Send("stand");
        else if (Pressed(Key.D) && acts.Contains("double")) Send("double");
        else if (Pressed(Key.P) && acts.Contains("split")) Send("split");
        else if (Pressed(Key.Space) && acts.Contains("bet")) Send("bet", _amount);
        else if (Pressed(Key.X) && acts.Contains("clear")) Send("clear");
        else if (Pressed(Key.Enter) && acts.Contains("deal")) Send("deal");
    }

    private static Texture2D _feltStrip;

    /// <summary>
    /// The felt and rail along the bottom of the screen, drawn once. The rail's top edge is low in the middle and
    /// rises to the sides, as the near rail of a half-moon table looks from a stool on its arc; the felt beyond it
    /// fades out upward.
    /// </summary>
    private static Texture2D FeltStrip()
    {
        if (_feltStrip != null) return _feltStrip;
        const int w = 1024;
        const int h = 330;
        var px = new Color32[w * h];
        var rng = new System.Random(5);
        var noise = new float[w * h];
        for (int i = 0; i < noise.Length; i++) noise[i] = (float)rng.NextDouble();
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float u = x / (float)(w - 1) * 2f - 1f;
                float railTop = 40f + 30f * u * u;
                float n = noise[y * w + x];
                Color c;
                if (y < railTop - 3f)
                {
                    // The padded black leather arm rest the stools face, as on the real table: a soft roll
                    // with a sheen along its top.
                    float across = Mathf.Clamp01((railTop - 3f - y) / Mathf.Max(1f, railTop - 3f));
                    float roll = Mathf.Sin(across * Mathf.PI);
                    float sheen = Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(across - 0.25f) / 0.18f), 2f);
                    float v = 0.05f + 0.06f * roll + 0.16f * sheen + n * 0.015f;
                    c = new Color(v, v, v * 1.05f, 0.97f);
                }
                else if (y < railTop)
                {
                    c = new Color(0.8f, 0.6f, 0.24f, 0.97f);
                }
                else
                {
                    float d = y - railTop;
                    var green = Color.Lerp(new Color(0.07f, 0.26f, 0.15f), new Color(0.1f, 0.34f, 0.2f), n * 0.35f + Mathf.PerlinNoise(x * 0.05f, y * 0.05f) * 0.4f);
                    // The rail's shadow on the felt.
                    green = Color.Lerp(green, Color.black, Mathf.Clamp01(1f - d / 22f) * 0.35f);
                    // Solid felt, softening only near the mat's top edge.
                    float fade = Mathf.Clamp01((h - y) / 40f);
                    green.a = 0.95f * fade;
                    c = green;
                }
                // Texture rows run bottom to top.
                px[y * w + x] = c;
            }
        }
        _feltStrip = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "CasinoFeltStrip" };
        _feltStrip.SetPixels32(px);
        _feltStrip.Apply();
        return _feltStrip;
    }

    private static long MyStack(TableView v) => v.you >= 0 && v.seats != null && v.you < v.seats.Length && v.seats[v.you] != null ? v.seats[v.you].stack : 0;

    private static Label Net(long net)
    {
        var l = Text(net > 0 ? $"  +{net:N0}" : $"  {net:N0}", 13, net > 0 ? WinGreen : LoseRed);
        l.style.unityFontStyleAndWeight = FontStyle.Bold;
        return l;
    }

    /// <summary>The amount in gold between a minus and a plus that move it by step, kept within min..max.</summary>
    private static VisualElement AmountStepper(long min, long max, long step)
    {
        var row = Row();
        row.style.marginRight = 6;
        row.Add(Button("−", () => { _amount = Math.Max(min, _amount - step); Rebuild(); }, _amount - step >= min, small: true));
        var amt = Text($"{_amount:N0}", 22, Gold);
        amt.style.minWidth = 76;
        amt.style.unityFontStyleAndWeight = FontStyle.Bold;
        amt.style.unityTextAlign = TextAnchor.MiddleCenter;
        row.Add(amt);
        row.Add(Button("+", () => { _amount = Math.Min(max, _amount + step); Rebuild(); }, _amount + step <= max, small: true));
        return row;
    }

    /// <summary>Blackjack's bet: chips that add to it, the amount, and a reset back to the table minimum.</summary>
    private static VisualElement ChipPicker(long min, long max)
    {
        var row = Row();
        row.style.marginRight = 10;
        foreach (var chip in Chips) row.Add(ChipButton(chip, max));
        var amt = Text($"{_amount:N0}", 22, Gold);
        amt.style.minWidth = 76;
        amt.style.unityFontStyleAndWeight = FontStyle.Bold;
        amt.style.unityTextAlign = TextAnchor.MiddleCenter;
        amt.style.textShadow = new TextShadow { offset = new Vector2(1f, 1f), blurRadius = 3f, color = new Color(0f, 0f, 0f, 0.9f) };
        row.Add(amt);
        row.Add(Button("Reset", () => { _amount = min; Rebuild(); }, _amount > min, small: true, look: Look.Quiet));
        return row;
    }

    /// <summary>A playing card from its two-letter code ("As", "Td"), width px wide; "??" is face down. aspect is unused (kept for call sites).</summary>
    private static VisualElement Card(string code, float width, float aspect)
    {
        var card = new VisualElement { pickingMode = PickingMode.Ignore };
        float height = width * 1.4f;
        card.style.width = width;
        card.style.height = height;
        card.style.marginRight = 6;
        card.style.alignItems = Align.Center;
        card.style.justifyContent = Justify.Center;
        Round(card, Mathf.Max(3f, width * 0.07f));
        var sprite = CasinoCardArt.Sprite(code);
        if (sprite != null)
        {
            card.style.backgroundImage = new StyleBackground(sprite);
            // A soft shadow just off the card's left edge, falling on the card it overlaps, so fanned cards
            // read as separate (they blended together in game).
            var shade = new VisualElement { pickingMode = PickingMode.Ignore };
            shade.style.position = Position.Absolute;
            float sw = Mathf.Max(6f, width * 0.12f);
            shade.style.left = -sw;
            shade.style.top = 0;
            shade.style.bottom = 0;
            shade.style.width = sw;
            shade.style.backgroundImage = new StyleBackground(EdgeShadow());
            card.Add(shade);
            return card;
        }
        if (code == null || code.Length < 2 || code == "??")
        {
            card.style.backgroundColor = CardBack;
            UIHelpers.SetBorder(card, 2, new Color(0.95f, 0.9f, 0.85f));
            return card;
        }
        card.style.backgroundColor = new Color(0.97f, 0.96f, 0.93f);
        char suit = code[1];
        var color = suit == 'h' || suit == 'd' ? CardRed : CardBlack;
        var rank = Text(code[0] == 'T' ? "10" : code[0].ToString(), (int)(width * 0.36f), color);
        rank.style.unityFontStyleAndWeight = FontStyle.Bold;
        card.Add(rank);
        var s = Text(SuitGlyph(suit), (int)(width * 0.32f), color);
        GlyphFont.ApplyStarFont(s);
        card.Add(s);
        return card;
    }

    private static readonly Color[] AvatarTints =
    {
        new(0.75f, 0.35f, 0.2f),
        new(0.25f, 0.45f, 0.7f),
        new(0.35f, 0.6f, 0.3f),
        new(0.6f, 0.3f, 0.6f),
        new(0.7f, 0.6f, 0.2f),
    };

    /// <summary>
    /// A seat's face: the player's Steam avatar in a circle, or their initial on a colour (bots, and anyone whose
    /// avatar Steam hasn't sent yet; the next update picks it up).
    /// </summary>
    private static VisualElement Avatar(ulong clientId, string name, float size)
    {
        var a = new VisualElement { pickingMode = PickingMode.Ignore };
        a.style.width = size;
        a.style.height = size;
        a.style.alignItems = Align.Center;
        a.style.justifyContent = Justify.Center;
        Round(a, size / 2f);
        UIHelpers.SetBorder(a, 1, new Color(1f, 1f, 1f, 0.5f));
        Texture2D tex = null;
        try
        {
            var player = clientId != 0 ? PlayerRegistry.GetPlayers().FirstOrDefault(p => p != null && p.OwnerClientId == clientId) : null;
            string steamId = player != null ? player.SteamId : null;
            if (!string.IsNullOrEmpty(steamId) && steamId != "0")
            {
                Steamworks.SteamFriends.RequestUserInformation(new Steamworks.CSteamID(ulong.Parse(steamId)), false);
                tex = SteamIntegrationManager.GetAvatar(steamId, AvatarSize.Medium);
            }
        }
        catch
        {
            // No Steam (or no such player): the initial instead.
        }
        if (tex != null)
        {
            a.style.backgroundImage = new StyleBackground(tex);
            return a;
        }
        string initial = string.IsNullOrEmpty(name) ? "?" : name.StartsWith("Bot ", StringComparison.Ordinal) && name.Length > 4 ? name.Substring(4, 1) : name.Substring(0, 1);
        a.style.backgroundColor = AvatarTints[Math.Abs((name ?? "").GetHashCode()) % AvatarTints.Length];
        var l = Text(initial.ToUpperInvariant(), (int)(size * 0.55f), Color.white);
        l.style.unityFontStyleAndWeight = FontStyle.Bold;
        l.style.unityTextAlign = TextAnchor.MiddleCenter;
        a.Add(l);
        return a;
    }

    private static readonly HashSet<string> _seenCards = new();
    private static int _dealOrder;
    /// <summary>Time between cards as a fresh deal lands, so it reads as dealt, not dumped.</summary>
    private const int DealStaggerMs = 260;

    /// <summary>
    /// A card shown for the first time slides down into place and grows from a sliver, as if flipped onto the
    /// felt; several new at once go one after another. A card already shown just sits there.
    /// </summary>
    private static void DealIn(VisualElement card, string key)
    {
        if (!_seenCards.Add(key)) return;
        int delay = _dealOrder++ * DealStaggerMs;
        card.style.opacity = 0f;
        card.schedule.Execute(() =>
        {
            card.experimental.animation.Start(0f, 1f, 280, (e, t) =>
            {
                float ease = 1f - (1f - t) * (1f - t);
                e.style.opacity = Mathf.Clamp01(t * 2f);
                e.style.translate = new Translate(0f, (1f - ease) * -70f, 0f);
                e.style.scale = new Scale(new Vector3(Mathf.Lerp(0.15f, 1f, ease), 1f, 1f));
            });
        }).StartingIn(delay);
    }

    private static Texture2D _edgeShadow;

    /// <summary>A horizontal fade from clear to dark, drawn once: the card overlap shadow.</summary>
    /// <summary>
    /// The shadow a card casts to its left, as tall as the card: falls off with distance from the card's outline,
    /// rounded corners included, so it tapers at the top and bottom like the card does instead of ending square.
    /// </summary>
    private static Texture2D EdgeShadow()
    {
        if (_edgeShadow != null) return _edgeShadow;
        // Matches Card(): shadow 0.12 of the width, height 1.4 widths, corner radius 0.07 widths.
        const int w = 24;
        const int h = 280;
        const float corner = w / 0.12f * 0.07f;
        _edgeShadow = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "CasinoCardShadow" };
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float px = x + 0.5f;
                float py = y + 0.5f;
                // Distance from the card's left edge, which starts at x = w, rounding at its corners.
                float d;
                if (py < corner) d = Vector2.Distance(new Vector2(px, py), new Vector2(w + corner, corner)) - corner;
                else if (py > h - corner) d = Vector2.Distance(new Vector2(px, py), new Vector2(w + corner, h - corner)) - corner;
                else d = w - px;
                float t = Mathf.Clamp01(1f - d / w);
                _edgeShadow.SetPixel(x, y, new Color(0f, 0f, 0f, 0.55f * t * t));
            }
        _edgeShadow.Apply();
        return _edgeShadow;
    }

    public static string SuitGlyph(char suit) => suit switch
    {
        'c' => "♣",
        'd' => "♦",
        'h' => "♥",
        _ => "♠",
    };

    private static VisualElement CardSlot()
    {
        var slot = new VisualElement();
        slot.style.width = 44;
        slot.style.height = 62;
        slot.style.marginRight = 3;
        Round(slot, 5);
        UIHelpers.SetBorder(slot, 1, new Color(1f, 1f, 1f, 0.15f));
        return slot;
    }

    private static VisualElement FeltBox()
    {
        var felt = new VisualElement();
        felt.style.backgroundColor = Felt;
        Round(felt, 8);
        felt.style.paddingTop = 10;
        felt.style.paddingBottom = 10;
        felt.style.paddingLeft = 8;
        felt.style.paddingRight = 8;
        return felt;
    }

    private static VisualElement ActionRow()
    {
        var row = Row();
        row.style.justifyContent = Justify.Center;
        row.style.marginTop = 10;
        row.style.minHeight = 42;
        return row;
    }

    private static VisualElement Row()
    {
        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Center;
        return row;
    }

    private static Label Text(string text, int size, Color color)
    {
        var l = new Label(text);
        l.style.fontSize = size;
        l.style.color = color;
        l.style.marginLeft = 0;
        l.style.marginRight = 0;
        l.style.paddingLeft = 0;
        l.style.paddingRight = 0;
        return l;
    }

    private enum Look
    {
        Plain,
        Main,
        Quiet,
    }

    private static readonly Color ButtonBg = new(0.16f, 0.17f, 0.16f, 1f);
    private static readonly Color ButtonHover = new(0.24f, 0.25f, 0.24f, 1f);
    private static readonly Color MainText = new(0.12f, 0.08f, 0.02f, 1f);

    /// <summary>
    /// A button with its text centred both ways. Main is the action you most likely want (gold), Plain the
    /// others, Quiet an outline for leaving or folding.
    /// </summary>
    private static Button Button(string text, Action click, bool enabled, bool small = false, Look look = Look.Plain)
    {
        var b = new Button(() =>
        {
            if (enabled) click();
        }) { text = text };
        b.style.fontSize = small ? 13 : 15;
        b.style.unityFontStyleAndWeight = FontStyle.Bold;
        b.style.unityTextAlign = TextAnchor.MiddleCenter;
        b.style.height = small ? 28 : 36;
        b.style.minWidth = small ? 44 : 96;
        b.style.marginLeft = 4;
        b.style.marginRight = 4;
        b.style.marginTop = 0;
        b.style.marginBottom = 0;
        b.style.paddingLeft = small ? 10 : 16;
        b.style.paddingRight = small ? 10 : 16;
        b.style.paddingTop = 0;
        b.style.paddingBottom = 0;
        Round(b, 3);

        Color bg, hover, fg, edge;
        switch (look)
        {
            case Look.Main:
                bg = Gold;
                hover = new Color(1f, 0.86f, 0.5f);
                fg = MainText;
                edge = Gold;
                break;
            case Look.Quiet:
                bg = new Color(0f, 0f, 0f, 0f);
                hover = new Color(1f, 1f, 1f, 0.08f);
                fg = new Color(1f, 1f, 1f, 0.8f);
                edge = new Color(1f, 1f, 1f, 0.25f);
                break;
            default:
                bg = ButtonBg;
                hover = ButtonHover;
                fg = Color.white;
                edge = new Color(1f, 1f, 1f, 0.12f);
                break;
        }
        b.style.backgroundColor = bg;
        b.style.color = fg;
        UIHelpers.SetBorder(b, 1, edge);
        if (enabled)
        {
            b.RegisterCallback<MouseEnterEvent>(_ => b.style.backgroundColor = hover);
            b.RegisterCallback<MouseLeaveEvent>(_ => b.style.backgroundColor = bg);
        }
        else
        {
            b.style.opacity = 0.35f;
        }
        b.SetEnabled(enabled);
        return b;
    }

    /// <summary>A round chip that adds its value to the bet, in the chip colours on the tables.</summary>
    private static Button ChipButton(long value, long max)
    {
        Color face = value switch
        {
            <= 10 => new Color(0.93f, 0.93f, 0.9f),
            <= 25 => new Color(0.82f, 0.12f, 0.12f),
            <= 100 => new Color(0.12f, 0.55f, 0.25f),
            _ => new Color(0.1f, 0.1f, 0.1f),
        };
        bool ok = _amount + value <= max;
        var b = new Button(() =>
        {
            if (!ok) return;
            _amount = Math.Min(max, _amount + value);
            Rebuild();
        }) { text = value.ToString() };
        b.style.width = 40;
        b.style.height = 40;
        b.style.marginLeft = 3;
        b.style.marginRight = 3;
        b.style.paddingLeft = 0;
        b.style.paddingRight = 0;
        b.style.paddingTop = 0;
        b.style.paddingBottom = 0;
        b.style.fontSize = 12;
        b.style.unityFontStyleAndWeight = FontStyle.Bold;
        b.style.unityTextAlign = TextAnchor.MiddleCenter;
        b.style.backgroundColor = face;
        b.style.color = value <= 10 ? MainText : Color.white;
        UIHelpers.SetBorder(b, 3, new Color(1f, 1f, 1f, 0.55f));
        Round(b, 3);
        if (!ok) b.style.opacity = 0.35f;
        b.SetEnabled(ok);
        return b;
    }

    private static void Round(VisualElement e, float r)
    {
        e.style.borderTopLeftRadius = r;
        e.style.borderTopRightRadius = r;
        e.style.borderBottomLeftRadius = r;
        e.style.borderBottomRightRadius = r;
    }

    public class CasinoRunner : MonoBehaviour
    {
        private void Update()
        {
            try
            {
                HubCasino.Tick();
                CasinoDealers.Tick();
                HubCasinoCards.Tick();
            }
            catch (Exception e)
            {
                Plugin.LogError($"HubCasino tick threw: {e}");
                enabled = false;
            }
        }
    }
}
