using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using Newtonsoft.Json;
using TMPro;
using ToastersRinkCompanion.collectibles;
using UnityEngine;
using UnityEngine.Networking;

namespace ToastersRinkCompanion.handlers;

public static class MemeDisplay
{
    private static GameObject _memeBoard;
    private static GameObject _memeQuad;
    private static Texture2D _currentTexture;
    private static int _currentMemeId;
    private static MemeDisplayPayload _currentPayload;
    private static bool _textureReady; // texture downloaded but board may not be shown
    private static TMP_Text _infoText; // submitter line
    private static TMP_Text _likeCountText;
    private static TMP_Text _dislikeCountText;

    // Meshes, materials and textures built for the current board, destroyed with it.
    private static readonly List<Mesh> _boardMeshes = new();
    private static readonly List<Material> _boardMaterials = new();
    private static readonly List<Texture2D> _boardTextures = new();

    // Press animation per vote button, keyed by reaction ("like" / "dislike")
    private static readonly Dictionary<string, MemeButtonPress> _buttonPresses = new();

    // In-flight download, and a counter that a teardown bumps so a download already
    // past its yield cannot build a board afterwards.
    private static Coroutine _loadCoroutine;
    private static int _generation;

    // The model: a monitor with a vote station either side, no stands. It is built, previewed
    // and exported by ToastersRinkModels/meme_board/build_meme_board.py, which also places the
    // anchor empties named below. Its origin is on the floor under the middle of the screen.
    private const string ModelFile = "meme_board.glb";
    private const string AnchorDisplay = "DisplayCenter";
    private const string AnchorChin = "ChinCenter";
    private const string AnchorLikeFace = "LikeFace";
    private const string AnchorDislikeFace = "DislikeFace";
    private const string AnchorLikeCount = "LikeCount";
    private const string AnchorDislikeCount = "DislikeCount";
    private const string PartLikeCap = "LikeCap";
    private const string PartDislikeCap = "DislikeCap";

    // How far a cap travels in when hit (model +Z is into the wall). It stands 0.05 proud of its ring.
    private const float PressDepth = 0.035f;

    // Height of the middle of the modeled display. Vertices above it move up when the display grows.
    private const float DisplayMidY = 4.2475f;

    // Behind the glass, outside the boards. The model faces model -Z; turning it -90 degrees
    // points that at the rink (+X) and puts the like station at +Z, where the server collider is.
    private static readonly Vector3 BoardPosition = new Vector3(-22.4f, 0f, 0f);
    private static readonly Quaternion BoardRotation = Quaternion.Euler(0f, -90f, 0f);

    /// <summary>
    /// Stands the board where <see cref="MemePlacement"/> says: the default spot, or a map's FEAT_meme
    /// markers (the hub hall). Called when the board is built and when a map moves it.
    /// </summary>
    public static void ApplyPlacement()
    {
        if (_memeBoard == null) return;
        _memeBoard.transform.SetPositionAndRotation(MemePlacement.Map(BoardPosition), MemePlacement.Turn * BoardRotation);
    }

    // The display as modeled, from the build script. Each meme resizes it: the image is fitted
    // inside MaxDisplay, and the monitor is reshaped around the result. Below the minimums a
    // meme gets dark bars instead of a smaller monitor.
    private const float ModelDisplayWidth = 6.0f;
    private const float ModelDisplayHeight = 3.375f;
    private const float MaxDisplayWidth = 6.0f; // wider would run into the vote stations
    private const float MaxDisplayHeight = 4.0f;
    private const float MinDisplayWidth = 3.6f;
    private const float MinDisplayHeight = 2.0f; // keeps a very wide meme from turning the monitor into a strip

    // Model parts that stretch with the display. Everything else (the vote stations) keeps its
    // modeled shape and place.
    private static readonly HashSet<string> WidensWithDisplay = new()
    {
        "Housing",
        "BackShell",
        "Display",
        "ChinPlate",
    };
    private static readonly HashSet<string> GrowsWithDisplay = new()
    {
        "Housing",
        "BackShell",
        "Display",
    };
    private const float ChinTextInset = 0.15f;
    private const float CountPanelWidth = 0.54f;
    private const float ButtonFaceRadius = 0.235f;
    private const float IconShare = 0.55f; // icon width as a share of the button face

    // Runtime pieces sit this far in front of the anchor (toward the rink, model -Z). Text sits
    // a little further out so it never fights the surface under it.
    private const float Lift = 0.002f;
    private const float TextLift = 0.01f;

    private static readonly Color AccentColor = new Color(1f, 0.74f, 0.22f);
    private static readonly Color MutedTextColor = new Color(0.62f, 0.65f, 0.7f);
    private static readonly Color LikeColor = new Color(0.16f, 0.62f, 0.33f);
    private static readonly Color DislikeColor = new Color(0.8f, 0.24f, 0.26f);

    // Text and the arena glass are both transparent, which Unity sorts by object distance, so
    // the glass could draw first and hide lines behind it. A lower sorting order draws our text
    // first every time, without touching the font material.
    private const int TextSortingOrder = -50;

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterHandler("meme_display", (sender, payloadJson) =>
        {
            if (!MessagingHandler.connectedToToastersRink) return;

            try
            {
                var payload = JsonConvert.DeserializeObject<MemeDisplayPayload>(payloadJson);
                if (payload == null || string.IsNullOrEmpty(payload.url))
                {
                    Plugin.LogError("meme_display: invalid payload");
                    return;
                }

                _currentPayload = payload;

                // If same meme already downloaded, just show/hide based on phase
                if (payload.id == _currentMemeId && _textureReady)
                {
                    ShowIfWarmup();
                    return;
                }

                _currentMemeId = payload.id;
                _textureReady = false;
                HideBoard(); // tear down old board so new texture gets displayed

                var monoBehaviourHook = GameSingleton<UIManager>.Instance;
                if (monoBehaviourHook == null)
                {
                    Plugin.LogError("meme_display: UIGameState.Instance is null");
                    return;
                }

                _loadCoroutine = monoBehaviourHook.StartCoroutine(LoadMemeTexture(payload, _generation));
            }
            catch (Exception e)
            {
                Plugin.LogError($"meme_display handler error: {e}");
            }
        });

        // A puck or stick hit a vote button: sent on contact, before (and whether or not) the
        // vote counts, so the button reacts at once.
        JsonMessageRouter.RegisterHandler("meme_button_press", (sender, payloadJson) =>
        {
            if (!MessagingHandler.connectedToToastersRink) return;

            try
            {
                var payload = JsonConvert.DeserializeObject<MemeButtonPressPayload>(payloadJson);
                if (payload?.reaction == null) return;
                if (_buttonPresses.TryGetValue(payload.reaction, out var press) && press != null) press.Press();
            }
            catch (Exception e)
            {
                Plugin.LogError($"meme_button_press handler error: {e}");
            }
        });

        JsonMessageRouter.RegisterHandler("meme_clear", (sender, payloadJson) =>
        {
            Cleanup();
        });

        JsonMessageRouter.RegisterHandler("meme_react_update", (sender, payloadJson) =>
        {
            if (!MessagingHandler.connectedToToastersRink) return;

            try
            {
                var payload = JsonConvert.DeserializeObject<MemeReactUpdatePayload>(payloadJson);
                if (payload == null) return;

                if (_currentPayload != null && payload.id == _currentPayload.id)
                {
                    _currentPayload.likes = payload.likes;
                    _currentPayload.dislikes = payload.dislikes;
                    UpdateCountLabels();
                }
            }
            catch (Exception e)
            {
                Plugin.LogError($"meme_react_update handler error: {e}");
            }
        });
    }

    /// <summary>
    /// Called from game state change patch. Shows board on warmup, hides otherwise.
    /// </summary>
    public static void OnGamePhaseChanged(GamePhase oldPhase, GamePhase newPhase)
    {
        if (newPhase == GamePhase.Warmup)
        {
            ShowIfWarmup();
        }
        else if (oldPhase == GamePhase.Warmup && newPhase != GamePhase.Warmup)
        {
            HideBoard();
        }
    }

    private static void ShowIfWarmup()
    {
        if (!_textureReady || _currentTexture == null) return;

        // Check if currently in warmup
        if (GlobalStateManager.GameState.Phase != GamePhase.Warmup) return;

        // Already showing
        if (_memeBoard != null) return;

        CreateBoard();
    }

    private static void HideBoard()
    {
        if (_memeBoard != null)
        {
            UnityEngine.Object.Destroy(_memeBoard);
            _memeBoard = null;
            _memeQuad = null;
        }

        foreach (var mesh in _boardMeshes)
            if (mesh != null) UnityEngine.Object.Destroy(mesh);
        _boardMeshes.Clear();

        foreach (var mat in _boardMaterials)
            if (mat != null) UnityEngine.Object.Destroy(mat);
        _boardMaterials.Clear();

        foreach (var tex in _boardTextures)
            if (tex != null) UnityEngine.Object.Destroy(tex);
        _boardTextures.Clear();

        _infoText = null;
        _likeCountText = null;
        _dislikeCountText = null;
        _buttonPresses.Clear();
    }

    private static IEnumerator LoadMemeTexture(MemeDisplayPayload payload, int generation)
    {
        Plugin.Log($"MemeDisplay: downloading meme #{payload.id} from {payload.url}");

        Texture2D downloadedTexture = null;

        using (UnityWebRequest request = UnityWebRequestTexture.GetTexture(payload.url))
        {
            yield return request.SendWebRequest();

            if (generation != _generation) yield break; // torn down while downloading

            if (request.result == UnityWebRequest.Result.ConnectionError ||
                request.result == UnityWebRequest.Result.ProtocolError)
            {
                Plugin.LogError($"MemeDisplay: download failed: {request.error}");
                yield break;
            }

            downloadedTexture = DownloadHandlerTexture.GetContent(request);
        }

        if (downloadedTexture == null)
        {
            Plugin.LogError("MemeDisplay: downloaded texture is null");
            yield break;
        }

        // Clean up old texture
        if (_currentTexture != null)
        {
            UnityEngine.Object.Destroy(_currentTexture);
        }

        _currentTexture = downloadedTexture;
        _textureReady = true;

        string submittedBy = !string.IsNullOrEmpty(payload.uploaded_by_name)
            ? payload.uploaded_by_name
            : payload.uploaded_by_steam_id;
        Plugin.Log($"MemeDisplay: meme #{payload.id} by {submittedBy} ready ({payload.likes} likes, {payload.dislikes} dislikes)");

        // Show immediately if we're in warmup
        ShowIfWarmup();
    }

    private static void CreateBoard()
    {
        // Clean up existing board first
        HideBoard();

        // Fit the meme, then size the display around it
        float fit = Mathf.Min(
            MaxDisplayWidth / _currentTexture.width,
            MaxDisplayHeight / _currentTexture.height);
        float imageWidth = _currentTexture.width * fit;
        float imageHeight = _currentTexture.height * fit;
        float displayWidth = Mathf.Max(imageWidth, MinDisplayWidth);
        float displayHeight = Mathf.Max(imageHeight, MinDisplayHeight);

        float widen = (displayWidth - ModelDisplayWidth) / 2f; // per side
        float grow = displayHeight - ModelDisplayHeight;

        string path = System.IO.Path.Combine(PrefabHelper.PluginDataDirectory, "meme", ModelFile);
        var litShader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        guns.GlbLoader.LoadedModel model;
        try
        {
            model = guns.GlbLoader.Load(path, litShader,
                deform: (node, p) => ReshapeMonitor(node, p, widen, grow),
                partNodes: new[] { PartLikeCap, PartDislikeCap });
        }
        catch (Exception e)
        {
            Plugin.LogError($"MemeDisplay: could not load {path}: {e.Message}");
            return;
        }

        _memeBoard = model.Root;
        _memeBoard.name = "DailyMemeBoard";
        ApplyPlacement();
        foreach (var filter in _memeBoard.GetComponentsInChildren<MeshFilter>(true))
            _boardMeshes.Add(filter.sharedMesh);
        foreach (var renderer in _memeBoard.GetComponentsInChildren<MeshRenderer>(true))
        {
            _boardMaterials.Add(renderer.sharedMaterial);

            // Count screens use the same unlit color as the button faces so the two match exactly
            // The loader merges meshes by material, so match on the glTF material name
            Color? screenColor = renderer.sharedMaterial != null ? renderer.sharedMaterial.name switch
            {
                "LikeScreen" => LikeColor,
                "DislikeScreen" => DislikeColor,
                _ => null,
            } : null;
            if (screenColor.HasValue && ScreenMaterial(screenColor.Value) is Material screenMat)
                renderer.sharedMaterial = screenMat;
        }
        _memeBoard.SetActive(true);

        Transform root = _memeBoard.transform;
        var anchors = model.Anchors;
        TMP_FontAsset font = ResolveFont();

        // The meme, filling the display
        if (anchors.TryGetValue(AnchorDisplay, out var display))
        {
            display.y += grow / 2f;
            var shader = Shader.Find("Unlit/Texture") ?? Shader.Find("UI/Default");
            if (shader != null)
            {
                var mat = new Material(shader);
                mat.mainTexture = _currentTexture;
                _boardMaterials.Add(mat);
                _memeQuad = CreateQuad(root, "MemeImage",
                    Lifted(display),
                    imageWidth, imageHeight,
                    mat);
            }
        }

        // Credits on the chin under the display
        if (anchors.TryGetValue(AnchorChin, out var chin))
        {
            float boxWidth = displayWidth / 2f - ChinTextInset;
            float leftX = chin.x - displayWidth / 2f + ChinTextInset + boxWidth / 2f;
            float rightX = chin.x + displayWidth / 2f - ChinTextInset - boxWidth / 2f;

            string submittedBy = _currentPayload?.uploaded_by_name;
            if (!string.IsNullOrEmpty(submittedBy))
            {
                _infoText = CreateText(root, font,
                    $"Submitted by <color=#FFFFFF><b><noparse>{submittedBy}</noparse></b></color>",
                    MutedTextColor,
                    TextLifted(new Vector3(leftX, chin.y, chin.z)),
                    boxWidth, 0.2f,
                    TextAlignmentOptions.MidlineLeft);
            }
            CreateText(root, font,
                $"Submit your own at <color=#{ColorUtility.ToHtmlStringRGB(AccentColor)}><b>puckstats.io/memes</b></color>",
                MutedTextColor,
                TextLifted(new Vector3(rightX, chin.y, chin.z)),
                boxWidth, 0.2f,
                TextAlignmentOptions.MidlineRight);
        }

        // Vote stations
        model.Parts.TryGetValue(PartLikeCap, out var likeCap);
        model.Parts.TryGetValue(PartDislikeCap, out var dislikeCap);
        _likeCountText = CreateVoteStation(root, font, anchors, AnchorLikeFace, AnchorLikeCount,
            "thumbs-up", LikeColor, _currentPayload?.likes ?? 0, likeCap, "like");
        _dislikeCountText = CreateVoteStation(root, font, anchors, AnchorDislikeFace, AnchorDislikeCount,
            "thumbs-down", DislikeColor, _currentPayload?.dislikes ?? 0, dislikeCap, "dislike");

        Plugin.Log($"MemeDisplay: board shown for meme #{_currentMemeId}");
    }

    /// <summary>
    /// Resize the monitor without stretching its corners, bezel or chin: the modeled parts are
    /// rounded boxes whose only vertices are near their edges, so moving every vertex right of
    /// center outward (and left of center the other way) widens the flat middle alone. The
    /// same goes upward for everything above the middle of the display, which leaves the chin
    /// where it is.
    /// </summary>
    private static Vector3 ReshapeMonitor(string node, Vector3 p, float widen, float grow)
    {
        if (node == null) return p;

        if (WidensWithDisplay.Contains(node))
            p.x += Mathf.Sign(p.x) * widen;

        if (GrowsWithDisplay.Contains(node) && p.y > DisplayMidY)
            p.y += grow;

        return p;
    }

    /// <summary>A model-space point nudged toward the rink so it sits on the surface in front of it.</summary>
    private static Vector3 Lifted(Vector3 anchor) => anchor + new Vector3(0f, 0f, -Lift);

    private static Vector3 TextLifted(Vector3 anchor) => anchor + new Vector3(0f, 0f, -TextLift);

    /// <summary>
    /// The lit face of one vote button, with its Lucide icon, and the count above it. The face
    /// rides on the button's cap, which presses in when the server reports a hit.
    /// Returns the count text.
    /// </summary>
    private static TMP_Text CreateVoteStation(Transform root, TMP_FontAsset font,
        Dictionary<string, Vector3> anchors, string faceAnchor, string countAnchor,
        string icon, Color color, int count, Transform cap, string reaction)
    {
        if (anchors.TryGetValue(faceAnchor, out var face))
        {
            var faceMat = ButtonFaceMaterial(color, icon);
            if (faceMat != null)
            {
                // Model-space anchor, made local to the cap when there is one
                Transform faceParent = cap != null ? cap : root;
                Vector3 facePos = Lifted(face) - (cap != null ? cap.localPosition : Vector3.zero);
                CreateDisc(faceParent, $"MemeButtonFace-{icon}", facePos, ButtonFaceRadius, faceMat);
            }
        }

        if (cap != null)
        {
            var press = cap.gameObject.AddComponent<MemeButtonPress>();
            press.Init(new Vector3(0f, 0f, PressDepth));
            _buttonPresses[reaction] = press;
        }

        if (!anchors.TryGetValue(countAnchor, out var countPos)) return null;

        // Straight onto the model's colored count screen. An unlit panel of our own here hid
        // the number in game, while text on the model's own surfaces (the chin) shows fine.
        return CreateText(root, font,
            count.ToString(),
            Color.white,
            TextLifted(countPos),
            CountPanelWidth - 0.06f, 0.26f,
            TextAlignmentOptions.Center,
            FontStyles.Bold);
    }

    /// <summary>
    /// The button's color with its icon painted on in white, as one opaque texture. Opaque on
    /// purpose: a separate transparent icon quad would be subject to the same sorting against
    /// the glass as the text, and Sprites/Default draws nothing on a mesh without vertex colors.
    /// </summary>
    private static Material ButtonFaceMaterial(Color color, string icon)
    {
        Texture2D iconTex = LoadIcon(icon);
        if (iconTex == null) return SolidMaterial(color);

        var shader = Shader.Find("Unlit/Texture") ?? Shader.Find("UI/Default");
        if (shader == null) return null;

        const int size = 256;
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float u = ((x + 0.5f) / size - 0.5f) / IconShare + 0.5f;
                float v = ((y + 0.5f) / size - 0.5f) / IconShare + 0.5f;
                float alpha = 0f;
                if (u >= 0f && u <= 1f && v >= 0f && v <= 1f)
                    alpha = iconTex.GetPixelBilinear(u, v).a;
                pixels[y * size + x] = Color.Lerp(color, Color.white, alpha);
            }
        }

        var faceTex = new Texture2D(size, size, TextureFormat.RGBA32, true);
        faceTex.SetPixels32(pixels);
        faceTex.Apply(true, false);
        faceTex.wrapMode = TextureWrapMode.Clamp;
        faceTex.filterMode = FilterMode.Trilinear;
        faceTex.anisoLevel = 4;
        _boardTextures.Add(faceTex);

        var mat = new Material(shader);
        mat.mainTexture = faceTex;
        _boardMaterials.Add(mat);
        return mat;
    }

    /// <summary>
    /// Lucide icons (ISC license, lucide.dev), rasterized white at 256px and embedded in the DLL.
    /// </summary>
    private static Texture2D LoadIcon(string name)
    {
        string resource = $"ToastersRinkCompanion.icons.{name}.png";
        using var stream = typeof(MemeDisplay).Assembly.GetManifestResourceStream(resource);
        if (stream == null)
        {
            Plugin.LogError($"MemeDisplay: missing embedded icon {resource}");
            return null;
        }

        using var buffer = new System.IO.MemoryStream();
        stream.CopyTo(buffer);

        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!tex.LoadImage(buffer.ToArray()))
        {
            UnityEngine.Object.Destroy(tex);
            Plugin.LogError($"MemeDisplay: could not decode icon {resource}");
            return null;
        }
        _boardTextures.Add(tex);
        return tex;
    }

    /// <summary>
    /// Borrow the font from the collectibles bundle's text prefab, the one TMP font the mod
    /// is known to ship. Not cached: the bundle unloads on plugin disable.
    /// </summary>
    private static TMP_FontAsset ResolveFont()
    {
        try
        {
            CollectiblePrefabs.InitializeTextPrefab();
            GameObject prefab = CollectiblePrefabs.billboardTextPrefab;
            if (prefab != null)
            {
                TMP_Text source = prefab.GetComponentInChildren<TMP_Text>(true);
                if (source != null && source.font != null) return source.font;
            }
        }
        catch (Exception e)
        {
            Plugin.LogError($"MemeDisplay: could not load the collectibles font: {e.Message}");
        }

        try
        {
            if (TMP_Settings.defaultFontAsset != null) return TMP_Settings.defaultFontAsset;
        }
        catch (Exception)
        {
            // No TMP settings in this build.
        }

        Plugin.LogError("MemeDisplay: no TMP font available, board text will be missing");
        return null;
    }

    /// <summary>Text facing model -Z, centered on localPos.</summary>
    private static TMP_Text CreateText(Transform parent, TMP_FontAsset font, string text, Color color,
        Vector3 localPos, float width, float height,
        TextAlignmentOptions alignment, FontStyles style = FontStyles.Normal)
    {
        if (font == null) return null;

        var go = new GameObject("MemeText");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;

        var tmp = go.AddComponent<TextMeshPro>();
        tmp.font = font;
        tmp.rectTransform.sizeDelta = new Vector2(width, height);
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Overflow;

        // Height decides the size; autosizing only steps in to keep long names inside the box.
        tmp.enableAutoSizing = true;
        tmp.fontSizeMin = 0.1f;
        tmp.fontSizeMax = height * 12f;

        tmp.alignment = alignment;
        tmp.fontStyle = style;
        tmp.color = color;
        tmp.text = text;

        var renderer = go.GetComponent<MeshRenderer>();
        if (renderer != null) renderer.sortingOrder = TextSortingOrder;
        return tmp;
    }

    /// <summary>A quad facing model -Z, centered on localPos.</summary>
    private static GameObject CreateQuad(Transform parent, string name, Vector3 localPos,
        float width, float height, Material mat)
    {
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        quad.name = name;
        quad.transform.SetParent(parent, false);
        quad.transform.localPosition = localPos;
        quad.transform.localScale = new Vector3(width, height, 1f);
        UnityEngine.Object.Destroy(quad.GetComponent<Collider>());
        if (mat != null) quad.GetComponent<MeshRenderer>().material = mat;
        return quad;
    }

    /// <summary>A flat disc facing model -Z, its texture mapped across the full square around it.</summary>
    private static void CreateDisc(Transform parent, string name, Vector3 localPos, float radius, Material mat)
    {
        const int segments = 64;
        var vertices = new Vector3[segments + 1];
        var uvs = new Vector2[segments + 1];
        var triangles = new int[segments * 3];

        vertices[0] = Vector3.zero;
        uvs[0] = new Vector2(0.5f, 0.5f);
        for (int i = 0; i < segments; i++)
        {
            float a = i * Mathf.PI * 2f / segments;
            float c = Mathf.Cos(a);
            float s = Mathf.Sin(a);
            vertices[i + 1] = new Vector3(c * radius, s * radius, 0f);
            uvs[i + 1] = new Vector2(0.5f + c * 0.5f, 0.5f + s * 0.5f);

            // Clockwise seen from -Z, so the face points at the viewer
            triangles[i * 3] = 0;
            triangles[i * 3 + 1] = (i + 1) % segments + 1;
            triangles[i * 3 + 2] = i + 1;
        }

        var mesh = new Mesh { name = name };
        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        _boardMeshes.Add(mesh);

        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
    }

    /// <summary>
    /// Flat unlit color, so the panel reads the same under any arena lighting. Unlit/Texture
    /// over a 1x1 texture, since it is the unlit shader known to be in the build.
    /// </summary>
    // URP's own unlit shader: flat color like the button faces, but the count text still draws over it
    // (text over the built-in Unlit/Texture shader disappears)
    private static Material ScreenMaterial(Color color)
    {
        var shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) return SolidMaterial(color);

        var mat = new Material(shader);
        mat.SetColor("_BaseColor", color);
        _boardMaterials.Add(mat);
        return mat;
    }

    private static Material SolidMaterial(Color color)
    {
        var shader = Shader.Find("Unlit/Texture") ?? Shader.Find("UI/Default");
        if (shader == null) return null;

        var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        tex.SetPixel(0, 0, color);
        tex.Apply();
        _boardTextures.Add(tex);

        var mat = new Material(shader);
        mat.mainTexture = tex;
        _boardMaterials.Add(mat);
        return mat;
    }

    private static void UpdateCountLabels()
    {
        if (_currentPayload == null) return;
        if (_likeCountText != null) _likeCountText.text = _currentPayload.likes.ToString();
        if (_dislikeCountText != null) _dislikeCountText.text = _currentPayload.dislikes.ToString();
    }

    private static void DestroyBoard()
    {
        HideBoard();

        if (_currentTexture != null)
        {
            UnityEngine.Object.Destroy(_currentTexture);
            _currentTexture = null;
        }
    }

    public static void Cleanup()
    {
        DestroyBoard();
        _currentMemeId = 0;
        _currentPayload = null;
        _textureReady = false;
    }

    /// <summary>
    /// Plugin disable: stop an in-flight download (the UIManager outlives us and would
    /// finish it), then drop the board, its materials and the texture.
    /// </summary>
    public static void Teardown()
    {
        _generation++;

        var hook = GameSingleton<UIManager>.Instance;
        if (_loadCoroutine != null && hook != null) hook.StopCoroutine(_loadCoroutine);
        _loadCoroutine = null;

        Cleanup();
    }

    /// <summary>
    /// Send a like or dislike reaction for the current meme.
    /// </summary>
    public static void SendReaction(string reaction)
    {
        if (_currentMemeId == 0) return;

        JsonMessageRouter.SendMessage(
            "meme_react",
            Unity.Netcode.NetworkManager.ServerClientId,
            new { reaction }
        );
    }

    // Harmony patch to hook game phase changes
    [HarmonyPatch(typeof(Level), "OnGameStateChanged")]
    public static class MemeDisplayGamePhaseChangedPatch
    {
        static void Postfix(GameStateChanged eventParams)
        {
            try
            {
                GamePhase newPhase = eventParams.NewGameState.Phase;
                GamePhase oldPhase = eventParams.OldGameState.Phase;

                if (oldPhase != newPhase)
                {
                    OnGamePhaseChanged(oldPhase, newPhase);
                }
            }
            catch (Exception e)
            {
                Plugin.LogError($"MemeDisplay phase change patch error: {e}");
            }
        }
    }

    // Payload classes
    public class MemeDisplayPayload
    {
        public int id;
        public string url;
        public string active_until;
        public string uploaded_by_steam_id;
        public string uploaded_by_name;
        public int likes;
        public int dislikes;
    }

    public class MemeButtonPressPayload
    {
        public string reaction;
    }

    public class MemeReactUpdatePayload
    {
        public int id;
        public int likes;
        public int dislikes;
    }
}

/// <summary>
/// Pushes a vote button's cap in and lets it spring back out, from its resting position.
/// </summary>
internal class MemeButtonPress : MonoBehaviour
{
    private const float InTime = 0.06f;
    private const float HoldTime = 0.05f;
    private const float OutTime = 0.3f;

    private Vector3 _rest;
    private Vector3 _travel;
    private float _elapsed = float.MaxValue;

    public void Init(Vector3 travel)
    {
        _rest = transform.localPosition;
        _travel = travel;
    }

    public void Press()
    {
        // A press while already in keeps it down rather than snapping back out first
        float depth = Mathf.Max(0f, Depth(_elapsed));
        _elapsed = depth >= 1f ? InTime : depth * InTime;
    }

    private void Update()
    {
        if (_elapsed > InTime + HoldTime + OutTime) return;
        _elapsed += Time.deltaTime;
        transform.localPosition = _rest + _travel * Depth(_elapsed);
    }

    /// <summary>0 at rest, 1 fully in.</summary>
    private static float Depth(float t)
    {
        if (t < InTime) return t / InTime;
        if (t < InTime + HoldTime) return 1f;
        float back = (t - InTime - HoldTime) / OutTime;
        if (back >= 1f) return 0f;
        // Ease out, slight overshoot past rest feels springy without being cartoonish
        return Mathf.Cos(back * Mathf.PI * 0.5f) * (1f - back) - Mathf.Sin(back * Mathf.PI) * 0.08f;
    }
}
