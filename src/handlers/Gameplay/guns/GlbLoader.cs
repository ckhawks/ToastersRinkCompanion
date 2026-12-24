using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace ToastersRinkCompanion.handlers.guns;

/// <summary>
/// Minimal binary glTF (.glb) loader for the gun models. Loads straight from the Blender
/// exports, so adding a gun needs no Unity project or asset bundle build.
///
/// Supports what those exports use and nothing more: a node hierarchy with TRS
/// transforms, triangle primitives with POSITION / NORMAL / TEXCOORD_0, PBR material colours,
/// and base colour and emissive textures embedded in the file (PNG or JPEG). Skins, morph
/// targets, animations and sparse accessors are ignored.
///
/// Every primitive is baked into model space and merged into one mesh per material, so a
/// 60-part gun becomes a handful of draw calls. One named node (and its children) can be
/// kept apart as a movable part, such as the magazine, and named nodes can be left out.
///
/// glTF is right-handed and Unity left-handed. Negating Z converts between them and keeps
/// the Blender exporter's barrel direction (glTF -Z) pointing down Unity +Z, which is the
/// forward the gun holder aims.
/// </summary>
public static class GlbLoader
{
    private const uint GlbMagic = 0x46546C67;
    private const uint ChunkJson = 0x4E4F534A;
    private const uint ChunkBin = 0x004E4942;

    private const int ComponentFloat = 5126;
    private const int ComponentUShort = 5123;
    private const int ComponentUInt = 5125;
    private const int ComponentUByte = 5121;

    public class LoadedModel
    {
        /// <summary>Root object, inactive, normalized so the barrel points down +Z.</summary>
        public GameObject Root;

        /// <summary>Model-space bounds of every mesh, after the handedness flip.</summary>
        public Bounds Bounds;

        /// <summary>Model-space position of a node named "Muzzle", if the export has one.</summary>
        public Vector3? Muzzle;

        /// <summary>Model-space position of a node named "Ejection" or "EjectionPort", if any.</summary>
        public Vector3? Ejection;

        /// <summary>
        /// The split-off part, a child of <see cref="Root"/> named "Part" whose origin is the
        /// middle of its geometry. Null when no part node was asked for or found.
        /// </summary>
        public Transform Part;

        /// <summary>
        /// Every split-off part by node name, the one in <see cref="Part"/> included. Each is
        /// re-centred on its own geometry the same way.
        /// </summary>
        public Dictionary<string, Transform> Parts;

        /// <summary>
        /// Model-space position of every named node without a mesh (Blender empties), for
        /// models that mark where runtime pieces go.
        /// </summary>
        public Dictionary<string, Vector3> Anchors;

        /// <summary>
        /// Model-space origin of each split-off part's own node (its pivot in Blender), for parts that
        /// turn about a hinge rather than their middle.
        /// </summary>
        public Dictionary<string, Vector3> PartOrigins;
    }

    /// <summary>Merge groups: everything else is 0, and split-off part i is i + 1.</summary>
    private const int GroupMain = 0;

    private class Markers
    {
        public Vector3? Muzzle;
        public Vector3? Ejection;
        public readonly Dictionary<string, Vector3> Anchors = new();
        public readonly Dictionary<string, Vector3> PartOrigins = new();
    }

    private class Batch
    {
        public readonly List<Vector3> Positions = new();
        public readonly List<Vector3> Normals = new();
        public readonly List<Vector2> UVs = new();
        public readonly List<int> Indices = new();
    }

    /// <param name="partNode">Node to keep as its own movable child, or null.</param>
    /// <param name="partNodes">More nodes to keep as movable children, each on its own.</param>
    /// <param name="hiddenNodes">Nodes left out entirely, with their children.</param>
    /// <param name="deform">
    /// Optional per-vertex reshape, given the name of the node that owns the mesh and the vertex's
    /// model-space position, returning the new position. Runs before meshes are merged.
    /// </param>
    public static LoadedModel Load(string path, Shader shader, string partNode = null, ICollection<string> hiddenNodes = null,
        Func<string, Vector3, Vector3> deform = null, IList<string> partNodes = null)
    {
        byte[] bytes = File.ReadAllBytes(path);

        if (bytes.Length < 20 || BitConverter.ToUInt32(bytes, 0) != GlbMagic)
            throw new InvalidDataException($"{Path.GetFileName(path)} is not a .glb file");

        JObject json = null;
        int binOffset = -1;

        int offset = 12;
        while (offset + 8 <= bytes.Length)
        {
            int chunkLength = BitConverter.ToInt32(bytes, offset);
            uint chunkType = BitConverter.ToUInt32(bytes, offset + 4);
            int chunkStart = offset + 8;

            if (chunkType == ChunkJson) json = JObject.Parse(Encoding.UTF8.GetString(bytes, chunkStart, chunkLength));
            else if (chunkType == ChunkBin) binOffset = chunkStart;

            offset = chunkStart + chunkLength;
        }

        if (json == null || binOffset < 0)
            throw new InvalidDataException($"{Path.GetFileName(path)} has no JSON or BIN chunk");

        var nodes = (JArray)json["nodes"] ?? new JArray();
        var meshes = (JArray)json["meshes"] ?? new JArray();
        var materials = (JArray)json["materials"] ?? new JArray();

        var batches = new Dictionary<(int Group, int Material), Batch>();
        var markers = new Markers();
        var partNames = new List<string>();
        if (partNode != null) partNames.Add(partNode);
        if (partNodes != null) partNames.AddRange(partNodes);

        var walk = new Walk
        {
            PartNodes = partNames,
            Hidden = hiddenNodes,
            Deform = deform,
        };

        // Walk from the scene roots so parent transforms are composed in order.
        var parentOf = new Dictionary<int, int>();
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes[i]["children"] is JArray children)
                foreach (var child in children) parentOf[(int)child] = i;
        }

        for (int i = 0; i < nodes.Count; i++)
        {
            if (parentOf.ContainsKey(i)) continue;
            Visit(json, bytes, binOffset, nodes, meshes, i, Matrix4x4.identity, GroupMain, batches, markers, walk);
        }

        // Decoded once per file however many materials share an image.
        var textures = new Dictionary<int, Texture2D>();

        var root = new GameObject("GunModel");
        root.SetActive(false);

        bool hasBounds = false;
        var bounds = new Bounds();

        // Each part is re-centred on its own middle so it can be moved and turned about it.
        var parts = new Dictionary<string, Transform>();
        var partTransforms = new Dictionary<int, Transform>();
        var partCentres = new Dictionary<int, Vector3>();
        for (int p = 0; p < partNames.Count; p++)
        {
            int group = p + 1;
            if (!HasGroup(batches.Keys, group)) continue;

            bool first = true;
            var partBounds = new Bounds();
            foreach (var kvp in batches)
            {
                if (kvp.Key.Group != group) continue;
                foreach (var v in kvp.Value.Positions)
                {
                    if (first) partBounds = new Bounds(v, Vector3.zero);
                    else partBounds.Encapsulate(v);
                    first = false;
                }
            }

            var t = new GameObject(p == 0 && partNode != null ? "Part" : partNames[p]).transform;
            t.SetParent(root.transform, false);
            t.localPosition = partBounds.center;
            partTransforms[group] = t;
            partCentres[group] = partBounds.center;
            parts[partNames[p]] = t;
        }
        Transform part = partNode != null && partTransforms.TryGetValue(1, out var firstPart) ? firstPart : null;

        foreach (var kvp in batches)
        {
            var batch = kvp.Value;
            if (batch.Indices.Count == 0) continue;

            bool isPart = kvp.Key.Group != GroupMain;
            Vector3 partCentre = isPart ? partCentres[kvp.Key.Group] : Vector3.zero;
            if (isPart)
            {
                for (int i = 0; i < batch.Positions.Count; i++) batch.Positions[i] -= partCentre;
            }

            var mesh = new Mesh { name = $"gun_{(isPart ? "part" : "main")}_mat{kvp.Key.Material}" };
            if (batch.Positions.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(batch.Positions);
            mesh.SetNormals(batch.Normals);
            mesh.SetUVs(0, batch.UVs);
            mesh.SetTriangles(batch.Indices, 0);
            mesh.RecalculateBounds();

            var meshBounds = mesh.bounds;
            if (isPart) meshBounds.center += partCentre;

            if (!hasBounds)
            {
                bounds = meshBounds;
                hasBounds = true;
            }
            else
            {
                bounds.Encapsulate(meshBounds);
            }

            var piece = new GameObject(mesh.name);
            piece.transform.SetParent(isPart ? partTransforms[kvp.Key.Group] : root.transform, false);
            piece.AddComponent<MeshFilter>().sharedMesh = mesh;

            int material = kvp.Key.Material;
            var renderer = piece.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = BuildMaterial(shader, material >= 0 && material < materials.Count ? materials[material] : null,
                json, bytes, binOffset, textures);
            renderer.shadowCastingMode = ShadowCastingMode.On;
        }

        return new LoadedModel
        {
            Root = root,
            Bounds = bounds,
            Muzzle = markers.Muzzle,
            Ejection = markers.Ejection,
            Part = part,
            Parts = parts,
            Anchors = markers.Anchors,
            PartOrigins = markers.PartOrigins,
        };
    }

    private class Walk
    {
        public List<string> PartNodes;
        public ICollection<string> Hidden;
        public Func<string, Vector3, Vector3> Deform;
    }

    private static bool HasGroup(IEnumerable<(int Group, int Material)> keys, int group)
    {
        foreach (var key in keys)
            if (key.Group == group) return true;
        return false;
    }

    private static void Visit(JObject json, byte[] bytes, int binOffset, JArray nodes, JArray meshes, int index,
        Matrix4x4 parent, int group, Dictionary<(int Group, int Material), Batch> batches, Markers markers, Walk walk)
    {
        var node = nodes[index];
        Matrix4x4 world = parent * LocalMatrix(node);

        string name = (string)node["name"];
        if (name != null && walk.Hidden != null && walk.Hidden.Contains(name)) return;
        if (name != null)
        {
            int partIndex = walk.PartNodes.IndexOf(name);
            if (partIndex >= 0)
            {
                group = partIndex + 1;
                markers.PartOrigins[name] = world.MultiplyPoint3x4(Vector3.zero);
            }
        }

        if (name != null)
        {
            if (name.Equals("Muzzle", StringComparison.OrdinalIgnoreCase))
                markers.Muzzle = world.MultiplyPoint3x4(Vector3.zero);
            else if (name.Equals("Ejection", StringComparison.OrdinalIgnoreCase) || name.Equals("EjectionPort", StringComparison.OrdinalIgnoreCase))
                markers.Ejection = world.MultiplyPoint3x4(Vector3.zero);

            if (node["mesh"] == null) markers.Anchors[name] = world.MultiplyPoint3x4(Vector3.zero);
        }

        if (node["mesh"] != null)
        {
            var mesh = meshes[(int)node["mesh"]];
            foreach (var primitive in (JArray)mesh["primitives"])
                AddPrimitive(json, bytes, binOffset, primitive, world, group, batches, name, walk.Deform);
        }

        if (node["children"] is JArray children)
        {
            foreach (var child in children)
                Visit(json, bytes, binOffset, nodes, meshes, (int)child, world, group, batches, markers, walk);
        }
    }

    /// <summary>A node's local transform, already converted to Unity's handedness.</summary>
    private static Matrix4x4 LocalMatrix(JToken node)
    {
        if (node["matrix"] is JArray m && m.Count == 16)
        {
            // glTF matrices are column-major; flip Z by conjugating with S = diag(1,1,-1,1).
            var raw = new Matrix4x4();
            for (int col = 0; col < 4; col++)
            for (int row = 0; row < 4; row++)
                raw[row, col] = (float)m[col * 4 + row];

            var flip = Matrix4x4.Scale(new Vector3(1f, 1f, -1f));
            return flip * raw * flip;
        }

        Vector3 t = Vector3.zero;
        Quaternion r = Quaternion.identity;
        Vector3 s = Vector3.one;

        if (node["translation"] is JArray ta) t = new Vector3((float)ta[0], (float)ta[1], -(float)ta[2]);
        if (node["rotation"] is JArray ra) r = new Quaternion(-(float)ra[0], -(float)ra[1], (float)ra[2], (float)ra[3]);
        if (node["scale"] is JArray sa) s = new Vector3((float)sa[0], (float)sa[1], (float)sa[2]);

        return Matrix4x4.TRS(t, r, s);
    }

    private static void AddPrimitive(JObject json, byte[] bytes, int binOffset, JToken primitive, Matrix4x4 world,
        int group, Dictionary<(int Group, int Material), Batch> batches, string nodeName, Func<string, Vector3, Vector3> deform)
    {
        int mode = primitive["mode"] != null ? (int)primitive["mode"] : 4;
        if (mode != 4) return;

        var attributes = primitive["attributes"];
        if (attributes?["POSITION"] == null) return;

        int materialIndex = primitive["material"] != null ? (int)primitive["material"] : -1;
        if (!batches.TryGetValue((group, materialIndex), out var batch))
        {
            batch = new Batch();
            batches[(group, materialIndex)] = batch;
        }

        float[] positions = ReadFloats(json, bytes, binOffset, (int)attributes["POSITION"], 3);
        float[] normals = attributes["NORMAL"] != null ? ReadFloats(json, bytes, binOffset, (int)attributes["NORMAL"], 3) : null;
        float[] uvs = attributes["TEXCOORD_0"] != null ? ReadFloats(json, bytes, binOffset, (int)attributes["TEXCOORD_0"], 2) : null;

        int vertexCount = positions.Length / 3;
        int baseVertex = batch.Positions.Count;

        Matrix4x4 normalMatrix = world.inverse.transpose;

        for (int v = 0; v < vertexCount; v++)
        {
            var p = new Vector3(positions[v * 3], positions[v * 3 + 1], -positions[v * 3 + 2]);
            Vector3 position = world.MultiplyPoint3x4(p);
            if (deform != null) position = deform(nodeName, position);
            batch.Positions.Add(position);

            if (normals != null)
            {
                var n = new Vector3(normals[v * 3], normals[v * 3 + 1], -normals[v * 3 + 2]);
                batch.Normals.Add(normalMatrix.MultiplyVector(n).normalized);
            }
            else
            {
                batch.Normals.Add(Vector3.up);
            }

            // glTF puts V = 0 at the top of the image, Unity at the bottom.
            batch.UVs.Add(uvs != null ? new Vector2(uvs[v * 2], 1f - uvs[v * 2 + 1]) : Vector2.zero);
        }

        int[] indices;
        if (primitive["indices"] != null)
        {
            indices = ReadIndices(json, bytes, binOffset, (int)primitive["indices"]);
        }
        else
        {
            indices = new int[vertexCount];
            for (int i = 0; i < vertexCount; i++) indices[i] = i;
        }

        // Negating one axis mirrors the mesh, so winding has to be reversed to keep faces
        // pointing out. A node with a negative-determinant transform mirrors it back.
        bool reverse = world.determinant >= 0f;

        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            if (reverse)
            {
                batch.Indices.Add(baseVertex + indices[i]);
                batch.Indices.Add(baseVertex + indices[i + 2]);
                batch.Indices.Add(baseVertex + indices[i + 1]);
            }
            else
            {
                batch.Indices.Add(baseVertex + indices[i]);
                batch.Indices.Add(baseVertex + indices[i + 1]);
                batch.Indices.Add(baseVertex + indices[i + 2]);
            }
        }
    }

    private static float[] ReadFloats(JObject json, byte[] bytes, int binOffset, int accessorIndex, int components)
    {
        var accessor = json["accessors"][accessorIndex];
        if ((int)accessor["componentType"] != ComponentFloat)
            throw new InvalidDataException("Only float vertex attributes are supported");

        int count = (int)accessor["count"];
        var view = json["bufferViews"][(int)accessor["bufferView"]];

        int start = binOffset + ((int?)view["byteOffset"] ?? 0) + ((int?)accessor["byteOffset"] ?? 0);
        int stride = (int?)view["byteStride"] ?? components * 4;

        var result = new float[count * components];
        for (int i = 0; i < count; i++)
        {
            int at = start + i * stride;
            for (int c = 0; c < components; c++)
                result[i * components + c] = BitConverter.ToSingle(bytes, at + c * 4);
        }

        return result;
    }

    private static int[] ReadIndices(JObject json, byte[] bytes, int binOffset, int accessorIndex)
    {
        var accessor = json["accessors"][accessorIndex];
        int type = (int)accessor["componentType"];
        int count = (int)accessor["count"];
        var view = json["bufferViews"][(int)accessor["bufferView"]];

        int start = binOffset + ((int?)view["byteOffset"] ?? 0) + ((int?)accessor["byteOffset"] ?? 0);

        var result = new int[count];
        for (int i = 0; i < count; i++)
        {
            result[i] = type switch
            {
                ComponentUShort => BitConverter.ToUInt16(bytes, start + i * 2),
                ComponentUInt => (int)BitConverter.ToUInt32(bytes, start + i * 4),
                ComponentUByte => bytes[start + i],
                _ => throw new InvalidDataException($"Unsupported index component type {type}"),
            };
        }

        return result;
    }

    private static Material BuildMaterial(Shader shader, JToken source, JObject json, byte[] bytes, int binOffset,
        Dictionary<int, Texture2D> textures)
    {
        var material = new Material(shader);
        if ((string)source?["name"] is string name) material.name = name;

        Color color = new Color(0.25f, 0.25f, 0.25f, 1f);
        float metallic = 0f;
        float roughness = 0.6f;

        var pbr = source?["pbrMetallicRoughness"];
        if (pbr != null)
        {
            if (pbr["baseColorFactor"] is JArray c && c.Count >= 3)
            {
                // glTF colour factors are linear; Material.SetColor expects sRGB.
                color = new Color((float)c[0], (float)c[1], (float)c[2], 1f).gamma;
            }

            // A texture is multiplied by the factor, which glTF defaults to white.
            var baseMap = TextureFor(pbr["baseColorTexture"], json, bytes, binOffset, textures);
            if (baseMap != null)
            {
                if (pbr["baseColorFactor"] == null) color = Color.white;
                if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", baseMap);
                if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", baseMap);
            }

            if (pbr["metallicFactor"] != null) metallic = (float)pbr["metallicFactor"];
            if (pbr["roughnessFactor"] != null) roughness = (float)pbr["roughnessFactor"];
        }

        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        if (material.HasProperty("_Color")) material.SetColor("_Color", color);
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", metallic);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 1f - roughness);

        // Self-lit surfaces (screens, indicator panels). glTF factors are linear, like the base colour.
        if (source?["emissiveFactor"] is JArray e && e.Count >= 3 && material.HasProperty("_EmissionColor"))
        {
            float strength = (float?)source["extensions"]?["KHR_materials_emissive_strength"]?["emissiveStrength"] ?? 1f;
            var emission = new Color((float)e[0], (float)e[1], (float)e[2], 1f).gamma * strength;
            if (emission.maxColorComponent > 0f)
            {
                material.EnableKeyword("_EMISSION");
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                material.SetColor("_EmissionColor", emission);

                var emissionMap = TextureFor(source["emissiveTexture"], json, bytes, binOffset, textures);
                if (emissionMap != null && material.HasProperty("_EmissionMap")) material.SetTexture("_EmissionMap", emissionMap);
            }
        }

        return material;
    }

    /// <summary>The image a material's texture reference points at, decoded from the file's binary chunk. Null if there is none.</summary>
    private static Texture2D TextureFor(JToken textureInfo, JObject json, byte[] bytes, int binOffset, Dictionary<int, Texture2D> textures)
    {
        if (textureInfo?["index"] == null) return null;

        var texture = json["textures"]?[(int)textureInfo["index"]];
        if (texture?["source"] == null) return null;

        int imageIndex = (int)texture["source"];
        if (textures.TryGetValue(imageIndex, out var cached)) return cached;

        var image = json["images"]?[imageIndex];
        if (image?["bufferView"] == null) return null;

        var view = json["bufferViews"][(int)image["bufferView"]];
        int start = binOffset + ((int?)view["byteOffset"] ?? 0);
        int length = (int)view["byteLength"];
        var data = new byte[length];
        Buffer.BlockCopy(bytes, start, data, 0, length);

        var result = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = (string)image["name"] ?? $"glb_image{imageIndex}" };
        if (!result.LoadImage(data))
        {
            UnityEngine.Object.Destroy(result);
            result = null;
        }
        else
        {
            result.wrapMode = TextureWrapMode.Clamp;
            result.anisoLevel = 4;
        }

        textures[imageIndex] = result;
        return result;
    }
}
