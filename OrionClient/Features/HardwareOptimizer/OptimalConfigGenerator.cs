using OrionClient.Features.HardwareOptimizer.Models;

namespace OrionClient.Features.HardwareOptimizer
{
    public enum OptimizerPreset
    {
        Recommended,
        CompetitiveFps,
        Balanced,
        UltraLow,
        VisualQuality
    }

    public static class OptimalConfigGenerator
    {
        public static readonly string[] ManagedFlagKeys =
        {
            "DFIntTaskSchedulerTargetFps",
            "FFlagDebugGraphicsPreferD3D11",
            "DFFlagDebugRenderForceTechnologyVoxel",
            "FIntRenderShadowIntensity",
            "FFlagGlobalWindRendering",
            "FIntDebugForceMSAASamples",
            "FIntDebugTextureManagerSkipMips",
            "DFIntTextureQualityOverride",
            "DFFlagDisableDPIScale",
            "FFlagHandleAltEnterFullscreenManually",
            "FFlagDisablePostFx",
            "DFIntMaxFrameBufferSize"
        };

        public static Dictionary<string, object> Generate(HardwareInfo hw)
            => GeneratePreset(OptimizerPreset.Recommended, hw);

        public static Dictionary<string, object> GeneratePreset(OptimizerPreset preset, HardwareInfo? hw = null)
        {
            int refreshRate = Math.Max(60, hw?.MonitorRefreshRate ?? 60);

            if (preset == OptimizerPreset.Recommended && hw != null)
            {
                return hw.Tier switch
                {
                    HardwareTier.Low when hw.IsIntegratedGpu => GeneratePreset(OptimizerPreset.UltraLow, hw),
                    HardwareTier.Low => GeneratePreset(OptimizerPreset.CompetitiveFps, hw),
                    HardwareTier.Mid => GeneratePreset(OptimizerPreset.Balanced, hw),
                    HardwareTier.High => GenerateHighTier(refreshRate),
                    HardwareTier.Ultra => GeneratePreset(OptimizerPreset.VisualQuality, hw),
                    _ => GeneratePreset(OptimizerPreset.Balanced, hw)
                };
            }

            return preset switch
            {
                OptimizerPreset.CompetitiveFps => new Dictionary<string, object>
                {
                    ["DFIntTaskSchedulerTargetFps"] = Math.Max(144, refreshRate * 2),
                    ["FFlagDebugGraphicsPreferD3D11"] = true,
                    ["DFFlagDebugRenderForceTechnologyVoxel"] = true,
                    ["FIntRenderShadowIntensity"] = 0,
                    ["FFlagGlobalWindRendering"] = false,
                    ["FIntDebugForceMSAASamples"] = 0,
                    ["FIntDebugTextureManagerSkipMips"] = 2,
                    ["DFFlagDisableDPIScale"] = true,
                    ["FFlagHandleAltEnterFullscreenManually"] = false,
                    ["DFIntMaxFrameBufferSize"] = 4,
                },

                OptimizerPreset.Balanced => new Dictionary<string, object>
                {
                    ["DFIntTaskSchedulerTargetFps"] = refreshRate,
                    ["FFlagDebugGraphicsPreferD3D11"] = true,
                    ["DFFlagDebugRenderForceTechnologyVoxel"] = false,
                    ["FIntRenderShadowIntensity"] = 1,
                    ["FFlagGlobalWindRendering"] = true,
                    ["FIntDebugForceMSAASamples"] = 1,
                    ["FIntDebugTextureManagerSkipMips"] = 0,
                    ["DFFlagDisableDPIScale"] = true,
                    ["DFIntMaxFrameBufferSize"] = 4,
                },

                OptimizerPreset.UltraLow => new Dictionary<string, object>
                {
                    ["DFIntTaskSchedulerTargetFps"] = Math.Min(refreshRate, 60),
                    ["FFlagDebugGraphicsPreferD3D11"] = true,
                    ["DFFlagDebugRenderForceTechnologyVoxel"] = true,
                    ["FIntRenderShadowIntensity"] = 0,
                    ["FFlagGlobalWindRendering"] = false,
                    ["FFlagDisablePostFx"] = true,
                    ["FIntDebugForceMSAASamples"] = 0,
                    ["FIntDebugTextureManagerSkipMips"] = 3,
                    ["DFIntTextureQualityOverride"] = 0,
                    ["DFFlagDisableDPIScale"] = true,
                    ["DFIntMaxFrameBufferSize"] = 4,
                },

                OptimizerPreset.VisualQuality => new Dictionary<string, object>
                {
                    ["DFIntTaskSchedulerTargetFps"] = Math.Max(120, refreshRate),
                    ["FFlagDebugGraphicsPreferD3D11"] = true,
                    ["DFFlagDebugRenderForceTechnologyVoxel"] = false,
                    ["FIntRenderShadowIntensity"] = 1,
                    ["FFlagGlobalWindRendering"] = true,
                    ["FFlagDisablePostFx"] = false,
                    ["FIntDebugForceMSAASamples"] = 4,
                    ["FIntDebugTextureManagerSkipMips"] = 0,
                    ["DFIntMaxFrameBufferSize"] = 8,
                },

                _ => GenerateHighTier(refreshRate)
            };
        }

        private static Dictionary<string, object> GenerateHighTier(int refreshRate) => new()
        {
            ["DFIntTaskSchedulerTargetFps"] = Math.Max(120, refreshRate),
            ["FFlagDebugGraphicsPreferD3D11"] = true,
            ["FIntRenderShadowIntensity"] = 1,
            ["FIntDebugForceMSAASamples"] = 2,
            ["FFlagGlobalWindRendering"] = true,
            ["FIntDebugTextureManagerSkipMips"] = 0,
            ["DFFlagDebugRenderForceTechnologyVoxel"] = false,
            ["DFFlagDisableDPIScale"] = true,
            ["DFIntMaxFrameBufferSize"] = 4,
        };

        public static string GetDescription(HardwareTier tier) => tier switch
        {
            HardwareTier.Low => "Performance boost — voxel lighting, zero shadows & low frame buffer queue.",
            HardwareTier.Mid => "Balanced configuration — crisp visuals matched to monitor refresh rate.",
            HardwareTier.High => "High-refresh gaming — 2x MSAA, full shadows, minimal input buffer latency.",
            HardwareTier.Ultra => "Ultra quality — 4x MSAA, full textures and wind rendering enabled.",
            _ => "Balanced defaults for your system."
        };

        public static string GetPresetDescription(OptimizerPreset preset, HardwareTier detectedTier) => preset switch
        {
            OptimizerPreset.Recommended => $"Auto-matched ({detectedTier}): {GetDescription(detectedTier)}",
            OptimizerPreset.CompetitiveFps => "Competitive FPS: Voxel lighting, zero shadows, disabled DPI scale & 4-frame latency queue.",
            OptimizerPreset.Balanced => "Balanced: Native refresh FPS cap with light 1x MSAA, standard shadows & low frame queue.",
            OptimizerPreset.UltraLow => "Potato / Ultra-Low: Minimal GPU load with texture mip skip, disabled Post-FX & 60 FPS target.",
            OptimizerPreset.VisualQuality => "Visual Quality: Full Future/ShadowMap lighting fidelity, 4x MSAA and uncapped textures.",
            _ => GetDescription(detectedTier)
        };
    }
}
