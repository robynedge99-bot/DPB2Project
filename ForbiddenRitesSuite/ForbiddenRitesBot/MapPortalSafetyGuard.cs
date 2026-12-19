using System;
using System.Collections.Generic;
using System.Linq;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;
using ForbiddenRitesSuite.Routine;

namespace ForbiddenRitesSuite.Bot
{
    public readonly struct MapPortalSafetyResult
    {
        public bool IsSafeToPortalOut { get; init; }
        public int InitialAttempts { get; init; }
        public int DeathsInCurrentMap { get; init; }
        public int RemainingAttempts { get; init; }
        public string Reason { get; init; }
    }

    public static class MapPortalSafetyGuard
    {
        private const float HostileCheckRadius = 55f;

        public static MapPortalSafetyResult CheckCurrentArea()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null)
            {
                return new MapPortalSafetyResult
                {
                    IsSafeToPortalOut = false,
                    Reason = "Not in game"
                };
            }

            var area = LokiPoe.CurrentWorldArea;
            bool isTownOrHideout = area != null && (area.IsTown || area.IsHideoutArea);
            if (isTownOrHideout)
            {
                return new MapPortalSafetyResult
                {
                    IsSafeToPortalOut = true,
                    InitialAttempts = 6,
                    DeathsInCurrentMap = 0,
                    RemainingAttempts = 6,
                    Reason = "In town or hideout"
                };
            }

            string areaId = area?.Id ?? string.Empty;
            string areaName = area?.Name ?? string.Empty;
            bool disablePlayerPortals = false;

            bool isTrialOrAbyss =
                areaId.Contains("Trial", StringComparison.OrdinalIgnoreCase) ||
                areaId.Contains("Sekhema", StringComparison.OrdinalIgnoreCase) ||
                areaId.Contains("Chaos", StringComparison.OrdinalIgnoreCase) ||
                areaId.Contains("Abyss", StringComparison.OrdinalIgnoreCase) ||
                areaName.Contains("Trial of", StringComparison.OrdinalIgnoreCase) ||
                areaName.Contains("Abyssal", StringComparison.OrdinalIgnoreCase);

            bool isBossArena =
                areaId.Contains("Boss", StringComparison.OrdinalIgnoreCase) ||
                areaId.Contains("Pinnacle", StringComparison.OrdinalIgnoreCase) ||
                areaId.Contains("Arbiter", StringComparison.OrdinalIgnoreCase) ||
                HasActiveUniqueBossNearby(90f);

            bool isDeliriumSprint = AtlasProgressionService.IsTimedDeliriumMirrorSprintActive();
            bool canOpenTownPortal = false;
            try { canOpenTownPortal = LokiPoe.InGameState.CanOpenTownPortal; } catch { }

            int mapContainsPosPortals = 0;
            bool mapPinnaclesHave1Portal = false;
            bool mapDisablePortalUse = false;
            try
            {
                var stats = LokiPoe.LocalData.MapMods;
                if (stats != null)
                {
                    stats.TryGetValue(StatTypeGGG.MapContainsPosPortals, out mapContainsPosPortals);
                    if (stats.TryGetValue(StatTypeGGG.MapPinnaclesHave1Portal, out int pinnacleVal) && pinnacleVal > 0)
                        mapPinnaclesHave1Portal = true;
                    if (stats.TryGetValue(StatTypeGGG.MapDisablePortalUse, out int disableVal) && disableVal > 0)
                        mapDisablePortalUse = true;
                    if (stats.TryGetValue(StatTypeGGG.DisablePlayerPortals, out int dpVal) && dpVal > 0)
                        disablePlayerPortals = true;
                }
                var specialStats = LokiPoe.LocalData.SpecialMapMods;
                if (specialStats != null)
                {
                    if (specialStats.TryGetValue(StatTypeGGG.MapDisablePortalUse, out int sDisableVal) && sDisableVal > 0)
                        mapDisablePortalUse = true;
                    if (specialStats.TryGetValue(StatTypeGGG.DisablePlayerPortals, out int dpVal) && dpVal > 0)
                        disablePlayerPortals = true;
                }
            }
            catch { }

            int deaths = ResurrectionTask.DeathsInCurrentMap;
            bool anyHostileWithin55 = AnyHostileWithin(HostileCheckRadius);
            bool isPinnacleNoRevive = IsPinnacleNoReviveEncounter();

            return EvaluateSafety(
                isInGame: true,
                isTownOrHideout: false,
                isBossArenaOrTrialOrAbyss: isTrialOrAbyss || isBossArena || isPinnacleNoRevive,
                isDeliriumSprintActive: isDeliriumSprint,
                disablePlayerPortals: disablePlayerPortals,
                canOpenTownPortal: canOpenTownPortal,
                mapDisablePortalUse: mapDisablePortalUse,
                mapPinnaclesHave1Portal: mapPinnaclesHave1Portal,
                mapContainsPosPortals: mapContainsPosPortals,
                deathsInCurrentMap: deaths,
                anyHostileWithin55f: anyHostileWithin55);
        }

        public static bool IsPinnacleNoReviveEncounter()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                return false;

            var area = LokiPoe.CurrentWorldArea;
            if (area == null || area.IsTown || area.IsHideoutArea)
                return false;

            string areaId = area.Id ?? string.Empty;
            string areaName = area.Name ?? string.Empty;
            bool disablePlayerPortals = false;
            bool mapDisablePortalUse = false;
            bool mapPinnaclesHave1Portal = false;
            int mapContainsPosPortals = 0;
            bool hasPinnacleModOrOption = false;

            try
            {
                if (AtlasProgressionService.CurrentAreaPreloadTags.Contains("Citadel/Pinnacle"))
                {
                    if (areaId.StartsWith("MapUberBoss", StringComparison.OrdinalIgnoreCase) ||
                        areaId.Contains("Pinnacle", StringComparison.OrdinalIgnoreCase) ||
                        areaName.Contains("Pinnacle", StringComparison.OrdinalIgnoreCase) ||
                        areaName.Contains("Arbiter", StringComparison.OrdinalIgnoreCase))
                    {
                        hasPinnacleModOrOption = true;
                    }
                }
            }
            catch { }

            static bool IsPinnacleOrNoReviveStatName(string statName)
            {
                if (string.IsNullOrEmpty(statName))
                    return false;
                return statName.Contains("Pinnacle", StringComparison.OrdinalIgnoreCase) ||
                       statName.Contains("UberBoss", StringComparison.OrdinalIgnoreCase) ||
                       statName.Contains("HeadOfTheSnake", StringComparison.OrdinalIgnoreCase) ||
                       statName.Contains("NoRevive", StringComparison.OrdinalIgnoreCase) ||
                       statName.Contains("CannotRevive", StringComparison.OrdinalIgnoreCase);
            }

            try
            {
                var stats = LokiPoe.LocalData.MapMods;
                if (stats != null)
                {
                    stats.TryGetValue(StatTypeGGG.MapContainsPosPortals, out mapContainsPosPortals);
                    if (stats.TryGetValue(StatTypeGGG.MapPinnaclesHave1Portal, out int pinnacleVal) && pinnacleVal > 0)
                        mapPinnaclesHave1Portal = true;
                    if (stats.TryGetValue(StatTypeGGG.MapDisablePortalUse, out int disableVal) && disableVal > 0)
                        mapDisablePortalUse = true;
                    if (stats.TryGetValue(StatTypeGGG.DisablePlayerPortals, out int mDpVal) && mDpVal > 0)
                        disablePlayerPortals = true;
                    foreach (var kvp in stats)
                    {
                        if (kvp.Value > 0 && IsPinnacleOrNoReviveStatName(kvp.Key.ToString()))
                        {
                            hasPinnacleModOrOption = true;
                            break;
                        }
                    }
                }

                var specialStats = LokiPoe.LocalData.SpecialMapMods;
                if (specialStats != null)
                {
                    if (specialStats.TryGetValue(StatTypeGGG.MapDisablePortalUse, out int sDisableVal) && sDisableVal > 0)
                        mapDisablePortalUse = true;
                    if (specialStats.TryGetValue(StatTypeGGG.DisablePlayerPortals, out int dpVal) && dpVal > 0)
                        disablePlayerPortals = true;
                    foreach (var kvp in specialStats)
                    {
                        if (kvp.Value > 0 && IsPinnacleOrNoReviveStatName(kvp.Key.ToString()))
                        {
                            hasPinnacleModOrOption = true;
                            break;
                        }
                    }
                }
            }
            catch { }

            bool hasVisibleResurrectPanel = true;
            try
            {
                if (LokiPoe.Me.IsDead)
                    hasVisibleResurrectPanel = LokiPoe.InGameState.ResurrectPanel.IsOpened;
            }
            catch { }

            return IsPinnacleNoReviveEncounter(
                areaId: areaId,
                areaName: areaName,
                disablePlayerPortals: disablePlayerPortals,
                mapDisablePortalUse: mapDisablePortalUse,
                mapPinnaclesHave1Portal: mapPinnaclesHave1Portal,
                mapContainsPosPortals: mapContainsPosPortals,
                deathsInCurrentMap: ResurrectionTask.DeathsInCurrentMap,
                hasPinnacleModOrOption: hasPinnacleModOrOption,
                hasVisibleResurrectButton: hasVisibleResurrectPanel,
                isTownOrHideout: false);
        }

        public static bool IsPinnacleNoReviveEncounter(
            string areaId,
            string areaName,
            bool disablePlayerPortals,
            bool mapDisablePortalUse,
            bool mapPinnaclesHave1Portal,
            int mapContainsPosPortals,
            int deathsInCurrentMap,
            bool hasPinnacleModOrOption = false,
            bool hasVisibleResurrectButton = true,
            bool isTownOrHideout = false)
        {
            if (isTownOrHideout)
                return false;

            string id = areaId ?? string.Empty;
            string name = areaName ?? string.Empty;

            bool isQuestEnigmaOrHub =
                id.EndsWith("_Quest", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Enigma Chamber", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Withered Willow", StringComparison.OrdinalIgnoreCase);

            bool isPinnacleArea = !isQuestEnigmaOrHub && (
                id.StartsWith("MapUberBoss", StringComparison.OrdinalIgnoreCase) ||
                id.Contains("Pinnacle", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Pinnacle", StringComparison.OrdinalIgnoreCase) ||
                id.Contains("Arbiter", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Arbiter", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Head of the Snake", StringComparison.OrdinalIgnoreCase) ||
                hasPinnacleModOrOption);

            int initialAttempts = mapPinnaclesHave1Portal
                ? 1
                : Math.Max(0, 6 + mapContainsPosPortals);
            int remainingAttempts = initialAttempts - Math.Max(0, deathsInCurrentMap);

            // PoE2 1.0.0: Confirmed Pinnacle Boss encounters (Doryani's Head of the Snake / MapUberBoss* / Pinnacle / Arbiter,
            // excluding _Quest Enigma Chambers and The Withered Willow) never allow player revives during the encounter,
            // regardless of mapPinnaclesHave1Portal or ResurrectPanel.IsOpened on Death #1.
            if (isPinnacleArea)
                return true;

            if (mapPinnaclesHave1Portal && remainingAttempts <= 0)
                return true;

            return false;
        }

        public static MapPortalSafetyResult EvaluateSafety(
            bool isInGame,
            bool isTownOrHideout,
            bool isBossArenaOrTrialOrAbyss,
            bool isDeliriumSprintActive,
            bool disablePlayerPortals,
            bool canOpenTownPortal,
            bool mapDisablePortalUse,
            bool mapPinnaclesHave1Portal,
            int mapContainsPosPortals,
            int deathsInCurrentMap,
            bool anyHostileWithin55f)
        {
            if (!isInGame)
            {
                return new MapPortalSafetyResult
                {
                    IsSafeToPortalOut = false,
                    Reason = "Not in game"
                };
            }

            if (isTownOrHideout)
            {
                return new MapPortalSafetyResult
                {
                    IsSafeToPortalOut = true,
                    InitialAttempts = 6,
                    DeathsInCurrentMap = 0,
                    RemainingAttempts = 6,
                    Reason = "In town or hideout"
                };
            }

            int initialAttempts = mapPinnaclesHave1Portal
                ? 1
                : Math.Max(0, 6 + mapContainsPosPortals);
            int clampedDeaths = Math.Max(0, deathsInCurrentMap);
            int remainingAttempts = initialAttempts - clampedDeaths;

            if (isBossArenaOrTrialOrAbyss)
            {
                return new MapPortalSafetyResult
                {
                    IsSafeToPortalOut = false,
                    InitialAttempts = initialAttempts,
                    DeathsInCurrentMap = clampedDeaths,
                    RemainingAttempts = remainingAttempts,
                    Reason = "Inside boss arena / Trial / Abyss Depths"
                };
            }

            if (isDeliriumSprintActive)
            {
                return new MapPortalSafetyResult
                {
                    IsSafeToPortalOut = false,
                    InitialAttempts = initialAttempts,
                    DeathsInCurrentMap = clampedDeaths,
                    RemainingAttempts = remainingAttempts,
                    Reason = "Timed Delirium Mirror sprint active"
                };
            }

            if (disablePlayerPortals || mapDisablePortalUse)
            {
                return new MapPortalSafetyResult
                {
                    IsSafeToPortalOut = false,
                    InitialAttempts = initialAttempts,
                    DeathsInCurrentMap = clampedDeaths,
                    RemainingAttempts = remainingAttempts,
                    Reason = "Portals disabled by area/map mod"
                };
            }

            if (!canOpenTownPortal)
            {
                return new MapPortalSafetyResult
                {
                    IsSafeToPortalOut = false,
                    InitialAttempts = initialAttempts,
                    DeathsInCurrentMap = clampedDeaths,
                    RemainingAttempts = remainingAttempts,
                    Reason = "CanOpenTownPortal is false"
                };
            }

            if (remainingAttempts <= 0)
            {
                return new MapPortalSafetyResult
                {
                    IsSafeToPortalOut = false,
                    InitialAttempts = initialAttempts,
                    DeathsInCurrentMap = clampedDeaths,
                    RemainingAttempts = remainingAttempts,
                    Reason = $"Insufficient portal attempts remaining to safely portal out ({remainingAttempts}/{initialAttempts}, deaths={clampedDeaths})"
                };
            }

            if (anyHostileWithin55f)
            {
                return new MapPortalSafetyResult
                {
                    IsSafeToPortalOut = false,
                    InitialAttempts = initialAttempts,
                    DeathsInCurrentMap = clampedDeaths,
                    RemainingAttempts = remainingAttempts,
                    Reason = "Hostile monster within 55f"
                };
            }

            return new MapPortalSafetyResult
            {
                IsSafeToPortalOut = true,
                InitialAttempts = initialAttempts,
                DeathsInCurrentMap = clampedDeaths,
                RemainingAttempts = remainingAttempts,
                Reason = $"Safe to portal out ({remainingAttempts}/{initialAttempts} attempts remaining)"
            };
        }

        private static bool AnyHostileWithin(float radius)
        {
            try
            {
                return LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && !m.IsDead && m.IsHostile &&
                              m.Distance <= radius &&
                              !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m));
            }
            catch
            {
                return true;
            }
        }

        private static bool HasActiveUniqueBossNearby(float radius)
        {
            try
            {
                return LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                    .Any(m => m != null && m.IsValid && !m.IsDead && m.IsHostile &&
                              m.Rarity == Rarity.Unique && m.Distance <= radius &&
                              !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m));
            }
            catch
            {
                return false;
            }
        }
    }
}
