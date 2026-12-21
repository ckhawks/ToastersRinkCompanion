using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace ToastersRinkCompanion.net;

/// <summary>
/// Puck packs every synced object's position into shorts over a rink-sized box (X +/-25, Y +/-50,
/// Z +/-50 m) and clamps anything outside it, so a hub bigger than the rink would pin players to the
/// box edge on clients. These patches make the box follow the fields below, which stay at the game's
/// values unless the hub turns wide sync on (X and Z +/-100 m, 3 mm steps; Y unchanged).
///
/// Approach from PoncePuck/CompetitiveAdjustments (src/Net/SyncRangePatch.cs):
/// - Packing: transpile the SynchronizedObjectData constructor, replacing the two bounds that feed
///   each CompressFloatToShort whose result is stored into X, Y or Z (matched by field, not by value).
/// - Unpacking: do NOT patch SynchronizedObjectData.GetPosition. Harmony detours a value-type instance
///   method returning a Vector3 wrongly here: the result is written over the record and the call
///   returns (0,0,0). Instead the two client call sites (SynchronizedObjectClientReceiver.ReceiveReliable
///   and BufferObjects) are redirected to <see cref="ScaledPosition"/>. The other GetPosition callers
///   only compare two records for change detection, where a uniform scale doesn't matter.
///
/// Server and client must agree, so the hub tells Companion (hub_map carries wideSync) and Companion
/// picks the range before it connects. Suite's copy (src/gamemodes/hub/SyncRange.cs) must stay identical.
/// </summary>
public static class SyncRange
{
    public const float WideHalfXZ = 100f;

    public static float MinX = -25f;
    public static float MaxX = 25f;
    public static float MinY = -50f;
    public static float MaxY = 50f;
    public static float MinZ = -50f;
    public static float MaxZ = 50f;

    public static bool IsWide => MaxX > 25f;

    public static void SetWide(bool wide)
    {
        if (wide)
        {
            MinX = -WideHalfXZ;
            MaxX = WideHalfXZ;
            MinZ = -WideHalfXZ;
            MaxZ = WideHalfXZ;
        }
        else
        {
            MinX = -25f;
            MaxX = 25f;
            MinZ = -50f;
            MaxZ = 50f;
        }
    }

    /// <summary>The range-aware replacement for SynchronizedObjectData.GetPosition at the receiver's call sites.</summary>
    public static Vector3 ScaledPosition(ref SynchronizedObjectData d)
    {
        return new Vector3(
            NetworkUtils.DecompressShortToFloat(d.X, MinX, MaxX),
            NetworkUtils.DecompressShortToFloat(d.Y, MinY, MaxY),
            NetworkUtils.DecompressShortToFloat(d.Z, MinZ, MaxZ));
    }

    /// <summary>Packs and unpacks a far-off position, to check the patches; returns a log line.</summary>
    public static string SelfTest()
    {
        var probe = new Vector3(60f, 3f, -80f);
        var data = new SynchronizedObjectData(1, probe, Quaternion.identity, Vector3.zero, Vector3.zero);
        short x = data.X;
        short y = data.Y;
        short z = data.Z;
        Vector3 back = ScaledPosition(ref data);
        return $"SyncRange self-test (wide={IsWide}): packed {probe} -> X={x} Y={y} Z={z} -> unpacked {back}";
    }

    private static FieldInfo Bound(string axis, bool min)
    {
        return AccessTools.Field(typeof(SyncRange), (min ? "Min" : "Max") + axis);
    }

    [HarmonyPatch(typeof(SynchronizedObjectData), MethodType.Constructor, new[] { typeof(ulong), typeof(Vector3), typeof(Quaternion), typeof(Vector3), typeof(Vector3) })]
    public static class PackPatch
    {
        /// <summary>
        /// Per position axis the constructor reads: ldarg position; ldfld Vector3::x; ldc.r4 min;
        /// ldc.r4 max; call CompressFloatToShort; stfld SynchronizedObjectData::X. The two ldc.r4
        /// become loads of this class's bounds for that axis.
        /// </summary>
        [HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var codes = new List<CodeInstruction>(instructions);
            var compress = AccessTools.Method(typeof(NetworkUtils), nameof(NetworkUtils.CompressFloatToShort));
            int rewritten = 0;
            for (int i = 2; i < codes.Count - 1; i++)
            {
                if (codes[i].opcode != OpCodes.Call || !Equals(codes[i].operand, compress)) continue;
                if (codes[i + 1].opcode != OpCodes.Stfld) continue;
                if (!(codes[i + 1].operand is FieldInfo field) || field.DeclaringType != typeof(SynchronizedObjectData)) continue;
                if (field.Name != "X" && field.Name != "Y" && field.Name != "Z") continue;
                if (codes[i - 2].opcode != OpCodes.Ldc_R4 || codes[i - 1].opcode != OpCodes.Ldc_R4) continue;

                codes[i - 2] = new CodeInstruction(OpCodes.Ldsfld, Bound(field.Name, true)).MoveLabelsFrom(codes[i - 2]).MoveBlocksFrom(codes[i - 2]);
                codes[i - 1] = new CodeInstruction(OpCodes.Ldsfld, Bound(field.Name, false));
                rewritten++;
            }
            if (rewritten != 3)
                Plugin.LogError($"SyncRange: packing patch rewrote {rewritten} of 3 position axes; the hub's wide range will not work on this build.");
            return codes;
        }
    }

    [HarmonyPatch]
    public static class UnpackPatch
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
            var replacement = AccessTools.Method(typeof(SyncRange), nameof(ScaledPosition));
            int rewritten = 0;
            for (int i = 0; i < codes.Count; i++)
            {
                if ((codes[i].opcode != OpCodes.Call && codes[i].opcode != OpCodes.Callvirt) || !Equals(codes[i].operand, getPosition)) continue;
                codes[i] = new CodeInstruction(OpCodes.Call, replacement).MoveLabelsFrom(codes[i]).MoveBlocksFrom(codes[i]);
                rewritten++;
            }
            if (rewritten != 1)
                Plugin.LogError($"SyncRange: unpacking patch rewrote {rewritten} GetPosition call(s) in {original?.Name}, expected 1.");
            return codes;
        }
    }
}
