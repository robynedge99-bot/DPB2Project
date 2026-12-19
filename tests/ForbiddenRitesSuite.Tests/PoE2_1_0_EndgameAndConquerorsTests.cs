using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DreamPoeBot.Loki;
using DreamPoeBot.Loki.Elements;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;
using DreamPoeBot.Loki.RemoteMemoryObjects;
using ForbiddenRitesSuite.Bot;
using ForbiddenRitesSuite.Routine;
using Xunit;

namespace ForbiddenRitesSuite.Tests
{
    public class PoE2_1_0_EndgameAndConquerorsTests
    {
        private sealed class WaystoneMockItemDef
        {
            public string Name = "Waystone";
            public string FullName = "Waystone";
            public string Class = "Map";
            public bool IsValid = true;
            public bool IsIdentified = true;
            public Rarity Rarity = Rarity.Rare;
            public int MapTier = 12;
            public bool IsCorrupted = false;
            public bool IsMirrored = false;
            public Dictionary<StatTypeGGG, int> Stats = new Dictionary<StatTypeGGG, int>();
            public List<ModAffix> Affixes = new List<ModAffix>();
        }

        private sealed class WaystoneMockHarness : IDisposable
        {
            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool VirtualProtect(IntPtr lpAddress, UIntPtr dwSize, uint flNewProtect, out uint lpflOldProtect);

            private sealed class PatchRecord
            {
                public IntPtr CodeAddr;
                public byte[] OrigCodeBytes;
                public IntPtr? SlotAddr;
                public IntPtr OrigSlotTarget;
            }

            private static readonly FieldInfo RemoteAddrField =
                typeof(RemoteMemoryObject).GetFields(BindingFlags.NonPublic | BindingFlags.Instance)
                    .FirstOrDefault(f => f.FieldType == typeof(long));
            private static long _nextMockAddress = 0x10000L;

            private static readonly Dictionary<Item, WaystoneMockItemDef> ItemDefs = new Dictionary<Item, WaystoneMockItemDef>(ReferenceEqualityComparer.Instance);
            private static readonly Dictionary<ModAffix, (string Display, string Internal)> AffixDefs = new Dictionary<ModAffix, (string, string)>(ReferenceEqualityComparer.Instance);
            private readonly List<PatchRecord> _patches = new List<PatchRecord>();

            public WaystoneMockHarness()
            {
                ItemDefs.Clear();
                AffixDefs.Clear();

                Hook(typeof(Item).GetProperty("IsValid")!.GetGetMethod()!, nameof(HookIsValid));
                Hook(typeof(Item).GetProperty("Name")!.GetGetMethod()!, nameof(HookName));
                Hook(typeof(Item).GetProperty("FullName")!.GetGetMethod()!, nameof(HookFullName));
                Hook(typeof(Item).GetProperty("Class")!.GetGetMethod()!, nameof(HookClass));
                Hook(typeof(Item).GetProperty("IsIdentified")!.GetGetMethod()!, nameof(HookIsIdentified));
                Hook(typeof(Item).GetProperty("Rarity")!.GetGetMethod()!, nameof(HookRarity));
                Hook(typeof(Item).GetProperty("MapTier")!.GetGetMethod()!, nameof(HookMapTier));
                Hook(typeof(Item).GetProperty("IsCorrupted")!.GetGetMethod()!, nameof(HookIsCorrupted));
                Hook(typeof(Item).GetProperty("IsMirrored")!.GetGetMethod()!, nameof(HookIsMirrored));
                Hook(typeof(Item).GetProperty("Stats")!.GetGetMethod()!, nameof(HookStats));
                Hook(typeof(Item).GetProperty("Affixes")!.GetGetMethod()!, nameof(HookAffixes));
                Hook(typeof(ModAffix).GetProperty("DisplayName")!.GetGetMethod()!, nameof(HookAffixDisplayName));
                Hook(typeof(ModAffix).GetProperty("InternalName")!.GetGetMethod()!, nameof(HookAffixInternalName));
            }

            public Item CreateWaystone(int tier, Rarity rarity, bool isIdentified, params string[] affixDisplayNames)
            {
                var affixes = new List<ModAffix>();
                foreach (string name in affixDisplayNames)
                {
                    var affix = (ModAffix)RuntimeHelpers.GetUninitializedObject(typeof(ModAffix));
                    AffixDefs[affix] = (name, name.Replace(" ", "_"));
                    affixes.Add(affix);
                }

                var item = (Item)RuntimeHelpers.GetUninitializedObject(typeof(Item));
                RemoteAddrField?.SetValue(item, _nextMockAddress++);
                ItemDefs[item] = new WaystoneMockItemDef
                {
                    Name = $"Waystone (Tier {tier})",
                    FullName = $"Waystone (Tier {tier})",
                    Class = "Map",
                    IsValid = true,
                    IsIdentified = isIdentified,
                    Rarity = rarity,
                    MapTier = tier,
                    Affixes = affixes
                };
                return item;
            }

            private void Hook(MethodInfo source, string hookMethodName)
            {
                MethodInfo destination = typeof(WaystoneMockHarness).GetMethod(hookMethodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!;
                RuntimeHelpers.PrepareMethod(source.MethodHandle);
                RuntimeHelpers.PrepareMethod(destination.MethodHandle);

                IntPtr srcThunk = source.MethodHandle.GetFunctionPointer();
                IntPtr dstCode = destination.MethodHandle.GetFunctionPointer();

                var thunkHead = new byte[6];
                Marshal.Copy(srcThunk, thunkHead, 0, 6);
                if (thunkHead[0] == 0xFF && thunkHead[1] == 0x25)
                {
                    int offset = BitConverter.ToInt32(thunkHead, 2);
                    IntPtr slotAddr = new IntPtr(srcThunk.ToInt64() + 6 + offset);
                    IntPtr origTarget = Marshal.ReadIntPtr(slotAddr);
                    VirtualProtect(slotAddr, (UIntPtr)IntPtr.Size, 0x40, out uint oldSlotProtect);
                    Marshal.WriteIntPtr(slotAddr, dstCode);
                    VirtualProtect(slotAddr, (UIntPtr)IntPtr.Size, oldSlotProtect, out _);
                    _patches.Add(new PatchRecord { SlotAddr = slotAddr, OrigSlotTarget = origTarget });
                    return;
                }

                IntPtr srcCode = ResolveNativeCode(srcThunk);
                var origBytes = new byte[12];
                Marshal.Copy(srcCode, origBytes, 0, 12);

                var patchBytes = new byte[12];
                patchBytes[0] = 0x48;
                patchBytes[1] = 0xB8;
                Buffer.BlockCopy(BitConverter.GetBytes(dstCode.ToInt64()), 0, patchBytes, 2, 8);
                patchBytes[10] = 0xFF;
                patchBytes[11] = 0xE0;

                VirtualProtect(srcCode, (UIntPtr)12, 0x40, out uint oldProtect);
                Marshal.Copy(patchBytes, 0, srcCode, 12);
                VirtualProtect(srcCode, (UIntPtr)12, oldProtect, out _);

                _patches.Add(new PatchRecord { CodeAddr = srcCode, OrigCodeBytes = origBytes });
            }

            private static IntPtr ResolveNativeCode(IntPtr ptr)
            {
                var head = new byte[6];
                Marshal.Copy(ptr, head, 0, 6);
                if (head[0] == 0xFF && head[1] == 0x25)
                {
                    int offset = BitConverter.ToInt32(head, 2);
                    IntPtr targetSlot = new IntPtr(ptr.ToInt64() + 6 + offset);
                    return Marshal.ReadIntPtr(targetSlot);
                }
                return ptr;
            }

            public void Dispose()
            {
                for (int i = _patches.Count - 1; i >= 0; i--)
                {
                    var rec = _patches[i];
                    if (rec.SlotAddr.HasValue)
                    {
                        VirtualProtect(rec.SlotAddr.Value, (UIntPtr)IntPtr.Size, 0x40, out uint oldSlotProtect);
                        Marshal.WriteIntPtr(rec.SlotAddr.Value, rec.OrigSlotTarget);
                        VirtualProtect(rec.SlotAddr.Value, (UIntPtr)IntPtr.Size, oldSlotProtect, out _);
                    }
                    else if (rec.CodeAddr != IntPtr.Zero && rec.OrigCodeBytes != null)
                    {
                        VirtualProtect(rec.CodeAddr, (UIntPtr)12, 0x40, out uint oldProtect);
                        Marshal.Copy(rec.OrigCodeBytes, 0, rec.CodeAddr, 12);
                        VirtualProtect(rec.CodeAddr, (UIntPtr)12, oldProtect, out _);
                    }
                }
                ItemDefs.Clear();
                AffixDefs.Clear();
            }

            private static bool HookIsValid(Item item) => !ReferenceEquals(item, null) && ItemDefs.TryGetValue(item, out var d) && d.IsValid;
            private static string HookName(Item item) => !ReferenceEquals(item, null) && ItemDefs.TryGetValue(item, out var d) ? d.Name : string.Empty;
            private static string HookFullName(Item item) => !ReferenceEquals(item, null) && ItemDefs.TryGetValue(item, out var d) ? d.FullName : string.Empty;
            private static string HookClass(Item item) => !ReferenceEquals(item, null) && ItemDefs.TryGetValue(item, out var d) ? d.Class : string.Empty;
            private static bool HookIsIdentified(Item item) => !ReferenceEquals(item, null) && ItemDefs.TryGetValue(item, out var d) && d.IsIdentified;
            private static Rarity HookRarity(Item item) => !ReferenceEquals(item, null) && ItemDefs.TryGetValue(item, out var d) ? d.Rarity : Rarity.Normal;
            private static int HookMapTier(Item item) => !ReferenceEquals(item, null) && ItemDefs.TryGetValue(item, out var d) ? d.MapTier : 0;
            private static bool HookIsCorrupted(Item item) => !ReferenceEquals(item, null) && ItemDefs.TryGetValue(item, out var d) && d.IsCorrupted;
            private static bool HookIsMirrored(Item item) => !ReferenceEquals(item, null) && ItemDefs.TryGetValue(item, out var d) && d.IsMirrored;
            private static Dictionary<StatTypeGGG, int> HookStats(Item item) => !ReferenceEquals(item, null) && ItemDefs.TryGetValue(item, out var d) ? d.Stats : new Dictionary<StatTypeGGG, int>();
            private static IEnumerable<ModAffix> HookAffixes(Item item) => !ReferenceEquals(item, null) && ItemDefs.TryGetValue(item, out var d) ? d.Affixes : Array.Empty<ModAffix>();
            private static string HookAffixDisplayName(ModAffix affix) => !ReferenceEquals(affix, null) && AffixDefs.TryGetValue(affix, out var a) ? a.Display : string.Empty;
            private static string HookAffixInternalName(ModAffix affix) => !ReferenceEquals(affix, null) && AffixDefs.TryGetValue(affix, out var a) ? a.Internal : string.Empty;
        }

        // =====================================================================
        // 1. Dual-SDK Reflection Safety (0.4.6.10 & simulated 0.4.5.104)
        // =====================================================================

        [Fact]
        public void DualSdkReflectionHelpers_DoNotThrowOnNullOrSimulatedLegacyObjects()
        {
            // ConquerorsStrongholdTask UI probes (must return false cleanly offline / on 0.4.5.104)
            Assert.False(ConquerorsStrongholdTask.HasActiveConquerorsUi());

            var bridgeType = typeof(ConquerorsStrongholdTask).GetNestedType("ConquerorsSdkBridge", BindingFlags.NonPublic);
            Assert.NotNull(bridgeType);
            Assert.False((bool)bridgeType!.GetMethod("IsBattlefieldUiOpened", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null)!);
            Assert.False((bool)bridgeType.GetMethod("IsMissionsUiOpened", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null)!);
            Assert.False((bool)bridgeType.GetMethod("IsItemContainerUiOpened", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null)!);

            // AtlasProgressionService reflection probes
            Assert.Null(AtlasProgressionService.TryGetIsAccessRequirementMet(null));
            Assert.Equal(0, AtlasProgressionService.GetMinWaystoneExplicitModsRequired(null));

            var uninitNode = (AtlasPanel2.AtlasNode)RuntimeHelpers.GetUninitializedObject(typeof(AtlasPanel2.AtlasNode));
            _ = AtlasProgressionService.TryGetIsAccessRequirementMet(uninitNode);
            Assert.Equal(0, AtlasProgressionService.GetMinWaystoneExplicitModsRequired(uninitNode));

            // Task.AutoBindSkillBar reflection helper (SkillBarBindHelper.SafeCanBeAssignedToSkillBar)
            var bindHelperType = typeof(ConquerorsStrongholdTask).Assembly.GetType("ForbiddenRitesSuite.Bot.SkillBarBindHelper");
            Assert.NotNull(bindHelperType);
            var safeCanBindMi = bindHelperType!.GetMethod("SafeCanBeAssignedToSkillBar", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(safeCanBindMi);
            Assert.False((bool)safeCanBindMi!.Invoke(null, new object[] { null })!);

            var uninitSkill = (Skill)RuntimeHelpers.GetUninitializedObject(typeof(Skill));
            // Must not throw even without game memory; on 0.4.5.104 fallback returns true
            _ = (bool)safeCanBindMi.Invoke(null, new object[] { uninitSkill })!;

            // Task.EngraveUncutGem reflection helper (EngraveUncutGemTask.SafeCanActivateGemEntry)
            Assert.False(EngraveUncutGemTask.SafeCanActivateGemEntry(null));
            // Passing an arbitrary object simulates an entry lacking CanActivate (0.4.5.104 fallback -> true)
            Assert.True(EngraveUncutGemTask.SafeCanActivateGemEntry(new object()));
        }

        // =====================================================================
        // 2. 75-Point Core Atlas Cap & 1.0.0 Failable-on-Death Maps Guard
        // =====================================================================

        [Fact]
        public void AtlasProgressionService_Tracks75PointCapAndClampsCorrectly()
        {
            int originalPoints = AtlasProgressionService.LastKnownCoreAtlasPointsAllocated;
            try
            {
                Assert.Equal(75, AtlasProgressionService.CoreAtlasMaxPoints);
                Assert.Equal(3, AtlasProgressionService.LeaguePinnacleAtlasPoints);
                Assert.Equal(6, AtlasProgressionService.ExpeditionLeagueAtlasPoints);
                Assert.Equal(3, AtlasProgressionService.GetLeaguePinnacleAtlasPointsReward("Ritual"));
                Assert.Equal(6, AtlasProgressionService.GetLeaguePinnacleAtlasPointsReward("Expedition"));

                AtlasProgressionService.UpdateCoreAtlasPointsAllocated(0);
                Assert.Equal(0, AtlasProgressionService.LastKnownCoreAtlasPointsAllocated);
                Assert.Equal(75, AtlasProgressionService.RemainingCoreAtlasPointsToCap);

                AtlasProgressionService.UpdateCoreAtlasPointsAllocated(42);
                Assert.Equal(42, AtlasProgressionService.LastKnownCoreAtlasPointsAllocated);
                Assert.Equal(33, AtlasProgressionService.RemainingCoreAtlasPointsToCap);

                AtlasProgressionService.UpdateCoreAtlasPointsAllocated(75);
                Assert.Equal(75, AtlasProgressionService.LastKnownCoreAtlasPointsAllocated);
                Assert.Equal(0, AtlasProgressionService.RemainingCoreAtlasPointsToCap);

                AtlasProgressionService.UpdateCoreAtlasPointsAllocated(120);
                Assert.Equal(75, AtlasProgressionService.LastKnownCoreAtlasPointsAllocated);
                Assert.Equal(0, AtlasProgressionService.RemainingCoreAtlasPointsToCap);
            }
            finally
            {
                AtlasProgressionService.UpdateCoreAtlasPointsAllocated(originalPoints);
            }
        }

        [Fact]
        public void AutoAllocatePassivesTask_ComputeCoreAtlasPointsTotal_AvoidsDoubleCountingAndClampsNegatives()
        {
            var computeMi = typeof(AutoAllocatePassivesTask).GetMethod(
                "ComputeCoreAtlasPointsTotal",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(computeMi);

            int total = (int)computeMi!.Invoke(null, new object[] { 70, 4 })!;
            Assert.Equal(74, total);

            Assert.Equal(3, (int)computeMi.Invoke(null, new object[] { -5, 3 })!);
            Assert.Equal(10, (int)computeMi.Invoke(null, new object[] { 10, -4 })!);
            Assert.Equal(0, (int)computeMi.Invoke(null, new object[] { -5, -4 })!);

            int originalPoints = AtlasProgressionService.LastKnownCoreAtlasPointsAllocated;
            try
            {
                AtlasProgressionService.UpdateCoreAtlasPointsAllocated(total);
                Assert.Equal(74, AtlasProgressionService.LastKnownCoreAtlasPointsAllocated);
                Assert.Equal(1, AtlasProgressionService.RemainingCoreAtlasPointsToCap);

                AtlasProgressionService.UpdateCoreAtlasPointsAllocated(-10);
                Assert.Equal(0, AtlasProgressionService.LastKnownCoreAtlasPointsAllocated);
                Assert.Equal(75, AtlasProgressionService.RemainingCoreAtlasPointsToCap);
            }
            finally
            {
                AtlasProgressionService.UpdateCoreAtlasPointsAllocated(originalPoints);
            }
        }

        [Theory]
        [InlineData("The Jade Isles", true)]
        [InlineData("Sacred Reservoir", true)]
        [InlineData("Derelict Mansion", true)]
        [InlineData("Sealed Vault", true)]
        [InlineData("The Patriarch Halls", true)]
        [InlineData("The Matriarch Halls", true)]
        [InlineData("The Arbiter of Divinity", true)]
        [InlineData("The Arbiter of Ash", true)]
        [InlineData("Rustbowl", false)]
        [InlineData("Willow", false)]
        [InlineData("Savannah", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void AtlasProgressionService_IsFailableOnFirstDeathMap_MatchesAllSix1_0Maps(string areaName, bool expected)
        {
            Assert.Equal(expected, AtlasProgressionService.IsFailableOnFirstDeathMap(areaName));
        }

        // =====================================================================
        // 3. Explicit Mod Waystone Gate (MinWaystoneExplicitModsRequired >= 4)
        // =====================================================================

        [Fact]
        public void WaystoneManager_SelectBestWaystone_EnforcesMinExplicitModsAndExcludesInstilled()
        {
            using var harness = new WaystoneMockHarness();

            Item twoModMagic = harness.CreateWaystone(
                tier: 14,
                rarity: Rarity.Magic,
                isIdentified: true,
                "+20% Monster Pack Size",
                "+30% Quantity of Waystones found");

            Item threeModRare = harness.CreateWaystone(
                tier: 15,
                rarity: Rarity.Rare,
                isIdentified: true,
                "+25% Monster Pack Size",
                "+40% Item Rarity",
                "+15% Monster Life");

            Item instilledThreePlusOne = harness.CreateWaystone(
                tier: 15,
                rarity: Rarity.Rare,
                isIdentified: true,
                "+25% Monster Pack Size",
                "+40% Item Rarity",
                "+15% Monster Life",
                "Instilled with Liquid Greed");

            Item fourModRare = harness.CreateWaystone(
                tier: 12,
                rarity: Rarity.Rare,
                isIdentified: true,
                "+20% Monster Pack Size",
                "+35% Item Rarity",
                "+15% Monster Life",
                "+20% Magic Monsters");

            Assert.Equal(2, WaystoneManager.GetExplicitModCount(twoModMagic));
            Assert.Equal(3, WaystoneManager.GetExplicitModCount(threeModRare));
            Assert.Equal(3, WaystoneManager.GetExplicitModCount(instilledThreePlusOne));
            Assert.Equal(4, WaystoneManager.GetExplicitModCount(fourModRare));

            Assert.True(WaystoneManager.NeedsExplicitModUpgrade(twoModMagic, 4));
            Assert.True(WaystoneManager.NeedsExplicitModUpgrade(threeModRare, 4));
            Assert.False(WaystoneManager.NeedsExplicitModUpgrade(fourModRare, 4));

            var selected = WaystoneManager.SelectBestWaystone(
                new[] { twoModMagic, threeModRare, instilledThreePlusOne, fourModRare },
                minTier: 10,
                maxTier: 15,
                allowUnidentified: false,
                preferHighModWaystone: false,
                minExplicitMods: 4);

            Assert.Same(fourModRare, selected);

            var noneEligible = WaystoneManager.SelectBestWaystone(
                new[] { twoModMagic, threeModRare, instilledThreePlusOne },
                minTier: 10,
                maxTier: 15,
                minExplicitMods: 4);

            Assert.Null(noneEligible);
        }

        // =====================================================================
        // 4. 1.0 Master Tooltip & AldursLegacy Execution Gate
        // =====================================================================

        [Fact]
        public void MapDeviceTask_ScoreMasterTileTooltip_Scores1_0PassivesAndPenalizesHeadOfTheSnakeDuringStepDown()
        {
            AtlasProgressionService.ResetDeathTierStepDown();
            try
            {
                int jadoSecrets = MapDeviceTask.ScoreMasterTileTooltip("Jado", "Secrets of the Azmeri: +25% Azmeri Spirit");
                int jadoGeneric = MapDeviceTask.ScoreMasterTileTooltip("Jado", "Small Gold Bonus");
                int jadoRelics = MapDeviceTask.ScoreMasterTileTooltip("Jado", "Stolen Relics: Ornate Strongbox");
                Assert.True(jadoSecrets > jadoGeneric);
                Assert.True(jadoRelics > jadoGeneric);

                int doryaniStitchNormal = MapDeviceTask.ScoreMasterTileTooltip("Doryani", "Stitch the Flesh: +1 Revive");
                int doryaniSnakeNormal = MapDeviceTask.ScoreMasterTileTooltip("Doryani", "Head of the Snake: 0 Revives, +Quantity");
                Assert.True(doryaniStitchNormal > 400);
                Assert.True(doryaniSnakeNormal > 100);

                AtlasProgressionService.ApplyDeathTierStepDown("AcceptanceTest", 12);
                int doryaniSnakeStepDown = MapDeviceTask.ScoreMasterTileTooltip("Doryani", "Head of the Snake: 0 Revives, +Quantity");
                int doryaniStitchStepDown = MapDeviceTask.ScoreMasterTileTooltip("Doryani", "Stitch the Flesh: +1 Revive");
                Assert.Equal(10, doryaniSnakeStepDown);
                Assert.True(doryaniStitchStepDown >= 750);
                Assert.True(doryaniStitchStepDown > doryaniSnakeStepDown);
            }
            finally
            {
                AtlasProgressionService.ResetDeathTierStepDown();
            }
        }

        [Fact]
        public void Poe2CraftingAndTownLogistics_GatesAldursLegacyInConquerorsWhileKeeping160PlusRecipes()
        {
            Assert.False(Poe2CraftingAndTownLogistics.IsReforgingCategoryActiveInCurrentLeague(
                Poe2CraftingAndTownLogistics.ReforgingCategory.AldursLegacy,
                "Conquerors of Wraeclast"));

            Assert.True(Poe2CraftingAndTownLogistics.IsReforgingCategoryActiveInCurrentLeague(
                Poe2CraftingAndTownLogistics.ReforgingCategory.PrecursorTablet,
                "Conquerors of Wraeclast"));

            Assert.True(Poe2CraftingAndTownLogistics.IsReforgingCategoryActiveInCurrentLeague(
                Poe2CraftingAndTownLogistics.ReforgingCategory.WaystoneUpgrade,
                "Conquerors of Wraeclast"));

            var recipesField = typeof(Poe2CraftingAndTownLogistics).GetField("RegisteredRecipes", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(recipesField);
            var recipes = recipesField!.GetValue(null) as ICollection;
            Assert.NotNull(recipes);
            Assert.True(recipes!.Count >= 160, $"Expected >= 160 registered recipes, found {recipes.Count}");
        }

        // =====================================================================
        // 5. 1.0 Boss Tactical Profiles
        // =====================================================================

        [Theory]
        [InlineData("The Raven Trickster", "Metadata/Monsters/Bosses/RavenTrickster")]
        [InlineData("The Shackled Horror", "Metadata/Monsters/Bosses/ShackledHorror")]
        [InlineData("Sevira, Sovereign of Silas", "Metadata/Monsters/Bosses/Sevira")]
        [InlineData("The Arbiter of Divinity", "Metadata/Monsters/Bosses/ArbiterOfDivinity")]
        public void ForbiddenRitesRoutine_GetBossTacticalProfile_Classifies1_0EndgameBossesAs34fContinuousOrbit(
            string bossName, string metadata)
        {
            var profile = ForbiddenRitesRoutine.GetBossTacticalProfile(bossName, metadata, isMapArea: false);

            Assert.Equal(34, profile.PreferredOrbitRadius);
            Assert.True(profile.LateralDodgeOnly);
            Assert.False(profile.DisableCloseBackKite);
            Assert.True(profile.ContinuousOrbit);
        }

        // =====================================================================
        // 7. Knowledgebase, Hub & League Hygiene
        // =====================================================================

        [Fact]
        public void LeagueDefaultsHubsAndKnowledgebase_ReflectPoE2_1_0AndConquerors()
        {
            string root = SuiteTestHelpers.ResolveRepoRoot();

            // 1. LocalTradeProxyServer.cs and Sync-ExileData.ps1 default to Conquerors of Wraeclast
            string proxyText = File.ReadAllText(Path.Combine(root, "ForbiddenRitesMarketApp", "Services", "LocalTradeProxyServer.cs"));
            Assert.Contains("Conquerors of Wraeclast", proxyText);
            Assert.DoesNotContain("Runes of Aldur", proxyText);

            string syncScriptText = File.ReadAllText(Path.Combine(root, "scripts", "Sync-ExileData.ps1"));
            Assert.Contains("$League = \"Conquerors of Wraeclast\"", syncScriptText);
            Assert.DoesNotContain("$League = \"Runes of Aldur\"", syncScriptText);

            // 2. Canonical Hub mappings (CaerTarth=Ritual, TheWitheredWillow=Delirium, VaalRuins=Temple, TheOriginTower=Divinity)
            Assert.True(EndgameHubUnlockTask.IsTargetEndgameHubArea("Caer Tarth"));
            Assert.True(EndgameHubUnlockTask.IsTargetEndgameHubArea("The Withered Willow"));
            Assert.True(EndgameHubUnlockTask.IsTargetEndgameHubArea("Vaal Ruins"));
            Assert.True(EndgameHubUnlockTask.IsTargetEndgameHubArea("The Origin Tower"));

            Assert.True(EndgameHubUnlockTask.TryMatchPendingHubQuest("EndgameLeagueRitual", "Travel to Caer Tarth", out var ritualHub));
            Assert.Equal(LokiPoe.InGameState.WorldUi.EndGameRightWaypointType.CaerTarth, ritualHub);

            string hubUnlockSrc = File.ReadAllText(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.EndgameHubUnlock.cs"));
            Assert.Contains("EndgameLeagueRitual", hubUnlockSrc);
            Assert.Contains("EndGameRightWaypointType.CaerTarth", hubUnlockSrc);
            Assert.Contains("EndGameRightWaypointType.TheWitheredWillow", hubUnlockSrc);
            Assert.Contains("EndGameRightWaypointType.VaalRuins", hubUnlockSrc);
            Assert.Contains("EndGameRightWaypointType.TheOriginTower", hubUnlockSrc);

            string atlasSvcSrc = File.ReadAllText(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot", "AtlasProgressionService.cs"));
            Assert.Contains("MapUberBoss_Divinity", atlasSvcSrc);
            Assert.Contains("Origin Tower", atlasSvcSrc);
            Assert.Contains("Caer Tarth", atlasSvcSrc);

            // 3. knowledgebase/15 & knowledgebase/16 completeness checks
            string kb15 = File.ReadAllText(Path.Combine(root, "knowledgebase", "15-poe2-waystones-and-endgame-deep-dive.md"));
            string kb16 = File.ReadAllText(Path.Combine(root, "knowledgebase", "16-dpb2-endgame-waystone-bot-plan.md"));

            foreach (string required in new[] { "75", "BattlefieldUi", "MissionsUi", "ItemContainerUi", "Caer Tarth", "The Origin Tower", "The Withered Willow" })
            {
                Assert.Contains(required, kb15);
            }
            Assert.Contains("4 Master", kb15);

            foreach (string required in new[]
            {
                "75",
                "4 active Atlas Master",
                "BattlefieldUi",
                "MissionsUi",
                "ItemContainerUi",
                "ForbiddenRitesBot",
                "ForbiddenRitesRoutine",
                "ForbiddenRitesMover",
                "Dpb2Supervisor",
                "DPBMcpEval",
                "ForbiddenRitesMarketApp",
                "pob-redux"
            })
            {
                Assert.Contains(required, kb16);
            }
        }
    }
}
