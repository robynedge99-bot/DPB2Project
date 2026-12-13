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
    public sealed class EngraveUncutGemTask : ITask
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private readonly Stopwatch _runSw = Stopwatch.StartNew();
        private static readonly HashSet<int> _attemptedCutGemIds = new HashSet<int>();
        private static readonly HashSet<string> _failedCutGemNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<int> _unusableUncutGemIds = new HashSet<int>();
        internal static bool IsCutGemFailedToSocket(string gemName) => !string.IsNullOrEmpty(gemName) && _failedCutGemNames.Contains(gemName);
        internal static bool IsUncutGemUnusable(int localId) => _unusableUncutGemIds.Contains(localId);
        private static readonly HashSet<string> _cachedSocketedGemNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> _cachedSocketedSupportGemNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private sealed class CachedHostGemInfo
        {
            public int LocalId;
            public string Name;
            public int TotalSockets;
            public List<string> SocketedSupports = new List<string>();
        }
        private static readonly List<CachedHostGemInfo> _cachedHostGems = new List<CachedHostGemInfo>();
        private static int _cachedPanelMaxSlots = 9;
        private static int _observedPanelFullAtCount = int.MaxValue;
        private static readonly Dictionary<int, (int TotalSpirit, int ReservedSpirit)> _failedSpiritToggleBudgets =
            new Dictionary<int, (int TotalSpirit, int ReservedSpirit)>();

        internal static void RefreshCachedHostGemsFromOpenPanel()
        {
            try
            {
                if (!LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
                    return;
                var entries = LokiPoe.InGameState.SkillGemPanelUi.Gems;
                if (entries == null)
                    return;
                var refreshed = new List<CachedHostGemInfo>();
                var supportNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in entries)
                {
                    var it = entry?.Item;
                    if (it == null) continue;
                    var info = new CachedHostGemInfo
                    {
                        LocalId = it.LocalId,
                        Name = it.FullName ?? it.Name ?? string.Empty,
                        TotalSockets = Math.Max(it.SocketCount, entry.SupportSockets?.Count ?? 0)
                    };
                    var sg = it.SocketedGems;
                    if (sg != null)
                    {
                        foreach (var s in sg)
                        {
                            var sn = s?.FullName ?? s?.Name;
                            if (!string.IsNullOrWhiteSpace(sn))
                            {
                                info.SocketedSupports.Add(sn);
                                supportNames.Add(sn);
                            }
                        }
                    }
                    refreshed.Add(info);
                }
                if (refreshed.Count > 0)
                {
                    _cachedHostGems.Clear();
                    _cachedHostGems.AddRange(refreshed);
                    _cachedSocketedSupportGemNames.Clear();
                    foreach (var sn in supportNames)
                        _cachedSocketedSupportGemNames.Add(sn);
                    var panelInv = LokiPoe.InGameState.SkillGemPanelUi.InventoryControl?.Inventory;
                    if (panelInv != null && panelInv.Rows > 0 && panelInv.Cols > 0)
                        _cachedPanelMaxSlots = Math.Max(9, panelInv.Rows * panelInv.Cols);
                }
            }
            catch { }
        }

        internal static HashSet<string> GetSocketedGemNames()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                RefreshCachedHostGemsFromOpenPanel();
                var items = LokiPoe.InGameState.SkillGemPanelUi.InventoryControl?.Inventory?.Items
                         ?? LokiPoe.InGameState.SkillGemPanelUi.Gems?.Where(g => g?.Item != null).Select(g => g.Item);
                if (items != null)
                {
                    foreach (var it in items)
                    {
                        var n = it?.FullName ?? it?.Name;
                        if (!string.IsNullOrWhiteSpace(n))
                            names.Add(n);
                    }
                }
            }
            catch { }
            if (names.Count > 0)
            {
                _cachedSocketedGemNames.Clear();
                foreach (var n in names) _cachedSocketedGemNames.Add(n);
                return names;
            }
            return new HashSet<string>(_cachedSocketedGemNames, StringComparer.OrdinalIgnoreCase);
        }
        internal static bool IsGemAlreadySocketed(string gemName)
        {
            if (string.IsNullOrWhiteSpace(gemName)) return false;
            return GetSocketedGemNames().Any(n =>
                MatchesSkillOrConfiguredAlias(n, gemName) ||
                MatchesSkillOrConfiguredAlias(gemName, n));
        }
        internal static HashSet<string> GetSocketedSupportGemNames()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                RefreshCachedHostGemsFromOpenPanel();
                var items = LokiPoe.InGameState.SkillGemPanelUi.InventoryControl?.Inventory?.Items
                         ?? LokiPoe.InGameState.SkillGemPanelUi.Gems?.Where(g => g?.Item != null).Select(g => g.Item);
                if (items != null)
                {
                    foreach (var it in items)
                    {
                        var socketed = it?.SocketedGems;
                        if (socketed == null) continue;
                        foreach (var sg in socketed)
                        {
                            var n = sg?.FullName ?? sg?.Name;
                            if (!string.IsNullOrWhiteSpace(n))
                                names.Add(n);
                        }
                    }
                }
            }
            catch { }
            if (names.Count > 0 || LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
            {
                _cachedSocketedSupportGemNames.Clear();
                foreach (var n in names) _cachedSocketedSupportGemNames.Add(n);
                return names;
            }
            return new HashSet<string>(_cachedSocketedSupportGemNames, StringComparer.OrdinalIgnoreCase);
        }
        private static readonly Dictionary<string, int> SkillMinLevels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            // Active Spells
            { "Contagion", 1 },
            { "Unearth", 1 },
            { "Frost Bomb", 1 },
            { "Sigil of Power", 1 },
            { "Bone Blast", 1 },
            { "Spark", 1 },
            { "Fireball", 1 },
            { "Essence Drain", 6 },
            { "Dark Effigy", 6 },
            { "Despair", 22 },
            { "Profane Ritual", 22 },
            { "Temporal Chains", 31 },
            // Spirit Buffs / Reservations
            { "Withering Presence", 10 },
            { "Ravenous Swarm", 10 },
            { "Blasphemy", 26 },
            { "Grim Feast", 30 },
            { "Convalescence", 41 },
            { "Blink", 58 }
        };

        private static bool MatchesSkillOrConfiguredAlias(string candidateName, string skillTarget)
        {
            if (string.IsNullOrWhiteSpace(candidateName) || string.IsNullOrWhiteSpace(skillTarget))
                return false;

            if (IsDecaySupport(skillTarget))
                return IsDecaySupport(candidateName);

            if (skillTarget.Equals("Soul Extraction", StringComparison.OrdinalIgnoreCase) &&
                LichDecayRoutineConfig.Current.IsSoulExtractionName(candidateName))
                return true;

            if (candidateName.Contains(skillTarget, StringComparison.OrdinalIgnoreCase))
                return true;

            return false;
        }

        private static bool IsDecaySupport(string supportName)
        {
            if (string.IsNullOrWhiteSpace(supportName))
                return false;
            string trimmed = supportName.Trim();
            if (trimmed.Contains("Decaying Hex", StringComparison.OrdinalIgnoreCase))
                return false;
            return trimmed.Equals("Decay", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.Equals("Decay Support", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Decay ", StringComparison.OrdinalIgnoreCase) ||
                   LichDecayRoutineConfig.Current.IsDecaySupportName(trimmed);
        }

        public static int GetSkillMinLevel(string skillName)
        {
            if (string.IsNullOrWhiteSpace(skillName)) return 1;
            if (LichDecayRoutineConfig.Current.IsSoulExtractionName(skillName) ||
                skillName.Contains("Soul Extraction", StringComparison.OrdinalIgnoreCase))
            {
                return Math.Max(1, LichDecayRoutineConfig.Current.SoulExtractionMinCharLevel);
            }
            foreach (var kv in SkillMinLevels)
            {
                if (skillName.Equals(kv.Key, StringComparison.OrdinalIgnoreCase) ||
                    skillName.Contains(kv.Key, StringComparison.OrdinalIgnoreCase))
                    return kv.Value;
            }
            return 1;
        }

        public static void HasMissingUnlockedCoreSkills(out bool needActive, out bool needSpirit)
        {
            int playerLevel = LokiPoe.Me?.Level ?? 1;
            var socketed = GetSocketedGemNames();
            if (socketed.Count == 0 || _cachedHostGems.Count >= 9)
            {
                needActive = false;
                needSpirit = false;
                return;
            }
            var invItems = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items ?? Enumerable.Empty<Item>();
            var invCutNames = new HashSet<string>(
                invItems.Where(i => i != null && i.IsValid && (i.Class ?? string.Empty).Contains("Skill Gem", StringComparison.OrdinalIgnoreCase))
                        .Select(i => i.FullName ?? i.Name ?? string.Empty)
                        .Where(n => !string.IsNullOrWhiteSpace(n)),
                StringComparer.OrdinalIgnoreCase);

            needActive = CoreLichActiveSkills
                .Where(s => !s.Equals("Sigil of Power", StringComparison.OrdinalIgnoreCase))
                .Where(s => GetSkillMinLevel(s) <= playerLevel)
                .Any(s => !socketed.Any(n => MatchesSkillOrConfiguredAlias(n, s)) &&
                          !invCutNames.Any(n => MatchesSkillOrConfiguredAlias(n, s)));

            string[] coreSpiritTargets = { "Withering Presence", "Ravenous Swarm", "Blasphemy", "Convalescence" };
            needSpirit = coreSpiritTargets
                .Where(s => GetSkillMinLevel(s) <= playerLevel)
                .Any(s => !socketed.Any(n => MatchesSkillOrConfiguredAlias(n, s)) &&
                          !invCutNames.Any(n => MatchesSkillOrConfiguredAlias(n, s)));
        }

        internal static bool HasAnyOpenSupportSocketOnCoreSkills()
        {
            try
            {
                var entries = LokiPoe.InGameState.SkillGemPanelUi.Gems;
                if (entries == null) return false;
                foreach (var entry in entries)
                {
                    var item = entry?.Item;
                    if (item == null) continue;
                    string n = item.FullName ?? item.Name ?? string.Empty;
                    if (!CoreLichActiveSkills.Any(s => n.Contains(s, StringComparison.OrdinalIgnoreCase)) &&
                        !PreferredSpiritSkills.Any(s => n.Contains(s, StringComparison.OrdinalIgnoreCase)))
                        continue;

                    if (FindFirstOpenSupportSocketIndex(entry) >= 0)
                        return true;
                }
            }
            catch { }
            return false;
        }

        internal static bool HasCoreSkillNeedingLesserJeweller()
        {
            try
            {
                var entries = LokiPoe.InGameState.SkillGemPanelUi.Gems;
                if (entries == null)
                    return false;
                string[] jewellerTargets = { "Essence Drain", "Soul Extraction", "Contagion", "Dark Effigy", "Profane Ritual" };
                foreach (var entry in entries)
                {
                    var it = entry?.Item;
                    if (it == null || !it.IsValid || it.IsCorrupted)
                        continue;
                    string n = it.FullName ?? it.Name ?? string.Empty;
                    if (!jewellerTargets.Any(t => MatchesSkillOrConfiguredAlias(n, t)))
                        continue;
                    int totalSockets = Math.Max(it.SocketCount, entry.SupportSockets?.Count ?? 0);
                    if (totalSockets > 0 && totalSockets < 3)
                        return true;
                }
            }
            catch { }
            return false;
        }

        private static readonly HashSet<int> _attemptedJewellerGemIds = new HashSet<int>();
        private static readonly Dictionary<int, Stopwatch> _failedUncutCooldowns = new Dictionary<int, Stopwatch>();
        public static readonly string[] CoreLichActiveSkills =
        {
            "Contagion",
            "Essence Drain",
            "Soul Extraction",
            "Dark Effigy",
            "Despair",
            "Profane Ritual",
            "Temporal Chains",
            "Unearth",
            "Sigil of Power",
            "Frost Bomb"
        };
        public static readonly string[] PreferredWitchSkills = 
        { 
            "Contagion",
            "Essence Drain",
            "Dark Effigy",
            "Despair",
            "Soul Extraction",
            "Profane Ritual",
            "Temporal Chains",
            "Unearth",
            "Sigil of Power",
            "Frost Bomb",
            "Bone Blast",
            "Spark",
            "Fireball"
        };
        public static readonly string[] SkillUpgradePriority =
        {
            "Essence Drain",
            "Soul Extraction",
            "Dark Effigy",
            "Despair",
            "Profane Ritual",
            "Contagion",
            "Temporal Chains",
            "Unearth",
            "Sigil of Power",
            "Frost Bomb",
            "Bone Blast",
            "Spark",
            "Fireball"
        };
        public static readonly string[] PreferredSupportSkills = 
        { 
            "Swift Affliction II",
            "Swift Affliction I",
            "Swift Affliction",
            "Chaos Mastery",
            "Decay",
            "Withering Touch",
            "Deadly Poison II",
            "Deadly Poison I",
            "Deadly Poison",
            "Poison II",
            "Poison I",
            "Poison",
            "Prolonged Duration II",
            "Prolonged Duration I",
            "Prolonged Duration",
            "Controlled Destruction",
            "Concentrated Area",
            "Efficacy",
            "Chain III",
            "Chain II",
            "Chain",
            "Pierce",
            "Unleash",
            "Magnified Area II",
            "Magnified Area I",
            "Magnified Area",
            "Faster Casting",
            "Rapid Casting III",
            "Rapid Casting II",
            "Rapid Casting",
            "Overabundance II",
            "Overabundance I",
            "Overabundance",
            "Urgent Totems III",
            "Urgent Totems II",
            "Urgent Totems",
            "Heightened Curse",
            "Cursed Ground",
            "Ritualistic Curse",
            "Slow Potency",
            "Decaying Hex",
            "Hex Bloom",
            "Efficiency II",
            "Efficiency I",
            "Efficiency",
            "Second Wind III",
            "Second Wind II",
            "Second Wind",
            "Cooldown Recovery II",
            "Cooldown Recovery I",
            "Cooldown Recovery",
            "Considered Casting",
            "Zenith II",
            "Zenith I",
            "Zenith",
            "Deliberation",
            "Derange",
            "Intense Agony",
            "Added Chaos Damage",
            "Multiple Projectiles",
            "Arcane Surge",
            "Chaotic Freeze",
            "Culling Strike II",
            "Culling Strike I",
            "Culling Strike",
            "Blind II",
            "Blind I",
            "Blind",
            "Bounty I",
            "Bounty",
            "Execute III",
            "Execute II",
            "Execute",
            "Feeding Frenzy II",
            "Feeding Frenzy I",
            "Feeding Frenzy",
            "Meat Shield II",
            "Meat Shield I",
            "Meat Shield",
            "Extraction",
            "Burgeon",
            "Iron Will",
            "Clarity II",
            "Clarity I",
            "Clarity",
            "Cannibalism II",
            "Cannibalism I",
            "Cannibalism",
            "Vitality II",
            "Vitality I",
            "Strong Hearted"
        };
        public static readonly string[] PreferredSpiritSkills =
        {
            "Ravenous Swarm",
            "Withering Presence",
            "Convalescence",
            "Blasphemy",
            "Blink",
            "Grim Feast"
        };
        public static readonly string[] CampaignKeepSpiritSkills =
        {
            "Skeletal Warrior",
            "Skeletal Arsonist"
        };

        public string Name => "EngraveUncutGemTask";
        private uint _lastTownPanelSyncHash;
        private uint _lastJewellerCheckHash;
        private int _lastJewellerOrbCount;
        public string Description => "Engraves Uncut Skill, Spirit & Support Gems into Witch build gems and sockets/activates them in SkillGemPanelUi.";
        public string Author => "Antigravity";
        public string Version => "2.0.0";

        public void Start()
        {
            _attemptedCutGemIds.Clear();
            _failedCutGemNames.Clear();
            _unusableUncutGemIds.Clear();
            _failedUncutCooldowns.Clear();
            _lastJewellerCheckHash = 0;
            _lastJewellerOrbCount = 0;
        }

        private static async Task CloseSkillGemPanelIfNeededAsync(bool shouldClose, string context)
        {
            if (!shouldClose || !LokiPoe.IsInGame)
                return;

            if (LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
            {
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.SkillGemPanelUi.IsOpened, 250, 2, context);
            }

            if (LokiPoe.IsInGame && LokiPoe.Me != null && !LokiPoe.Me.IsDead &&
                LokiPoe.ProcessHookManager.IsEnabled &&
                !LokiPoe.StateManager.IsEscapeStateActive &&
                LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
            {
                Log.InfoFormat("[EngraveUncutGemTask] SkillGemPanelUi still open after Escape ({0}); toggling Keys.G.", context);
                LokiPoe.Input.SimulateKeyEvent(Keys.G, true, false, false);
                await Coroutine.Sleep(250);
            }
        }

        private static bool IsUncutOnCooldown(int localId)
        {
            return _failedUncutCooldowns.TryGetValue(localId, out var sw) && sw.ElapsedMilliseconds < 15000;
        }

        private static void MarkUncutFailed(int localId)
        {
            if (!_failedUncutCooldowns.TryGetValue(localId, out var sw))
            {
                sw = Stopwatch.StartNew();
                _failedUncutCooldowns[localId] = sw;
            }
            else
            {
                sw.Restart();
            }
        }
        public void Tick() { }
        public void Stop() { }
        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public async Task<LogicResult> Logic(Logic logic) => LogicResult.Unprovided;

        private static string SafeItemClass(Item item)
        {
            if (item == null || !item.IsValid) return string.Empty;
            try { return item.Class ?? string.Empty; }
            catch (NullReferenceException) { return string.Empty; }
            catch (InvalidDataException) { return string.Empty; }
        }

        public static Item GetUncutSkillGem()
        {
            var inv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
            if (inv == null || inv.Items == null) return null;
            return inv.Items
                .Where(i =>
                {
                    if (i == null || !i.IsValid || IsUncutGemUnusable(i.LocalId)) return false;
                    string cls = SafeItemClass(i);
                    string meta = i.Metadata ?? string.Empty;
                    return cls == "UncutSkillGemStackable" ||
                           cls == "UncutSkillGem" ||
                           meta.Contains("SkillGemUncut", StringComparison.OrdinalIgnoreCase) ||
                           (i.FullName != null && i.FullName.Contains("Uncut Skill Gem", StringComparison.OrdinalIgnoreCase)) ||
                           (i.Name != null && i.Name.Contains("Uncut Skill Gem", StringComparison.OrdinalIgnoreCase));
                })
                .OrderByDescending(i => i.ItemLevel)
                .FirstOrDefault();
        }

        public static Item GetUncutSpiritGem()
        {
            var inv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
            if (inv == null || inv.Items == null) return null;
            return inv.Items
                .Where(i =>
                {
                    if (i == null || !i.IsValid || IsUncutGemUnusable(i.LocalId)) return false;
                    string cls = SafeItemClass(i);
                    string meta = i.Metadata ?? string.Empty;
                    return cls == "UncutSpiritGemStackable" ||
                           cls == "UncutSpiritGem" ||
                           meta.Contains("ReservationGemUncut", StringComparison.OrdinalIgnoreCase) ||
                           (i.FullName != null && i.FullName.Contains("Uncut Spirit Gem", StringComparison.OrdinalIgnoreCase)) ||
                           (i.Name != null && i.Name.Contains("Uncut Spirit Gem", StringComparison.OrdinalIgnoreCase));
                })
                .OrderByDescending(i => i.ItemLevel)
                .FirstOrDefault();
        }

        public static Item GetUncutSupportGem()
        {
            var inv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
            if (inv == null || inv.Items == null) return null;
            return inv.Items
                .Where(i =>
                {
                    if (i == null || !i.IsValid || IsUncutGemUnusable(i.LocalId)) return false;
                    string cls = SafeItemClass(i);
                    return cls == "UncutSupportGemStackable" ||
                           cls == "UncutSupportGem" ||
                           (i.FullName != null && i.FullName.Contains("Uncut Support Gem", StringComparison.OrdinalIgnoreCase)) ||
                           (i.Name != null && i.Name.Contains("Uncut Support Gem", StringComparison.OrdinalIgnoreCase));
                })
                .OrderBy(i => i.ItemLevel)
                .FirstOrDefault();
        }

        public static Item GetCutSkillGemInInventory(HashSet<int> skipIds = null)
        {
            var inv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main);
            if (inv == null || inv.Items == null) return null;
            return inv.Items
                .Where(i =>
                {
                    if (i == null || !i.IsValid || (skipIds != null && skipIds.Contains(i.LocalId)))
                        return false;
                    string fullGemKey = i.FullName ?? i.Name ?? string.Empty;
                    if (skipIds != null && !string.IsNullOrEmpty(fullGemKey) && _failedCutGemNames.Contains(fullGemKey))
                        return false;

                    string cls = SafeItemClass(i);
                    string meta = i.Metadata ?? string.Empty;
                    bool isGem = string.Equals(cls, "Active Skill Gem", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(cls, "SkillGem", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(cls, "Support Skill Gem", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(cls, "SupportGem", StringComparison.OrdinalIgnoreCase) ||
                                 (cls.Contains("Skill Gem", StringComparison.OrdinalIgnoreCase) && !cls.Contains("Uncut", StringComparison.OrdinalIgnoreCase)) ||
                                 meta.Contains("/Gems/SkillGem", StringComparison.OrdinalIgnoreCase) ||
                                 meta.Contains("/Gems/SupportGem", StringComparison.OrdinalIgnoreCase);

                    if (!isGem)
                        return false;

                    string gemName = i.FullName ?? i.Name ?? string.Empty;
                    bool isPreferred =
                        CoreLichActiveSkills.Any(p => MatchesSkillOrConfiguredAlias(gemName, p)) ||
                        PreferredSpiritSkills.Any(p => MatchesSkillOrConfiguredAlias(gemName, p)) ||
                        PreferredSupportSkills.Any(p => MatchesSkillOrConfiguredAlias(gemName, p));
                    if (!isPreferred)
                        return false;

                    if (gemName.Contains("Spark", StringComparison.OrdinalIgnoreCase) ||
                        gemName.Contains("Fireball", StringComparison.OrdinalIgnoreCase) ||
                        gemName.Contains("Bone Blast", StringComparison.OrdinalIgnoreCase))
                    {
                        var eqItems = LokiPoe.InGameState.SkillGemPanelUi.InventoryControl?.Inventory?.Items
                            ?? LokiPoe.InGameState.SkillGemPanelUi.Gems?.Where(g => g?.Item != null).Select(g => g.Item).ToList();
                        bool hasCoreFromPanel = eqItems != null &&
                            eqItems.Any(g => g != null && (g.FullName ?? g.Name ?? "").Contains("Contagion", StringComparison.OrdinalIgnoreCase)) &&
                            eqItems.Any(g => g != null && (g.FullName ?? g.Name ?? "").Contains("Essence Drain", StringComparison.OrdinalIgnoreCase));
                        var hudSkills = LokiPoe.InGameState.SkillBarHud.Skills;
                        bool hasCoreFromHud = hudSkills != null &&
                            hudSkills.Any(s => s != null && (s.Name ?? "").Contains("Contagion", StringComparison.OrdinalIgnoreCase)) &&
                            hudSkills.Any(s => s != null && (s.Name ?? "").Contains("Essence Drain", StringComparison.OrdinalIgnoreCase));
                        if (hasCoreFromPanel || hasCoreFromHud)
                        {
                            return false;
                        }
                    }

                    try
                    {
                        return i.FitsEquipRequirements;
                    }
                    catch
                    {
                        return false;
                    }
                })
                .OrderBy(i => (i.Class ?? string.Empty).Contains("Support", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .FirstOrDefault();
        }

        public async Task<bool> Run()
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            try
            {
                return await RunInternalAsync();
            }
            catch (Exception ex) when (!BotManager.IsRunning || !LokiPoe.IsInGame || !LokiPoe.ProcessHookManager.IsEnabled ||
                                       (ex.Message != null && ex.Message.Contains("SoftMagic", StringComparison.OrdinalIgnoreCase)))
            {
                Log.DebugFormat("[EngraveUncutGemTask] Suppressing shutdown/auth exception: {0}", ex.Message);
                return false;
            }
        }

        private async Task<bool> RunInternalAsync()
        {
            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            // Yield to NpcDialogTask if RewardUi is open, or if NpcDialogUi is open on a non-vendor quest dialog
            if (LokiPoe.InGameState.RewardUi.IsOpened)
                return false;
            if (LokiPoe.InGameState.NpcDialogUi.IsOpened &&
                (LokiPoe.InGameState.NpcDialogUi.DialogDepth != 1 ||
                 !(LokiPoe.InGameState.NpcDialogUi.Title ?? string.Empty).Contains("Renly", StringComparison.OrdinalIgnoreCase)))
                return false;

            uint currentHash = LokiPoe.LocalData.AreaHash;

            // Do not interrupt active dialogs or reward screens
            if (LokiPoe.InGameState.NpcDialogUi.IsOpened || LokiPoe.InGameState.RewardUi.IsOpened)
                return false;

            // Never open Inventory / Gemcutting / SkillGemPanel UIs inside Endgame Maps / League Sub-Areas (defer strictly to Town/Hideout) or in active combat
            var area = LokiPoe.CurrentWorldArea;
            if (area != null && (area.IsMap || AtlasProgressionService.IsEndgameLeagueSubArea(area)))
            {
                if (LokiPoe.InGameState.Gemcutting.SkillGemcuttingUi.IsOpened ||
                    LokiPoe.InGameState.Gemcutting.SpiritGemcuttingUi.IsOpened ||
                    LokiPoe.InGameState.Gemcutting.SupportGemcuttingUi.IsOpened ||
                    LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
                {
                    await UiEscapeGuard.SafeCloseUiAsync(
                        () => LokiPoe.InGameState.Gemcutting.SkillGemcuttingUi.IsOpened ||
                              LokiPoe.InGameState.Gemcutting.SpiritGemcuttingUi.IsOpened ||
                              LokiPoe.InGameState.Gemcutting.SupportGemcuttingUi.IsOpened ||
                              LokiPoe.InGameState.SkillGemPanelUi.IsOpened,
                        250, 2, "EngraveUncutGemTask.DeferInMap");
                    return true;
                }
                return false;
            }
            if (area != null && !area.IsTown && !area.IsHideoutArea)
            {
                if (LokiPoe.InGameState.Gemcutting.SkillGemcuttingUi.IsOpened ||
                    LokiPoe.InGameState.Gemcutting.SupportGemcuttingUi.IsOpened ||
                    LokiPoe.InGameState.Gemcutting.SpiritGemcuttingUi.IsOpened ||
                    LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
                {
                    await UiEscapeGuard.SafeCloseUiAsync(
                        () => LokiPoe.InGameState.Gemcutting.SkillGemcuttingUi.IsOpened ||
                              LokiPoe.InGameState.Gemcutting.SupportGemcuttingUi.IsOpened ||
                              LokiPoe.InGameState.Gemcutting.SpiritGemcuttingUi.IsOpened ||
                              LokiPoe.InGameState.SkillGemPanelUi.IsOpened,
                        250, 2, "EngraveUncutGemTask.DeferInField");
                    return true;
                }
                return false;
            }

            var uncutSkill = GetUncutSkillGem();
            if (uncutSkill != null && IsUncutOnCooldown(uncutSkill.LocalId)) uncutSkill = null;
            var uncutSpirit = GetUncutSpiritGem();
            if (uncutSpirit != null && IsUncutOnCooldown(uncutSpirit.LocalId)) uncutSpirit = null;
            var uncutSupport = GetUncutSupportGem();
            if (uncutSupport != null && IsUncutOnCooldown(uncutSupport.LocalId)) uncutSupport = null;
            var unequippedCutGem = GetCutSkillGemInInventory(_attemptedCutGemIds);

            bool inTownOrHideout = area != null && (area.IsTown || area.IsHideoutArea);
            bool openedPanelThisRun = false;
            if (inTownOrHideout && _lastTownPanelSyncHash != currentHash)
            {
                _lastTownPanelSyncHash = currentHash;
                _attemptedJewellerGemIds.Clear();
                _lastJewellerCheckHash = 0;
                if (!LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
                {
                    LokiPoe.Input.SimulateKeyEvent(Keys.G, true, false, false);
                    await Coroutine.Sleep(300);
                    openedPanelThisRun = true;
                }
                GetSocketedGemNames();
                GetSocketedSupportGemNames();
                await TryActivateSocketedSpiritBuffs();
            }

            // Unlock 3rd/4th/5th support sockets (Lesser/Greater/Perfect Jeweller's Orb) and Quality (Gemcutter's Prism) on Core Lich skills in Town/Hideout!
            if (inTownOrHideout)
            {
                var mainItemsForOrbs = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items?.Where(i => i != null && i.IsValid).ToList();
                var upgradeOrbSpecs = new (string OrbName, int TargetMinSockets, int TargetMinQuality)[]
                {
                    ("Lesser Jeweller's Orb", 3, 0),
                    ("Greater Jeweller's Orb", 4, 0),
                    ("Perfect Jeweller's Orb", 5, 0),
                    ("Gemcutter's Prism", 0, 20)
                };

                var matchingOrbs = mainItemsForOrbs?
                    .Where(i => upgradeOrbSpecs.Any(s => string.Equals(i.Name, s.OrbName, StringComparison.OrdinalIgnoreCase)))
                    .ToList();
                int jewellerOrbCount = matchingOrbs?.Sum(i => Math.Max(1, i.StackCount)) ?? 0;

                if (matchingOrbs != null && matchingOrbs.Count > 0 && (_lastJewellerCheckHash != currentHash || _lastJewellerOrbCount != jewellerOrbCount))
                {
                    _lastJewellerCheckHash = currentHash;
                    _lastJewellerOrbCount = jewellerOrbCount;

                    if (!LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
                    {
                        LokiPoe.Input.SimulateKeyEvent(Keys.G, true, false, false);
                        await Coroutine.Sleep(280);
                        openedPanelThisRun = true;
                    }

                    string[] jewellerTargets = { "Essence Drain", "Soul Extraction", "Dark Effigy", "Despair", "Profane Ritual", "Contagion", "Ravenous Swarm", "Convalescence", "Blasphemy" };
                    foreach (var spec in upgradeOrbSpecs)
                    {
                        var orbItem = matchingOrbs.FirstOrDefault(i => string.Equals(i.Name, spec.OrbName, StringComparison.OrdinalIgnoreCase));
                        if (orbItem == null) continue;

                        var targetEntry = LokiPoe.InGameState.SkillGemPanelUi.Gems?
                            .Where(e => e?.Item != null && e.Item.IsValid && !e.Item.IsCorrupted && !_attemptedJewellerGemIds.Contains(e.Item.LocalId))
                            .Where(e => jewellerTargets.Any(t => MatchesSkillOrConfiguredAlias(e.Item.FullName ?? e.Item.Name ?? string.Empty, t)))
                            .OrderBy(e =>
                            {
                                string gn = e.Item.FullName ?? e.Item.Name ?? string.Empty;
                                int idx = Array.FindIndex(jewellerTargets, t => MatchesSkillOrConfiguredAlias(gn, t));
                                return idx >= 0 ? idx : int.MaxValue;
                            })
                            .FirstOrDefault(e =>
                            {
                                int sockets = Math.Max(e.Item.SocketCount, e.SupportSockets?.Count ?? 0);
                                if (spec.TargetMinSockets > 0)
                                    return sockets < spec.TargetMinSockets && (spec.TargetMinSockets == 3 || sockets == spec.TargetMinSockets - 1);
                                return e.Item.Quality < spec.TargetMinQuality;
                            });

                        if (targetEntry?.Item == null)
                            continue;

                        if (!LokiPoe.InGameState.InventoryUi.IsOpened)
                        {
                            LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                            await Coroutine.Sleep(240);
                        }
                        var invCtrlJ = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                        var gemCtrlJ = LokiPoe.InGameState.SkillGemPanelUi.InventoryControl;
                        if (invCtrlJ != null && gemCtrlJ != null && LokiPoe.InGameState.InventoryUi.IsOpened && LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
                        {
                            if (spec.TargetMinQuality == 0)
                                _attemptedJewellerGemIds.Add(targetEntry.Item.LocalId);
                            _lastJewellerCheckHash = 0; // allow re-check if more orbs remain
                            Log.InfoFormat("[EngraveUncutGemTask] Applying '{0}' to '{1}' (Sockets={2}, Quality={3}%)...",
                                spec.OrbName, targetEntry.Item.FullName ?? targetEntry.Item.Name,
                                Math.Max(targetEntry.Item.SocketCount, targetEntry.SupportSockets?.Count ?? 0),
                                targetEntry.Item.Quality);
                            targetEntry.BringIntoView(0);
                            await Coroutine.Sleep(120);
                            invCtrlJ.UseItem(orbItem.LocalId);
                            await Coroutine.Sleep(150);
                            gemCtrlJ.ApplyCursorTo(targetEntry.Item.LocalId);
                            await Coroutine.Sleep(300);
                            await ClearCursorItemHelper();
                            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.SkillGemPanelUi.IsOpened, 200, 2, "EngraveUncutGemTask.JewellerPanel");
                            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InventoryUi.IsOpened, 200, 1, "EngraveUncutGemTask.JewellerInv");
                            return true;
                        }
                    }
                }
            }

            // Auto-unequip obsolete starter gems (Spark, Fireball, Bone Blast) AND any non-build gems in town once core Contagion + Essence Drain are active
            var equippedItemsNow = LokiPoe.InGameState.SkillGemPanelUi.InventoryControl?.Inventory?.Items
                ?? LokiPoe.InGameState.SkillGemPanelUi.Gems?.Where(g => g?.Item != null).Select(g => g.Item).ToList();
            bool hasCoreChaos = equippedItemsNow != null &&
                equippedItemsNow.Any(i => i != null && (i.FullName ?? i.Name ?? "").Contains("Contagion", StringComparison.OrdinalIgnoreCase)) &&
                equippedItemsNow.Any(i => i != null && (i.FullName ?? i.Name ?? "").Contains("Essence Drain", StringComparison.OrdinalIgnoreCase));
            var obsoleteStarter = hasCoreChaos
                ? equippedItemsNow.FirstOrDefault(i => i != null && i.LocalId > 0 && !_attemptedCutGemIds.Contains(i.LocalId) &&
                    ((((i.FullName ?? i.Name ?? "").Contains("Spark", StringComparison.OrdinalIgnoreCase)) ||
                      ((i.FullName ?? i.Name ?? "").Contains("Fireball", StringComparison.OrdinalIgnoreCase)) ||
                      ((i.FullName ?? i.Name ?? "").Contains("Bone Blast", StringComparison.OrdinalIgnoreCase))) ||
                     (inTownOrHideout &&
                      !CoreLichActiveSkills.Any(s => MatchesSkillOrConfiguredAlias(i.FullName ?? i.Name ?? "", s)) &&
                      !PreferredSpiritSkills.Any(s => MatchesSkillOrConfiguredAlias(i.FullName ?? i.Name ?? "", s)) &&
                      !CampaignKeepSpiritSkills.Any(s => MatchesSkillOrConfiguredAlias(i.FullName ?? i.Name ?? "", s)))))
                : null;

            if (uncutSkill == null && uncutSpirit == null && uncutSupport == null && unequippedCutGem == null && obsoleteStarter == null)
            {
                await CloseSkillGemPanelIfNeededAsync(openedPanelThisRun || inTownOrHideout, "EngraveUncutGemTask.SyncClose");
                return false;
            }

            if (_runSw.ElapsedMilliseconds < 800)
            {
                await CloseSkillGemPanelIfNeededAsync(openedPanelThisRun || inTownOrHideout, "EngraveUncutGemTask.CooldownClose");
                return false;
            }
            _runSw.Restart();

            if (obsoleteStarter != null && !_attemptedCutGemIds.Contains(obsoleteStarter.LocalId))
            {
                if (!LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
                {
                    LokiPoe.Input.SimulateKeyEvent(Keys.G, true, false, false);
                    await Coroutine.Sleep(250);
                }
                if (!LokiPoe.InGameState.InventoryUi.IsOpened)
                {
                    LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                    await Coroutine.Sleep(250);
                }
                var gemCtrl = LokiPoe.InGameState.SkillGemPanelUi.InventoryControl;
                if (gemCtrl != null && LokiPoe.InGameState.SkillGemPanelUi.IsOpened && LokiPoe.InGameState.InventoryUi.IsOpened)
                {
                    Log.InfoFormat("[EngraveUncutGemTask] Unequipping obsolete starter skill '{0}' now that Contagion + Essence Drain are active.",
                        obsoleteStarter.FullName ?? obsoleteStarter.Name);
                    var moveRes = gemCtrl.FastMove(obsoleteStarter.LocalId);
                    await Coroutine.Sleep(300);
                    if (moveRes != FastMoveResult.None)
                        _attemptedCutGemIds.Add(obsoleteStarter.LocalId);
                }
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.SkillGemPanelUi.IsOpened, 200, 1, "EngraveUncutGemTask.ObsoleteGemPanel");
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InventoryUi.IsOpened, 200, 1, "EngraveUncutGemTask.ObsoleteInv");
                return true;
            }

            // Always socket any cut Active/Spirit/Support Gem already in inventory BEFORE engraving new uncut gems!
            if (unequippedCutGem != null)
            {
                Log.InfoFormat("[EngraveUncutGemTask] Found cut skill gem '{0}' (LocalId={1}, Class='{2}') in inventory. Socketing into SkillGemPanelUi (G)...",
                    unequippedCutGem.Name, unequippedCutGem.LocalId, unequippedCutGem.Class);
                await SocketCutGemIntoPanel();
                _lastJewellerCheckHash = 0;
                await TryActivateSocketedSpiritBuffs();
                await ClearCursorItemHelper();
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.SkillGemPanelUi.IsOpened, 250, 2, "EngraveUncutGemTask.CutGemPanel");
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InventoryUi.IsOpened, 200, 1, "EngraveUncutGemTask.CutGemInv");
                return true;
            }

            // Handle Uncut Spirit Gem engraving if present (Priority 4: Withering Presence, Grim Feast, Minions)
            if (uncutSpirit != null)
            {
                Log.InfoFormat("[EngraveUncutGemTask] Found uncut spirit gem '{0}' (LocalId={1}). Beginning Spirit Gem engraving sequence...",
                    uncutSpirit.Name, uncutSpirit.LocalId);

                if (!LokiPoe.InGameState.InventoryUi.IsOpened)
                {
                    LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                    await Coroutine.Sleep(300);
                }

                var invCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                if (invCtrl == null)
                {
                    await CloseSkillGemPanelIfNeededAsync(openedPanelThisRun || inTownOrHideout, "EngraveUncutGemTask.SpiritNoInv");
                    return false;
                }

                // Snapshot SkillGemPanelUi BEFORE SpiritGemcuttingUi opens (opening Gemcutting closes SkillGemPanelUi)
                if (_cachedHostGems.Count == 0 && !LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
                {
                    LokiPoe.Input.SimulateKeyEvent(Keys.G, true, false, false);
                    await Coroutine.Sleep(300);
                    RefreshCachedHostGemsFromOpenPanel();
                    GetSocketedGemNames();
                    GetSocketedSupportGemNames();
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.SkillGemPanelUi.IsOpened, 200, 1, "EngraveUncutGemTask.PreSpiritSnapshotClose");
                }
                else if (LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
                {
                    RefreshCachedHostGemsFromOpenPanel();
                    GetSocketedGemNames();
                    GetSocketedSupportGemNames();
                }

                invCtrl.UseItem(uncutSpirit.LocalId, true);
                await Coroutine.Sleep(500);

                if (!LokiPoe.InGameState.Gemcutting.SpiritGemcuttingUi.IsOpened)
                    await Coroutine.Sleep(400);

                if (LokiPoe.InGameState.Gemcutting.SpiritGemcuttingUi.IsOpened)
                {
                    var spiritCats = LokiPoe.InGameState.Gemcutting.SpiritGemcuttingUi.Category;
                    var spiritCatNames = spiritCats?
                        .Where(c => c != null && !string.IsNullOrWhiteSpace(c.Name))
                        .Select(c => c.Name)
                        .ToList() ?? new List<string>();
                    string primarySpiritCatName = ResolveSpiritFallbackCategory(spiritCatNames, null);
                    var allSpiritCat = spiritCats?.FirstOrDefault(c => c != null &&
                        string.Equals(c.Name, primarySpiritCatName, StringComparison.OrdinalIgnoreCase))
                        ?? spiritCats?.FirstOrDefault();
                    if (allSpiritCat != null)
                    {
                        allSpiritCat.Select();
                        await Coroutine.Sleep(250);
                    }

                    var spiritOffers = LokiPoe.InGameState.Gemcutting.SpiritGemcuttingUi.Skills
                        ?.Where(s => s != null && s.CanEngraveOrUpgrade && s.IsVisible)
                        .ToList() ?? new List<DreamPoeBot.Loki.Game.LokiPoe.InGameState.Gemcutting.SkillUpgrade>();

                    int playerLevel = LokiPoe.Me?.Level ?? 1;
                    var spiritSocketedNames = GetSocketedGemNames();
                    var spiritInvCutNames = new HashSet<string>(
                        (LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items ?? Enumerable.Empty<Item>())
                            .Where(i => i != null && i.IsValid && (i.Class ?? string.Empty).Contains("Skill Gem", StringComparison.OrdinalIgnoreCase))
                            .Select(i => i.FullName ?? i.Name ?? string.Empty)
                            .Where(n => !string.IsNullOrWhiteSpace(n)),
                        StringComparer.OrdinalIgnoreCase);

                    DreamPoeBot.Loki.Game.LokiPoe.InGameState.Gemcutting.SkillUpgrade chosenSpirit = null;
                    bool hasOpenActiveGemSlot = _cachedHostGems.Count > 0 &&
                        _cachedHostGems.Count < Math.Min(_observedPanelFullAtCount, Math.Max(9, _cachedPanelMaxSlots));
                    int freeSpirit = SafeTryGetSpirit(out _, out _, out int spAvail) ? spAvail : 0;

                    DreamPoeBot.Loki.Game.LokiPoe.InGameState.Gemcutting.SkillUpgrade PickMissingPreferredSpirit(
                        List<DreamPoeBot.Loki.Game.LokiPoe.InGameState.Gemcutting.SkillUpgrade> offers,
                        bool convalescenceOnly)
                    {
                        foreach (var pref in PreferredSpiritSkills)
                        {
                            if (convalescenceOnly && !pref.Equals("Convalescence", StringComparison.OrdinalIgnoreCase))
                                continue;
                            if (_failedCutGemNames.Contains(pref))
                                continue;
                            if (GetSkillMinLevel(pref) > playerLevel)
                                continue;
                            if ((pref.Contains("Blink", StringComparison.OrdinalIgnoreCase) ||
                                 pref.Contains("Blasphemy", StringComparison.OrdinalIgnoreCase) ||
                                 pref.Contains("Cast on", StringComparison.OrdinalIgnoreCase)) &&
                                freeSpirit < 60)
                                continue;
                            if (spiritSocketedNames.Any(n => MatchesSkillOrConfiguredAlias(n, pref)) ||
                                spiritInvCutNames.Any(n => MatchesSkillOrConfiguredAlias(n, pref)))
                                continue;
                            var match = offers.FirstOrDefault(s => s.Name.Equals(pref, StringComparison.OrdinalIgnoreCase));
                            if (match != null) return match;
                        }
                        return null;
                    }

                    if (hasOpenActiveGemSlot && freeSpirit >= 30)
                    {
                        chosenSpirit = PickMissingPreferredSpirit(spiritOffers, convalescenceOnly: false);

                        // PoE2 1.0: Convalescence was removed from the Witch Spirit page; route via GetSpiritCategorySearchOrder / ResolveSpiritFallbackCategory
                        if (chosenSpirit == null)
                        {
                            var searchOrder = GetSpiritCategorySearchOrder("Convalescence");
                            string fallbackCatName = ResolveSpiritFallbackCategory(spiritCatNames, "Convalescence");
                            foreach (string catHint in searchOrder)
                            {
                                if (string.Equals(catHint, "All", StringComparison.OrdinalIgnoreCase) &&
                                    allSpiritCat != null &&
                                    (allSpiritCat.Name ?? string.Empty).Contains("All", StringComparison.OrdinalIgnoreCase))
                                {
                                    continue;
                                }

                                var targetCat = spiritCats?.FirstOrDefault(c => c != null && !string.IsNullOrWhiteSpace(c.Name) &&
                                    (string.Equals(c.Name, fallbackCatName, StringComparison.OrdinalIgnoreCase) ||
                                     c.Name.Contains(catHint, StringComparison.OrdinalIgnoreCase)));
                                if (targetCat == null || ReferenceEquals(targetCat, allSpiritCat))
                                    continue;

                                Log.InfoFormat("[EngraveUncutGemTask] Switching SpiritGemcuttingUi category to '{0}' for Convalescence fallback.", targetCat.Name);
                                targetCat.Select();
                                await Coroutine.Sleep(250);
                                var fallbackOffers = LokiPoe.InGameState.Gemcutting.SpiritGemcuttingUi.Skills
                                    ?.Where(s => s != null && s.CanEngraveOrUpgrade && s.IsVisible)
                                    .ToList() ?? new List<DreamPoeBot.Loki.Game.LokiPoe.InGameState.Gemcutting.SkillUpgrade>();
                                chosenSpirit = PickMissingPreferredSpirit(fallbackOffers, convalescenceOnly: true)
                                            ?? PickMissingPreferredSpirit(fallbackOffers, convalescenceOnly: false);
                                if (chosenSpirit != null)
                                    break;
                            }
                        }
                    }

                    if (chosenSpirit == null)
                    {
                        var upgradeCat = spiritCats?.FirstOrDefault(c => c.Name.Contains("Upgrade", StringComparison.OrdinalIgnoreCase));
                        if (upgradeCat != null)
                        {
                            upgradeCat.Select();
                            await Coroutine.Sleep(250);
                            var upgradeSpirits = LokiPoe.InGameState.Gemcutting.SpiritGemcuttingUi.Skills
                                ?.Where(s => s != null && s.CanEngraveOrUpgrade && s.IsVisible)
                                .ToList() ?? new List<DreamPoeBot.Loki.Game.LokiPoe.InGameState.Gemcutting.SkillUpgrade>();
                            foreach (var pref in PreferredSpiritSkills)
                            {
                                if (!spiritSocketedNames.Any(n => n.Equals(pref, StringComparison.OrdinalIgnoreCase)))
                                    continue;
                                chosenSpirit = upgradeSpirits.FirstOrDefault(s => s.Name.Equals(pref, StringComparison.OrdinalIgnoreCase));
                                if (chosenSpirit != null) break;
                            }
                        }
                    }

                    if (chosenSpirit != null)
                    {
                        Log.InfoFormat("[EngraveUncutGemTask] Engraving Spirit Gem '{0}' (Level {1})...", chosenSpirit.Name, chosenSpirit.Level);
                        chosenSpirit.EngraveOrUpgrade();
                        await Coroutine.Sleep(600);
                    }
                    else
                    {
                        Log.InfoFormat("[EngraveUncutGemTask] No unlocked missing Spirit Gem or upgrade available at Level {0} for '{1}' (LocalId={2}). Marking for stash.",
                            playerLevel, uncutSpirit.Name, uncutSpirit.LocalId);
                        _unusableUncutGemIds.Add(uncutSpirit.LocalId);
                        MarkUncutFailed(uncutSpirit.LocalId);
                    }

                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.Gemcutting.SpiritGemcuttingUi.IsOpened, 250, 1, "EngraveUncutGemTask.SpiritGemcutting");

                    await SocketCutGemIntoPanel();
                    await TryActivateSocketedSpiritBuffs();
                    await ClearCursorItemHelper();
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.SkillGemPanelUi.IsOpened, 200, 1, "EngraveUncutGemTask.SpiritPanel");
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InventoryUi.IsOpened, 200, 1, "EngraveUncutGemTask.SpiritInv");
                    return chosenSpirit != null;
                }
                else
                {
                    Log.WarnFormat("[EngraveUncutGemTask] SpiritGemcuttingUi did not open after UseItem (LocalId={0}).", uncutSpirit.LocalId);
                    MarkUncutFailed(uncutSpirit.LocalId);
                    await CloseSkillGemPanelIfNeededAsync(openedPanelThisRun || inTownOrHideout, "EngraveUncutGemTask.SpiritFailPanel");
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InventoryUi.IsOpened, 200, 1, "EngraveUncutGemTask.SpiritFailInv");
                    return false;
                }
            }

            // Handle Uncut Support Gem engraving first if present
            if (uncutSupport != null)
            {
                if (_cachedHostGems.Count == 0 && !LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
                {
                    LokiPoe.Input.SimulateKeyEvent(Keys.G, true, false, false);
                    await Coroutine.Sleep(300);
                    RefreshCachedHostGemsFromOpenPanel();
                    GetSocketedGemNames();
                    GetSocketedSupportGemNames();
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.SkillGemPanelUi.IsOpened, 200, 1, "EngraveUncutGemTask.PreSupportCacheClose");
                }
                else if (LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
                {
                    RefreshCachedHostGemsFromOpenPanel();
                    GetSocketedGemNames();
                    GetSocketedSupportGemNames();
                }

                // Never open SupportGemcuttingUi or cut an Uncut Support Gem unless at least one equipped skill
                // has an open support socket AND a compatible preferred support gem can actually be socketed into it.
                var precheckOpenHosts = _cachedHostGems
                    .Where(h => h != null && h.TotalSockets > 0 && h.SocketedSupports.Count < h.TotalSockets)
                    .ToList();
                var precheckOwnedSupports = GetSocketedSupportGemNames();
                foreach (var invGem in LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items ?? Enumerable.Empty<Item>())
                {
                    var invGemName = invGem?.FullName ?? invGem?.Name;
                    if (!string.IsNullOrWhiteSpace(invGemName) && (invGem?.Class ?? string.Empty).Contains("Support", StringComparison.OrdinalIgnoreCase))
                        precheckOwnedSupports.Add(invGemName);
                }
                bool anyNeed = precheckOpenHosts.Count > 0 && PreferredSupportSkills.Any(pref =>
                    !precheckOwnedSupports.Any(n => MatchesSkillOrConfiguredAlias(n, pref)) &&
                    HasCompatibleOpenHostSocketForSupport(pref));
                if (!anyNeed)
                {
                    Log.InfoFormat("[EngraveUncutGemTask] No equipped skill has an open compatible support socket for '{0}' (LocalId={1}, OpenHosts={2}). Leaving uncut for stash.",
                        uncutSupport.Name, uncutSupport.LocalId, precheckOpenHosts.Count);
                    _unusableUncutGemIds.Add(uncutSupport.LocalId);
                    MarkUncutFailed(uncutSupport.LocalId);
                    await CloseSkillGemPanelIfNeededAsync(openedPanelThisRun || inTownOrHideout, "EngraveUncutGemTask.NoOpenSupportHost");
                    return false;
                }

                Log.InfoFormat("[EngraveUncutGemTask] Found uncut support gem '{0}' (LocalId={1}, OpenHosts={2}). Beginning support engraving sequence...",
                    uncutSupport.Name, uncutSupport.LocalId, precheckOpenHosts.Count);

                if (!LokiPoe.InGameState.InventoryUi.IsOpened)
                {
                    LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                    await Coroutine.Sleep(300);
                }

                var invControl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                if (invControl == null)
                {
                    await CloseSkillGemPanelIfNeededAsync(openedPanelThisRun || inTownOrHideout, "EngraveUncutGemTask.SupportNoInv");
                    return false;
                }

                invControl.UseItem(uncutSupport.LocalId, true);
                await Coroutine.Sleep(500);

                if (!LokiPoe.InGameState.Gemcutting.SupportGemcuttingUi.IsOpened)
                {
                    await Coroutine.Sleep(400);
                }

                if (LokiPoe.InGameState.Gemcutting.SupportGemcuttingUi.IsOpened)
                {
                    var supportCategories = LokiPoe.InGameState.Gemcutting.SupportGemcuttingUi.Category;
                    var allValidFilter = LokiPoe.InGameState.Gemcutting.SupportGemcuttingUi.Filters?
                        .FirstOrDefault(f => f != null && (f.Name ?? string.Empty).Contains("Valid", StringComparison.OrdinalIgnoreCase));
                    if (allValidFilter != null)
                    {
                        allValidFilter.Select();
                        await Coroutine.Sleep(150);
                    }

                    var ownedSupports = GetSocketedSupportGemNames();
                    foreach (var invGem in LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items ?? Enumerable.Empty<Item>())
                    {
                        var invGemName = invGem?.FullName ?? invGem?.Name;
                        if (!string.IsNullOrWhiteSpace(invGemName) && (invGem?.Class ?? string.Empty).Contains("Support", StringComparison.OrdinalIgnoreCase))
                            ownedSupports.Add(invGemName);
                    }

                    // Select each host skill's own SupportGemcuttingUi category first so PoE2 itself guarantees 100% compatibility before cutting!
                    DreamPoeBot.Loki.Game.LokiPoe.InGameState.Gemcutting.SkillUpgrade chosenSupport = null;
                    var openHosts = _cachedHostGems
                        .Where(h => h != null && h.TotalSockets > 0 && h.SocketedSupports.Count < h.TotalSockets)
                        .ToList();

                    foreach (var host in openHosts)
                    {
                        var hostCat = supportCategories?.FirstOrDefault(c =>
                            c != null && !string.IsNullOrWhiteSpace(c.Name) &&
                            host.Name.Contains(c.Name, StringComparison.OrdinalIgnoreCase));
                        if (hostCat == null)
                            continue;

                        hostCat.Select();
                        await Coroutine.Sleep(200);
                        if (allValidFilter != null)
                        {
                            allValidFilter.Select();
                            await Coroutine.Sleep(150);
                        }

                        var hostOffers = LokiPoe.InGameState.Gemcutting.SupportGemcuttingUi.Skills
                            ?.Where(s => s != null && s.CanEngraveOrUpgrade && s.IsVisible)
                            .ToList() ?? new List<DreamPoeBot.Loki.Game.LokiPoe.InGameState.Gemcutting.SkillUpgrade>();

                        foreach (var pref in PreferredSupportSkills)
                        {
                            if (ownedSupports.Any(n => MatchesSkillOrConfiguredAlias(n, pref)))
                                continue;
                            if (host.SocketedSupports.Any(s => MatchesSkillOrConfiguredAlias(s, pref)))
                                continue;
                            if (!HasCompatibleOpenHostSocketForSupport(pref))
                                continue;
                            chosenSupport = hostOffers.FirstOrDefault(s =>
                                !string.IsNullOrWhiteSpace(s.Name) &&
                                (IsDecaySupport(pref)
                                    ? IsDecaySupport(s.Name)
                                    : string.Equals(s.Name, pref, StringComparison.OrdinalIgnoreCase)));
                            if (chosenSupport != null) break;
                        }
                        if (chosenSupport != null) break;
                    }

                    // Fallback to 'All' category ONLY if an open-socket host skill had no matching host category in SupportGemcuttingUi
                    bool anyOpenHostMissingCat = openHosts.Any(h =>
                        supportCategories?.Any(c => c != null && !string.IsNullOrWhiteSpace(c.Name) &&
                            h.Name.Contains(c.Name, StringComparison.OrdinalIgnoreCase)) != true);
                    if (chosenSupport == null && anyOpenHostMissingCat)
                    {
                        var allCat = supportCategories?.FirstOrDefault(c => c != null && !string.IsNullOrWhiteSpace(c.Name) && c.Name.Contains("All", StringComparison.OrdinalIgnoreCase)) ?? supportCategories?.FirstOrDefault();
                        if (allCat != null)
                        {
                            allCat.Select();
                            await Coroutine.Sleep(250);
                        }
                        var offers = LokiPoe.InGameState.Gemcutting.SupportGemcuttingUi.Skills?.Where(s => s != null && s.CanEngraveOrUpgrade && s.IsVisible).ToList()
                                     ?? new List<DreamPoeBot.Loki.Game.LokiPoe.InGameState.Gemcutting.SkillUpgrade>();
                        foreach (var pref in PreferredSupportSkills)
                        {
                            if (ownedSupports.Any(n => MatchesSkillOrConfiguredAlias(n, pref)))
                                continue;
                            if (!HasCompatibleOpenHostSocketForSupport(pref))
                                continue;
                            chosenSupport = offers.FirstOrDefault(s =>
                                !string.IsNullOrWhiteSpace(s.Name) &&
                                (IsDecaySupport(pref)
                                    ? IsDecaySupport(s.Name)
                                    : string.Equals(s.Name, pref, StringComparison.OrdinalIgnoreCase)));
                            if (chosenSupport != null) break;
                        }
                    }

                    if (chosenSupport != null)
                    {
                        Log.InfoFormat("[EngraveUncutGemTask] Engraving Support '{0}' (Level {1})...", chosenSupport.Name, chosenSupport.Level);
                        chosenSupport.EngraveOrUpgrade();
                        await Coroutine.Sleep(600);
                    }
                    else
                    {
                        Log.InfoFormat("[EngraveUncutGemTask] All preferred support gems are already owned/socketed for '{0}' (LocalId={1}). Marking for stash.", uncutSupport.Name, uncutSupport.LocalId);
                        _unusableUncutGemIds.Add(uncutSupport.LocalId);
                        MarkUncutFailed(uncutSupport.LocalId);
                    }

                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.Gemcutting.SupportGemcuttingUi.IsOpened, 250, 1, "EngraveUncutGemTask.SupportGemcutting");

                    // Socket cursor support gem into first equipped skill's support socket
                    if (LokiPoe.InGameState.CursorItemOverlay.IsOpened)
                    {
                        if (!LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
                        {
                            LokiPoe.Input.SimulateKeyEvent(Keys.G, true, false, false);
                            await Coroutine.Sleep(300);
                        }

                        var panelCtrl = LokiPoe.InGameState.SkillGemPanelUi.InventoryControl;
                        var hostGem = FindBestHostGemForSupport(chosenSupport?.Name ?? string.Empty, out int openSocketIdx);
                        if (panelCtrl != null && hostGem != null)
                        {
                            Log.InfoFormat("[EngraveUncutGemTask] Equipping Support Gem into host skill '{0}' (LocalId={1}, SocketIdx={2}).",
                                hostGem.Item.Name, hostGem.Item.LocalId, openSocketIdx);
                            hostGem.BringIntoView(0);
                            await Coroutine.Sleep(150);
                            panelCtrl.EquipSkillGem(hostGem.Item.LocalId, openSocketIdx, true);
                            await Coroutine.Sleep(350);
                        }
                    }

                    await ClearCursorItemHelper();
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.SkillGemPanelUi.IsOpened, 200, 1, "EngraveUncutGemTask.SupportPanel");
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InventoryUi.IsOpened, 200, 1, "EngraveUncutGemTask.SupportInv");
                    return true;
                }
                else
                {
                    Log.WarnFormat("[EngraveUncutGemTask] SupportGemcuttingUi did not open after UseItem (LocalId={0}).", uncutSupport.LocalId);
                    MarkUncutFailed(uncutSupport.LocalId);
                    await CloseSkillGemPanelIfNeededAsync(openedPanelThisRun || inTownOrHideout, "EngraveUncutGemTask.SupportFailPanel");
                    await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InventoryUi.IsOpened, 200, 1, "EngraveUncutGemTask.SupportFailInv");
                    return false;
                }
            }

            var uncutGem = uncutSkill;
            if (uncutGem == null)
            {
                await CloseSkillGemPanelIfNeededAsync(openedPanelThisRun || inTownOrHideout, "EngraveUncutGemTask.NoUncutSkillPanel");
                return false;
            }

            Log.InfoFormat("[EngraveUncutGemTask] Found uncut skill gem '{0}' (LocalId={1}). Beginning engraving sequence...", uncutGem.Name, uncutGem.LocalId);

            // 1. Open inventory if closed
            if (!LokiPoe.InGameState.InventoryUi.IsOpened)
            {
                LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                await Coroutine.Sleep(300);
            }

            var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
            if (mainCtrl == null)
            {
                await CloseSkillGemPanelIfNeededAsync(openedPanelThisRun || inTownOrHideout, "EngraveUncutGemTask.SkillNoInv");
                return false;
            }

            // 1b. Snapshot SkillGemPanelUi BEFORE SkillGemcuttingUi opens (opening SkillGemcuttingUi closes SkillGemPanelUi)
            if (_cachedHostGems.Count == 0 && !LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
            {
                LokiPoe.Input.SimulateKeyEvent(Keys.G, true, false, false);
                await Coroutine.Sleep(300);
                RefreshCachedHostGemsFromOpenPanel();
                GetSocketedGemNames();
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.SkillGemPanelUi.IsOpened, 200, 1, "EngraveUncutGemTask.PreEngraveSnapshotClose");
            }
            else if (LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
            {
                RefreshCachedHostGemsFromOpenPanel();
                GetSocketedGemNames();
            }

            // 2. Right-click / Use uncut skill gem
            Log.InfoFormat("[EngraveUncutGemTask] Using uncut gem (LocalId={0})...", uncutGem.LocalId);
            mainCtrl.UseItem(uncutGem.LocalId, true);
            await Coroutine.Sleep(500);

            // 3. Await SkillGemcuttingUi
            if (!LokiPoe.InGameState.Gemcutting.SkillGemcuttingUi.IsOpened)
            {
                await Coroutine.Sleep(400);
            }

            if (!LokiPoe.InGameState.Gemcutting.SkillGemcuttingUi.IsOpened)
            {
                Log.WarnFormat("[EngraveUncutGemTask] SkillGemcuttingUi did not open after UseItem (LocalId={0}).", uncutGem.LocalId);
                MarkUncutFailed(uncutGem.LocalId);
                await CloseSkillGemPanelIfNeededAsync(openedPanelThisRun || inTownOrHideout, "EngraveUncutGemTask.SkillFailPanel");
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InventoryUi.IsOpened, 200, 1, "EngraveUncutGemTask.SkillFailInv");
                return false;
            }

            // 4. Select "Occult" first (where Contagion, Essence Drain, Dark Effigy, Despair, Temporal Chains live), or "All Gems"
            var cats = LokiPoe.InGameState.Gemcutting.SkillGemcuttingUi.Category;
            var occultCat = cats?.FirstOrDefault(c => c.Name.Equals("Occult", StringComparison.OrdinalIgnoreCase));
            var allGemsCat = cats?.FirstOrDefault(c => c.Name.Equals("All Gems", StringComparison.OrdinalIgnoreCase))
                          ?? cats?.FirstOrDefault();
            var chosenCat = occultCat ?? allGemsCat;
            if (chosenCat != null)
            {
                Log.InfoFormat("[EngraveUncutGemTask] Selecting category '{0}'.", chosenCat.Name);
                chosenCat.Select();
                await Coroutine.Sleep(250);
            }

            // 5. Select Witch starter skill offer (never engrave a duplicate of an already-socketed or in-inventory skill)
            var skills = LokiPoe.InGameState.Gemcutting.SkillGemcuttingUi.Skills
                ?.Where(s => s != null && s.CanEngraveOrUpgrade)
                .OrderByDescending(s => s.IsVisible)
                .ToList() ?? new List<DreamPoeBot.Loki.Game.LokiPoe.InGameState.Gemcutting.SkillUpgrade>();

            var socketedNames = GetSocketedGemNames();
            bool hasCoreChaosNow = socketedNames.Any(n => n.Contains("Contagion", StringComparison.OrdinalIgnoreCase)) &&
                                   socketedNames.Any(n => n.Contains("Essence Drain", StringComparison.OrdinalIgnoreCase));
            var invCutNames = new HashSet<string>(
                (LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(InventorySlot.Main)?.Items ?? Enumerable.Empty<Item>())
                    .Where(i => i != null && i.IsValid && (i.Class ?? string.Empty).Contains("Skill Gem", StringComparison.OrdinalIgnoreCase))
                    .Select(i => i.FullName ?? i.Name ?? string.Empty)
                    .Where(n => !string.IsNullOrWhiteSpace(n)),
                StringComparer.OrdinalIgnoreCase);

            int playerSkillLevel = LokiPoe.Me?.Level ?? 1;
            int maxSkillSlots = Math.Min(_observedPanelFullAtCount, 9);
            bool panelSnapshotted = _cachedHostGems.Count > 0;
            bool panelHasOpenSlot = panelSnapshotted && _cachedHostGems.Count < maxSkillSlots;
            bool hasDespairSocketed = socketedNames.Any(n => n.Contains("Despair", StringComparison.OrdinalIgnoreCase));

            bool CanSocketOrReplaceInPanel(string candidateName)
            {
                if (!panelSnapshotted || !panelHasOpenSlot)
                    return false;
                if (_failedCutGemNames.Contains(candidateName))
                    return false;
                if (candidateName.Equals("Temporal Chains", StringComparison.OrdinalIgnoreCase) && hasDespairSocketed)
                    return false;
                return true;
            }

            DreamPoeBot.Loki.Game.LokiPoe.InGameState.Gemcutting.SkillUpgrade targetSkill = null;
            foreach (var pref in PreferredWitchSkills)
            {
                if (GetSkillMinLevel(pref) > playerSkillLevel)
                    continue;
                if (hasCoreChaosNow && (pref.Equals("Spark", StringComparison.OrdinalIgnoreCase) ||
                                        pref.Equals("Fireball", StringComparison.OrdinalIgnoreCase) ||
                                        pref.Equals("Bone Blast", StringComparison.OrdinalIgnoreCase)))
                    continue;
                if (!CanSocketOrReplaceInPanel(pref))
                    continue;
                if (socketedNames.Any(n => MatchesSkillOrConfiguredAlias(n, pref)) ||
                    invCutNames.Any(n => MatchesSkillOrConfiguredAlias(n, pref)))
                    continue;

                targetSkill = skills.FirstOrDefault(s => MatchesSkillOrConfiguredAlias(s.Name, pref));
                if (targetSkill != null) break;
            }

            // If a non-Occult preferred skill (e.g. Frost Bomb) is missing and wasn't found under Occult, check All Gems
            if (targetSkill == null && allGemsCat != null && !ReferenceEquals(chosenCat, allGemsCat))
            {
                Log.InfoFormat("[EngraveUncutGemTask] Switching category to '{0}' to check non-Occult preferred skills.", allGemsCat.Name);
                allGemsCat.Select();
                await Coroutine.Sleep(250);
                var allSkills = LokiPoe.InGameState.Gemcutting.SkillGemcuttingUi.Skills
                    ?.Where(s => s != null && s.CanEngraveOrUpgrade)
                    .OrderByDescending(s => s.IsVisible)
                    .ToList() ?? new List<DreamPoeBot.Loki.Game.LokiPoe.InGameState.Gemcutting.SkillUpgrade>();
                foreach (var pref in PreferredWitchSkills)
                {
                    if (GetSkillMinLevel(pref) > playerSkillLevel)
                        continue;
                    if (hasCoreChaosNow && (pref.Equals("Spark", StringComparison.OrdinalIgnoreCase) ||
                                            pref.Equals("Fireball", StringComparison.OrdinalIgnoreCase) ||
                                            pref.Equals("Bone Blast", StringComparison.OrdinalIgnoreCase)))
                        continue;
                    if (!CanSocketOrReplaceInPanel(pref))
                        continue;
                    if (socketedNames.Any(n => MatchesSkillOrConfiguredAlias(n, pref)) ||
                        invCutNames.Any(n => MatchesSkillOrConfiguredAlias(n, pref)))
                        continue;

                    targetSkill = allSkills.FirstOrDefault(s => MatchesSkillOrConfiguredAlias(s.Name, pref));
                    if (targetSkill != null) break;
                }
            }

            // If no missing preferred skill is needed, try upgrading an already-socketed preferred skill in place
            if (targetSkill == null)
            {
                var upgradeCat = cats?.FirstOrDefault(c => c.Name.Contains("Upgrade", StringComparison.OrdinalIgnoreCase));
                if (upgradeCat != null)
                {
                    upgradeCat.Select();
                    await Coroutine.Sleep(250);
                    var upgradeSkills = LokiPoe.InGameState.Gemcutting.SkillGemcuttingUi.Skills
                        ?.Where(s => s != null && s.CanEngraveOrUpgrade && s.IsVisible)
                        .ToList() ?? new List<DreamPoeBot.Loki.Game.LokiPoe.InGameState.Gemcutting.SkillUpgrade>();
                    foreach (var pref in SkillUpgradePriority)
                    {
                        if (!socketedNames.Any(n => MatchesSkillOrConfiguredAlias(n, pref)))
                            continue;
                        targetSkill = upgradeSkills.FirstOrDefault(s => MatchesSkillOrConfiguredAlias(s.Name, pref));
                        if (targetSkill != null) break;
                    }
                }
            }

            if (targetSkill == null)
            {
                Log.InfoFormat("[EngraveUncutGemTask] No missing skill to create or existing skill to upgrade for '{0}' (LocalId={1}). Marking for stash.", uncutGem.Name, uncutGem.LocalId);
                _unusableUncutGemIds.Add(uncutGem.LocalId);
                MarkUncutFailed(uncutGem.LocalId);
                await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.Gemcutting.SkillGemcuttingUi.IsOpened, 200, 1, "EngraveUncutGemTask.NoTargetSkillClose");
                await CloseSkillGemPanelIfNeededAsync(openedPanelThisRun || inTownOrHideout, "EngraveUncutGemTask.NoTargetSkillPanel");
                return false;
            }

            Log.InfoFormat("[EngraveUncutGemTask] Engraving '{0}' (Level {1})...", targetSkill.Name, targetSkill.Level);
            var engraveRes = targetSkill.EngraveOrUpgrade();
            Log.InfoFormat("[EngraveUncutGemTask] Engrave result: {0}", engraveRes);
            await Coroutine.Sleep(600);

            // 6. Close SkillGemcuttingUi if still open
            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.Gemcutting.SkillGemcuttingUi.IsOpened, 250, 1, "EngraveUncutGemTask.PostEngraveClose");

            // 7. Socket newly cut gem into SkillGemPanelUi
            await SocketCutGemIntoPanel();
            _lastJewellerCheckHash = 0;

            // 8. Safely clear cursor item and close panels
            await ClearCursorItemHelper();

            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.SkillGemPanelUi.IsOpened, 250, 2, "EngraveUncutGemTask.FinalPanelClose");
            await UiEscapeGuard.SafeCloseUiAsync(() => LokiPoe.InGameState.InventoryUi.IsOpened, 200, 1, "EngraveUncutGemTask.FinalInvClose");

            Log.Info("[EngraveUncutGemTask] Gem engraving and socketing sequence completed successfully.");
            return true;
        }

        private static async Task SocketCutGemIntoPanel()
        {
            // If cut gem is on cursor:
            if (LokiPoe.InGameState.CursorItemOverlay.IsOpened)
            {
                if (!LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
                {
                    LokiPoe.Input.SimulateKeyEvent(Keys.G, true, false, false);
                    await Coroutine.Sleep(300);
                }
                if (LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
                {
                    var gemCtrl = LokiPoe.InGameState.SkillGemPanelUi.InventoryControl;
                    var hostGem = FindBestHostGemForSupport(string.Empty, out int openSocketIdx);

                    if (gemCtrl != null && hostGem != null)
                    {
                        Log.InfoFormat("[EngraveUncutGemTask] Equipping cursor support gem into host skill '{0}' (LocalId={1}, SocketIdx={2})...",
                            hostGem.Item.Name, hostGem.Item.LocalId, openSocketIdx);
                        hostGem.BringIntoView(0);
                        await Coroutine.Sleep(150);
                        gemCtrl.EquipSkillGem(hostGem.Item.LocalId, openSocketIdx, true);
                        await Coroutine.Sleep(350);
                    }
                    else if (gemCtrl != null)
                    {
                        Log.Info("[EngraveUncutGemTask] Placing cursor active gem into SkillGemPanelUi main slot.");
                        gemCtrl.PlaceCursorInto(false, true);
                        await Coroutine.Sleep(300);
                    }
                }
                return;
            }

            // If cut gem is in main inventory:
            var cutGem = GetCutSkillGemInInventory(_attemptedCutGemIds);

            if (cutGem != null)
            {
                _attemptedCutGemIds.Add(cutGem.LocalId);
                string cls = cutGem.Class ?? string.Empty;
                string name = cutGem.FullName ?? cutGem.Name ?? string.Empty;
                string meta = cutGem.Metadata ?? string.Empty;
                bool isExplicitActive = cls.Contains("Active", StringComparison.OrdinalIgnoreCase);
                bool isSupport = !isExplicitActive &&
                                 (cls.Contains("Support", StringComparison.OrdinalIgnoreCase) ||
                                  meta.Contains("Support", StringComparison.OrdinalIgnoreCase) ||
                                  name.Contains("Support", StringComparison.OrdinalIgnoreCase) ||
                                  PreferredSupportSkills.Any(s => name.Equals(s, StringComparison.OrdinalIgnoreCase) ||
                                                                  name.StartsWith(s + " ", StringComparison.OrdinalIgnoreCase)));

                Log.InfoFormat("[EngraveUncutGemTask] Picking up cut gem '{0}' (LocalId={1}, IsSupport={2}) from inventory to socket.",
                    cutGem.Name, cutGem.LocalId, isSupport);

                if (!LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
                {
                    LokiPoe.Input.SimulateKeyEvent(Keys.G, true, false, false);
                    await Coroutine.Sleep(300);
                }
                if (!LokiPoe.InGameState.InventoryUi.IsOpened)
                {
                    LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                    await Coroutine.Sleep(250);
                }

                var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                if (mainCtrl != null && LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
                {
                    mainCtrl.Pickup(cutGem.LocalId, true);
                    await Coroutine.Sleep(250);

                    if (LokiPoe.InGameState.CursorItemOverlay.IsOpened)
                    {
                        var gemCtrl = LokiPoe.InGameState.SkillGemPanelUi.InventoryControl;
                        if (gemCtrl != null)
                        {
                            if (isSupport)
                            {
                                var triedHostIds = new HashSet<int>();
                                bool socketedSupport = false;
                                while (LokiPoe.InGameState.CursorItemOverlay.IsOpened)
                                {
                                    var hostGem = FindBestHostGemForSupport(cutGem.Name, out int openSocketIdx, gemCtrl, triedHostIds);
                                    if (hostGem == null)
                                        break;

                                    triedHostIds.Add(hostGem.Item.LocalId);
                                    Log.InfoFormat("[EngraveUncutGemTask] Equipping Support Gem '{0}' into host skill '{1}' (LocalId={2}, SocketIndex={3})...",
                                        cutGem.Name, hostGem.Item.Name, hostGem.Item.LocalId, openSocketIdx);
                                    hostGem.BringIntoView(0);
                                    await Coroutine.Sleep(150);
                                    var eqErr = gemCtrl.EquipSkillGem(hostGem.Item.LocalId, openSocketIdx, true);
                                    await Coroutine.Sleep(350);
                                    if (!LokiPoe.InGameState.CursorItemOverlay.IsOpened)
                                    {
                                        socketedSupport = true;
                                        break;
                                    }
                                    Log.WarnFormat("[EngraveUncutGemTask] EquipSkillGem('{0}' -> '{1}' idx={2}) returned {3}; trying next compatible host if any.",
                                        cutGem.Name, hostGem.Item.Name, openSocketIdx, eqErr);
                                }

                                if (!socketedSupport && LokiPoe.InGameState.CursorItemOverlay.IsOpened)
                                {
                                    if (TryFindOpenWeaponSkillSocketUi(cutGem.Name, out var weaponSkillName, out var sockClickPos))
                                    {
                                        Log.InfoFormat("[EngraveUncutGemTask] Equipping Support Gem '{0}' into weapon-granted skill '{1}' at ({2},{3})...",
                                            cutGem.Name, weaponSkillName, sockClickPos.X, sockClickPos.Y);
                                        MouseManager.SetMousePosition(sockClickPos, false);
                                        await Coroutine.Sleep(100);
                                        MouseManager.ClickLMB(sockClickPos.X, sockClickPos.Y);
                                        await Coroutine.Sleep(350);
                                        if (!LokiPoe.InGameState.CursorItemOverlay.IsOpened)
                                        {
                                            socketedSupport = true;
                                            if (!_weaponSkillSocketedSupports.TryGetValue(weaponSkillName, out var set))
                                            {
                                                set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                                                _weaponSkillSocketedSupports[weaponSkillName] = set;
                                            }
                                            set.Add(cutGem.FullName ?? cutGem.Name ?? string.Empty);
                                        }
                                    }
                                }

                                if (!socketedSupport && LokiPoe.InGameState.CursorItemOverlay.IsOpened)
                                {
                                    string gemKey = cutGem.FullName ?? cutGem.Name ?? string.Empty;
                                    if (!string.IsNullOrEmpty(gemKey))
                                        _failedCutGemNames.Add(gemKey);
                                    Log.WarnFormat("[EngraveUncutGemTask] Support Gem '{0}' could not be socketed into any compatible host; suppressing repeat attempts this session.", cutGem.Name);
                                }
                            }
                            else
                            {
                                Log.Info("[EngraveUncutGemTask] Placing picked Active/Spirit gem into SkillGemPanelUi.");
                                gemCtrl.PlaceCursorInto(false, true);
                                await Coroutine.Sleep(300);

                                // If SkillGemPanelUi was full, the gem remains on the cursor.
                                // Unequip a lower-priority/obsolete starter gem (e.g., Spark, Fireball, Bone Blast) and retry.
                                if (LokiPoe.InGameState.CursorItemOverlay.IsOpened &&
                                    await TryMakeRoomForHigherPriorityGem(cutGem.Name, mainCtrl, gemCtrl))
                                {
                                    var refreshedCut = LokiPoe.InGameState.InventoryUi.InventoryControl_Main?.Inventory?.Items
                                        ?.FirstOrDefault(i => i != null && i.IsValid &&
                                            ((i.FullName ?? i.Name ?? string.Empty).Equals(name, StringComparison.OrdinalIgnoreCase)));
                                    if (refreshedCut != null)
                                    {
                                        mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
                                        gemCtrl = LokiPoe.InGameState.SkillGemPanelUi.InventoryControl;
                                        mainCtrl?.Pickup(refreshedCut.LocalId, true);
                                        await Coroutine.Sleep(250);
                                        if (LokiPoe.InGameState.CursorItemOverlay.IsOpened)
                                        {
                                            gemCtrl?.PlaceCursorInto(false, true);
                                            await Coroutine.Sleep(300);
                                        }
                                    }
                                }

                                if (LokiPoe.InGameState.CursorItemOverlay.IsOpened)
                                {
                                    string gemKey = cutGem.FullName ?? cutGem.Name ?? string.Empty;
                                    if (!string.IsNullOrEmpty(gemKey))
                                        _failedCutGemNames.Add(gemKey);
                                    if (_cachedHostGems.Count > 0)
                                        _observedPanelFullAtCount = Math.Min(_observedPanelFullAtCount, _cachedHostGems.Count);
                                    Log.WarnFormat("[EngraveUncutGemTask] Active/Spirit Gem '{0}' remained on cursor after PlaceCursorInto; suppressing repeat attempts this session (observedFullAt={1}).",
                                        cutGem.Name, _observedPanelFullAtCount);
                                }

                                await TryActivateSocketedSpiritBuffs();
                                await TryBindUnassignedActiveSkillsToSkillBar();
                            }
                        }
                    }
                }
            }
        }

        public static int GetGemBuildPriority(string gemName)
        {
            if (string.IsNullOrWhiteSpace(gemName))
                return 0;

            if (gemName.Contains("Contagion", StringComparison.OrdinalIgnoreCase)) return 100;
            if (gemName.Contains("Essence Drain", StringComparison.OrdinalIgnoreCase)) return 98;
            if (gemName.Contains("Withering Presence", StringComparison.OrdinalIgnoreCase)) return 95;
            if (gemName.Contains("Soul Extraction", StringComparison.OrdinalIgnoreCase) ||
                LichDecayRoutineConfig.Current.IsSoulExtractionName(gemName)) return 94;
            if (gemName.Contains("Dark Effigy", StringComparison.OrdinalIgnoreCase)) return 92;
            if (gemName.Contains("Despair", StringComparison.OrdinalIgnoreCase)) return 90;
            if (gemName.Contains("Grim Feast", StringComparison.OrdinalIgnoreCase)) return 88;
            if (gemName.Contains("Profane Ritual", StringComparison.OrdinalIgnoreCase)) return 86;
            if (gemName.Contains("Unearth", StringComparison.OrdinalIgnoreCase)) return 85;
            if (gemName.Contains("Bone Offering", StringComparison.OrdinalIgnoreCase)) return 80;
            if (gemName.Contains("Sigil of Power", StringComparison.OrdinalIgnoreCase)) return 75;
            if (gemName.Contains("Raging Spirits", StringComparison.OrdinalIgnoreCase)) return 70;
            if (gemName.Contains("Temporal Chains", StringComparison.OrdinalIgnoreCase)) return 40;
            if (gemName.Contains("Skeletal Arsonist", StringComparison.OrdinalIgnoreCase) ||
                gemName.Contains("Skeletal Cleric", StringComparison.OrdinalIgnoreCase) ||
                gemName.Contains("Skeletal Sniper", StringComparison.OrdinalIgnoreCase))
            {
                return 65;
            }

            // Early Act 1 starter fallback skills that should be replaced once core Chaos/Spirit skills arrive
            if (gemName.Contains("Spark", StringComparison.OrdinalIgnoreCase) ||
                gemName.Contains("Fireball", StringComparison.OrdinalIgnoreCase) ||
                gemName.Contains("Bone Blast", StringComparison.OrdinalIgnoreCase) ||
                gemName.Contains("Frostbolt", StringComparison.OrdinalIgnoreCase) ||
                gemName.Contains("Ice Nova", StringComparison.OrdinalIgnoreCase))
            {
                return 10;
            }

            return 30;
        }

        private static async Task<bool> TryMakeRoomForHigherPriorityGem(
            string incomingGemName,
            InventoryControlWrapper mainCtrl,
            InventoryControlWrapper gemCtrl)
        {
            int incomingPriority = GetGemBuildPriority(incomingGemName);
            var equippedGems = LokiPoe.InGameState.SkillGemPanelUi.Gems
                ?.Where(g => g?.Item != null && g.Item.LocalId > 0)
                .OrderBy(g => GetGemBuildPriority(g.Item.FullName ?? g.Item.Name))
                .ToList();

            if (equippedGems == null || equippedGems.Count == 0)
                return false;

            var lowest = equippedGems.First();
            string lowestName = lowest.Item.FullName ?? lowest.Item.Name ?? "Unknown";
            int lowestPriority = GetGemBuildPriority(lowestName);
            if (incomingPriority <= lowestPriority)
                return false;

            await ClearCursorItemHelper();
            if (LokiPoe.InGameState.CursorItemOverlay.IsOpened)
                return false;

            Log.InfoFormat("[EngraveUncutGemTask] SkillGemPanelUi full: unequipping lower-priority '{0}' (prio={1}) to make room for '{2}' (prio={3}).",
                lowestName, lowestPriority, incomingGemName, incomingPriority);

            gemCtrl = LokiPoe.InGameState.SkillGemPanelUi.InventoryControl;
            if (gemCtrl == null)
                return false;

            gemCtrl.FastMove(lowest.Item.LocalId);
            await Coroutine.Sleep(300);
            return true;
        }

        public static IReadOnlyList<string> GetSpiritCategorySearchOrder(string spiritSkillName)
        {
            if (!string.IsNullOrWhiteSpace(spiritSkillName) &&
                spiritSkillName.Contains("Convalescence", StringComparison.OrdinalIgnoreCase))
            {
                return new[] { "All", "Sorceress" };
            }
            return new[] { "All" };
        }

        public static string ResolveSpiritFallbackCategory(IEnumerable<string> availableCategories, string spiritSkillName)
        {
            if (availableCategories == null)
                return null;
            var list = availableCategories.Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
            if (!string.IsNullOrWhiteSpace(spiritSkillName) &&
                spiritSkillName.Contains("Convalescence", StringComparison.OrdinalIgnoreCase))
            {
                var sorc = list.FirstOrDefault(c => c.Contains("Sorceress", StringComparison.OrdinalIgnoreCase));
                if (sorc != null)
                    return sorc;
            }
            return list.FirstOrDefault(c => c.Contains("All", StringComparison.OrdinalIgnoreCase)) ?? list.FirstOrDefault();
        }

        private static bool SafeTryGetSpirit(out int total, out int reserved, out int available)
        {
            total = 0;
            reserved = 0;
            available = 0;
            try
            {
                if (LokiPoe.Me == null) return false;
                var sp = LokiPoe.Me.Spirit;
                total = sp.Total;
                reserved = sp.Reserved;
                available = sp.Available;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool HasCompatibleOpenHostSocketForSupport(string supportName)
        {
            if (FindBestHostGemForSupport(supportName, out _) != null)
                return true;

            if (_cachedHostGems.Count == 0)
                return false;

            bool isDecaySupport = IsDecaySupport(supportName);
            bool requiresHit = supportName != null &&
                               (supportName.Contains("Controlled Destruction", StringComparison.OrdinalIgnoreCase) ||
                                supportName.Contains("Pierce", StringComparison.OrdinalIgnoreCase) ||
                                supportName.Contains("Multiple Projectiles", StringComparison.OrdinalIgnoreCase));

            bool isUnleash = supportName != null && supportName.Contains("Unleash", StringComparison.OrdinalIgnoreCase);
            bool isSpellOnlySupport = isDecaySupport || requiresHit || isUnleash || (supportName != null &&
                (supportName.Contains("Swift Affliction", StringComparison.OrdinalIgnoreCase) ||
                 supportName.Contains("Efficacy", StringComparison.OrdinalIgnoreCase) ||
                 supportName.Contains("Faster Casting", StringComparison.OrdinalIgnoreCase) ||
                 supportName.Contains("Rapid Casting", StringComparison.OrdinalIgnoreCase) ||
                 supportName.Contains("Considered Casting", StringComparison.OrdinalIgnoreCase) ||
                 supportName.Contains("Chain", StringComparison.OrdinalIgnoreCase)));

            bool isCurseOnlySupport = supportName != null &&
                (supportName.Contains("Hex Bloom", StringComparison.OrdinalIgnoreCase) ||
                 supportName.Contains("Ritualistic Curse", StringComparison.OrdinalIgnoreCase) ||
                 supportName.Contains("Heightened Curse", StringComparison.OrdinalIgnoreCase) ||
                 supportName.Contains("Cursed Ground", StringComparison.OrdinalIgnoreCase) ||
                 supportName.Contains("Decaying Hex", StringComparison.OrdinalIgnoreCase));

            bool isTotemOnlySupport = supportName != null &&
                (supportName.Contains("Overabundance", StringComparison.OrdinalIgnoreCase) ||
                 supportName.Contains("Urgent Totems", StringComparison.OrdinalIgnoreCase));

            bool isPersistentAuraOnlySupport = supportName != null &&
                (supportName.Contains("Clarity", StringComparison.OrdinalIgnoreCase) ||
                 supportName.Contains("Vitality", StringComparison.OrdinalIgnoreCase) ||
                 supportName.Contains("Cannibalism", StringComparison.OrdinalIgnoreCase) ||
                 supportName.Contains("Herbalism", StringComparison.OrdinalIgnoreCase) ||
                 supportName.Contains("Mysticism", StringComparison.OrdinalIgnoreCase) ||
                 supportName.Contains("Upwelling", StringComparison.OrdinalIgnoreCase));

            // Guard: Do not cut or socket Spirit-multiplying aura supports when unreserved Spirit is tight (<= 10).
            if (isPersistentAuraOnlySupport &&
                SafeTryGetSpirit(out int spTot1, out _, out int spAvail1) &&
                spTot1 > 0 &&
                spAvail1 <= 10)
                return false;

            foreach (var g in _cachedHostGems)
            {
                string gn = g.Name ?? string.Empty;
                if (!IsSupportCompatibleWithHostName(supportName, gn))
                    continue;
                if (isCurseOnlySupport &&
                    !gn.Contains("Despair", StringComparison.OrdinalIgnoreCase) &&
                    !gn.Contains("Temporal Chains", StringComparison.OrdinalIgnoreCase) &&
                    !gn.Contains("Blasphemy", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (isTotemOnlySupport && !gn.Contains("Dark Effigy", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (isPersistentAuraOnlySupport &&
                    !gn.Contains("Withering Presence", StringComparison.OrdinalIgnoreCase) &&
                    !gn.Contains("Blasphemy", StringComparison.OrdinalIgnoreCase) &&
                    !gn.Contains("Convalescence", StringComparison.OrdinalIgnoreCase) &&
                    !gn.Contains("Ravenous Swarm", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (requiresHit && gn.Contains("Contagion", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (isSpellOnlySupport &&
                    (gn.Contains("Skeletal", StringComparison.OrdinalIgnoreCase) ||
                     gn.Contains("Withering Presence", StringComparison.OrdinalIgnoreCase) ||
                     gn.Contains("Grim Feast", StringComparison.OrdinalIgnoreCase) ||
                     gn.Contains("Convalescence", StringComparison.OrdinalIgnoreCase) ||
                     gn.Contains("Blasphemy", StringComparison.OrdinalIgnoreCase) ||
                     gn.Contains("Blink", StringComparison.OrdinalIgnoreCase) ||
                     gn.Contains("Temporal Chains", StringComparison.OrdinalIgnoreCase) ||
                     gn.Contains("Despair", StringComparison.OrdinalIgnoreCase)))
                    continue;

                if (!string.IsNullOrWhiteSpace(supportName) &&
                    g.SocketedSupports.Any(s => MatchesSkillOrConfiguredAlias(s, supportName)))
                    continue;

                if (g.TotalSockets <= 0 || g.SocketedSupports.Count < g.TotalSockets)
                    return true;
            }
            return TryFindOpenWeaponSkillSocketUi(supportName, out _, out _);
        }

        private static readonly Dictionary<string, HashSet<string>> _weaponSkillSocketedSupports =
            new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        private static bool IsSupportCompatibleWithWeaponSkill(string supportName, string weaponSkillName)
        {
            if (string.IsNullOrWhiteSpace(supportName) || string.IsNullOrWhiteSpace(weaponSkillName))
                return false;

            if (weaponSkillName.Contains("Sigil of Power", StringComparison.OrdinalIgnoreCase))
            {
                return supportName.Contains("Prolonged Duration", StringComparison.OrdinalIgnoreCase) ||
                       supportName.Contains("Magnified Area", StringComparison.OrdinalIgnoreCase) ||
                       supportName.Contains("Cooldown Recovery", StringComparison.OrdinalIgnoreCase) ||
                       supportName.Contains("Efficiency", StringComparison.OrdinalIgnoreCase) ||
                       supportName.Contains("Second Wind", StringComparison.OrdinalIgnoreCase) ||
                       supportName.Contains("Rapid Casting", StringComparison.OrdinalIgnoreCase) ||
                       supportName.Contains("Considered Casting", StringComparison.OrdinalIgnoreCase);
            }

            if (weaponSkillName.Contains("Power Siphon", StringComparison.OrdinalIgnoreCase))
            {
                return supportName.Contains("Rapid Casting", StringComparison.OrdinalIgnoreCase) ||
                       supportName.Contains("Blind", StringComparison.OrdinalIgnoreCase) ||
                       supportName.Contains("Execute", StringComparison.OrdinalIgnoreCase) ||
                       supportName.Contains("Bounty", StringComparison.OrdinalIgnoreCase) ||
                       supportName.Contains("Mobility", StringComparison.OrdinalIgnoreCase) ||
                       supportName.Contains("Charge Profusion", StringComparison.OrdinalIgnoreCase) ||
                       supportName.Contains("Innervate", StringComparison.OrdinalIgnoreCase);
            }

            return false;
        }

        private static bool TryFindOpenWeaponSkillSocketUi(string supportName, out string weaponSkillName, out Vector2i clickPos)
        {
            weaponSkillName = null;
            clickPos = Vector2i.Zero;
            if (!LokiPoe.InGameState.SkillGemPanelUi.IsOpened || string.IsNullOrWhiteSpace(supportName))
                return false;

            var first = LokiPoe.InGameState.SkillGemPanelUi.Gems?.FirstOrDefault(g => g?.Element != null);
            if (first?.Element == null)
                return false;

            var root = first.Element;
            while (root.Parent != null && root.Parent.Parent != null)
                root = root.Parent;

            string[] targets = { "Sigil of Power", "Power Siphon" };
            foreach (var target in targets)
            {
                if (!IsSupportCompatibleWithWeaponSkill(supportName, target))
                    continue;
                if (_weaponSkillSocketedSupports.TryGetValue(target, out var already) &&
                    already.Any(s => MatchesSkillOrConfiguredAlias(s, supportName)))
                    continue;

                var row = FindVisibleSkillRowByName(root, target, 0);
                if (row == null || row.Children == null || row.Children.Count < 6)
                    continue;

                // Children[1] is the active skill icon; Children[2..6] are support sockets 1..5.
                for (int s = 2; s < row.Children.Count; s++)
                {
                    var sock = row.Children[s];
                    if (sock == null || !sock.IsVisible || sock.Children == null || sock.Children.Count < 3)
                        continue;
                    if (sock.Children[2].IsVisible)
                        continue; // Socket already contains a support gem

                    var pos = sock.CenterClickLocation();
                    if (pos.X > 50 && pos.X < 1800 && pos.Y > 100 && pos.Y < 950)
                    {
                        weaponSkillName = target;
                        clickPos = pos;
                        return true;
                    }
                }
            }

            return false;
        }

        private static dynamic FindVisibleSkillRowByName(
            dynamic el, string skillName, int depth)
        {
            if (el == null || !el.IsVisible || depth > 12)
                return null;

            try
            {
                if (el.Children != null && el.Children.Count >= 6)
                {
                    var header = el.Children[0];
                    if (header != null && header.IsVisible && header.Children != null)
                    {
                        for (int i = 0; i < header.Children.Count; i++)
                        {
                            var t = header.Children[i]?.Text;
                            if (!string.IsNullOrWhiteSpace(t) && t.Equals(skillName, StringComparison.OrdinalIgnoreCase))
                                return el;
                        }
                    }
                }

                if (el.Children != null)
                {
                    for (int i = 0; i < el.Children.Count; i++)
                    {
                        var found = FindVisibleSkillRowByName(el.Children[i], skillName, depth + 1);
                        if (found != null)
                            return found;
                    }
                }
            }
            catch
            {
            }

            return null;
        }

        public static bool IsSupportCompatibleWithHostName(string supportName, string hostName)
        {
            if (string.IsNullOrWhiteSpace(supportName) || string.IsNullOrWhiteSpace(hostName))
                return false;

            if (IsDecaySupport(supportName))
            {
                return hostName.Contains("Essence Drain", StringComparison.OrdinalIgnoreCase) ||
                       hostName.Contains("Contagion", StringComparison.OrdinalIgnoreCase) ||
                       hostName.Contains("Dark Effigy", StringComparison.OrdinalIgnoreCase) ||
                       hostName.Contains("Profane Ritual", StringComparison.OrdinalIgnoreCase) ||
                       hostName.Contains("Unearth", StringComparison.OrdinalIgnoreCase);
            }

            bool isPersistentAuraSupport =
                supportName.Contains("Clarity", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Vitality", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Cannibalism", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Herbalism", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Mysticism", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Upwelling", StringComparison.OrdinalIgnoreCase);

            // Never cut or socket Spirit-multiplying aura supports when unreserved Spirit is tight (<= 10).
            if (isPersistentAuraSupport &&
                SafeTryGetSpirit(out int spTot2, out _, out int spAvail2) &&
                spTot2 > 0 &&
                spAvail2 <= 10)
                return false;

            bool isCurseOnlySupport =
                supportName.Contains("Hex Bloom", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Ritualistic Curse", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Heightened Curse", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Cursed Ground", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Decaying Hex", StringComparison.OrdinalIgnoreCase);
            if (isCurseOnlySupport)
            {
                return hostName.Contains("Despair", StringComparison.OrdinalIgnoreCase) ||
                       hostName.Contains("Temporal Chains", StringComparison.OrdinalIgnoreCase) ||
                       hostName.Contains("Blasphemy", StringComparison.OrdinalIgnoreCase);
            }

            bool isTotemOnlySupport =
                supportName.Contains("Overabundance", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Urgent Totems", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Splinter Totem", StringComparison.OrdinalIgnoreCase);
            if (isTotemOnlySupport)
                return hostName.Contains("Dark Effigy", StringComparison.OrdinalIgnoreCase);

            bool isCooldownOnlySupport =
                supportName.Contains("Second Wind", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Cooldown Recovery", StringComparison.OrdinalIgnoreCase);
            if (isCooldownOnlySupport)
            {
                return hostName.Contains("Convalescence", StringComparison.OrdinalIgnoreCase) ||
                       hostName.Contains("Blink", StringComparison.OrdinalIgnoreCase) ||
                       hostName.Contains("Frost Bomb", StringComparison.OrdinalIgnoreCase) ||
                       hostName.Contains("Sigil of Power", StringComparison.OrdinalIgnoreCase);
            }

            bool isMinionOnlySupport =
                supportName.Contains("Feeding Frenzy", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Meat Shield", StringComparison.OrdinalIgnoreCase);
            if (isMinionOnlySupport)
            {
                return hostName.Contains("Unearth", StringComparison.OrdinalIgnoreCase) ||
                       hostName.Contains("Skeletal", StringComparison.OrdinalIgnoreCase) ||
                       hostName.Contains("Raging Spirits", StringComparison.OrdinalIgnoreCase) ||
                       hostName.Contains("Raise Zombie", StringComparison.OrdinalIgnoreCase);
            }

            if (supportName.Contains("Slow Potency", StringComparison.OrdinalIgnoreCase))
            {
                return hostName.Contains("Blasphemy", StringComparison.OrdinalIgnoreCase) ||
                       hostName.Contains("Temporal Chains", StringComparison.OrdinalIgnoreCase) ||
                       hostName.Contains("Entangle", StringComparison.OrdinalIgnoreCase) ||
                       hostName.Contains("Frost Bomb", StringComparison.OrdinalIgnoreCase) ||
                       hostName.Contains("Despair", StringComparison.OrdinalIgnoreCase);
            }

            if (supportName.Contains("Magnified Area", StringComparison.OrdinalIgnoreCase) &&
                hostName.Contains("Essence Drain", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (isPersistentAuraSupport || supportName.Contains("Strong Hearted", StringComparison.OrdinalIgnoreCase))
            {
                return hostName.Contains("Withering Presence", StringComparison.OrdinalIgnoreCase) ||
                       hostName.Contains("Blasphemy", StringComparison.OrdinalIgnoreCase) ||
                       hostName.Contains("Convalescence", StringComparison.OrdinalIgnoreCase) ||
                       hostName.Contains("Ravenous Swarm", StringComparison.OrdinalIgnoreCase);
            }

            bool isHitOrSpellDamageSupport =
                supportName.Contains("Controlled Destruction", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Concentrated Area", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Unleash", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Swift Affliction", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Efficacy", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Faster Casting", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Rapid Casting", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Considered Casting", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Chain", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Pierce", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Multiple Projectiles", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Deliberation", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Derange", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Intense Agony", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Extraction", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Ignite", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Poison", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Deadly Poison", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Execute", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Culling Strike", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Blind", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Bounty", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Chaotic Freeze", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Zenith", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Chaos Attunement", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Concussive Runes", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Fortress", StringComparison.OrdinalIgnoreCase) ||
                supportName.Contains("Runeforged Blades", StringComparison.OrdinalIgnoreCase);

            if (isHitOrSpellDamageSupport)
            {
                if (hostName.Contains("Skeletal", StringComparison.OrdinalIgnoreCase) ||
                    hostName.Contains("Withering Presence", StringComparison.OrdinalIgnoreCase) ||
                    hostName.Contains("Grim Feast", StringComparison.OrdinalIgnoreCase) ||
                    hostName.Contains("Convalescence", StringComparison.OrdinalIgnoreCase) ||
                    hostName.Contains("Blasphemy", StringComparison.OrdinalIgnoreCase) ||
                    hostName.Contains("Blink", StringComparison.OrdinalIgnoreCase) ||
                    hostName.Contains("Temporal Chains", StringComparison.OrdinalIgnoreCase) ||
                    hostName.Contains("Despair", StringComparison.OrdinalIgnoreCase))
                    return false;

                if (hostName.Contains("Ravenous Swarm", StringComparison.OrdinalIgnoreCase))
                {
                    return supportName.Contains("Poison", StringComparison.OrdinalIgnoreCase) ||
                           supportName.Contains("Deadly Poison", StringComparison.OrdinalIgnoreCase) ||
                           supportName.Contains("Culling Strike", StringComparison.OrdinalIgnoreCase) ||
                           supportName.Contains("Blind", StringComparison.OrdinalIgnoreCase) ||
                           supportName.Contains("Concentrated Area", StringComparison.OrdinalIgnoreCase) ||
                           supportName.Contains("Swift Affliction", StringComparison.OrdinalIgnoreCase);
                }

                if (hostName.Contains("Contagion", StringComparison.OrdinalIgnoreCase) ||
                    hostName.Contains("Profane Ritual", StringComparison.OrdinalIgnoreCase))
                {
                    if (supportName.Contains("Pierce", StringComparison.OrdinalIgnoreCase) ||
                        supportName.Contains("Multiple Projectiles", StringComparison.OrdinalIgnoreCase) ||
                        supportName.Contains("Chain", StringComparison.OrdinalIgnoreCase) ||
                        supportName.Contains("Fortress", StringComparison.OrdinalIgnoreCase) ||
                        supportName.Contains("Runeforged Blades", StringComparison.OrdinalIgnoreCase))
                        return false;
                    if (hostName.Contains("Contagion", StringComparison.OrdinalIgnoreCase) &&
                        (supportName.Contains("Controlled Destruction", StringComparison.OrdinalIgnoreCase) ||
                         supportName.Contains("Poison", StringComparison.OrdinalIgnoreCase) ||
                         supportName.Contains("Execute", StringComparison.OrdinalIgnoreCase) ||
                         supportName.Contains("Extraction", StringComparison.OrdinalIgnoreCase) ||
                         supportName.Contains("Ignite", StringComparison.OrdinalIgnoreCase)))
                        return false;
                }
            }

            return true;
        }

        public static int ScoreHostGemForSupport(string supportName, string hostName)
        {
            if (!IsSupportCompatibleWithHostName(supportName, hostName))
                return int.MinValue;

            string sup = supportName ?? string.Empty;
            string n = hostName ?? string.Empty;
            bool isDecay = IsDecaySupport(sup);
            bool isUnleash = sup.Contains("Unleash", StringComparison.OrdinalIgnoreCase);
            bool isControlledDestruction = sup.Contains("Controlled Destruction", StringComparison.OrdinalIgnoreCase);
            bool isMagnifiedArea = sup.Contains("Magnified Area", StringComparison.OrdinalIgnoreCase);
            bool isProlongedDuration = sup.Contains("Prolonged Duration", StringComparison.OrdinalIgnoreCase);
            bool isCooldownSupport = sup.Contains("Second Wind", StringComparison.OrdinalIgnoreCase) ||
                                     sup.Contains("Cooldown Recovery", StringComparison.OrdinalIgnoreCase);
            bool isMinionSupport = sup.Contains("Feeding Frenzy", StringComparison.OrdinalIgnoreCase) ||
                                   sup.Contains("Meat Shield", StringComparison.OrdinalIgnoreCase);
            bool isSlowPotency = sup.Contains("Slow Potency", StringComparison.OrdinalIgnoreCase);
            bool isSwarmUtility = sup.Contains("Culling Strike", StringComparison.OrdinalIgnoreCase) ||
                                  sup.Contains("Blind", StringComparison.OrdinalIgnoreCase) ||
                                  sup.Contains("Bounty", StringComparison.OrdinalIgnoreCase);
            bool isTotemOrPoisonHit = sup.Contains("Execute", StringComparison.OrdinalIgnoreCase) ||
                                      sup.Contains("Deadly Poison", StringComparison.OrdinalIgnoreCase);

            if (isDecay)
            {
                if (n.Contains("Essence Drain", StringComparison.OrdinalIgnoreCase)) return 100;
                if (n.Contains("Dark Effigy", StringComparison.OrdinalIgnoreCase)) return 95;
                if (n.Contains("Contagion", StringComparison.OrdinalIgnoreCase)) return 92;
                if (n.Contains("Profane Ritual", StringComparison.OrdinalIgnoreCase)) return 90;
                if (n.Contains("Unearth", StringComparison.OrdinalIgnoreCase)) return 75;
                return 40;
            }
            if (isUnleash)
            {
                if (n.Contains("Contagion", StringComparison.OrdinalIgnoreCase)) return 100;
                if (n.Contains("Profane Ritual", StringComparison.OrdinalIgnoreCase)) return 90;
                if (n.Contains("Unearth", StringComparison.OrdinalIgnoreCase)) return 85;
                if (n.Contains("Entangle", StringComparison.OrdinalIgnoreCase)) return 80;
                if (n.Contains("Essence Drain", StringComparison.OrdinalIgnoreCase)) return 70;
                return 40;
            }
            if (isControlledDestruction)
            {
                if (n.Contains("Dark Effigy", StringComparison.OrdinalIgnoreCase)) return 100;
                if (LichDecayRoutineConfig.Current.IsSoulExtractionName(n)) return 95;
                if (n.Contains("Frost Bomb", StringComparison.OrdinalIgnoreCase)) return 90;
                if (n.Contains("Profane Ritual", StringComparison.OrdinalIgnoreCase)) return 85;
                if (n.Contains("Unearth", StringComparison.OrdinalIgnoreCase)) return 80;
                if (n.Contains("Essence Drain", StringComparison.OrdinalIgnoreCase)) return 35;
                return 50;
            }
            if (isMagnifiedArea)
            {
                if (n.Contains("Contagion", StringComparison.OrdinalIgnoreCase)) return 100;
                if (n.Contains("Profane Ritual", StringComparison.OrdinalIgnoreCase)) return 95;
                if (n.Contains("Despair", StringComparison.OrdinalIgnoreCase)) return 92;
                if (n.Contains("Blasphemy", StringComparison.OrdinalIgnoreCase)) return 90;
                if (LichDecayRoutineConfig.Current.IsSoulExtractionName(n)) return 88;
                if (n.Contains("Unearth", StringComparison.OrdinalIgnoreCase)) return 85;
                if (n.Contains("Frost Bomb", StringComparison.OrdinalIgnoreCase)) return 80;
                if (n.Contains("Ravenous Swarm", StringComparison.OrdinalIgnoreCase)) return 75;
                if (n.Contains("Dark Effigy", StringComparison.OrdinalIgnoreCase)) return 60;
                if (n.Contains("Essence Drain", StringComparison.OrdinalIgnoreCase)) return 10;
                return 50;
            }
            if (isProlongedDuration)
            {
                if (n.Contains("Contagion", StringComparison.OrdinalIgnoreCase)) return 100;
                if (n.Contains("Profane Ritual", StringComparison.OrdinalIgnoreCase)) return 96;
                if (n.Contains("Despair", StringComparison.OrdinalIgnoreCase)) return 92;
                if (n.Contains("Convalescence", StringComparison.OrdinalIgnoreCase)) return 90;
                if (n.Contains("Unearth", StringComparison.OrdinalIgnoreCase)) return 86;
                if (n.Contains("Ravenous Swarm", StringComparison.OrdinalIgnoreCase)) return 84;
                if (n.Contains("Withering Presence", StringComparison.OrdinalIgnoreCase)) return 82;
                if (n.Contains("Dark Effigy", StringComparison.OrdinalIgnoreCase)) return 75;
                if (n.Contains("Essence Drain", StringComparison.OrdinalIgnoreCase)) return 35;
                return 50;
            }
            if (isCooldownSupport)
            {
                if (n.Contains("Convalescence", StringComparison.OrdinalIgnoreCase)) return 100;
                if (n.Contains("Blink", StringComparison.OrdinalIgnoreCase)) return 90;
                if (n.Contains("Frost Bomb", StringComparison.OrdinalIgnoreCase)) return 80;
                if (n.Contains("Sigil of Power", StringComparison.OrdinalIgnoreCase)) return 70;
                return 40;
            }
            if (isMinionSupport)
            {
                if (n.Contains("Unearth", StringComparison.OrdinalIgnoreCase)) return 100;
                if (n.Contains("Skeletal", StringComparison.OrdinalIgnoreCase)) return 85;
                return 40;
            }
            if (isSlowPotency)
            {
                if (n.Contains("Blasphemy", StringComparison.OrdinalIgnoreCase)) return 100;
                if (n.Contains("Temporal Chains", StringComparison.OrdinalIgnoreCase)) return 95;
                if (n.Contains("Entangle", StringComparison.OrdinalIgnoreCase)) return 85;
                if (n.Contains("Frost Bomb", StringComparison.OrdinalIgnoreCase)) return 80;
                return 40;
            }
            if (isSwarmUtility)
            {
                if (n.Contains("Ravenous Swarm", StringComparison.OrdinalIgnoreCase)) return 100;
                if (n.Contains("Dark Effigy", StringComparison.OrdinalIgnoreCase)) return 85;
                if (n.Contains("Unearth", StringComparison.OrdinalIgnoreCase)) return 80;
                if (n.Contains("Essence Drain", StringComparison.OrdinalIgnoreCase)) return 40;
                return 50;
            }
            if (isTotemOrPoisonHit)
            {
                if (n.Contains("Dark Effigy", StringComparison.OrdinalIgnoreCase)) return 100;
                if (LichDecayRoutineConfig.Current.IsSoulExtractionName(n) && sup.Contains("Execute", StringComparison.OrdinalIgnoreCase)) return 95;
                if (n.Contains("Ravenous Swarm", StringComparison.OrdinalIgnoreCase) && sup.Contains("Poison", StringComparison.OrdinalIgnoreCase)) return 90;
                if (n.Contains("Unearth", StringComparison.OrdinalIgnoreCase)) return 80;
                if (n.Contains("Essence Drain", StringComparison.OrdinalIgnoreCase)) return 40;
                return 50;
            }
            if (n.Contains("Essence Drain", StringComparison.OrdinalIgnoreCase)) return 100;
            if (LichDecayRoutineConfig.Current.IsSoulExtractionName(n)) return 94;
            if (n.Contains("Contagion", StringComparison.OrdinalIgnoreCase)) return 90;
            if (n.Contains("Ravenous Swarm", StringComparison.OrdinalIgnoreCase) &&
                (sup.Contains("Poison", StringComparison.OrdinalIgnoreCase) ||
                 sup.Contains("Withering Touch", StringComparison.OrdinalIgnoreCase) ||
                 sup.Contains("Concentrated Area", StringComparison.OrdinalIgnoreCase) ||
                 sup.Contains("Swift Affliction", StringComparison.OrdinalIgnoreCase)))
                return 88;
            if (n.Contains("Profane Ritual", StringComparison.OrdinalIgnoreCase)) return 87;
            if (n.Contains("Dark Effigy", StringComparison.OrdinalIgnoreCase)) return 85;
            if (n.Contains("Frost Bomb", StringComparison.OrdinalIgnoreCase)) return 82;
            if (n.Contains("Unearth", StringComparison.OrdinalIgnoreCase)) return 80;
            if (n.Contains("Despair", StringComparison.OrdinalIgnoreCase)) return 75;
            if ((sup.Contains("Vitality", StringComparison.OrdinalIgnoreCase) ||
                 sup.Contains("Cool Headed", StringComparison.OrdinalIgnoreCase) ||
                 sup.Contains("Strong Hearted", StringComparison.OrdinalIgnoreCase)) &&
                n.Contains("Skeletal Warrior", StringComparison.OrdinalIgnoreCase))
                return 95;
            return 50;
        }

        private static LokiPoe.InGameState.SkillGemPanelUi.SkillGemEntry FindBestHostGemForSupport(
            string supportName,
            out int openSocketIndex,
            InventoryControlWrapper gemCtrl = null,
            HashSet<int> excludeHostIds = null)
        {
            openSocketIndex = 0;
            var allGems = LokiPoe.InGameState.SkillGemPanelUi.Gems?.Where(g => g?.Item != null).ToList();
            if (allGems == null || allGems.Count == 0)
                return null;

            // Order preferred host skills per support archetype, strictly filtering incompatible hosts first
            var orderedCandidates = allGems
                .Where(g => IsSupportCompatibleWithHostName(supportName, g.Item.Name ?? string.Empty))
                .OrderByDescending(g => ScoreHostGemForSupport(supportName, g.Item.Name ?? string.Empty))
                .ToList();

            foreach (var candidate in orderedCandidates)
            {
                if (excludeHostIds != null && excludeHostIds.Contains(candidate.Item.LocalId))
                    continue;

                if (!string.IsNullOrWhiteSpace(supportName) && candidate.Item.SocketedGems != null &&
                    candidate.Item.SocketedGems.Any(sg => sg != null &&
                        MatchesSkillOrConfiguredAlias(sg.FullName ?? sg.Name ?? string.Empty, supportName)))
                    continue;

                int idx = FindFirstOpenSupportSocketIndex(candidate);
                if (idx >= 0)
                {
                    openSocketIndex = idx;
                    return candidate;
                }
            }

            openSocketIndex = -1;
            return null;
        }

        private static int FindFirstOpenSupportSocketIndex(LokiPoe.InGameState.SkillGemPanelUi.SkillGemEntry entry)
        {
            if (entry == null) return -1;
            try
            {
                var item = entry.Item;
                int total = Math.Max(item?.SocketCount ?? 0, entry.SupportSockets?.Count ?? 0);
                if (total <= 0)
                    return 0;

                var gems = item?.SocketedGems;
                for (int i = 0; i < total; i++)
                {
                    if (gems == null || i >= gems.Length || gems[i] == null)
                        return i;
                }
                return -1;
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>
        /// Priority 4: Activates persistent Spirit reservation buffs (Withering Presence, Grim Feast, Raging Spirits)
        /// via SkillGemEntry.SetActive(true) whenever sufficient unreserved Spirit is available.
        /// </summary>
        private static async Task TryActivateSocketedSpiritBuffs()
        {
            try
            {
                if (!LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
                {
                    LokiPoe.Input.SimulateKeyEvent(Keys.G, true, false, false);
                    await Coroutine.Sleep(300);
                }
                if (!LokiPoe.InGameState.SkillGemPanelUi.IsOpened)
                    return;

                var entries = LokiPoe.InGameState.SkillGemPanelUi.Gems;
                if (entries == null) return;

                int spiritTotal = 0;
                int spiritReserved = 0;
                try
                {
                    spiritTotal = LokiPoe.Me.Spirit.Total;
                    spiritReserved = LokiPoe.Me.Spirit.Reserved;
                }
                catch { }
                int freeSpirit = Math.Max(0, spiritTotal - spiritReserved);

                foreach (var entry in entries)
                {
                    if (entry?.Item == null) continue;
                    bool canToggle = false;
                    bool isActive = false;
                    try
                    {
                        canToggle = entry.CanToggle;
                        isActive = entry.IsActive == true;
                    }
                    catch { continue; }

                    if (canToggle && !isActive)
                    {
                        string gemName = entry.Item.FullName ?? entry.Item.Name ?? string.Empty;
                        string auraToken = gemName.Trim().ToLowerInvariant().Replace(" ", "_");
                        bool alreadyHasAura = false;
                        try
                        {
                            alreadyHasAura = LokiPoe.Me.Auras != null && LokiPoe.Me.Auras.Any(a =>
                            {
                                if (a == null) return false;
                                string iname = a.InternalName ?? string.Empty;
                                string aname = a.Name ?? string.Empty;
                                return (!string.IsNullOrEmpty(auraToken) && iname.Contains(auraToken, StringComparison.OrdinalIgnoreCase)) ||
                                       (!string.IsNullOrEmpty(gemName) &&
                                        (aname.Contains(gemName, StringComparison.OrdinalIgnoreCase) ||
                                         iname.Contains(gemName.Replace(" ", string.Empty), StringComparison.OrdinalIgnoreCase)));
                            });
                        }
                        catch { }

                        if (alreadyHasAura)
                            continue;

                        int estimatedCost = gemName.Contains("Blink", StringComparison.OrdinalIgnoreCase) ||
                                            gemName.Contains("Blasphemy", StringComparison.OrdinalIgnoreCase)
                            ? 60
                            : (gemName.Contains("Grim Feast", StringComparison.OrdinalIgnoreCase) ||
                               gemName.Contains("Withering Presence", StringComparison.OrdinalIgnoreCase) ||
                               gemName.Contains("Convalescence", StringComparison.OrdinalIgnoreCase) ||
                               gemName.Contains("Raging Spirits", StringComparison.OrdinalIgnoreCase)
                                ? 30
                                : 10);

                        if (spiritTotal > 0 && freeSpirit < estimatedCost)
                            continue;

                        if (_failedSpiritToggleBudgets.TryGetValue(entry.Item.LocalId, out var prevBudget) &&
                            prevBudget.TotalSpirit == spiritTotal && prevBudget.ReservedSpirit == spiritReserved)
                            continue;

                        Log.InfoFormat("[EngraveUncutGemTask] Activating socketed Spirit Gem '{0}' via SetActive(true) (freeSpirit={1}/{2})...",
                            entry.Item.Name, freeSpirit, spiritTotal);
                        entry.BringIntoView(0);
                        await Coroutine.Sleep(120);
                        var res = entry.SetActive(true);
                        Log.InfoFormat("[EngraveUncutGemTask] SetActive(true) on '{0}' -> {1}.", entry.Item.Name, res);
                        if (!res)
                        {
                            _failedSpiritToggleBudgets[entry.Item.LocalId] = (spiritTotal, spiritReserved);
                        }
                        else
                        {
                            _failedSpiritToggleBudgets.Remove(entry.Item.LocalId);
                            try
                            {
                                spiritTotal = LokiPoe.Me.Spirit.Total;
                                spiritReserved = LokiPoe.Me.Spirit.Reserved;
                                freeSpirit = Math.Max(0, spiritTotal - spiritReserved);
                            }
                            catch { }
                        }
                        await Coroutine.Sleep(250);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[EngraveUncutGemTask] TryActivateSocketedSpiritBuffs handled: {0}", ex.Message);
            }
        }

        private static async Task TryBindUnassignedActiveSkillsToSkillBar()
        {
            try
            {
                await SkillBarBindHelper.BindMissingPrioritySkillsAsync(maxBindsPerCall: 4, callerName: "EngraveUncutGemTask");
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[EngraveUncutGemTask] TryBindUnassignedActiveSkillsToSkillBar note: {0}", ex.Message);
            }
        }

        public static async Task<bool> ClearCursorItemHelper()
        {
            if (!LokiPoe.InGameState.CursorItemOverlay.IsOpened)
                return true;

            if (!LokiPoe.InGameState.InventoryUi.IsOpened)
            {
                LokiPoe.Input.SimulateKeyEvent(LokiPoe.Input.Binding.open_inventory_panel, true, false, false);
                await Coroutine.Sleep(250);
            }

            var mainCtrl = LokiPoe.InGameState.InventoryUi.InventoryControl_Main;
            var mainInv = mainCtrl?.Inventory;
            if (mainCtrl != null && mainInv != null)
            {
                var cursorSize = LokiPoe.InGameState.CursorItemOverlay.ItemSize;
                if (cursorSize == Vector2i.Zero && LokiPoe.InGameState.CursorItemOverlay.Item != null)
                    cursorSize = LokiPoe.InGameState.CursorItemOverlay.Item.Size;
                if (cursorSize == Vector2i.Zero)
                    cursorSize = new Vector2i(1, 1);

                if (mainInv.CanFitItem(cursorSize, out int freeCol, out int freeRow))
                {
                    mainCtrl.PlaceCursorInto(freeCol, freeRow, false, true);
                    await Coroutine.Sleep(250);
                }
                else
                {
                    mainCtrl.PlaceCursorInto(false, true);
                    await Coroutine.Sleep(250);
                }
            }

            return !LokiPoe.InGameState.CursorItemOverlay.IsOpened;
        }
    }

    // =========================================================================
    // TASK: AutoIdentifyAndEquipTask â€” Witch Wisdom Identification & Auto-Equip
    // =========================================================================
}
