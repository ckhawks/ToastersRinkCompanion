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

    private static void Rebuild()
    {
        var ui = GameSingleton<UIManager>.Instance?.RootVisualElement;
        if (ui == null || _mine == null) return;
        _root?.RemoveFromHierarchy();
        var v = _mine;

        if (_amountFor != v.id + v.phase + v.turn)
        {
            _amountFor = v.id + v.phase + v.turn;
            _amount = v.kind == "poker" ? v.minRaiseTo : Math.Max(v.toCall, v.minBet);
        }

        _root = new VisualElement { name = "TRC_Casino" };
        _root.style.position = Position.Absolute;
        _root.style.left = 0;
        _root.style.right = 0;
        // Above the game's speed bar along the bottom.
        _root.style.bottom = 54;
        _root.style.alignItems = Align.Center;
        _root.pickingMode = PickingMode.Ignore;

        var panel = new VisualElement();
        panel.style.width = 980;
        panel.style.backgroundColor = PanelBg;
        Round(panel, 10);
        UIHelpers.SetBorder(panel, 1, new Color(Gold.r, Gold.g, Gold.b, 0.4f));
        panel.style.paddingLeft = 14;
        panel.style.paddingRight = 14;
        panel.style.paddingTop = 10;
        panel.style.paddingBottom = 12;
        _root.Add(panel);

        panel.Add(Header(v));
        panel.Add(TimerBar());
        panel.Add(v.kind == "poker" ? PokerFelt(v) : BlackjackFelt(v));

        string line = _notice ?? v.message;
        if (!string.IsNullOrEmpty(line))
        {
            var msg = Text(line, 15, _notice != null ? TurnColor : Color.white);
            msg.style.marginTop = 6;
            msg.style.unityTextAlign = TextAnchor.MiddleCenter;
            msg.style.whiteSpace = WhiteSpace.Normal;
            panel.Add(msg);
        }

        panel.Add(v.kind == "poker" ? PokerActions(v) : BlackjackActions(v));
        ui.Add(_root);
        Tick();
    }

    private static VisualElement Header(TableView v)
    {
        var row = Row();
        row.style.justifyContent = Justify.SpaceBetween;
        var left = Row();
        var title = Text(v.title, 22, Gold);
        title.style.unityFontStyleAndWeight = FontStyle.Bold;
        left.Add(title);
        string rules = v.kind == "poker"
            ? $"Blinds {v.smallBlind}/{v.bigBlind}"
            : $"Bets {v.minBet}\u2013{v.maxBet}  \u00b7  Blackjack pays 3:2";
        var rulesLabel = Text(rules, 13, Muted);
        rulesLabel.style.marginLeft = 14;
        left.Add(rulesLabel);
        row.Add(left);

        var right = Row();
        var bal = new VisualElement();
        bal.style.flexDirection = FlexDirection.Row;
        bal.style.alignItems = Align.Center;
        bal.style.height = 28;
        bal.style.paddingLeft = 12;
        bal.style.paddingRight = 12;
        bal.style.marginRight = 8;
        bal.style.backgroundColor = new Color(0f, 0f, 0f, 0.35f);
        Round(bal, 14);
        var amount = Text($"T$ {v.balance:N0}", 15, Color.white);
        amount.style.unityFontStyleAndWeight = FontStyle.Bold;
        bal.Add(amount);
        if (v.testMoney)
        {
            var play = Text("PLAY MONEY", 10, Muted);
            play.style.marginLeft = 8;
            bal.Add(play);
        }
        right.Add(bal);
        right.Add(Button("Leave  Esc", Leave, true, small: true, look: Look.Quiet));
        row.Add(right);
        return row;
    }

    private static VisualElement TimerBar()
    {
        var bar = Row();
        bar.style.marginTop = 6;
        bar.style.marginBottom = 6;
        var track = new VisualElement();
        track.style.flexGrow = 1;
        track.style.height = 4;
        track.style.backgroundColor = new Color(1f, 1f, 1f, 0.08f);
        _timerFill = new VisualElement();
        _timerFill.style.height = 4;
        _timerFill.style.width = 0;
        _timerFill.style.backgroundColor = TurnColor;
        track.Add(_timerFill);
        bar.Add(track);
        _timer = Text("", 13, Muted);
        _timer.style.width = 36;
        _timer.style.unityTextAlign = TextAnchor.MiddleRight;
        bar.Add(_timer);
        return bar;
    }

    // ------------------------------------------------------------------ blackjack

    private static VisualElement BlackjackFelt(TableView v)
    {
        var felt = FeltBox();
        var dealer = Row();
        dealer.style.justifyContent = Justify.Center;
        dealer.style.marginBottom = 8;
        var who = Text("Dealer", 14, Muted);
        who.style.marginRight = 10;
        dealer.Add(who);
        foreach (var c in v.dealer ?? Array.Empty<string>()) dealer.Add(Card(c, false));
        if (!string.IsNullOrEmpty(v.dealerTotal))
        {
            var total = Text(v.dealerTotal, 18, Color.white);
            total.style.marginLeft = 10;
            dealer.Add(total);
        }
        if ((v.dealer?.Length ?? 0) == 0) dealer.Add(Text(v.phase == "betting" ? "Taking bets" : "Waiting for bets", 15, Muted));
        felt.Add(dealer);

        var seats = Row();
        seats.style.justifyContent = Justify.Center;
        // Seat 0 is at the dealer's left, the far right from the players' side: draw them right to left.
        for (int i = (v.seats?.Length ?? 0) - 1; i >= 0; i--)
            seats.Add(BlackjackSeat(v, i, v.seats[i]));
        felt.Add(seats);
        return felt;
    }

    private static VisualElement BlackjackSeat(TableView v, int index, SeatView s)
    {
        var box = SeatBox(v, index, s, 172);
        if (s == null) return box;
        if (s.hands == null || s.hands.Length == 0)
        {
            box.Add(Text(s.stack > 0 ? $"Bet {s.stack}" : "No bet", 14, s.stack > 0 ? Gold : Muted));
        }
        foreach (var h in s.hands ?? Array.Empty<HandView>())
        {
            var cards = Row();
            cards.style.marginTop = 4;
            foreach (var c in h.cards ?? Array.Empty<string>()) cards.Add(Card(c, true));
            box.Add(cards);
            var info = Row();
            info.Add(Text($"{h.total}", 15, h.active ? TurnColor : Color.white));
            var bet = Text($"  bet {h.bet}", 13, Muted);
            info.Add(bet);
            if (!string.IsNullOrEmpty(h.result))
            {
                var r = Text("  " + h.result.ToUpperInvariant(), 13,
                    h.result == "win" || h.result == "blackjack" ? WinGreen : h.result == "push" ? Color.white : LoseRed);
                r.style.unityFontStyleAndWeight = FontStyle.Bold;
                info.Add(r);
            }
            box.Add(info);
        }
        if (s.net != 0) box.Add(Net(s.net));
        if (s.hands?.Length > 0 && s.stack > 0) box.Add(Text($"Next bet {s.stack}", 12, Muted));
        return box;
    }

    private static VisualElement BlackjackActions(TableView v)
    {
        var row = ActionRow();
        var acts = new HashSet<string>(v.actions ?? Array.Empty<string>());
        if (acts.Contains("hit"))
        {
            row.Add(Button("Hit", () => Send("hit"), true, look: Look.Main));
            row.Add(Button("Stand", () => Send("stand"), true));
            row.Add(Button("Double", () => Send("double"), acts.Contains("double")));
            row.Add(Button("Split", () => Send("split"), acts.Contains("split")));
            return row;
        }
        if (acts.Contains("bet"))
        {
            row.Add(ChipPicker(v.minBet, v.maxBet));
            row.Add(Button($"Bet {_amount:N0}", () => Send("bet", _amount), _amount <= v.balance + MyStack(v), look: Look.Main));
            if (acts.Contains("clear")) row.Add(Button("Take back", () => Send("clear"), true, look: Look.Quiet));
            if (acts.Contains("deal")) row.Add(Button("Deal now", () => Send("deal"), true));
            return row;
        }
        var wait = v.turn >= 0 && v.seats != null && v.turn < v.seats.Length && v.seats[v.turn] != null
            ? $"{v.seats[v.turn].name} is playing"
            : v.phase == "dealer" ? "Dealer's turn" : "";
        row.Add(Text(wait, 15, Muted));
        return row;
    }

    private static long MyStack(TableView v) => v.you >= 0 && v.seats != null && v.you < v.seats.Length && v.seats[v.you] != null ? v.seats[v.you].stack : 0;

    // ------------------------------------------------------------------ poker

    private static VisualElement PokerFelt(TableView v)
    {
        var felt = FeltBox();
        var board = Row();
        board.style.justifyContent = Justify.Center;
        board.style.marginBottom = 8;
        var cards = v.board ?? Array.Empty<string>();
        for (int i = 0; i < 5; i++) board.Add(i < cards.Length ? Card(cards[i], false) : CardSlot());
        var pot = Text(v.pot > 0 ? $"Pot {v.pot:N0}" : "", 18, Gold);
        pot.style.marginLeft = 14;
        board.Add(pot);
        felt.Add(board);

        var seats = Row();
        seats.style.justifyContent = Justify.Center;
        seats.style.flexWrap = Wrap.Wrap;
        for (int i = 0; i < (v.seats?.Length ?? 0); i++)
            seats.Add(PokerSeat(v, i, v.seats[i]));
        felt.Add(seats);
        return felt;
    }

    private static VisualElement PokerSeat(TableView v, int index, SeatView s)
    {
        var box = SeatBox(v, index, s, 112);
        if (s == null) return box;
        var cards = Row();
        cards.style.marginTop = 2;
        cards.style.minHeight = 44;
        foreach (var c in s.cards ?? Array.Empty<string>()) cards.Add(Card(c, true));
        box.Add(cards);
        box.Add(Text($"{s.stack:N0}", 15, Color.white));
        if (s.bet > 0) box.Add(Text($"bet {s.bet}", 13, Gold));
        if (!string.IsNullOrEmpty(s.status)) box.Add(Text(s.status, 12, Muted));
        if (s.net != 0) box.Add(Net(s.net));
        return box;
    }

    private static VisualElement PokerActions(TableView v)
    {
        var row = ActionRow();
        var acts = new HashSet<string>(v.actions ?? Array.Empty<string>());
        if (acts.Contains("fold"))
        {
            row.Add(Button("Fold", () => Send("fold"), true, look: Look.Quiet));
            if (acts.Contains("check")) row.Add(Button("Check", () => Send("check"), true, look: Look.Main));
            if (acts.Contains("call")) row.Add(Button($"Call {v.toCall:N0}", () => Send("call"), true, look: Look.Main));
            if (acts.Contains("raise"))
            {
                long step = Math.Max(1, v.bigBlind);
                long half = Math.Max(v.minRaiseTo, v.pot / 2 + v.toCall);
                long full = Math.Max(v.minRaiseTo, v.pot + v.toCall);
                row.Add(AmountStepper(v.minRaiseTo, v.maxRaiseTo, step));
                row.Add(Button("\u00bd pot", () => { _amount = Math.Min(half, v.maxRaiseTo); Rebuild(); }, true, small: true, look: Look.Quiet));
                row.Add(Button("Pot", () => { _amount = Math.Min(full, v.maxRaiseTo); Rebuild(); }, true, small: true, look: Look.Quiet));
                row.Add(Button($"Raise to {_amount:N0}", () => Send("raise", _amount), true));
            }
            if (acts.Contains("allin")) row.Add(Button($"All in {v.maxRaiseTo:N0}", () => Send("allin"), true));
            return row;
        }
        string wait = v.turn >= 0 && v.seats != null && v.turn < v.seats.Length && v.seats[v.turn] != null
            ? $"{v.seats[v.turn].name} to act"
            : v.phase == "waiting" ? (v.timeLeft > 0 ? "Next hand soon" : "Waiting for another player") : "";
        row.Add(Text(wait, 15, Muted));
        if (acts.Contains("rebuy")) row.Add(Button($"Top up to {v.maxBuyIn}", () => Send("rebuy"), true));
        return row;
    }

    // ------------------------------------------------------------------ pieces

    private static VisualElement SeatBox(TableView v, int index, SeatView s, float width)
    {
        var box = new VisualElement();
        box.style.width = width;
        box.style.height = 124;
        box.style.alignItems = Align.Center;
        box.style.marginLeft = 3;
        box.style.marginRight = 3;
        box.style.marginTop = 3;
        box.style.paddingLeft = 6;
        box.style.paddingRight = 6;
        box.style.paddingTop = 4;
        box.style.paddingBottom = 4;
        box.style.backgroundColor = SeatBg;
        Round(box, 6);
        bool turn = v.turn == index && s != null;
        UIHelpers.SetBorder(box, turn ? 2 : 1, turn ? TurnColor : index == v.you ? Gold : new Color(1f, 1f, 1f, 0.08f));
        var name = Row();
        name.style.justifyContent = Justify.Center;
        string label = s == null ? "Open seat" : s.name;
        var n = Text(label, 13, s == null ? new Color(1f, 1f, 1f, 0.25f) : index == v.you ? Gold : Color.white);
        n.style.unityFontStyleAndWeight = FontStyle.Bold;
        n.style.overflow = Overflow.Hidden;
        n.style.maxWidth = width - 30;
        name.Add(n);
        if (v.button == index && s != null)
        {
            var d = Text(" D", 13, TurnColor);
            d.style.unityFontStyleAndWeight = FontStyle.Bold;
            name.Add(d);
        }
        box.Add(name);
        return box;
    }

    private static Label Net(long net)
    {
        var l = Text(net > 0 ? $"+{net:N0}" : $"{net:N0}", 15, net > 0 ? WinGreen : LoseRed);
        l.style.unityFontStyleAndWeight = FontStyle.Bold;
        return l;
    }

    /// <summary>The amount in gold between a minus and a plus that move it by step, kept within min..max.</summary>
    private static VisualElement AmountStepper(long min, long max, long step)
    {
        var row = Row();
        row.style.marginRight = 6;
        row.Add(Button("\u2212", () => { _amount = Math.Max(min, _amount - step); Rebuild(); }, _amount - step >= min, small: true));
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
        row.Add(amt);
        row.Add(Button("Reset", () => { _amount = min; Rebuild(); }, _amount > min, small: true, look: Look.Quiet));
        return row;
    }

    /// <summary>A playing card from its two-letter code ("As", "Td"); "??" is face down.</summary>
    private static VisualElement Card(string code, bool small)
    {
        var card = new VisualElement();
        card.style.width = small ? 30 : 44;
        card.style.height = small ? 42 : 62;
        card.style.marginRight = 3;
        card.style.alignItems = Align.Center;
        card.style.justifyContent = Justify.Center;
        Round(card, small ? 3 : 5);
        var sprite = CasinoCardArt.Sprite(code);
        if (sprite != null)
        {
            // The Toaster's Rink deck. Same 5:7 shape as the atlas cells.
            card.style.width = small ? 46 : 62;
            card.style.height = small ? 64 : 87;
            card.style.backgroundImage = new StyleBackground(sprite);
            // A soft shadow just off the card's left edge, falling on the card it overlaps, so fanned cards
            // read as separate (they blended together in game).
            var shade = new VisualElement { pickingMode = PickingMode.Ignore };
            shade.style.position = Position.Absolute;
            shade.style.left = small ? -7 : -8;
            shade.style.top = 2;
            shade.style.bottom = 2;
            shade.style.width = small ? 7 : 8;
            shade.style.backgroundImage = new StyleBackground(EdgeShadow());
            card.Add(shade);
            // Small cards fan out overlapping, so a five-card hand fits its seat; the corner index stays visible.
            card.style.marginRight = small ? -8 : 4;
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
        var rank = Text(code[0] == 'T' ? "10" : code[0].ToString(), small ? 15 : 22, color);
        rank.style.unityFontStyleAndWeight = FontStyle.Bold;
        rank.style.marginBottom = -4;
        card.Add(rank);
        var s = Text(SuitGlyph(suit), small ? 14 : 20, color);
        GlyphFont.ApplyStarFont(s);
        card.Add(s);
        return card;
    }

    private static Texture2D _edgeShadow;

    /// <summary>A horizontal fade from clear to dark, drawn once: the card overlap shadow.</summary>
    private static Texture2D EdgeShadow()
    {
        if (_edgeShadow != null) return _edgeShadow;
        const int w = 16;
        _edgeShadow = new Texture2D(w, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "CasinoCardShadow" };
        for (int x = 0; x < w; x++)
        {
            float t = x / (float)(w - 1);
            _edgeShadow.SetPixel(x, 0, new Color(0f, 0f, 0f, 0.55f * t * t));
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
        Round(b, 6);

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
        Round(b, 20);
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
            }
            catch (Exception e)
            {
                Plugin.LogError($"HubCasino tick threw: {e}");
                enabled = false;
            }
        }
    }
}
