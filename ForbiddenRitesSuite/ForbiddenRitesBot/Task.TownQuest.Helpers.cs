using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using DreamPoeBot.BotFramework;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Bot.Pathfinding;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;
using DreamPoeBot.Loki.RemoteMemoryObjects;
using log4net;
using CheckBox = System.Windows.Controls.CheckBox;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Label = System.Windows.Controls.Label;
using Message = DreamPoeBot.Loki.Bot.Message;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;
using Keys = System.Windows.Forms.Keys;
using ConverseResult = DreamPoeBot.Loki.Game.LokiPoe.InGameState.ConverseResult;
using Element = DreamPoeBot.Loki.Element;
using ForbiddenRitesSuite.Routine;

namespace ForbiddenRitesSuite.Bot
{
    public sealed partial class TownQuestTask
    {
        private static string NormalizeNpcKey(string npcName)
        {
            if (string.IsNullOrWhiteSpace(npcName))
                return string.Empty;
            int commaIdx = npcName.IndexOf(',');
            string trimmed = commaIdx > 0 ? npcName.Substring(0, commaIdx) : npcName;
            return trimmed.Trim();
        }

        public static string GetCurrentQuestTrackerSignature()
        {
            try
            {
                var texts = Poe2CampaignSpeedrunRouter.GetActiveQuestTrackerTexts();
                if (texts == null || texts.Count == 0)
                    return string.Empty;
                return string.Join("|", texts.OrderBy(t => t, StringComparer.Ordinal));
            }
            catch
            {
                return string.Empty;
            }
        }

        public static void ClearNpcNoPendingCooldownsForTests()
        {
            _npcNoPendingCooldowns.Clear();
            _npcCircuitBreakerUntilMs.Clear();
        }

        public static void NotifyNpcHadNoPendingTopics(string npcName, string questSignature = "", long? nowMsOverride = null)
        {
            string key = NormalizeNpcKey(npcName);
            if (string.IsNullOrEmpty(key))
                return;
            long nowMs = nowMsOverride ?? _npcNoPendingSw.ElapsedMilliseconds;
            _npcNoPendingCooldowns[key] = (questSignature ?? string.Empty, nowMs + 600_000L);
        }

        /// <summary>
        /// Forces a hard per-NPC cooldown that blocks re-interaction even when the NPC still shows a
        /// stale floating quest icon or the quest tracker text changes during the backoff window.
        /// </summary>
        public static void NotifyNpcCircuitBreakerCooldown(string npcName, long? nowMsOverride = null, long durationMs = 60_000L)
        {
            string key = NormalizeNpcKey(npcName);
            if (string.IsNullOrEmpty(key))
                return;
            long nowMs = nowMsOverride ?? _npcNoPendingSw.ElapsedMilliseconds;
            long untilMs = nowMs + Math.Max(1_000L, durationMs);
            if (!_npcCircuitBreakerUntilMs.TryGetValue(key, out long existing) || untilMs > existing)
                _npcCircuitBreakerUntilMs[key] = untilMs;
        }

        public static bool IsNpcOnNoPendingTopicsCooldown(
            string npcName,
            bool hasFloatingIcon,
            string currentQuestSignature,
            long? nowMsOverride = null)
        {
            string key = NormalizeNpcKey(npcName);
            if (string.IsNullOrEmpty(key))
                return false;
            long nowMs = nowMsOverride ?? _npcNoPendingSw.ElapsedMilliseconds;
            if (_npcCircuitBreakerUntilMs.TryGetValue(key, out long cbUntilMs))
            {
                if (nowMs < cbUntilMs)
                    return true;
                _npcCircuitBreakerUntilMs.Remove(key);
            }
            if (!_npcNoPendingCooldowns.TryGetValue(key, out var entry))
                return false;
            if (nowMs >= entry.UntilMs)
            {
                _npcNoPendingCooldowns.Remove(key);
                return false;
            }
            if (hasFloatingIcon && !string.Equals(entry.QuestSig, currentQuestSignature ?? string.Empty, StringComparison.Ordinal))
                return false;
            return true;
        }

        public static bool ShouldYieldToMapPortalReentry(
            bool isEndgameHub,
            bool isMapOpenedAndUnfinished,
            bool hasActiveUncompletedPortal)
        {
            return isEndgameHub && (isMapOpenedAndUnfinished || hasActiveUncompletedPortal);
        }

        /// <summary>
        /// Returns true for the optional Conquerors of Wraeclast league town NPC (Varric / Varek).
        /// In campaign towns his floating icon and "A Call to Arms" quest tracker line
        /// ("Speak to Varric to travel to the Forest Outpost") must be ignored so the bot does not
        /// repeatedly open his dialog and bounce off "Mission Map" / lore topics.
        /// </summary>
        public static bool IsOptionalConquerorsTownNpc(string npcName, string npcMetadata)
        {
            return (npcName ?? string.Empty).Contains("Varric", StringComparison.OrdinalIgnoreCase) ||
                   (npcName ?? string.Empty).Contains("Varek", StringComparison.OrdinalIgnoreCase) ||
                   (npcMetadata ?? string.Empty).Contains("VarekTown", StringComparison.OrdinalIgnoreCase);
        }

        // Verified live in Clearfell Encampment (G1_town):
        // Active RenlyIntro (IsTargetable=true): {260, 303}
        // Active Una (IsTargetable=true): {374, 289}
        // Active Clearfell Gate (IsTargetable=true): {453, 284}
        private static readonly Vector2i RenlyPos = new Vector2i(260, 303);
        private static readonly Vector2i UnaPos = new Vector2i(374, 289);
        private static readonly Vector2i GatePos = new Vector2i(453, 284);

        public static Vector2i? GetTownExitWalkHint(string curAreaId, string targetAreaId)
        {
            if (string.Equals(curAreaId, "G6_town", StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrEmpty(targetAreaId) || targetAreaId.StartsWith("G6_", StringComparison.OrdinalIgnoreCase)))
            {
                return new Vector2i(334, 859);
            }
            return null;
        }

        private static Npc FindActiveTownNpc(string nameSubstring)
        {
            return LokiPoe.ObjectManager.GetObjectsByType<Npc>()
                .Where(n => n != null && n.IsValid && n.IsTargetable &&
                            n.Name != null && n.Name.Contains(nameSubstring, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(n => n.HasNpcFloatingIcon)
                .ThenBy(n => n.Distance)
                .FirstOrDefault();
        }

    }
}
