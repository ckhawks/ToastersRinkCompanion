using UnityEngine.Rendering.Universal;

// Vendored copy, namespaced so it cannot clash with another mod (Toaster DJ) carrying the same types.
namespace ToastersRinkCompanion.Volumetric;

/// <summary>
/// Render pass events for the volumetric fog. Matches the ones in the Universal Render Pipeline.
/// </summary>
public enum VolumetricFogRenderPassEvent
{
	BeforeRenderingTransparents = RenderPassEvent.BeforeRenderingTransparents,
	AfterRenderingTransparents = RenderPassEvent.AfterRenderingTransparents,
	BeforeRenderingPostProcessing = RenderPassEvent.BeforeRenderingPostProcessing
}