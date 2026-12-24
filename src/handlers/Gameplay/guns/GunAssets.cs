using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace ToastersRinkCompanion.handlers.guns;

/// <summary>
/// Everything gun mode loads or generates once and shares: WAV clips from guns/audio,
/// casing models from guns/casings, procedural textures (muzzle star, flame plume, soft
/// puff, bullet hole) and the two transparent materials they are drawn with.
///
/// Sounds and casing models come from boxfps (assets/audio/SOURCES.md there lists them;
/// all CC0 or ckhawks' own). The textures are ports of boxfps's muzzle_flash.gd generators.
///
/// Transparency uses URP/Unlit with only <c>_SURFACE_TYPE_TRANSPARENT</c>, the keyword set
/// vanilla's "Puck Silhouette" material ships, so the variant survives build stripping.
/// Blend factors are plain properties, so the same variant does additive (One, One) for
/// flashes and alpha blending (SrcAlpha, OneMinusSrcAlpha) for holes and smoke.
/// </summary>
public static class GunAssets
{
    private const int StarVariants = 6;
    private const int FlashTextureSize = 64;

    private static readonly Dictionary<string, AudioClip> _clips = new();
    private static readonly HashSet<string> _missingClips = new();

    public class CasingModel
    {
        public Mesh Mesh;
        public Material[] Materials;

        /// <summary>Longest dimension of the source model, for scaling to a real length.</summary>
        public float SourceLength;
    }

    private static readonly Dictionary<string, CasingModel> _casings = new();
    private static readonly HashSet<string> _missingCasings = new();

    private static Texture2D[] _stars;
    private static Texture2D _plume;
    private static Texture2D _puff;
    private static Texture2D _hole;
    private static Texture2D _streak;

    public static string Folder => Path.Combine(PrefabHelper.PluginDataDirectory, "guns");

    /// <summary>
    /// Plugin disable: destroys every clip, casing mesh and material, and texture loaded or
    /// built here, and forgets them so a re-enable loads afresh. Run after the gun runner is
    /// gone, since its effects draw with these.
    /// </summary>
    public static void Teardown()
    {
        var clips = new HashSet<AudioClip>(_clips.Values);
        foreach (var set in _sets.Values)
        {
            if (set == null) continue;
            foreach (var layer in new[] { set.Fp, set.Tp, set.Tail })
                if (layer != null) clips.UnionWith(layer);
        }

        foreach (var clip in clips)
            if (clip != null) UnityEngine.Object.Destroy(clip);

        _clips.Clear();
        _missingClips.Clear();
        _sets.Clear();
        _lastPick.Clear();

        foreach (var casing in _casings.Values)
        {
            if (casing == null) continue;
            if (casing.Mesh != null) UnityEngine.Object.Destroy(casing.Mesh);
            if (casing.Materials == null) continue;
            foreach (var material in casing.Materials)
                if (material != null) UnityEngine.Object.Destroy(material);
        }

        _casings.Clear();
        _missingCasings.Clear();

        if (_stars != null)
            foreach (var star in _stars)
                if (star != null) UnityEngine.Object.Destroy(star);

        if (_plume != null) UnityEngine.Object.Destroy(_plume);
        if (_puff != null) UnityEngine.Object.Destroy(_puff);
        if (_hole != null) UnityEngine.Object.Destroy(_hole);
        if (_streak != null) UnityEngine.Object.Destroy(_streak);

        _stars = null;
        _plume = null;
        _puff = null;
        _hole = null;
        _streak = null;
    }

    // ------------------------------------------------------------------ audio

    public static AudioClip Clip(string file)
    {
        if (string.IsNullOrEmpty(file)) return null;
        if (_clips.TryGetValue(file, out var clip)) return clip;
        if (_missingClips.Contains(file)) return null;

        string path = Path.Combine(Folder, "audio", file);
        try
        {
            clip = LoadWav(path);
            _clips[file] = clip;
            return clip;
        }
        catch (Exception e)
        {
            Plugin.LogError($"GunAssets could not load {path}: {e.Message}");
            _missingClips.Add(file);
            return null;
        }
    }

    /// <summary>
    /// A boxfps gunsynth shot, split in layers: <see cref="Fp"/> is the shot as the shooter
    /// hears it, <see cref="Tp"/> as everyone else does, <see cref="Tail"/> the room
    /// answering. Each layer holds a few recorded variations to rotate through.
    /// </summary>
    public class SoundSet
    {
        public AudioClip[] Fp;
        public AudioClip[] Tp;
        public AudioClip[] Tail;
    }

    private static readonly Dictionary<string, SoundSet> _sets = new();
    private static readonly Dictionary<AudioClip[], int> _lastPick = new();

    /// <summary>Loads guns/audio/sets/&lt;name&gt;/{fp,tp,tail}/*.wav, or null when the folder is missing.</summary>
    public static SoundSet Set(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (_sets.TryGetValue(name, out var cached)) return cached;

        string folder = Path.Combine(Folder, "audio", "sets", name);
        SoundSet set = null;

        if (Directory.Exists(folder))
        {
            set = new SoundSet
            {
                Fp = LoadLayer(Path.Combine(folder, "fp")),
                Tp = LoadLayer(Path.Combine(folder, "tp")),
                Tail = LoadLayer(Path.Combine(folder, "tail")),
            };

            if (set.Fp.Length == 0 && set.Tp.Length == 0) set = null;
        }

        if (set == null) Plugin.LogError($"GunAssets: no sound set at {folder}; using the single shot sound.");

        _sets[name] = set;
        return set;
    }

    private static AudioClip[] LoadLayer(string folder)
    {
        if (!Directory.Exists(folder)) return new AudioClip[0];

        var clips = new List<AudioClip>();
        var files = Directory.GetFiles(folder, "*.wav");
        Array.Sort(files, StringComparer.Ordinal);

        foreach (var file in files)
        {
            try
            {
                clips.Add(LoadWav(file));
            }
            catch (Exception e)
            {
                Plugin.LogError($"GunAssets could not load {file}: {e.Message}");
            }
        }

        return clips.ToArray();
    }

    /// <summary>A random variation, never the same one twice in a row.</summary>
    public static AudioClip Pick(AudioClip[] clips)
    {
        if (clips == null || clips.Length == 0) return null;
        if (clips.Length == 1) return clips[0];

        _lastPick.TryGetValue(clips, out int last);
        int index = UnityEngine.Random.Range(0, clips.Length - 1);
        if (index >= last) index++;

        _lastPick[clips] = index;
        return clips[index];
    }

    /// <summary>
    /// 16-bit PCM WAV to a mono AudioClip. Stereo is mixed down: these play as 3D sounds,
    /// and Unity spatializes a mono source cleanly where a stereo one just spreads.
    /// </summary>
    private static AudioClip LoadWav(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length < 44 || bytes[0] != 'R' || bytes[1] != 'I' || bytes[2] != 'F' || bytes[3] != 'F')
            throw new InvalidDataException("not a RIFF file");

        int channels = 0;
        int sampleRate = 0;
        int bits = 0;
        int dataStart = -1;
        int dataLength = 0;

        int offset = 12;
        while (offset + 8 <= bytes.Length)
        {
            string id = System.Text.Encoding.ASCII.GetString(bytes, offset, 4);
            int size = BitConverter.ToInt32(bytes, offset + 4);
            int body = offset + 8;

            if (id == "fmt ")
            {
                int format = BitConverter.ToInt16(bytes, body);
                if (format != 1) throw new InvalidDataException($"unsupported WAV format {format}");
                channels = BitConverter.ToInt16(bytes, body + 2);
                sampleRate = BitConverter.ToInt32(bytes, body + 4);
                bits = BitConverter.ToInt16(bytes, body + 14);
            }
            else if (id == "data")
            {
                dataStart = body;
                dataLength = Math.Min(size, bytes.Length - body);
                break;
            }

            offset = body + size + (size & 1);
        }

        if (dataStart < 0 || channels <= 0 || bits != 16) throw new InvalidDataException("expected 16-bit PCM data");

        int frames = dataLength / (2 * channels);
        var samples = new float[frames];
        for (int f = 0; f < frames; f++)
        {
            float sum = 0f;
            for (int c = 0; c < channels; c++)
                sum += BitConverter.ToInt16(bytes, dataStart + (f * channels + c) * 2) / 32768f;
            samples[f] = sum / channels;
        }

        var clip = AudioClip.Create(Path.GetFileNameWithoutExtension(path), frames, 1, sampleRate, false);
        clip.SetData(samples, 0);
        return clip;
    }

    // ------------------------------------------------------------------ casings

    public static CasingModel Casing(string file, Shader litShader)
    {
        if (string.IsNullOrEmpty(file)) return null;
        if (_casings.TryGetValue(file, out var model)) return model;
        if (_missingCasings.Contains(file)) return null;

        string path = Path.Combine(Folder, "casings", file);
        try
        {
            var loaded = GlbLoader.Load(path, litShader);

            // Casings are single-part models, but merge whatever came out into one mesh
            // with a submesh per material, so each casing is one renderer.
            var filters = loaded.Root.GetComponentsInChildren<MeshFilter>(true);
            var combine = new CombineInstance[filters.Length];
            var materials = new Material[filters.Length];
            for (int i = 0; i < filters.Length; i++)
            {
                combine[i] = new CombineInstance { mesh = filters[i].sharedMesh, transform = Matrix4x4.identity };
                materials[i] = filters[i].GetComponent<MeshRenderer>().sharedMaterial;
            }

            var mesh = new Mesh { name = $"casing_{file}" };
            mesh.CombineMeshes(combine, false, false);

            // The per-material meshes were only needed for the combine.
            foreach (var part in combine)
                if (part.mesh != null) UnityEngine.Object.Destroy(part.mesh);

            // Centre it so it spins about its middle.
            var centre = loaded.Bounds.center;
            var vertices = mesh.vertices;
            for (int i = 0; i < vertices.Length; i++) vertices[i] -= centre;
            mesh.vertices = vertices;
            mesh.RecalculateBounds();

            var size = loaded.Bounds.size;
            model = new CasingModel
            {
                Mesh = mesh,
                Materials = materials,
                SourceLength = Mathf.Max(0.0001f, Mathf.Max(size.x, Mathf.Max(size.y, size.z))),
            };

            UnityEngine.Object.Destroy(loaded.Root);
            _casings[file] = model;
            return model;
        }
        catch (Exception e)
        {
            Plugin.LogError($"GunAssets could not load casing {path}: {e.Message}");
            _missingCasings.Add(file);
            return null;
        }
    }

    // ------------------------------------------------------------------ materials

    public static Material Additive(Shader unlit, Texture texture, Color tint)
    {
        var material = Transparent(unlit, texture, tint);
        material.SetFloat("_SrcBlend", (float)BlendMode.One);
        material.SetFloat("_DstBlend", (float)BlendMode.One);
        return material;
    }

    public static Material AlphaBlended(Shader unlit, Texture texture, Color tint)
    {
        var material = Transparent(unlit, texture, tint);
        material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        return material;
    }

    private static Material Transparent(Shader unlit, Texture texture, Color tint)
    {
        var material = new Material(unlit);
        material.shaderKeywords = Array.Empty<string>();
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.SetOverrideTag("RenderType", "Transparent");

        if (material.HasProperty("_Surface")) material.SetFloat("_Surface", 1f);
        if (material.HasProperty("_ZWrite")) material.SetFloat("_ZWrite", 0f);
        if (material.HasProperty("_Cull")) material.SetFloat("_Cull", (float)CullMode.Off);
        if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
        if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", texture);
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", tint);
        if (material.HasProperty("_Color")) material.SetColor("_Color", tint);

        material.renderQueue = (int)RenderQueue.Transparent;
        return material;
    }

    // ------------------------------------------------------------------ textures

    public static Texture2D Star(int variant)
    {
        if (_stars == null)
        {
            _stars = new Texture2D[StarVariants];
            for (int i = 0; i < StarVariants; i++) _stars[i] = BuildStar(i);
        }

        return _stars[((variant % StarVariants) + StarVariants) % StarVariants];
    }

    public static int StarCount => StarVariants;

    public static Texture2D Plume => _plume ??= BuildPlume();

    public static Texture2D Puff => _puff ??= BuildPuff();

    public static Texture2D Hole => _hole ??= BuildHole();

    public static Texture2D Streak => _streak ??= BuildStreak();

    /// <summary>A white-hot core with uneven soft lobes running out to orange.</summary>
    private static Texture2D BuildStar(int variant)
    {
        var rng = new System.Random(911 + variant * 7);
        int spikes = rng.Next(4, 7);
        var lengths = new float[spikes];
        float phase = (float)(rng.NextDouble() * Math.PI * 2);
        for (int i = 0; i < spikes; i++) lengths[i] = Mathf.Lerp(0.55f, 1f, (float)rng.NextDouble());

        int n = FlashTextureSize;
        var pixels = new Color[n * n];
        float half = n * 0.5f;

        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            var d = new Vector2(x - half, y - half) / half;
            float r = d.magnitude;
            float a = Mathf.Atan2(d.y, d.x) - phase;

            float spike = 0f;
            for (int i = 0; i < spikes; i++)
            {
                float centre = Mathf.PI * 2f * i / spikes;
                float off = Mathf.Abs(Mathf.DeltaAngle(a * Mathf.Rad2Deg, centre * Mathf.Rad2Deg) * Mathf.Deg2Rad);
                float lobe = Mathf.Exp(-off * off / (0.08f + 0.18f * r)) * Mathf.Exp(-Mathf.Pow(r / lengths[i], 2f) * 3f);
                spike = Mathf.Max(spike, lobe);
            }

            float core = Mathf.Exp(-r * r * 22f);
            float glow = Mathf.Exp(-r * r * 8f) * 0.22f;
            float alpha = Mathf.Clamp01(core + spike * 0.75f + glow) * (1f - Mathf.SmoothStep(0.8f, 1f, r));
            float heat = Mathf.Clamp01(core * 1.2f + spike * 0.25f);
            var color = Color.Lerp(new Color(1f, 0.55f, 0.18f), new Color(1f, 0.95f, 0.8f), heat);

            // Additive: premultiply so the clear parts add nothing.
            pixels[y * n + x] = new Color(color.r * alpha, color.g * alpha, color.b * alpha, alpha);
        }

        return Finish(n, n, pixels);
    }

    /// <summary>A flame tongue: narrow and bright at the muzzle end (v = 0), widening and cooling.</summary>
    private static Texture2D BuildPlume()
    {
        int w = FlashTextureSize / 2;
        int h = FlashTextureSize;
        var pixels = new Color[w * h];

        for (int y = 0; y < h; y++)
        {
            float along = (float)y / (h - 1);
            float spread = Mathf.Lerp(0.25f, 0.9f, Mathf.Sqrt(along));

            for (int x = 0; x < w; x++)
            {
                float across = Mathf.Abs((float)x / (w - 1) * 2f - 1f) / spread;
                float alpha = Mathf.Clamp01(Mathf.Exp(-across * across * 2.5f) * (1f - along * along) * 1.4f) * Mathf.SmoothStep(0f, 0.08f, along);
                var color = Color.Lerp(new Color(1f, 0.5f, 0.15f), new Color(1f, 0.92f, 0.75f), Mathf.Clamp01((1f - along) * (1f - across) * 1.5f));
                pixels[y * w + x] = new Color(color.r * alpha, color.g * alpha, color.b * alpha, alpha);
            }
        }

        return Finish(w, h, pixels);
    }

    /// <summary>Soft round puff for smoke and dust, white so a material tint colours it.</summary>
    private static Texture2D BuildPuff()
    {
        int n = 32;
        var pixels = new Color[n * n];
        float half = n * 0.5f;

        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float r = new Vector2(x - half + 0.5f, y - half + 0.5f).magnitude / half;
            float alpha = Mathf.Clamp01(1f - r);
            alpha *= alpha;
            pixels[y * n + x] = new Color(1f, 1f, 1f, alpha);
        }

        return Finish(n, n, pixels);
    }

    /// <summary>A bullet hole: dark ragged core, a scorched ring, fading out at the edge.</summary>
    private static Texture2D BuildHole()
    {
        int n = 64;
        var pixels = new Color[n * n];
        float half = n * 0.5f;
        var rng = new System.Random(4242);

        var wobble = new float[16];
        for (int i = 0; i < wobble.Length; i++) wobble[i] = 0.85f + (float)rng.NextDouble() * 0.3f;

        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            var d = new Vector2(x - half + 0.5f, y - half + 0.5f) / half;
            float angle = (Mathf.Atan2(d.y, d.x) / (Mathf.PI * 2f) + 0.5f) * wobble.Length;
            int i0 = (int)angle % wobble.Length;
            int i1 = (i0 + 1) % wobble.Length;
            float edge = Mathf.Lerp(wobble[i0], wobble[i1], angle - Mathf.Floor(angle));
            float r = d.magnitude / edge;

            float core = 1f - Mathf.SmoothStep(0.18f, 0.28f, r);
            float scorch = (1f - Mathf.SmoothStep(0.3f, 0.95f, r)) * 0.7f;
            float alpha = Mathf.Clamp01(Mathf.Max(core, scorch));
            float shade = Mathf.Lerp(0.16f, 0.02f, core);

            pixels[y * n + x] = new Color(shade, shade * 0.95f, shade * 0.9f, alpha);
        }

        return Finish(n, n, pixels);
    }

    /// <summary>Tracer streak: bright along the middle, soft across, hot at the head (u = 1).</summary>
    private static Texture2D BuildStreak()
    {
        int w = 64;
        int h = 8;
        var pixels = new Color[w * h];

        for (int y = 0; y < h; y++)
        {
            float across = Mathf.Abs((y + 0.5f) / h * 2f - 1f);
            for (int x = 0; x < w; x++)
            {
                float along = (float)x / (w - 1);
                float alpha = Mathf.Exp(-across * across * 6f) * Mathf.Pow(along, 1.5f);
                var color = Color.Lerp(new Color(1f, 0.55f, 0.2f), new Color(1f, 0.95f, 0.8f), along);
                pixels[y * w + x] = new Color(color.r * alpha, color.g * alpha, color.b * alpha, alpha);
            }
        }

        return Finish(w, h, pixels);
    }

    private static Texture2D Finish(int width, int height, Color[] pixels)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, true);
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.SetPixels(pixels);
        texture.Apply(true, true);
        return texture;
    }
}
