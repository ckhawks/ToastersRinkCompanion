using UnityEngine;

namespace ToastersRinkCompanion.collectibles;

public static class CollectibleMaterials
{
    private static Shader _urpLit;

    private static Shader UrpLit
    {
        get
        {
            if (_urpLit == null) _urpLit = Shader.Find("Universal Render Pipeline/Lit");
            return _urpLit;
        }
    }

    // Opaque materials get the game's URP/Lit shader. Transparent ones (the lightbulb and milk
    // glass, the goal net) keep the bundle's material as-is: reassigning the shader from script
    // drops their transparent surface setup and they render wrong.
    public static void Prepare(Material mat)
    {
        if (IsTransparent(mat)) return;
        mat.shader = UrpLit;
    }

    private static bool IsTransparent(Material mat)
    {
        return mat.HasProperty("_Surface") && mat.GetFloat("_Surface") >= 0.5f;
    }
}
