using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.handlers.guns;

/// <summary>
/// Gun mode HUD, built on the game's UI root the same way PissHUD is. A readout only;
/// clicks fall through everything here.
///
/// <list type="bullet">
/// <item>Health bar and ammo counter beside the stamina bar, with a reload bar while
/// reloading.</item>
/// <item>Crosshair: four white ticks pinned to where your shot would land in the world. The
/// gap is the gun's spread cone at that distance as seen from the camera, so it opens up on
/// far targets and closes on near ones.</item>
/// <item>Hit marker: four diagonal ticks that pop at the spot your pellet hit a player and
/// follow it for a moment. Red and larger on a kill.</item>
/// <item>Hurt: a red glow in from the screen edges on every hit, and an arc round the
/// middle of the screen pointing at whoever shot you. The arc is re-aimed every frame, so
/// it stays true as the camera turns.</item>
/// </list>
/// </summary>
public static class GunHud
{
    private const float BarWidth = 180f;
    private const float BarHeight = 12f;
    private const float CentreOffset = 70f;

    // Sizes include the 1 px dark outline, which UI Toolkit draws inside the box, so a
    // 4 px tick shows a 2 px white core. The outline keeps it readable over white ice.
    private const float CrosshairTickLength = 9f;
    private const float CrosshairTickWidth = 4f;
    private const float CrosshairMinGap = 4f;
    private const float CrosshairMaxGap = 140f;

    private const float HitMarkerLife = 0.25f;
    private const float KillMarkerLife = 0.45f;
    private const float HitTickLength = 10f;
    private const float HitTickWidth = 4f;

    /// <summary>Damage that gives the strongest hurt flash and the boldest arc.</summary>
    private const float HurtFullDamage = 40f;

    private const float HurtFlashDecay = 2.2f;
    private const float HurtArcLife = 1.4f;
    private const float HurtArcFade = 0.5f;
    private const float HurtArcRadius = 150f;
    private const int MaxHurtArcs = 4;

    /// <summary>Below this fraction of health the edge glow stays on, faintly.</summary>
    private const float LowHealthFraction = 0.3f;

    private static readonly Color HealthyColor = new(0.35f, 0.8f, 0.4f);
    private static readonly Color HurtColor = new(0.95f, 0.75f, 0.2f);
    private static readonly Color DyingColor = new(0.9f, 0.2f, 0.2f);
    private static readonly Color TickOutline = new(0f, 0f, 0f, 0.55f);
    private static readonly Color KillColor = new(1f, 0.25f, 0.2f);

    private static VisualElement _container;
    private static VisualElement _fill;
    private static Label _value;
    private static Label _deathNotice;

    private static VisualElement _ammoBlock;
    private static bool _armed = true;
    private static Label _ammo;
    private static Label _magazine;
    private static VisualElement _reloadTrack;
    private static VisualElement _reloadFill;

    private static VisualElement _crosshair;
    private static VisualElement[] _crosshairTicks;

    private static VisualElement _hitMarker;
    private static VisualElement[] _hitTicks;

    private static Image _vignette;
    private static readonly List<(VisualElement Pivot, Image Arc)> _arcElements = new();

    private static float _respawnAt;
    private static bool _dead;
    private static float _protectedUntil;
    private static float _healthFraction = 1f;

    /// <summary>"Killed by" line for the death notice, set by the kill that killed you.</summary>
    private static string _killedBy;

    private static float _reloadStart;
    private static float _reloadEnd;

    private static Vector3 _hitPoint;
    private static float _hitBorn = -999f;
    private static bool _hitKill;
    private static float _killPendingUntil;

    private static float _hurtFlash;

    private class HurtArc
    {
        public Vector3 Source;
        public float Strength;
        public float Born;
    }

    private static readonly List<HurtArc> _hurts = new();

    private static Texture2D _vignetteTexture;
    private static Texture2D _arcTexture;
    private static int _arcBaseline;

    // ------------------------------------------------------------------ build

    public static void Show()
    {
        if (_container != null) return;

        var root = GameSingleton<UIManager>.Instance?.RootVisualElement;
        if (root == null) return;

        _container = new VisualElement { name = "GunHUD" };
        _container.style.position = Position.Absolute;
        _container.style.left = 0;
        _container.style.right = 0;
        _container.style.top = 0;
        _container.style.bottom = 0;
        _container.pickingMode = PickingMode.Ignore;

        BuildVignette();
        BuildArcs();
        BuildHealth();
        BuildAmmo();
        BuildCrosshair();
        BuildHitMarker();

        _deathNotice = new Label();
        _deathNotice.style.position = Position.Absolute;
        _deathNotice.style.left = Length.Percent(50f);
        _deathNotice.style.top = Length.Percent(35f);
        _deathNotice.style.translate = new Translate(Length.Percent(-50f), 0);
        _deathNotice.style.fontSize = 22;
        _deathNotice.style.color = new Color(1f, 0.85f, 0.8f);
        _deathNotice.style.unityTextAlign = TextAnchor.MiddleCenter;
        _deathNotice.style.display = DisplayStyle.None;
        _deathNotice.pickingMode = PickingMode.Ignore;
        _container.Add(_deathNotice);

        root.Add(_container);
    }

    private static void BuildVignette()
    {
        _vignetteTexture ??= BuildVignetteTexture();

        // Oversized so the glow's soft inner edge sits just inside the screen and its
        // solid outer ring falls off the sides.
        _vignette = new Image { image = _vignetteTexture, scaleMode = ScaleMode.StretchToFill };
        _vignette.style.position = Position.Absolute;
        _vignette.style.left = Length.Percent(-8f);
        _vignette.style.top = Length.Percent(-8f);
        _vignette.style.width = Length.Percent(116f);
        _vignette.style.height = Length.Percent(116f);
        _vignette.style.opacity = 0f;
        _vignette.pickingMode = PickingMode.Ignore;
        _container.Add(_vignette);
    }

    private static void BuildArcs()
    {
        _arcTexture ??= BuildArcTexture(out _arcBaseline);
        _arcElements.Clear();

        for (int i = 0; i < MaxHurtArcs; i++)
        {
            // A zero-size pivot at the screen centre; rotating it swings the arc round.
            var pivot = new VisualElement();
            pivot.style.position = Position.Absolute;
            pivot.style.left = Length.Percent(50f);
            pivot.style.top = Length.Percent(50f);
            pivot.style.width = 0;
            pivot.style.height = 0;
            pivot.style.display = DisplayStyle.None;
            pivot.pickingMode = PickingMode.Ignore;

            var arc = new Image { image = _arcTexture, scaleMode = ScaleMode.StretchToFill };
            arc.style.position = Position.Absolute;
            arc.style.width = _arcTexture.width;
            arc.style.height = _arcTexture.height;
            arc.style.left = -_arcTexture.width * 0.5f;
            arc.style.top = -(HurtArcRadius + _arcTexture.height - _arcBaseline);
            arc.tintColor = new Color(0.95f, 0.16f, 0.12f);
            arc.pickingMode = PickingMode.Ignore;

            pivot.Add(arc);
            _container.Add(pivot);
            _arcElements.Add((pivot, arc));
        }
    }

    private static void BuildHealth()
    {
        var bar = new VisualElement();
        bar.style.position = Position.Absolute;
        bar.style.width = BarWidth;
        bar.style.left = Length.Percent(50f);
        bar.style.bottom = 70;
        bar.style.translate = new Translate(CentreOffset, 0);
        bar.pickingMode = PickingMode.Ignore;
        _container.Add(bar);

        bar.Add(Caption("HEALTH"));

        var track = new VisualElement();
        track.style.width = BarWidth;
        track.style.height = BarHeight;
        track.style.backgroundColor = new Color(0.1f, 0.1f, 0.1f, 0.75f);
        track.pickingMode = PickingMode.Ignore;
        modifiers.UIHelpers.SetBorder(track, 1f, new Color(0.4f, 0.4f, 0.4f, 0.9f));
        bar.Add(track);

        _fill = new VisualElement();
        _fill.style.height = Length.Percent(100f);
        _fill.style.width = Length.Percent(100f);
        _fill.style.backgroundColor = HealthyColor;
        _fill.pickingMode = PickingMode.Ignore;
        track.Add(_fill);

        _value = new Label("100");
        _value.style.position = Position.Absolute;
        _value.style.right = 4;
        _value.style.top = -2;
        _value.style.fontSize = 10;
        _value.style.color = Color.white;
        _value.pickingMode = PickingMode.Ignore;
        track.Add(_value);
    }

    private static void BuildAmmo()
    {
        var block = new VisualElement();
        block.style.position = Position.Absolute;
        block.style.left = Length.Percent(50f);
        block.style.bottom = 64;
        block.style.translate = new Translate(CentreOffset + BarWidth + 20f, 0);
        block.pickingMode = PickingMode.Ignore;
        block.style.display = _armed ? DisplayStyle.Flex : DisplayStyle.None;
        _container.Add(block);
        _ammoBlock = block;

        block.Add(Caption("AMMO"));

        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.FlexEnd;
        row.pickingMode = PickingMode.Ignore;
        block.Add(row);

        _ammo = new Label("--");
        _ammo.style.fontSize = 24;
        _ammo.style.unityFontStyleAndWeight = FontStyle.Bold;
        _ammo.style.color = Color.white;
        _ammo.style.paddingLeft = 0;
        _ammo.style.paddingBottom = 0;
        _ammo.style.marginBottom = -3;
        _ammo.pickingMode = PickingMode.Ignore;
        row.Add(_ammo);

        _magazine = new Label("/ --");
        _magazine.style.fontSize = 12;
        _magazine.style.color = new Color(0.75f, 0.75f, 0.75f);
        _magazine.style.marginLeft = 4;
        _magazine.pickingMode = PickingMode.Ignore;
        row.Add(_magazine);

        _reloadTrack = new VisualElement();
        _reloadTrack.style.width = 64;
        _reloadTrack.style.height = 3;
        _reloadTrack.style.marginTop = 3;
        _reloadTrack.style.backgroundColor = new Color(0.1f, 0.1f, 0.1f, 0.75f);
        _reloadTrack.style.display = DisplayStyle.None;
        _reloadTrack.pickingMode = PickingMode.Ignore;
        block.Add(_reloadTrack);

        _reloadFill = new VisualElement();
        _reloadFill.style.height = Length.Percent(100f);
        _reloadFill.style.width = 0;
        _reloadFill.style.backgroundColor = Color.white;
        _reloadFill.pickingMode = PickingMode.Ignore;
        _reloadTrack.Add(_reloadFill);
    }

    private static void BuildCrosshair()
    {
        _crosshair = Anchor();
        _crosshairTicks = new VisualElement[5];

        for (int i = 0; i < 5; i++)
        {
            var tick = new VisualElement();
            tick.style.position = Position.Absolute;
            tick.style.backgroundColor = Color.white;
            tick.pickingMode = PickingMode.Ignore;
            modifiers.UIHelpers.SetBorder(tick, 1f, TickOutline);
            _crosshair.Add(tick);
            _crosshairTicks[i] = tick;
        }

        // The fifth is the centre dot; it never moves.
        var dot = _crosshairTicks[4];
        dot.style.width = 4;
        dot.style.height = 4;
        dot.style.left = -2;
        dot.style.top = -2;

        _container.Add(_crosshair);
    }

    private static void BuildHitMarker()
    {
        _hitMarker = Anchor();
        _hitTicks = new VisualElement[4];

        for (int i = 0; i < 4; i++)
        {
            var pivot = new VisualElement();
            pivot.style.position = Position.Absolute;
            pivot.style.width = 0;
            pivot.style.height = 0;
            pivot.style.rotate = new Rotate(45f + 90f * i);
            pivot.pickingMode = PickingMode.Ignore;

            var tick = new VisualElement();
            tick.style.position = Position.Absolute;
            tick.style.width = HitTickWidth;
            tick.style.height = HitTickLength;
            tick.style.left = -HitTickWidth * 0.5f;
            tick.style.backgroundColor = Color.white;
            tick.pickingMode = PickingMode.Ignore;
            modifiers.UIHelpers.SetBorder(tick, 1f, TickOutline);

            pivot.Add(tick);
            _hitMarker.Add(pivot);
            _hitTicks[i] = tick;
        }

        _container.Add(_hitMarker);
    }

    /// <summary>A zero-size element that is moved to a screen point; children hang off its origin.</summary>
    private static VisualElement Anchor()
    {
        var anchor = new VisualElement();
        anchor.style.position = Position.Absolute;
        anchor.style.width = 0;
        anchor.style.height = 0;
        anchor.style.display = DisplayStyle.None;
        anchor.pickingMode = PickingMode.Ignore;
        return anchor;
    }

    private static Label Caption(string text)
    {
        var label = new Label(text);
        label.style.fontSize = 10;
        label.style.color = new Color(0.75f, 0.75f, 0.75f);
        label.style.letterSpacing = 2f;
        label.style.marginBottom = 3;
        label.style.paddingLeft = 0;
        label.pickingMode = PickingMode.Ignore;
        return label;
    }

    public static void Hide()
    {
        if (_container != null) _container.RemoveFromHierarchy();

        _container = null;
        _fill = null;
        _value = null;
        _deathNotice = null;
        _ammoBlock = null;
        _ammo = null;
        _magazine = null;
        _reloadTrack = null;
        _reloadFill = null;
        _crosshair = null;
        _crosshairTicks = null;
        _hitMarker = null;
        _hitTicks = null;
        _vignette = null;
        _arcElements.Clear();
        _hurts.Clear();

        _dead = false;
        _protectedUntil = 0f;
        _healthFraction = 1f;
        _hurtFlash = 0f;
        _reloadEnd = 0f;
        _hitBorn = -999f;
    }

    /// <summary>Plugin disable: removes the HUD, destroys its generated textures and resets its state.</summary>
    public static void Teardown()
    {
        Hide();

        if (_vignetteTexture != null) Object.Destroy(_vignetteTexture);
        if (_arcTexture != null) Object.Destroy(_arcTexture);
        _vignetteTexture = null;
        _arcTexture = null;
        _arcBaseline = 0;

        _armed = true;
        _killedBy = null;
        _respawnAt = 0f;
        _reloadStart = 0f;
        _hitKill = false;
        _killPendingUntil = 0f;
        _crosshairShown = false;
    }

    // ------------------------------------------------------------------ inputs

    public static void SetHealth(int health, float max, bool dead, float respawnIn)
    {
        Show();
        if (_fill == null) return;

        float fraction = max > 0f ? Mathf.Clamp01(health / max) : 0f;
        _fill.style.width = Length.Percent(fraction * 100f);
        _fill.style.backgroundColor = fraction > 0.6f ? HealthyColor : fraction > LowHealthFraction ? HurtColor : DyingColor;
        _value.text = health.ToString();

        _healthFraction = dead ? 1f : fraction;
        _dead = dead;
        _respawnAt = Time.time + respawnIn;
    }

    /// <summary>Who killed you and with what; a null killer means you killed yourself.</summary>
    public static void SetKiller(string killer, bool killerRed, string gunName)
    {
        if (killer == null)
        {
            _killedBy = "You died";
            return;
        }

        string colour = killerRed ? "#FF5A50" : "#55A0FF";
        string with = string.IsNullOrEmpty(gunName) ? "" : $" <size=16>with the {gunName}</size>";
        _killedBy = $"Killed by <color={colour}><b>{killer}</b></color>{with}";
    }

    /// <summary>Seconds of spawn protection you have left; shown under the crosshair while it lasts.</summary>
    public static void SetProtected(float seconds)
    {
        _protectedUntil = seconds > 0f ? Time.time + seconds : 0f;
    }

    /// <summary>
    /// Shows or hides the ammo readout. Gun mode is opt-in, and a player without a gun can
    /// still be shot, so health stays up either way.
    /// </summary>
    public static void SetArmed(bool armed)
    {
        _armed = armed;
        if (_ammoBlock != null) _ammoBlock.style.display = armed ? DisplayStyle.Flex : DisplayStyle.None;
        if (!armed) _reloadEnd = 0f;
    }

    public static void SetAmmo(int ammo, int magazine)
    {
        Show();
        if (_ammo == null) return;

        _ammo.text = ammo.ToString();
        _magazine.text = $"/ {magazine}";

        float fraction = magazine > 0 ? (float)ammo / magazine : 1f;
        _ammo.style.color = ammo <= 0 ? DyingColor : fraction <= 0.3f ? HurtColor : Color.white;
    }

    /// <summary>Starts the reload bar; a length of 0 or less clears it.</summary>
    public static void SetReload(float seconds)
    {
        Show();

        if (seconds <= 0f)
        {
            _reloadEnd = 0f;
            return;
        }

        _reloadStart = Time.time;
        _reloadEnd = Time.time + seconds;
    }

    public static bool Reloading => _reloadEnd > Time.time;

    private static Vector3 _crosshairPoint;
    private static float _crosshairRadius;
    private static bool _crosshairShown;

    /// <param name="point">Where a shot down the middle would land.</param>
    /// <param name="spreadRadius">Radius of the spread cone at that point, in metres.</param>
    public static void SetCrosshair(Vector3 point, float spreadRadius)
    {
        _crosshairPoint = point;
        _crosshairRadius = spreadRadius;
        _crosshairShown = true;
    }

    public static void HideCrosshair()
    {
        _crosshairShown = false;
    }

    /// <summary>One of your pellets hit a player at this point.</summary>
    public static void HitMarker(Vector3 point)
    {
        Show();
        float now = Time.time;

        // A kill marker still on screen is not downgraded by the next pellet.
        bool keepKill = _hitKill && now - _hitBorn < KillMarkerLife * 0.5f;
        bool becomesKill = !keepKill && now < _killPendingUntil;

        _hitPoint = point;
        if (keepKill) return;

        _hitBorn = now;
        _hitKill = becomesKill;
        if (becomesKill) _killPendingUntil = 0f;
    }

    /// <summary>
    /// You got a kill: the marker turns red and pops again. The server sends the kill the
    /// moment it happens but batches the shot that caused it, so the hit point usually
    /// arrives a moment after this; the kill waits briefly for it.
    /// </summary>
    public static void KillMarker()
    {
        Show();
        float now = Time.time;

        if (now - _hitBorn < 0.12f)
        {
            _hitBorn = now;
            _hitKill = true;
            return;
        }

        _killPendingUntil = now + 0.3f;
    }

    /// <summary>You were hit for this much from a shooter standing at <paramref name="source"/>.</summary>
    public static void Hurt(float damage, Vector3 source)
    {
        Show();

        float strength = Mathf.Clamp(damage / HurtFullDamage, 0.25f, 1f);
        _hurtFlash = Mathf.Max(_hurtFlash, strength);

        // Repeated hits from the same spot refresh one arc rather than stacking several.
        foreach (var hurt in _hurts)
        {
            if ((hurt.Source - source).sqrMagnitude > 4f) continue;

            hurt.Source = source;
            hurt.Strength = Mathf.Max(hurt.Strength * Mathf.Clamp01(1f - (Time.time - hurt.Born) / HurtArcLife), strength);
            hurt.Born = Time.time;
            return;
        }

        if (_hurts.Count >= MaxHurtArcs) _hurts.RemoveAt(0);
        _hurts.Add(new HurtArc
        {
            Source = source,
            Strength = strength,
            Born = Time.time,
        });
    }

    // ------------------------------------------------------------------ tick

    /// <summary>Called every frame by the gun runner.</summary>
    public static void Tick()
    {
        if (_container == null) return;

        var camera = Camera.main;
        float now = Time.time;

        TickCrosshair(camera);
        TickHitMarker(camera, now);
        TickHurt(camera, now);
        TickReload(now);

        if (_dead)
        {
            _deathNotice.style.display = DisplayStyle.Flex;
            _deathNotice.style.color = new Color(1f, 0.85f, 0.8f);
            _deathNotice.text = $"{_killedBy ?? "You were shot"}\nRespawning in {Mathf.Max(0f, _respawnAt - now):F1}";
        }
        else if (now < _protectedUntil)
        {
            _deathNotice.style.display = DisplayStyle.Flex;
            _deathNotice.style.color = SpawnShields.HudColor;
            _deathNotice.text = $"Spawn Protection {_protectedUntil - now:F1}";
        }
        else
        {
            _deathNotice.style.display = DisplayStyle.None;
        }
    }

    private static void TickCrosshair(Camera camera)
    {
        if (!_crosshairShown || _dead || camera == null || !ToPanel(camera, _crosshairPoint, out Vector2 centre))
        {
            _crosshair.style.display = DisplayStyle.None;
            return;
        }

        // The spread cone's radius as the camera sees it: project a point that far to the
        // side of the aim point and measure.
        float gap = CrosshairMinGap;
        if (_crosshairRadius > 0f && ToPanel(camera, _crosshairPoint + camera.transform.right * _crosshairRadius, out Vector2 edge))
            gap = Mathf.Clamp(Vector2.Distance(centre, edge), CrosshairMinGap, CrosshairMaxGap);

        _crosshair.style.display = DisplayStyle.Flex;
        _crosshair.style.left = centre.x;
        _crosshair.style.top = centre.y;
        _crosshair.style.opacity = Reloading ? 0.35f : 1f;

        const float length = CrosshairTickLength;
        const float width = CrosshairTickWidth;

        PlaceTick(_crosshairTicks[0], -width * 0.5f, -gap - length, width, length);
        PlaceTick(_crosshairTicks[1], -width * 0.5f, gap, width, length);
        PlaceTick(_crosshairTicks[2], -gap - length, -width * 0.5f, length, width);
        PlaceTick(_crosshairTicks[3], gap, -width * 0.5f, length, width);
    }

    private static void PlaceTick(VisualElement tick, float left, float top, float width, float height)
    {
        tick.style.left = left;
        tick.style.top = top;
        tick.style.width = width;
        tick.style.height = height;
    }

    private static void TickHitMarker(Camera camera, float now)
    {
        float life = _hitKill ? KillMarkerLife : HitMarkerLife;
        float age = now - _hitBorn;

        if (age >= life || camera == null || !ToPanel(camera, _hitPoint, out Vector2 point))
        {
            _hitMarker.style.display = DisplayStyle.None;
            return;
        }

        float t = age / life;
        float pop = _hitKill ? 1.5f : 1.15f;

        _hitMarker.style.display = DisplayStyle.Flex;
        _hitMarker.style.left = point.x;
        _hitMarker.style.top = point.y;
        _hitMarker.style.opacity = 1f - t * t;
        _hitMarker.style.scale = new Scale(Vector3.one * Mathf.Lerp(pop, 1f, Mathf.Clamp01(t * 3f)));

        float gap = Mathf.Lerp(5f, 9f, t);
        var color = _hitKill ? KillColor : Color.white;
        foreach (var tick in _hitTicks)
        {
            tick.style.top = -gap - HitTickLength;
            tick.style.backgroundColor = color;
        }
    }

    private static void TickHurt(Camera camera, float now)
    {
        _hurtFlash = Mathf.Max(0f, _hurtFlash - Time.deltaTime * HurtFlashDecay);

        // Low health keeps a faint pulse going under the hit flashes.
        float low = 0f;
        if (!_dead && _healthFraction < LowHealthFraction)
            low = (1f - _healthFraction / LowHealthFraction) * (0.18f + 0.06f * Mathf.Sin(now * 5f));

        _vignette.style.opacity = Mathf.Max(_hurtFlash * 0.55f, low);

        for (int i = _hurts.Count - 1; i >= 0; i--)
            if (now - _hurts[i].Born >= HurtArcLife) _hurts.RemoveAt(i);

        Vector3 forward = Vector3.forward;
        Vector3 eye = Vector3.zero;
        if (camera != null)
        {
            eye = camera.transform.position;
            forward = camera.transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f) forward = camera.transform.up;
        }

        for (int i = 0; i < _arcElements.Count; i++)
        {
            var (pivot, arc) = _arcElements[i];

            if (i >= _hurts.Count || camera == null || _dead)
            {
                pivot.style.display = DisplayStyle.None;
                continue;
            }

            var hurt = _hurts[i];
            Vector3 toSource = hurt.Source - eye;
            toSource.y = 0f;

            // Clockwise from straight up, matching how UI Toolkit rotates.
            float angle = toSource.sqrMagnitude > 0.0001f ? Vector3.SignedAngle(forward, toSource, Vector3.up) : 0f;
            float left = HurtArcLife - (now - hurt.Born);
            float alpha = Mathf.Clamp01(left / HurtArcFade) * Mathf.Lerp(0.6f, 0.95f, hurt.Strength);

            pivot.style.display = DisplayStyle.Flex;
            pivot.style.rotate = new Rotate(angle);
            pivot.style.opacity = alpha;
            pivot.style.scale = new Scale(new Vector3(Mathf.Lerp(0.85f, 1.15f, hurt.Strength), Mathf.Lerp(0.7f, 1.3f, hurt.Strength), 1f));
        }
    }

    private static void TickReload(float now)
    {
        if (_reloadEnd <= now)
        {
            _reloadTrack.style.display = DisplayStyle.None;
            return;
        }

        float duration = Mathf.Max(0.01f, _reloadEnd - _reloadStart);
        _reloadTrack.style.display = DisplayStyle.Flex;
        _reloadFill.style.width = Length.Percent(Mathf.Clamp01((now - _reloadStart) / duration) * 100f);
    }

    /// <summary>
    /// A world point in panel space, or false when it is behind the camera. ScreenToPanel
    /// wants a top-left origin; WorldToScreenPoint gives bottom-left (see ForgeUI.ToPanel).
    /// </summary>
    private static bool ToPanel(Camera camera, Vector3 world, out Vector2 panelPoint)
    {
        panelPoint = Vector2.zero;
        if (_container?.panel == null) return false;

        Vector3 screen = camera.WorldToScreenPoint(world);
        if (screen.z <= 0f) return false;

        panelPoint = RuntimePanelUtils.ScreenToPanel(_container.panel, new Vector2(screen.x, Screen.height - screen.y));
        return true;
    }

    // ------------------------------------------------------------------ textures

    /// <summary>Clear in the middle, ramping to solid red at the edge of the circle and beyond.</summary>
    private static Texture2D BuildVignetteTexture()
    {
        const int size = 128;
        var pixels = new Color32[size * size];

        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = (x + 0.5f) / size * 2f - 1f;
            float dy = (y + 0.5f) / size * 2f - 1f;
            float r = Mathf.Sqrt(dx * dx + dy * dy);
            float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.62f, 1f, r));
            pixels[y * size + x] = new Color32(205, 13, 13, (byte)(a * 255f));
        }

        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }

    /// <summary>
    /// A white crescent on a circle of <see cref="HurtArcRadius"/>: thickest in the middle,
    /// tapering to its ends. <paramref name="baseline"/> is the texture row the circle
    /// crosses at the middle, so the arc can be placed exactly on the radius.
    /// </summary>
    private static Texture2D BuildArcTexture(out int baseline)
    {
        const float radius = HurtArcRadius;
        const float half = 0.28f;
        const float thickness = 9f;

        float drop = radius * (1f - Mathf.Cos(half));
        baseline = Mathf.CeilToInt(drop) + 2;

        int width = Mathf.CeilToInt(2f * (radius + thickness) * Mathf.Sin(half)) + 4;
        int height = baseline + Mathf.CeilToInt(thickness) + 2;

        var pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            float px = x + 0.5f - width * 0.5f;
            float py = y + 0.5f - baseline + radius;

            float r = Mathf.Sqrt(px * px + py * py);
            float u = Mathf.Atan2(px, py) / half;

            float a = 0f;
            if (Mathf.Abs(u) <= 1f)
            {
                float w = thickness * (1f - 0.8f * u * u);
                float d = r - radius;
                a = Mathf.Clamp01(Mathf.Min(d, w - d) + 0.5f) * Mathf.Clamp01((1f - Mathf.Abs(u)) * 6f);
            }

            pixels[y * width + x] = new Color32(255, 255, 255, (byte)(a * 255f));
        }

        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }
}
