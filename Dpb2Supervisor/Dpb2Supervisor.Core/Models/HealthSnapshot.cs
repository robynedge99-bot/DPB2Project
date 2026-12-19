using System;
using System.Collections.Generic;

namespace Dpb2Supervisor.Core.Models;

/// <summary>
/// Represents a point-in-time telemetry snapshot from DPBMcpEval /health.
/// </summary>
public sealed class HealthSnapshot
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public bool InGame { get; set; }
    public bool IsInLoginScreen { get; set; }
    public bool IsCreateCharacterStateActive { get; set; }
    public bool IsSelectCharacterStateActive { get; set; }
    public bool IsAreaLoadingStateActive { get; set; }
    public bool IsLoadingStateActive { get; set; }
    public bool IsReturnToTownButtonShowing { get; set; }
    public string? LastDeathSummary { get; set; }
    public bool ProcessHookEnabled { get; set; }
    public bool BotRunning { get; set; }
    public string ActiveBot { get; set; } = "None";
    public string AreaName { get; set; } = "Not In Game";
    public uint AreaHash { get; set; }
    public bool IsTown { get; set; }
    public bool IsMyHideoutArea { get; set; }
    public bool IsMap { get; set; }
    public bool PausedGame { get; set; }
    public int NearbyHostiles { get; set; }
    public bool RecentNoTasksRan { get; set; }
    public string Position { get; set; } = "None";
    public bool IsDead { get; set; }
    public string CursorItem { get; set; } = "None";
    public List<string> OpenUIs { get; set; } = new();
    public int Level { get; set; }
    public long Experience { get; set; }
    public long ExperienceGainedThisLevel { get; set; }
    public long ExperienceLeftThisLevel { get; set; }
    public double ExperiencePercent { get; set; }
    public int Health { get; set; }
    public int MaxHealth { get; set; }
    public int EnergyShield { get; set; }
    public int EnergyShieldMax { get; set; }
    public int Mana { get; set; }
    public int MaxMana { get; set; }
    public uint Gold { get; set; }
    public string AtlasPhase { get; set; } = "Unknown";
    public string TargetTierRange { get; set; } = "T1-T16";
    public string CurrentAtlasGoal { get; set; } = "None";
    public List<string> ActiveEndgameQuests { get; set; } = new();
    public int MonstersRemaining { get; set; } = -1;
    public bool DeliriumActive { get; set; }
    public bool DeliriumBossRushActive { get; set; }
    public string MapPoiSummary { get; set; } = "None";
    public int CoreAtlasPointsAllocated { get; set; }
    public float CurFps { get; set; }
    public float CurFrameTime { get; set; }
    public int CurLatency { get; set; }
    public float EnergyShieldRegen { get; set; }
}
