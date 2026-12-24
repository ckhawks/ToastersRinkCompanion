using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion;

public static class UIPopup
{
    public class ImageNoticePayload
    {
        public ulong from;
        public string imageUrl;
        public string note;
    }

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterTypedHandler<ImageNoticePayload>("ImageNotice",
            (_, p) => Show(p.from, p.imageUrl, p.note));
    }

    // private static VisualElement prompt;

    // --- CURSOR MANAGEMENT ---
    // Static fields to store the cursor's state before we change it.
    private static bool _previousCursorVisible;
    private static CursorLockMode _previousCursorLockState;

    // Everything a popup owns, so Teardown can undo popups that are mid-download or still open.
    // The coroutines run on the game's UIManager, which outlives the plugin.
    private static MonoBehaviour _coroutineHost;
    private static readonly List<Coroutine> _loadCoroutines = new List<Coroutine>();
    private static readonly List<VisualElement> _openPopups = new List<VisualElement>();
    private static readonly HashSet<Object> _ownedAssets = new HashSet<Object>();
    
    /// <summary>
    /// Kicks off the process to download an image and show the popup.
    /// </summary>
    public static void Show(ulong fromClientId, string imageUrl, string note)
    {
        if (Application.isBatchMode)
            return;

        // The URL is server-supplied; only fetch over http/https so we don't hand
        // arbitrary schemes (file://, etc.) to UnityWebRequest.
        if (!System.Uri.TryCreate(imageUrl, System.UriKind.Absolute, out var uri) ||
            (uri.Scheme != System.Uri.UriSchemeHttp && uri.Scheme != System.Uri.UriSchemeHttps))
        {
            Plugin.LogError($"Refusing to show popup for non-http(s) image URL: '{imageUrl}'");
            return;
        }

        // We need a MonoBehaviour instance to start a coroutine.
        // The UIManager lives for the whole session.
        var monoBehaviourHook = GameSingleton<UIManager>.Instance;
        if (monoBehaviourHook == null)
        {
            Plugin.LogError("Cannot show popup, UIManager is null.");
            return;
        }

        // Start the coroutine on the MonoBehaviour instance.
        _coroutineHost = monoBehaviourHook;
        _loadCoroutines.Add(monoBehaviourHook.StartCoroutine(
            LoadAndShowPopupCoroutine(fromClientId, imageUrl, note)
        ));
    }
    
    /// <summary>
    /// Coroutine to download the image and then build/show the UI.
    /// </summary>
    private static IEnumerator LoadAndShowPopupCoroutine(
        ulong fromClientId,
        string imageUrl,
        string note
    )
    {
        Plugin.Log($"Starting download for: {imageUrl}");
        Texture2D downloadedTexture = null;

        // 1. DOWNLOAD THE IMAGE
        using (UnityWebRequest request = UnityWebRequestTexture.GetTexture(imageUrl))
        {
            yield return request.SendWebRequest();

            if (
                request.result == UnityWebRequest.Result.ConnectionError ||
                request.result == UnityWebRequest.Result.ProtocolError
            )
            {
                Plugin.LogError($"Image download failed: {request.error}");
                yield break; // Stop execution if the download fails
            }
            else
            {
                downloadedTexture = DownloadHandlerTexture.GetContent(request);
                if (downloadedTexture != null) _ownedAssets.Add(downloadedTexture);
            }
        }

        // --- At this point, the image is downloaded and in 'downloadedTexture' ---
        Plugin.Log("Download complete. Building UI...");

        // 2. BUILD THE UI (This is your original code, moved here)
        VisualElement wrapperContainer = new VisualElement();
        wrapperContainer.style.flexDirection = FlexDirection.Row;
        wrapperContainer.style.width =
            new StyleLength(new Length(100, LengthUnit.Percent));
        wrapperContainer.style.height = new StyleLength(new Length(100, LengthUnit.Percent));
        wrapperContainer.style.position = Position.Absolute;
        wrapperContainer.style.left = 0;
        wrapperContainer.style.top = 0;
        wrapperContainer.style.alignItems = Align.Center;
        wrapperContainer.style.justifyContent = Justify.Center;

        VisualElement container = new VisualElement();
        container.style.paddingBottom = 16;
        container.style.paddingTop = 16;
        container.style.paddingRight = 16;
        container.style.paddingLeft = 16;
        container.style.backgroundColor =
            new StyleColor(new Color(0.2f, 0.2f, 0.2f));
        container.style.display = DisplayStyle.Flex;
        container.style.flexDirection = FlexDirection.Column;
        container.style.maxWidth = 400;
        container.style.minWidth = 400;
        container.style.minHeight = 400;
        container.style.maxHeight = 400;
        wrapperContainer.Add(container);

        Label titleLabel = new Label();
        Player sendingPlayer = PlayerRegistry.GetPlayerByClientId(fromClientId);
        string senderName = sendingPlayer != null ? sendingPlayer.Username.ToString() : "the server";
        titleLabel.text = $"NOTICE from {senderName}";
        titleLabel.style.fontSize = 24;
        titleLabel.style.unityTextAlign = TextAnchor.MiddleLeft;
        titleLabel.style.color = Color.white;
        container.Add(titleLabel);

        // *** MODIFIED PART: Use the downloaded texture ***
        Image image = new Image();
        Sprite sprite = Sprite.Create(
            downloadedTexture,
            new Rect(0, 0, downloadedTexture.width, downloadedTexture.height),
            new Vector2(0.5f, 0.5f)
        );
        _ownedAssets.Add(sprite);
        image.sprite = sprite;
        image.scaleMode = ScaleMode.ScaleToFit;
        image.tintColor = Color.white; // no tint
        image.style.width = 300;
        image.style.height = 300;
        image.style.marginTop = 10;
        image.style.marginBottom = 10;
        container.Add(image);

        Label noteLabel = new Label();
        noteLabel.text = note; // Display the note, not the URL
        container.Add(noteLabel);

        Button closeButton = new Button();
        closeButton.text = "Agree";
        closeButton.style.backgroundColor =
            new StyleColor(new Color(0.25f, 0.25f, 0.25f));
        closeButton.style.unityTextAlign = TextAnchor.MiddleLeft;
        closeButton.style.width = 250;
        closeButton.style.minWidth = 250;
        closeButton.style.maxWidth = 250;
        closeButton.style.height = 50;
        closeButton.style.minHeight = 50;
        closeButton.style.maxHeight = 50;
        closeButton.style.paddingTop = 12;
        closeButton.style.paddingBottom = 12;
        closeButton.style.paddingLeft = 16;
        closeButton.style.paddingRight = 16;

        closeButton.RegisterCallback<MouseEnterEvent>(evt => {
            closeButton.style.backgroundColor = Color.white;
            closeButton.style.color = Color.black;
        });
        closeButton.RegisterCallback<MouseLeaveEvent>(evt => {
            closeButton.style.backgroundColor =
                new StyleColor(new Color(0.25f, 0.25f, 0.25f));
            closeButton.style.color = Color.white;
        });

        // *** MODIFIED PART: The click handler now needs to destroy the texture ***
        closeButton.RegisterCallback<ClickEvent>(evt => {
            // Pass both the container and the texture to the Hide method
            Hide(wrapperContainer, downloadedTexture);
            if (sprite != null)
            {
                _ownedAssets.Remove(sprite);
                Object.Destroy(sprite);
            }
        });
        container.Add(closeButton);

        // 3. ADD THE COMPLETED UI TO THE SCREEN
        VisualElement root = UiViews.Root;
        if (root == null)
        {
            Plugin.LogError($"UI root is null");
            yield break;
        }

        // --- CURSOR MANAGEMENT: SAVE AND SET ---
        // 1. Save the current state before changing it.
        _previousCursorVisible = UnityEngine.Cursor.visible;
        _previousCursorLockState = UnityEngine.Cursor.lockState;
        
        // 2. Set the cursor to be visible and unlocked for UI interaction.
        UnityEngine.Cursor.visible = true;
        UnityEngine.Cursor.lockState = CursorLockMode.None;
        
        root.Add(wrapperContainer);
        _openPopups.Add(wrapperContainer);
        Plugin.Log($"Popup is now visible.");
    }
    
    /// <summary>
    /// Hides the container and cleans up the downloaded texture to prevent memory leaks.
    /// </summary>
    public static void Hide(VisualElement container, Texture2D textureToDestroy)
    {
        if (container == null) return;
        _openPopups.Remove(container);

        container.style.display = DisplayStyle.None;
        container.RemoveFromHierarchy();
        
        // --- CURSOR MANAGEMENT: RESTORE ---
        // Restore the cursor to the state it was in before the popup appeared.
        UnityEngine.Cursor.visible = _previousCursorVisible;
        UnityEngine.Cursor.lockState = _previousCursorLockState;

        // IMPORTANT: Destroy the texture object to free up memory
        if (textureToDestroy != null)
        {
            _ownedAssets.Remove(textureToDestroy);
            Object.Destroy(textureToDestroy);
        }
    }

    /// <summary>
    /// Stop any popup still downloading, remove open popups, restore the cursor if a popup
    /// had taken it, and free the downloaded textures and sprites. Called on plugin disable.
    /// </summary>
    public static void Teardown()
    {
        if (_coroutineHost != null)
        {
            foreach (var coroutine in _loadCoroutines)
            {
                if (coroutine == null) continue;
                try { _coroutineHost.StopCoroutine(coroutine); }
                catch (System.Exception e) { Plugin.LogError($"UIPopup: failed to stop a download: {e.Message}"); }
            }
        }
        _loadCoroutines.Clear();
        _coroutineHost = null;

        if (_openPopups.Count > 0)
        {
            foreach (var popup in _openPopups)
                popup?.RemoveFromHierarchy();
            _openPopups.Clear();

            UnityEngine.Cursor.visible = _previousCursorVisible;
            UnityEngine.Cursor.lockState = _previousCursorLockState;
        }

        foreach (var asset in _ownedAssets)
        {
            if (asset != null) Object.Destroy(asset);
        }
        _ownedAssets.Clear();
    }
}