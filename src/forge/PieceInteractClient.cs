using PuckForge;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ToastersRinkCompanion.forge;

/// <summary>
/// Client half of interaction: watch the interact key and report presses.
///
/// Sends on the press edge only — an interaction is a discrete event, unlike the grab, which
/// is a held state the server has to track for as long as the button is down.
/// </summary>
public static class PieceInteractClient
{
    private static PieceInteractRunner runner;

    public static void Initialize()
    {
        if (runner != null) return;

        runner = new GameObject("PieceInteractRunner").AddComponent<PieceInteractRunner>();
        Object.DontDestroyOnLoad(runner.gameObject);
    }

    public static void Shutdown()
    {
        if (runner == null) return;
        Object.Destroy(runner.gameObject);
        runner = null;
    }

    public static void Send()
    {
        // Same rule as the grab: never speak first. On a server without the piece system this
        // would be an unhandled named message, logged as a warning on their side.
        if (!ForgeSession.Active) return;

        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsConnectedClient) return;

        var cmm = nm.CustomMessagingManager;
        if (cmm == null) return;

        using var writer = new FastBufferWriter(sizeof(byte), Allocator.Temp);
        writer.WriteValueSafe((byte)1);

        cmm.SendNamedMessage(PieceGrabMessages.Interact, NetworkManager.ServerClientId, writer, NetworkDelivery.Reliable);
    }
}

/// <summary>Polls the interact key.</summary>
public class PieceInteractRunner : MonoBehaviour
{
    private void Update()
    {
        if (!ForgeSession.Active) return;

        // Not while the player is typing. Polling a raw key catches every press, including
        // the E in a chat message.
        if (!ForgeInputGate.AcceptsGameplayInput) return;

        var keyboard = Keyboard.current;
        if (keyboard == null) return;

        // E is not among InputManager.RebindableInputActions, so it does not collide with a
        // game binding. It is also not rebindable here, which is fine for a prototype and
        // would not be for anything shipped.
        if (keyboard.eKey.wasPressedThisFrame)
            PieceInteractClient.Send();
    }
}
