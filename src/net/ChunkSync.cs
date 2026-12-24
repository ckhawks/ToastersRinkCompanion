using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;

namespace ToastersRinkCompanion.net;

/// <summary>
/// Synced positions anywhere within about a kilometre, at the game's own precision.
///
/// Puck packs each synced position axis into a short over a rink-sized box (X +/-25, Y +/-50, Z +/-50 m)
/// and clamps anything outside it. Here the server splits the world into chunks (40 m on X, 80 m on Y
/// and Z), packs the position relative to its object's chunk, so the short always lands inside the
/// game's box at the game's step size, and adds the chunk to the record on the wire. The client adds
/// the chunk back. Chunk and short travel in the same record, so a lost or late packet leaves an object
/// stale, the same as vanilla, never a chunk away from where it should be.
///
/// Wire (b1692 bit-packed records, SynchronizedObjectRecordCodec):
/// - A chunked payload is marked by <see cref="ChunkedCountFlag"/> in its record count, so each packet
///   says for itself whether chunks follow. The client needs no mode and no setting: an unmarked
///   payload (any vanilla or non-chunk server) decodes exactly as before, at chunk 0.
/// - In a marked payload, every record that carries any position axis is followed by one bit (chunk is
///   non-zero) and, if set, 16 bits: X 6 bits, Y 4 bits, Z 6 bits, signed.
/// - The client keeps an axis's chunk only from a record that carried that axis and that the receiver
///   accepted (TryMergeReceivedData), so each short is always paired with the chunk it was packed in.
///
/// Server: chunking runs while <see cref="Enabled"/> (a hub hall, or the warehouse modifier). Marked payloads go only
/// to clients that said they can read them (<see cref="MarkCapable"/>); everyone else gets an unmarked
/// stream with far-off objects pinned to the edge of the game's box (<see cref="PinForVanilla"/>), as
/// vanilla does. The planner forces an axis to be sent whenever its chunk differs from the last one that player was sent, which covers
/// a client turning capable mid-session (it decoded everything at chunk 0 until then), objects at
/// rest, and a teleport by exactly a whole number of chunks (which leaves the short unchanged).
///
/// The game's LOD and culling distances use true world positions and are not affected.
///
/// Suite's copy (src/net/ChunkSync.cs) must stay identical apart from the namespace.
/// </summary>
public static class ChunkSync
{
    public const float ChunkX = 40f;
    public const float ChunkY = 80f;
    public const float ChunkZ = 80f;

    // An object keeps its chunk until its chunk-local position passes these. The game's box is
    // +/-25 on X and +/-50 on Y and Z, so this leaves a few metres of margin, and an object hovering
    // at a chunk edge does not flip chunks every tick.
    private const float KeepX = 22f;
    private const float KeepYZ = 44f;

    private const int MinCX = -32;
    private const int MaxCX = 31;
    private const int MinCY = -8;
    private const int MaxCY = 7;
    private const int MinCZ = -32;
    private const int MaxCZ = 31;

    /// <summary>Client to server: this client reads chunked payloads (Companion sends it in answer to hub_map and warehouse).</summary>
    public const string CapableMessageType = "sync_chunks_capable";

    /// <summary>Set in a payload's record count when its records carry chunks. Real counts are far below it.</summary>
    public const uint ChunkedCountFlag = 1u << 29;

    private const ushort MaskX = 0x003F;
    private const ushort MaskY = 0x03C0;
    private const ushort MaskZ = 0xFC00;

    private const int Ids = 65536;

    // ---------------------------------------------------------------- server

    /// <summary>Whether the server packs positions per chunk. Off unless something reaches past the rink-sized box.</summary>
    public static bool Enabled { get; private set; }

    // Each object's chunk, by its 16-bit network id (the record truncates the id the same way).
    private static readonly ushort[] _serverChunk = new ushort[Ids];

    private static readonly HashSet<ulong> _capable = new();

    // True while the game encodes for a client that reads chunks.
    private static bool _targetCapable;

    // True while the payload being encoded is marked, set from its record count.
    private static bool _writing;

    private sealed class SentChunk
    {
        public ushort Value;
    }

    // The chunk each player was last sent per axis, per object (the game keeps one send state per player per object).
    private static readonly ConditionalWeakTable<SynchronizedObjectSendState, SentChunk> _sent = new();

    private static bool _clampLogged;

    /// <summary>Turns chunking on or off for this server. Refuses to turn on if the self-test fails.</summary>
    public static void SetEnabled(bool on)
    {
        if (on && !SelfTestPassed)
        {
            Plugin.LogError("ChunkSync: self-test failed, positions stay in the game's rink-sized box.");
            on = false;
        }
        if (Enabled == on) return;
        Enabled = on;
        if (!on) Array.Clear(_serverChunk, 0, Ids);
        Plugin.Log($"ChunkSync: {(on ? "on" : "off")} ({_capable.Count} capable clients).");
    }

    /// <summary>A client said it reads chunked payloads.</summary>
    public static void MarkCapable(ulong clientId)
    {
        if (_capable.Add(clientId))
            Plugin.Log($"ChunkSync: client {clientId} reads chunks.");
    }

    public static void ForgetClient(ulong clientId) => _capable.Remove(clientId);

    private static int Rechunk(float world, int chunk, float size, float keep, int min, int max)
    {
        if (Mathf.Abs(world - chunk * size) <= keep) return chunk;
        int next = Mathf.FloorToInt(world / size + 0.5f);
        int clamped = Mathf.Clamp(next, min, max);
        if (clamped != next && !_clampLogged)
        {
            _clampLogged = true;
            Plugin.LogError($"ChunkSync: an object at {world:F0} m is past the chunk range; it will be pinned at the edge.");
        }
        return clamped;
    }

    private static ushort Pack(int cx, int cy, int cz)
    {
        return (ushort)((cx & 0x3F) | ((cy & 0x0F) << 6) | ((cz & 0x3F) << 10));
    }

    private static void Unpack(ushort w, out int cx, out int cy, out int cz)
    {
        cx = ((w & 0x3F) ^ 0x20) - 0x20;
        cy = (((w >> 6) & 0x0F) ^ 0x08) - 0x08;
        cz = (((w >> 10) & 0x3F) ^ 0x20) - 0x20;
    }

    /// <summary>The axes (position mask bits 1, 2, 4) on which two packed chunks differ.</summary>
    private static ushort DifferingAxes(ushort a, ushort b)
    {
        ushort axes = 0;
        if (((a ^ b) & MaskX) != 0) axes |= 1;
        if (((a ^ b) & MaskY) != 0) axes |= 2;
        if (((a ^ b) & MaskZ) != 0) axes |= 4;
        return axes;
    }

    /// <summary>`into` with the axes in `axes` (position mask bits) taken from `from`.</summary>
    private static ushort TakeAxes(ushort into, ushort from, int axes)
    {
        int keep = 0;
        if ((axes & 1) != 0) keep |= MaskX;
        if ((axes & 2) != 0) keep |= MaskY;
        if ((axes & 4) != 0) keep |= MaskZ;
        return (ushort)((into & ~keep) | (from & keep));
    }

    /// <summary>
    /// Called by the planner (transpiled into SendPlanner.PlanSend) with the change mask it worked out:
    /// adds every axis whose chunk differs from the last one sent to this player, and remembers what
    /// this send carries.
    /// </summary>
    public static ushort ForceAxes(ushort mask, SynchronizedObjectDecodedData current, SynchronizedObjectSendState state)
    {
        if (!_targetCapable || state == null) return mask;
        ushort now = _serverChunk[current.Data.NetworkObjectId];
        var sent = _sent.GetValue(state, _ => new SentChunk());
        mask |= DifferingAxes(now, sent.Value);
        sent.Value = TakeAxes(sent.Value, now, mask & 7);
        return mask;
    }

    /// <summary>
    /// Turns a chunk-local record back into a world position for a client that can't read chunks,
    /// clamped to the game's box. The encoder keeps the same array as its delta history, so the
    /// records later packets refer to are the pinned ones too.
    /// </summary>
    private static void PinForVanilla(ref SynchronizedObjectData record)
    {
        ushort chunk = _serverChunk[record.NetworkObjectId];
        if (chunk == 0) return;
        Unpack(chunk, out int cx, out int cy, out int cz);
        if (cx != 0 && (record.ChangeMask & 1) != 0) record.X = Pin(record.X, 25f, cx * ChunkX);
        if (cy != 0 && (record.ChangeMask & 2) != 0) record.Y = Pin(record.Y, 50f, cy * ChunkY);
        if (cz != 0 && (record.ChangeMask & 4) != 0) record.Z = Pin(record.Z, 50f, cz * ChunkZ);
    }

    private static short Pin(short local, float range, float offset)
    {
        float world = NetworkUtils.DecompressShortToFloat(local, -range, range) + offset;
        return NetworkUtils.CompressFloatToShort(Mathf.Clamp(world, -range, range), -range, range);
    }

    /// <summary>Called with the record count as the encoder writes it (transpiled into the encoder).</summary>
    public static uint MarkCount(uint count)
    {
        _writing = (Enabled && _targetCapable) || _selfTesting;
        return _writing ? count | ChunkedCountFlag : count;
    }

    /// <summary>Called at the end of each record the codec writes.</summary>
    public static void AfterWrite(ref BitWriter writer, in SynchronizedObjectData record)
    {
        if (!_writing || (record.ChangeMask & 7) == 0) return;
        ushort chunk = _serverChunk[record.NetworkObjectId];
        WriteBits(ref writer, chunk == 0 ? 0UL : 1UL, 1);
        if (chunk != 0) WriteBits(ref writer, chunk, 16);
    }

    // ---------------------------------------------------------------- client

    // The chunk read with each id's latest decoded record, waiting for the receiver to accept it.
    private static readonly ushort[] _staged = new ushort[Ids];

    // Each object's chunk per axis, paired with the shorts the receiver holds for it.
    private static readonly ushort[] _clientChunk = new ushort[Ids];

    // True while the payload being decoded is marked.
    private static bool _reading;

    /// <summary>Called with the record count the decoder just read (transpiled into the decoder).</summary>
    public static void TakeCount(ref uint count)
    {
        _reading = (count & ChunkedCountFlag) != 0;
        count &= ~ChunkedCountFlag;
    }

    /// <summary>Called with each record the codec reads, before it is returned.</summary>
    public static SynchronizedObjectData AfterRead(SynchronizedObjectData record, ref BitReader reader)
    {
        ushort chunk = 0;
        if (_reading && (record.ChangeMask & 7) != 0 && ReadBits(ref reader, 1) != 0)
            chunk = (ushort)ReadBits(ref reader, 16);
        _staged[record.NetworkObjectId] = chunk;
        return record;
    }

    /// <summary>The receiver's replacement for SynchronizedObjectData.GetPosition: the game's decode plus the chunk.</summary>
    public static Vector3 WorldPosition(ref SynchronizedObjectData d)
    {
        Unpack(_clientChunk[d.NetworkObjectId], out int cx, out int cy, out int cz);
        return new Vector3(
            NetworkUtils.DecompressShortToFloat(d.X, -25f, 25f) + cx * ChunkX,
            NetworkUtils.DecompressShortToFloat(d.Y, -50f, 50f) + cy * ChunkY,
            NetworkUtils.DecompressShortToFloat(d.Z, -50f, 50f) + cz * ChunkZ);
    }

    private static void Commit(SynchronizedObjectData record)
    {
        ushort id = record.NetworkObjectId;
        _clientChunk[id] = TakeAxes(_clientChunk[id], _staged[id], record.ChangeMask & 7);
    }

    // ---------------------------------------------------------------- bits

    private static void WriteBits(ref BitWriter writer, ulong value, int bits)
    {
        if (!writer.TryBeginWriteBits(bits))
            throw new OverflowException($"ChunkSync: failed to reserve {bits} bits");
        writer.WriteBits(value, (uint)bits);
    }

    private static ulong ReadBits(ref BitReader reader, int bits)
    {
        if (!reader.TryBeginReadBits((uint)bits))
            throw new OverflowException($"ChunkSync: failed to read {bits} bits");
        reader.ReadBits(out ulong value, (uint)bits);
        return value;
    }

    // ---------------------------------------------------------------- self-test

    private static bool _selfTesting;
    private static bool? _selfTestPassed;
    private static int _patchFailures;

    /// <summary>Whether the patches applied and a far-off record survives the game's own encoder and decoder. Cached.</summary>
    public static bool SelfTestPassed
    {
        get
        {
            if (_selfTestPassed == null)
            {
                string result = SelfTest();
                _selfTestPassed = result == null;
                if (result == null) Plugin.Log("ChunkSync self-test passed.");
                else Plugin.LogError("ChunkSync self-test failed: " + result);
            }
            return _selfTestPassed.Value;
        }
    }

    /// <summary>Encodes two records (one far off, one in the rink) and decodes them back. Null on success.</summary>
    private static string SelfTest()
    {
        if (_patchFailures > 0) return $"{_patchFailures} patch(es) did not apply";
        // The encode/decode round trip below covers the codec, count and constructor patches; these it can't reach.
        foreach (var (type, name) in new[]
        {
            (typeof(SynchronizedObjectClientReceiver), "ReceiveReliable"),
            (typeof(SynchronizedObjectClientReceiver), "BufferObjects"),
            (typeof(SynchronizedObjectClientReceiver), "TryMergeReceivedData"),
            (typeof(SynchronizedObjectSendPlanner), "PlanSend"),
            (typeof(SynchronizedObjectManager), "Server_SynchronizePlayer"),
            (typeof(SynchronizedObjectManager), nameof(SynchronizedObjectManager.Server_ForceSynchronizeClientId)),
        })
        {
            var method = AccessTools.Method(type, name);
            if (method == null || Harmony.GetPatchInfo(method) == null) return $"{type.Name}.{name} is not patched";
        }
        const ushort far = 65001;
        const ushort near = 65002;
        var farPos = new Vector3(613.37f, 141.2f, -1987.6f);
        var nearPos = new Vector3(3.1f, 1.2f, -4.3f);
        _selfTesting = true;
        try
        {
            var records = new[]
            {
                new SynchronizedObjectData(far, farPos, Quaternion.identity, Vector3.zero, Vector3.zero),
                new SynchronizedObjectData(near, nearPos, Quaternion.identity, Vector3.zero, Vector3.zero),
            };
            if (_serverChunk[far] == 0) return "the far record was not chunked (constructor patch)";

            SynchronizedObjectData[] back;
            using (var encoder = new SynchronizedObjectRecordEncoder())
            {
                var payload = encoder.EncodeWithoutReferences(records);
                if (!new SynchronizedObjectRecordDecoder().TryDecodeWithoutReferences(payload, out back))
                    return "the game's decoder rejected the payload";
            }
            if (back == null || back.Length != 2) return $"decoded {back?.Length ?? 0} records, expected 2";
            if (!_reading) return "the payload was not marked (encoder or decoder count patch)";

            Commit(back[0]);
            Commit(back[1]);
            Vector3 gotFar = WorldPosition(ref back[0]);
            Vector3 gotNear = WorldPosition(ref back[1]);
            if ((gotFar - farPos).magnitude > 0.005f || (gotNear - nearPos).magnitude > 0.005f)
                return $"round trip {farPos} -> {gotFar}, {nearPos} -> {gotNear}";

            var pinned = records[0];
            PinForVanilla(ref pinned);
            float pinnedX = NetworkUtils.DecompressShortToFloat(pinned.X, -25f, 25f);
            float pinnedZ = NetworkUtils.DecompressShortToFloat(pinned.Z, -50f, 50f);
            if (Mathf.Abs(pinnedX - 25f) > 0.005f || Mathf.Abs(pinnedZ + 50f) > 0.005f)
                return $"pinning {farPos} for vanilla gave x {pinnedX}, z {pinnedZ}";
            return null;
        }
        catch (Exception e)
        {
            return e.GetType().Name + ": " + e.Message;
        }
        finally
        {
            _selfTesting = false;
            _writing = false;
            _reading = false;
            _serverChunk[far] = 0;
            _serverChunk[near] = 0;
            _staged[far] = 0;
            _staged[near] = 0;
            _clientChunk[far] = 0;
            _clientChunk[near] = 0;
        }
    }

    private static void PatchFailed(string what)
    {
        _patchFailures++;
        Plugin.LogError($"ChunkSync: {what}; chunked positions will not work on this build.");
    }

    // ---------------------------------------------------------------- patches

    /// <summary>Server: packs each position relative to its object's chunk. Only SynchronizedObjectSnapshot.Capture calls this constructor.</summary>
    [HarmonyPatch(typeof(SynchronizedObjectData), MethodType.Constructor, new[] { typeof(ulong), typeof(Vector3), typeof(Quaternion), typeof(Vector3), typeof(Vector3) })]
    public static class ChunkPatch
    {
        [HarmonyPrefix]
        public static void Prefix(ulong networkObjectId, ref Vector3 position)
        {
            if (!Enabled && !_selfTesting) return;
            ushort id = (ushort)networkObjectId;
            Unpack(_serverChunk[id], out int cx, out int cy, out int cz);
            cx = Rechunk(position.x, cx, ChunkX, KeepX, MinCX, MaxCX);
            cy = Rechunk(position.y, cy, ChunkY, KeepYZ, MinCY, MaxCY);
            cz = Rechunk(position.z, cz, ChunkZ, KeepYZ, MinCZ, MaxCZ);
            _serverChunk[id] = Pack(cx, cy, cz);
            position.x -= cx * ChunkX;
            position.y -= cy * ChunkY;
            position.z -= cz * ChunkZ;
        }
    }

    /// <summary>Server: which client the per-player encode is for.</summary>
    [HarmonyPatch(typeof(SynchronizedObjectManager), "Server_SynchronizePlayer")]
    public static class SynchronizePlayerPatch
    {
        [HarmonyPrefix]
        public static void Prefix(SynchronizedPlayerState synchronizedPlayerState)
        {
            var player = synchronizedPlayerState?.Player;
            _targetCapable = player != null && _capable.Contains(player.OwnerClientId);
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception)
        {
            _targetCapable = false;
            return __exception;
        }
    }

    /// <summary>Server: the full resync the game sends a joining client.</summary>
    [HarmonyPatch(typeof(SynchronizedObjectManager), nameof(SynchronizedObjectManager.Server_ForceSynchronizeClientId))]
    public static class ForceSynchronizePatch
    {
        [HarmonyPrefix]
        public static void Prefix(ulong clientId)
        {
            _targetCapable = _capable.Contains(clientId);
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception)
        {
            _targetCapable = false;
            return __exception;
        }
    }

    /// <summary>Server: the change mask passes through <see cref="ForceAxes"/> before it is stored.</summary>
    [HarmonyPatch(typeof(SynchronizedObjectSendPlanner), "PlanSend")]
    public static class PlanSendPatch
    {
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            int done = 0;
            for (int i = 0; i < codes.Count && done == 0; i++)
            {
                if (!(codes[i].operand is MethodInfo m) || m.Name != "GetChangeMask" || m.DeclaringType != typeof(SynchronizedObjectDecodedData)) continue;
                // The ternary (full send ? 3071 : GetChangeMask) meets at the next stloc.
                for (int j = i + 1; j < codes.Count; j++)
                {
                    if (!codes[j].IsStloc()) continue;
                    var first = new CodeInstruction(OpCodes.Ldarg_1).MoveLabelsFrom(codes[j]);
                    codes.InsertRange(j, new[]
                    {
                        first,
                        new CodeInstruction(OpCodes.Ldarg_2),
                        new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(ChunkSync), nameof(ForceAxes))),
                    });
                    done++;
                    break;
                }
            }
            if (done != 1) PatchFailed("PlanSend has no change mask to hook");
            return codes;
        }
    }

    /// <summary>Server: pins far-off objects for a client that can't read chunks.</summary>
    [HarmonyPatch(typeof(SynchronizedObjectRecordEncoder), "Encode")]
    public static class EncodePinPatch
    {
        [HarmonyPrefix]
        public static void Prefix(SynchronizedObjectData[] records)
        {
            if (!Enabled || _targetCapable || _selfTesting) return;
            for (int i = 0; i < records.Length; i++) PinForVanilla(ref records[i]);
        }
    }

    /// <summary>Server: marks the payload in its record count.</summary>
    [HarmonyPatch(typeof(SynchronizedObjectRecordEncoder), "Encode")]
    public static class EncodeCountPatch
    {
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            int done = 0;
            for (int i = 0; i < codes.Count; i++)
            {
                if (codes[i].opcode != OpCodes.Call || !(codes[i].operand is MethodInfo m)) continue;
                if (m.DeclaringType != typeof(BytePacker) || m.Name != "WriteValueBitPacked") continue;
                var ps = m.GetParameters();
                if (ps.Length != 2 || ps[1].ParameterType != typeof(uint)) continue;
                codes.Insert(i, new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(ChunkSync), nameof(MarkCount))).MoveLabelsFrom(codes[i]));
                i++;
                done++;
            }
            if (done != 1) PatchFailed($"the encoder wrote {done} record counts, expected 1");
            return codes;
        }
    }

    /// <summary>Server: appends the chunk to each record.</summary>
    [HarmonyPatch(typeof(SynchronizedObjectRecordCodec), nameof(SynchronizedObjectRecordCodec.Write))]
    public static class WritePatch
    {
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            int done = 0;
            for (int i = 0; i < codes.Count; i++)
            {
                if (codes[i].opcode != OpCodes.Ret) continue;
                var first = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(codes[i]);
                codes.InsertRange(i, new[]
                {
                    first,
                    new CodeInstruction(OpCodes.Ldarg_1),
                    new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(ChunkSync), nameof(AfterWrite))),
                });
                i += 3;
                done++;
            }
            if (done == 0) PatchFailed("the record writer has no return");
            return codes;
        }
    }

    /// <summary>Client: reads whether the payload is marked from its record count, and strips the mark.</summary>
    [HarmonyPatch(typeof(SynchronizedObjectRecordDecoder), "TryRead")]
    public static class DecodeCountPatch
    {
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            int done = 0;
            for (int i = 1; i < codes.Count; i++)
            {
                if (codes[i].opcode != OpCodes.Call || !(codes[i].operand is MethodInfo m)) continue;
                if (m.DeclaringType != typeof(ByteUnpacker) || m.Name != "ReadValueBitPacked") continue;
                var ps = m.GetParameters();
                if (ps.Length != 2 || ps[1].ParameterType != typeof(uint).MakeByRefType()) continue;
                var load = codes[i - 1];
                if (load.opcode != OpCodes.Ldloca && load.opcode != OpCodes.Ldloca_S) continue;
                codes.InsertRange(i + 1, new[]
                {
                    new CodeInstruction(load.opcode, load.operand),
                    new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(ChunkSync), nameof(TakeCount))),
                });
                done++;
                break;
            }
            if (done != 1) PatchFailed("the decoder's record count was not found");
            return codes;
        }
    }

    /// <summary>Client: reads the chunk after each record.</summary>
    [HarmonyPatch(typeof(SynchronizedObjectRecordCodec), nameof(SynchronizedObjectRecordCodec.Read))]
    public static class ReadPatch
    {
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            int done = 0;
            for (int i = 0; i < codes.Count; i++)
            {
                if (codes[i].opcode != OpCodes.Ret) continue;
                // The record is on the stack; AfterRead takes it with the reader and hands it back.
                var first = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(codes[i]);
                codes.InsertRange(i, new[]
                {
                    first,
                    new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(ChunkSync), nameof(AfterRead))),
                });
                i += 2;
                done++;
            }
            if (done == 0) PatchFailed("the record reader has no return");
            return codes;
        }
    }

    /// <summary>Client: keeps the chunk of each axis the receiver accepted.</summary>
    [HarmonyPatch(typeof(SynchronizedObjectClientReceiver), "TryMergeReceivedData")]
    public static class CommitPatch
    {
        [HarmonyPostfix]
        public static void Postfix(bool __result, SynchronizedObjectData synchronizedObjectData)
        {
            if (__result) Commit(synchronizedObjectData);
        }
    }

    [HarmonyPatch(typeof(SynchronizedObjectClientReceiver), nameof(SynchronizedObjectClientReceiver.Dispose))]
    public static class ReceiverDisposePatch
    {
        [HarmonyPostfix]
        public static void Postfix()
        {
            Array.Clear(_staged, 0, Ids);
            Array.Clear(_clientChunk, 0, Ids);
        }
    }

    /// <summary>
    /// Client: the receiver's two GetPosition calls go to <see cref="WorldPosition"/>. Do NOT patch
    /// SynchronizedObjectData.GetPosition itself: Harmony detours a value-type instance method returning a
    /// Vector3 wrongly here (the result is written over the record and the call returns (0,0,0)). The
    /// other GetPosition callers compare two records for change detection, where the chunk doesn't matter.
    /// </summary>
    [HarmonyPatch]
    public static class PositionPatch
    {
        public static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(SynchronizedObjectClientReceiver), "ReceiveReliable");
            yield return AccessTools.Method(typeof(SynchronizedObjectClientReceiver), "BufferObjects");
        }

        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var codes = new List<CodeInstruction>(instructions);
            var getPosition = AccessTools.Method(typeof(SynchronizedObjectData), nameof(SynchronizedObjectData.GetPosition));
            var replacement = AccessTools.Method(typeof(ChunkSync), nameof(WorldPosition));
            int done = 0;
            for (int i = 0; i < codes.Count; i++)
            {
                if ((codes[i].opcode != OpCodes.Call && codes[i].opcode != OpCodes.Callvirt) || !Equals(codes[i].operand, getPosition)) continue;
                codes[i] = new CodeInstruction(OpCodes.Call, replacement).MoveLabelsFrom(codes[i]).MoveBlocksFrom(codes[i]);
                done++;
            }
            if (done != 1) PatchFailed($"{original?.Name} had {done} GetPosition calls, expected 1");
            return codes;
        }
    }
}
