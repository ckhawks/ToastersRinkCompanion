using System;
using UnityEngine.Rendering;

// Vendored copy, namespaced so it cannot clash with another mod (Toaster DJ) carrying the same types.
namespace ToastersRinkCompanion.Volumetric;

/// <summary>
/// A volume parameter that holds a VolumetricFogRenderPassEvent value.
/// </summary>
[Serializable]
public sealed class VolumetricFogRenderPassEventParameter : VolumeParameter<VolumetricFogRenderPassEvent>
{
	/// <summary>
	/// Creates a new VolumetricFogRenderPassEventParameter instance.
	/// </summary>
	/// <param name="value"></param>
	/// <param name="overrideState"></param>
	public VolumetricFogRenderPassEventParameter(VolumetricFogRenderPassEvent value, bool overrideState = false) : base(value, overrideState)
	{
	}
}