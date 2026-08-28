using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

using PuckForge;

namespace ToastersRinkCompanion.forge;

/// <summary>
/// Client half of the grab mechanic. Does nothing but report middle mouse edges to the
/// server — no prediction, no local hold. The server decides what got grabbed, and the
/// piece's position arrives through the normal SynchronizedObject interpolation path, so
/// a carried piece is as smooth as a loose one.
///
/// Middle mouse is not one of InputManager.RebindableInputActions, so there is no game
/// action to hook. We poll the mouse directly.
/// </summary>
public static class PieceGrabClient
{
    private static PieceGrabInputRunner runner;

    /// <summary>
    /// True while the local player holds the grab button. Only ever reflects intent — the
    /// client is not told whether the grab actually found anything — but that is enough to
    /// stop outlining a piece that is already in hand.
    /// </summary>
    public static bool IsGrabbing { get; internal set; }

    public static void Initialize()
    {
        if (runner != null) return;

        runner = new GameObject("PieceGrabInputRunner").AddComponent<PieceGrabInputRunner>();
        Object.DontDestroyOnLoad(runner.gameObject);

        Plugin.Log("PieceGrabClient: watching middle mouse");
    }

    public static void Shutdown()
    {
        if (runner == null) return;
        Object.Destroy(runner.gameObject);
        runner = null;
    }

    /// <summary>Fire-and-forget one input byte at the server.</summary>
    public static void Send(byte state)
    {
        // Never speak first. On a server that does not run the piece system this would be
        // an unhandled named message, which the receiving server logs as a warning.
        if (!ForgeSession.Active) return;

        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsConnectedClient) return;

        var cmm = nm.CustomMessagingManager;
        if (cmm == null) return;

        using var writer = new FastBufferWriter(sizeof(byte), Allocator.Temp);
        writer.WriteValueSafe(state);

        cmm.SendNamedMessage(
            PieceGrabMessages.GrabInput,
            NetworkManager.ServerClientId,
            writer,
            NetworkDelivery.Reliable
        );
    }
}

/// <summary>Polls the mouse and sends only on the press and release edges.</summary>
public class PieceGrabInputRunner : MonoBehaviour
{
    private bool wasPressed;

    private void Update()
    {
        var mouse = Mouse.current;
        if (mouse == null) return;

        // Also released while a UI takes input, so opening chat mid-carry drops the piece
        // rather than leaving the server holding it indefinitely.
        if (!ForgeSession.Active || !ForgeInputGate.AcceptsGameplayInput)
        {
            if (wasPressed)
            {
                wasPressed = false;
                PieceGrabClient.IsGrabbing = false;
                PieceGrabClient.Send(PieceGrabMessages.Release);
            }
            return;
        }

        bool isPressed = mouse.middleButton.isPressed;
        if (isPressed == wasPressed) return;

        wasPressed = isPressed;
        PieceGrabClient.IsGrabbing = isPressed;
        PieceGrabClient.Send(isPressed ? PieceGrabMessages.Grab : PieceGrabMessages.Release);
    }

    private void OnDisable()
    {
        // Never leave the server thinking the button is still down.
        if (!wasPressed) return;
        wasPressed = false;
        PieceGrabClient.IsGrabbing = false;
        PieceGrabClient.Send(PieceGrabMessages.Release);
    }
}
