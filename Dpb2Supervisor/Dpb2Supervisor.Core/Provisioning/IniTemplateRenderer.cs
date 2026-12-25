using System.Text;
using System.Text.Json;
using Dpb2Supervisor.Core.Models;

namespace Dpb2Supervisor.Core.Provisioning;

/// <summary>
/// Single-source PoE2 <c>poe2_production_Config.ini</c> and DPB2 <c>GlobalSettings</c> override renderer.
/// Uses atomic temp-file + rename writes to prevent partial reads/corruption.
/// </summary>
public static class IniTemplateRenderer
{
    public static string Render(string presetName)
    {
        var (width, height, fgFps, bgFps, textureQuality, shadowType, lighting) = presetName switch
        {
            "Follower450p" => (800, 450, 30, 10, "Low", "Low", "Low"),
            "TradeMule450p" => (800, 450, 20, 5, "Low", "Low", "Low"),
            "Follower576p" => (1024, 576, 30, 15, "Low", "Low", "Low"),
            _ => (1280, 720, 30, 15, "Medium", "Low", "Low")
        };

        var sb = new StringBuilder();
        sb.AppendLine("[DISPLAY]");
        sb.AppendLine("renderer_type=Vulkan");
        sb.AppendLine($"resolution_width={width}");
        sb.AppendLine($"resolution_height={height}");
        sb.AppendLine("fullscreen=false");
        sb.AppendLine("borderless_windowed_fullscreen=false");
        sb.AppendLine($"framerate_limit={fgFps}");
        sb.AppendLine("framerate_limit_enabled=true");
        sb.AppendLine($"background_framerate_limit={bgFps}");
        sb.AppendLine("background_framerate_limit_enabled=true");
        sb.AppendLine("vsync=Off");
        sb.AppendLine($"texture_quality={textureQuality}");
        sb.AppendLine("texture_filtering=1");
        sb.AppendLine($"shadow_type={shadowType}");
        sb.AppendLine($"global_illumination_detail={lighting}");
        sb.AppendLine("upscale=NIS");
        sb.AppendLine("screenspace_effects=0");
        sb.AppendLine("bloom_strength=0.25");
        sb.AppendLine("dynamic_resolution_fps=30");
        sb.AppendLine("dynamic_resolution_enabled=true");
        sb.AppendLine();
        sb.AppendLine("[SOUND]");
        sb.AppendLine("master_volume2=0");
        sb.AppendLine("mute_in_background=true");
        sb.AppendLine("channel_count=low");
        return sb.ToString();
    }

    public static void WriteIniAtomic(SlotConfig slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        string iniPath = slot.GetConfigIniPath();
        if (string.IsNullOrWhiteSpace(iniPath))
            throw new ArgumentException($"Slot '{slot.SlotId}' has no valid SlotWorkspaceDir for INI output.");

        WriteTextAtomic(iniPath, Render(slot.IniPreset));
    }

    public static void WriteGlobalSettingsOverrideAtomic(SlotConfig slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        string dpbDir = slot.GetDpb2Dir();
        if (string.IsNullOrWhiteSpace(dpbDir))
            throw new ArgumentException($"Slot '{slot.SlotId}' has no valid SlotWorkspaceDir for GlobalSettings override.");

        string overridePath = Path.Combine(dpbDir, "Settings", "GlobalSettings.override.json");
        var payload = new
        {
            DontAutoFocusGameWindow = true,
            DontAutoFocusBotWindow = true,
            IsBackgroundFpsActive = slot.Role != SlotRole.Leader,
            StopRenderOnHook = slot.Role == SlotRole.TradeMule
        };

        string json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
        WriteTextAtomic(overridePath, json);
    }

    public static void WriteTextAtomic(string targetPath, string content)
    {
        string dir = Path.GetDirectoryName(targetPath) ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tempPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tempPath, targetPath, overwrite: true);
    }
}
