using System;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

using PuckForge;

namespace ToastersRinkCompanion.forge;

/// <summary>
/// Free-fly camera, ported from ToasterForgeFly. Toggling on builds a private camera where
/// the game's one is, parks the game camera and its audio listener, and flies from there.
///
///   F9            toggle
///   WASD          move, Space / Left-Ctrl up-down, Left-Shift boost
///   Right-mouse   hold to look
///
/// F9 rather than F8: ToasterReskinLoader ships its own fly camera on F8, and two fly
/// cameras fighting over one key means both toggle at once — each parking the other's
/// camera and neither handing control back cleanly.
///
/// The placement preview cube from the original is gone: the ghost that other players see is
/// a real networked object now, and placement will want to select existing objects rather
/// than preview a new one.
///
/// Entering also tells the server, so it can give this player a ghost. The two halves are
/// one action from the player's side — leaving your body and becoming visible as something
/// else should not be two separate things to remember.
/// </summary>
public class ForgeFly : MonoBehaviour
{
    /// <summary>Client to server: 1 entering fly, 0 leaving.</summary>
    public const string StateMessage = ForgeProtocol.FlyStateMessage;

    public static ForgeFly Instance { get; private set; }

    public bool IsActive { get; private set; }

    /// <summary>Where the fly camera is, for the ghost to follow. Identity when not flying.</summary>
    public static bool TryGetPose(out Vector3 position, out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;

        if (Instance == null || !Instance.IsActive || Instance.flyCam == null) return false;

        position = Instance.flyCam.transform.position;
        rotation = Instance.flyCam.transform.rotation;
        return true;
    }

    private Camera flyCam;

    // Saved so control hands back cleanly.
    private BaseCamera gameCam;
    private bool prevCamEnabled;
    private bool prevAudioEnabled;
    private CursorLockMode prevLock;
    private bool prevCursorVisible;

    private float yaw;
    private float pitch;
    private int errorBudget = 20;

    /// <summary>
    /// Whether the local body was hidden before Forge showed it.
    ///
    /// PlayerBodyController hides your own mesh renderers whenever your PlayerCamera is
    /// enabled, so from a fly camera you are invisible to yourself — and cannot click what
    /// you cannot see. Forge shows the body so you can grab and drag yourself, then puts it
    /// back the way it was.
    /// </summary>
    private bool restoreBodyHidden;

    private const float MoveSpeed = 8f;
    private const float BoostMult = 4f;
    private const float LookSens = 0.12f;

    private void Awake() => Instance = this;

    private void OnDestroy()
    {
        if (IsActive) Exit();
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        try
        {
            if (IsActive && flyCam == null) { Exit(); return; }

            // Leaving the server, or losing it, must hand the cursor back. Without this a
            // disconnect while flying left the pointer hidden with nothing to restore it.
            if (IsActive && !IsConnected()) { Exit(); return; }

            // Re-shown every frame, not once on entry: a period change respawns the player,
            // and the NEW body arrives hidden because PlayerBodyController hides it whenever
            // your own camera is enabled. Re-applying is a handful of bool writes.
            if (IsActive) KeepOwnBodyShown();

            // A UI taking input MUTES the controls; it must not eject you from fly mode.
            // The scoreboard is an interactive view, so exiting here meant every glance at
            // the score dropped you back into your body.
            if (!ForgeInputGate.AcceptsGameplayInput) return;

            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.f9Key.wasPressedThisFrame)
                Toggle();

            if (!IsActive) return;

            HandleLook();
            HandleMove();
        }
        catch (Exception e)
        {
            if (errorBudget-- > 0) Plugin.LogError($"ForgeFly: {e.Message}");
            if (errorBudget <= 0) Exit();
        }
    }

    /// <summary>
    /// Put the camera in front of a point, far enough back to see all of it.
    ///
    /// The camera keeps its current heading and simply moves so the target sits ahead of it,
    /// rather than jumping to a canned angle. Being spun round as well as teleported is
    /// disorienting, and the heading you were already using is usually the one you wanted.
    ///
    /// yaw and pitch are re-derived, or the next mouse movement would snap the view straight
    /// back to wherever they had drifted to.
    /// </summary>
    public void FrameOn(Vector3 point, float radius)
    {
        if (!IsActive || flyCam == null) return;

        Transform t = flyCam.transform;

        Vector3 direction = t.forward;
        if (direction.sqrMagnitude < 0.01f) direction = Vector3.forward;

        float distance = Mathf.Clamp(radius * 3.5f, 3f, 60f);
        t.position = point - direction.normalized * distance;
        t.rotation = Quaternion.LookRotation(direction, Vector3.up);

        Vector3 euler = t.rotation.eulerAngles;
        pitch = euler.x > 180f ? euler.x - 360f : euler.x;
        yaw = euler.y;
    }

    /// <summary>Leave fly mode from the UI rather than the key.</summary>
    public void RequestExit()
    {
        if (IsActive) Exit();
    }

    private void Toggle()
    {
        if (IsActive) Exit();
        else Enter();
    }

    private void Enter()
    {
        if (!ForgeSession.Active)
        {
            Plugin.Log("ForgeFly: this server does not run the piece system");
            return;
        }

        // Advisory check, purely so the refusal is immediate and explained. The server
        // refuses the ghost and every edit regardless of what this thinks.
        if (!ForgeSession.MayForge)
        {
            Plugin.Log("Forge: you are not a Toaster's Rink admin on this server.");
            return;
        }

        gameCam = CameraManager.GetActiveCamera();
        Camera source = (gameCam != null && gameCam.UnityCamera != null) ? gameCam.UnityCamera : Camera.main;
        if (source == null)
        {
            Plugin.LogError("ForgeFly: no active camera to fly from");
            return;
        }

        var go = new GameObject("ForgeFlyCam");
        flyCam = go.AddComponent<Camera>();
        flyCam.CopyFrom(source);
        flyCam.depth = source.depth + 10f;
        go.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);

        Vector3 euler = go.transform.rotation.eulerAngles;
        pitch = euler.x > 180f ? euler.x - 360f : euler.x;
        yaw = euler.y;

        prevCamEnabled = source.enabled;
        source.enabled = false;

        if (gameCam != null && gameCam.AudioListener != null)
        {
            prevAudioEnabled = gameCam.AudioListener.enabled;
            gameCam.AudioListener.enabled = false;
        }

        prevLock = Cursor.lockState;
        prevCursorVisible = Cursor.visible;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;

        ShowOwnBody();

        IsActive = true;
        SendState(true);

        Plugin.Log("Fly mode ON (F9 to exit). WASD to move, hold right-mouse to look.");
    }

    private void Exit()
    {
        IsActive = false;
        RestoreOwnBody();

        if (flyCam != null)
        {
            Destroy(flyCam.gameObject);
            flyCam = null;
        }

        if (gameCam != null && gameCam.UnityCamera != null)
            gameCam.UnityCamera.enabled = prevCamEnabled;
        else if (Camera.main != null)
            Camera.main.enabled = true;

        if (gameCam != null && gameCam.AudioListener != null)
            gameCam.AudioListener.enabled = prevAudioEnabled;

        Cursor.lockState = prevLock;
        Cursor.visible = prevCursorVisible;
        gameCam = null;

        SendState(false);
        Plugin.Log("Fly mode OFF.");
    }

    private static bool IsConnected()
    {
        var nm = NetworkManager.Singleton;
        return ForgeSession.Active && nm != null && nm.IsConnectedClient;
    }

    /// <summary>Make the local body visible so it can be seen, selected and dragged.</summary>
    private void ShowOwnBody()
    {
        MeshRendererHider hider = LocalHider();
        if (hider == null) return;

        // Sample the current state rather than assuming hidden: a third-person camera leaves
        // the body visible, and re-hiding it on exit would be wrong there.
        restoreBodyHidden = IsHidden(hider);
        hider.ShowMeshRenderers();
    }

    /// <summary>Re-show without re-sampling, so the entry state stays the one we restore.</summary>
    private void KeepOwnBodyShown() => LocalHider()?.ShowMeshRenderers();

    private void RestoreOwnBody()
    {
        if (!restoreBodyHidden) return;
        restoreBodyHidden = false;

        MeshRendererHider hider = LocalHider();
        hider?.HideMeshRenderers();
    }

    private static MeshRendererHider LocalHider()
    {
        Player local = PlayerManager.Instance?.GetLocalPlayer();
        return local != null && local.PlayerBody != null ? local.PlayerBody.MeshRendererHider : null;
    }

    private static bool IsHidden(MeshRendererHider hider)
    {
        if (hider.meshRenderers == null) return false;

        foreach (MeshRenderer renderer in hider.meshRenderers)
        {
            if (renderer != null) return !renderer.enabled;
        }
        return false;
    }

    private void HandleLook()
    {
        var mouse = Mouse.current;
        if (mouse == null) return;

        if (mouse.rightButton.isPressed)
        {
            Vector2 delta = mouse.delta.ReadValue() * LookSens;
            yaw += delta.x;
            pitch = Mathf.Clamp(pitch - delta.y, -89f, 89f);
            flyCam.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
        else
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }

    private void HandleMove()
    {
        var keyboard = Keyboard.current;
        if (keyboard == null) return;

        Transform t = flyCam.transform;
        Vector3 direction = Vector3.zero;

        if (keyboard.wKey.isPressed) direction += t.forward;
        if (keyboard.sKey.isPressed) direction -= t.forward;
        if (keyboard.dKey.isPressed) direction += t.right;
        if (keyboard.aKey.isPressed) direction -= t.right;
        if (keyboard.spaceKey.isPressed) direction += Vector3.up;
        if (keyboard.leftCtrlKey.isPressed) direction -= Vector3.up;

        float speed = MoveSpeed * (keyboard.leftShiftKey.isPressed ? BoostMult : 1f);
        t.position += direction * (speed * Time.unscaledDeltaTime);
    }

    /// <summary>
    /// Tell the server we have entered or left fly mode, so it can give us a ghost. The
    /// server decides whether we actually get one — this only reports.
    /// </summary>
    private static void SendState(bool flying)
    {
        if (!ForgeSession.Active) return;

        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsConnectedClient) return;

        var cmm = nm.CustomMessagingManager;
        if (cmm == null) return;

        using var writer = new FastBufferWriter(sizeof(byte), Allocator.Temp);
        writer.WriteValueSafe((byte)(flying ? 1 : 0));

        cmm.SendNamedMessage(StateMessage, NetworkManager.ServerClientId, writer, NetworkDelivery.Reliable);
    }
}
