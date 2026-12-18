using UnityEngine;
using UnityEngine.Rendering;

namespace ToastersRinkCompanion.handlers.guns;

/// <summary>
/// Finds where your own gun is aimed and hands it to <see cref="GunHud"/>, which draws the
/// crosshair there in screen space with a gap sized to the spread at that distance.
///
/// The point is found with the same ray the server shoots (stick raycast origin, along the
/// aim, same layers, ignoring your own body and every stick), so it marks where the server
/// will actually hit, not where the barrel happens to point.
///
/// A red laser from the muzzle to the aim point is built but switched off with
/// <see cref="ShowLaser"/>; it is kept for a later laser sight attachment.
/// </summary>
public sealed class GunCrosshair
{
    private const bool ShowLaser = false;
    private const float LaserWidth = 0.004f;

    private readonly GameObject _root;
    private readonly LineRenderer _laser;
    private readonly Material _laserMaterial;

    private readonly RaycastHit[] _hits = new RaycastHit[32];
    private int _mask;

    public GunCrosshair(Transform parent, Shader unlitShader)
    {
        _root = new GameObject("GunCrosshair");
        _root.transform.SetParent(parent, false);

        _laserMaterial = new Material(unlitShader);
        if (_laserMaterial.HasProperty("_BaseColor")) _laserMaterial.SetColor("_BaseColor", new Color(1f, 0.2f, 0.15f));

        var go = new GameObject("Laser");
        go.transform.SetParent(_root.transform, false);

        _laser = go.AddComponent<LineRenderer>();
        _laser.sharedMaterial = _laserMaterial;
        _laser.useWorldSpace = true;
        _laser.shadowCastingMode = ShadowCastingMode.Off;
        _laser.receiveShadows = false;
        _laser.numCapVertices = 0;
        _laser.positionCount = 2;
        _laser.widthMultiplier = LaserWidth;

        _root.SetActive(false);
    }

    public void Hide()
    {
        if (_root.activeSelf) _root.SetActive(false);
        GunHud.HideCrosshair();
    }

    public void Destroy()
    {
        Object.Destroy(_root);
        Object.Destroy(_laserMaterial);
        GunHud.HideCrosshair();
    }

    /// <param name="origin">Where the server's shot ray starts: the stick raycast origin.</param>
    /// <param name="aim">Unit aim direction.</param>
    /// <param name="muzzle">Muzzle of the drawn gun, where the laser starts.</param>
    /// <param name="range">Gun range in metres.</param>
    /// <param name="spread">Gun spread cone half-angle in degrees.</param>
    /// <param name="self">Your own body, which the ray must pass through.</param>
    public void Show(Vector3 origin, Vector3 aim, Vector3 muzzle, float range, float spread, PlayerBody self)
    {
        Cast(origin, aim, range, self, out Vector3 point, out float distance);

        GunHud.SetCrosshair(point, distance * Mathf.Tan(spread * Mathf.Deg2Rad));

        if (!ShowLaser)
        {
            if (_root.activeSelf) _root.SetActive(false);
            return;
        }

        if (!_root.activeSelf) _root.SetActive(true);
        _laser.SetPosition(0, muzzle);
        _laser.SetPosition(1, point);
    }

    private bool Cast(Vector3 origin, Vector3 aim, float range, PlayerBody self, out Vector3 point, out float distance)
    {
        point = origin + aim * range;
        distance = range;

        int count = Physics.RaycastNonAlloc(origin, aim, _hits, range, Mask, QueryTriggerInteraction.Ignore);

        bool found = false;
        for (int i = 0; i < count; i++)
        {
            var h = _hits[i];
            if (h.distance >= distance) continue;

            var body = h.collider.GetComponentInParent<PlayerBody>();
            if (body != null && body == self) continue;
            if (h.collider.GetComponentInParent<Stick>() != null) continue;

            point = h.point;
            distance = h.distance;
            found = true;
        }

        return found;
    }

    /// <summary>Same layers Suite's Guns shoots against.</summary>
    private int Mask
    {
        get
        {
            if (_mask != 0) return _mask;

            int mask = 1 << 0;
            foreach (var name in new[]
                     {
                         "Puck",
                         "Player",
                         "Player Mesh",
                         "Ice",
                         "Boards",
                         "Goal Post",
                         "Goal Net",
                     })
            {
                int layer = LayerMask.NameToLayer(name);
                if (layer >= 0) mask |= 1 << layer;
            }

            _mask = mask;
            return _mask;
        }
    }
}
