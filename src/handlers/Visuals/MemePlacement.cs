using UnityEngine;

namespace ToastersRinkCompanion;

/// <summary>
/// Where the daily meme board stands. By default it is where it always was (x -22.4, facing +X, behind
/// the rink glass); a map can move it by carrying FEAT_meme (the board's foot) and FEAT_meme_facing (a
/// point in front of it) markers, as the hub hall does. Suite has the same rule (src/MemePlacement.cs), so
/// the board drawn here lines up with the like and dislike colliders it places.
/// </summary>
public static class MemePlacement
{
    public static readonly Vector3 DefaultAnchor = new Vector3(-22.4f, 0f, 0f);

    private static Vector3 _anchor = DefaultAnchor;
    private static Quaternion _turn = Quaternion.identity;

    /// <summary>Moves the board to a map's markers; null puts it back.</summary>
    public static void Set(Transform foot, Transform facing)
    {
        if (foot == null || facing == null)
        {
            _anchor = DefaultAnchor;
            _turn = Quaternion.identity;
            return;
        }
        Vector3 dir = facing.position - foot.position;
        dir.y = 0f;
        float yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
        _anchor = foot.position;
        // The default board faces +X, which is yaw 90.
        _turn = Quaternion.Euler(0f, yaw - 90f, 0f);
    }

    /// <summary>Stands the board somewhere else, facing this way.</summary>
    public static void SetAtBoards(Vector3 foot, Vector3 facing)
    {
        _anchor = foot;
        // The default board faces +X, which is yaw 90.
        _turn = Quaternion.Euler(0f, Mathf.Atan2(facing.x, facing.z) * Mathf.Rad2Deg - 90f, 0f);
    }

    /// <summary>A point given for the default placement, moved to the current one.</summary>
    public static Vector3 Map(Vector3 defaultPosition) => _anchor + _turn * (defaultPosition - DefaultAnchor);

    /// <summary>The extra rotation from the default placement to the current one.</summary>
    public static Quaternion Turn => _turn;
}
