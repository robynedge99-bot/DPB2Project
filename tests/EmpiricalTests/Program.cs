using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using DreamPoeBot.Common;
using DreamPoeBot.Loki;
using DreamPoeBot.Loki.Components;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.NativeWrappers;
using DreamPoeBot.Loki.Game.Objects;
using DreamPoeBot.Loki.Game.Utilities;
using ForbiddenRitesSuite.Bot;
using ForbiddenRitesSuite.Mover;
using ForbiddenRitesSuite.Routine;
using Newtonsoft.Json.Linq;
using MarketModels = ForbiddenRitesMarketApp.Models;
using MarketServices = ForbiddenRitesMarketApp.Services;

namespace EmpiricalTests
{
    public static class JitterHook
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool VirtualProtect(IntPtr lpAddress, UIntPtr dwSize, uint flNewProtect, out uint lpflOldProtect);

        public static void Hook(MethodInfo source, MethodInfo destination)
        {
            RuntimeHelpers.PrepareMethod(source.MethodHandle);
            RuntimeHelpers.PrepareMethod(destination.MethodHandle);

            IntPtr srcThunk = source.MethodHandle.GetFunctionPointer();
            IntPtr dstCode = ResolveNativeCode(destination.MethodHandle.GetFunctionPointer());
            IntPtr srcCode = ResolveNativeCode(srcThunk);

            VirtualProtect(srcCode, (UIntPtr)12, 0x40, out uint oldProtect);
            unsafe
            {
                byte* p = (byte*)srcCode;
                *p = 0x48; *(p + 1) = 0xB8;
                *(long*)(p + 2) = dstCode.ToInt64();
                *(p + 10) = 0xFF; *(p + 11) = 0xE0;
            }
            VirtualProtect(srcCode, (UIntPtr)12, oldProtect, out _);

            unsafe
            {
                byte* p = (byte*)srcThunk;
                if (*p == 0xFF && *(p + 1) == 0x25)
                {
                    int offset = *(int*)(p + 2);
                    IntPtr targetSlot = new IntPtr(p + 6 + offset);
                    VirtualProtect(targetSlot, (UIntPtr)IntPtr.Size, 0x40, out uint oldProtectSlot);
                    *(long*)targetSlot = dstCode.ToInt64();
                    VirtualProtect(targetSlot, (UIntPtr)IntPtr.Size, oldProtectSlot, out _);
                }
            }
        }

        private static IntPtr ResolveNativeCode(IntPtr ptr)
        {
            unsafe
            {
                byte* p = (byte*)ptr;
                if (*p == 0xFF && *(p + 1) == 0x25)
                {
                    int offset = *(int*)(p + 2);
                    IntPtr targetSlot = new IntPtr(p + 6 + offset);
                    return Marshal.ReadIntPtr(targetSlot);
                }
                return ptr;
            }
        }
    }

    public class MockItemDef
    {
        public long Address;
        public string Name = "";
        public string FullName = "";
        public string Class = "";
        public string Metadata = "";
        public bool IsValid = true;
        public bool IsIdentified = true;
        public bool FitsEquipRequirements = true;
        public Rarity Rarity = Rarity.Rare;
        public int RequiredStr;
        public int RequiredDex;
        public int RequiredInt;
        public int RequiredLevel = 1;
        public int ItemLevel = 1;
        public int BaseEnergyShield;
        public int ArmorValue;
        public int BaseEvasion;
        public int SocketCount;
        public int Quality;
        public int MapTier;
        public bool IsCorrupted;
        public bool IsMirrored;
        public Vector2i Size = new Vector2i(1, 1);
        public Dictionary<StatTypeGGG, int> Stats = new();
    }

    class Program
    {
        public static Dictionary<long, MockItemDef> MockRegistry = new();
        private static FieldInfo s_addrField = typeof(RemoteMemoryObject).GetFields(BindingFlags.NonPublic | BindingFlags.Instance).FirstOrDefault(f => f.FieldType == typeof(long));
        private static ConstructorInfo s_spiritCtor = typeof(SpiritData).GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)[0];

        public static SpiritData MakeSpirit(int total, int reserved)
        {
            return (SpiritData)s_spiritCtor.Invoke(new object[] { 1, total, reserved, 0 });
        }

        // Monster hooks
        public static float MockHealth = 100f;
        public static Rarity MockRarity = Rarity.Normal;
        public static float Hook_get_HealthPercent(DreamPoeBot.Loki.Game.Objects.Actor a) => MockHealth;
        public static Rarity Hook_get_Rarity(DreamPoeBot.Loki.Game.Objects.Monster m) => MockRarity;

        // Player hooks
        public static LocalPlayer MockMe = (LocalPlayer)RuntimeHelpers.GetUninitializedObject(typeof(LocalPlayer));
        public static EntityComponentInformation MockEntityInfo = (EntityComponentInformation)RuntimeHelpers.GetUninitializedObject(typeof(EntityComponentInformation));
        public static DreamPoeBot.Loki.Components.Player MockPlayerComp = (DreamPoeBot.Loki.Components.Player)RuntimeHelpers.GetUninitializedObject(typeof(DreamPoeBot.Loki.Components.Player));

        public static int MockLevel = 2;
        public static int MockStr = 14;
        public static int MockDex = 14;
        public static int MockInt = 50;
        public static SpiritData MockSpirit;

        public static LocalPlayer Hook_LokiPoe_get_Me() => MockMe;
        public static EntityComponentInformation Hook_LocalPlayer_get_Components(LocalPlayer p) => MockEntityInfo;
        public static int Hook_LocalPlayer_get_Level(LocalPlayer p) => MockLevel;

        public sealed class SpiritHookHost
        {
            public SpiritData Hook_get_Spirit() => MockSpirit;
        }
        private static readonly SpiritHookHost s_spiritHookHost = new SpiritHookHost();

        public static DreamPoeBot.Loki.Components.Player Hook_EntityInfo_get_PlayerComponent(EntityComponentInformation info) => MockPlayerComp;
        public static int Hook_Player_get_Strength(DreamPoeBot.Loki.Components.Player p) => MockStr;
        public static int Hook_Player_get_Dexterity(DreamPoeBot.Loki.Components.Player p) => MockDex;
        public static int Hook_Player_get_Intelligence(DreamPoeBot.Loki.Components.Player p) => MockInt;

        // Item hooks
        private static MockItemDef GetDef(Item i)
        {
            if (i == null) return null;
            long addr = s_addrField != null ? (long)s_addrField.GetValue(i) : 0L;
            MockRegistry.TryGetValue(addr, out var def);
            return def;
        }

        public static bool Hook_Item_get_IsValid(Item i) => GetDef(i)?.IsValid ?? false;
        public static string Hook_Item_get_Name(Item i) => GetDef(i)?.Name ?? "";
        public static string Hook_Item_get_FullName(Item i) => GetDef(i)?.FullName ?? "";
        public static string Hook_Item_get_Class(Item i) => GetDef(i)?.Class ?? "";
        public static string Hook_Item_get_Metadata(Item i) => GetDef(i)?.Metadata ?? "";
        public static bool Hook_Item_get_IsIdentified(Item i) => GetDef(i)?.IsIdentified ?? false;
        public static bool Hook_Item_get_FitsEquipRequirements(Item i) => GetDef(i)?.FitsEquipRequirements ?? false;
        public static Rarity Hook_Item_get_Rarity(Item i) => GetDef(i)?.Rarity ?? Rarity.Normal;
        public static int Hook_Item_get_RequiredStr(Item i) => GetDef(i)?.RequiredStr ?? 0;
        public static int Hook_Item_get_RequiredDex(Item i) => GetDef(i)?.RequiredDex ?? 0;
        public static int Hook_Item_get_RequiredInt(Item i) => GetDef(i)?.RequiredInt ?? 0;
        public static int Hook_Item_get_RequiredLevel(Item i) => GetDef(i)?.RequiredLevel ?? 1;
        public static int Hook_Item_get_ItemLevel(Item i) => GetDef(i)?.ItemLevel ?? 1;
        public static int Hook_Item_get_BaseEnergyShield(Item i) => GetDef(i)?.BaseEnergyShield ?? 0;
        public static int Hook_Item_get_ArmorValue(Item i) => GetDef(i)?.ArmorValue ?? 0;
        public static int Hook_Item_get_BaseEvasion(Item i) => GetDef(i)?.BaseEvasion ?? 0;
        public static int Hook_Item_get_SocketCount(Item i) => GetDef(i)?.SocketCount ?? 0;
        public static int Hook_Item_get_Quality(Item i) => GetDef(i)?.Quality ?? 0;
        public static int Hook_Item_get_MapTier(Item i) => GetDef(i)?.MapTier ?? 0;
        public static bool Hook_Item_get_IsCorrupted(Item i) => GetDef(i)?.IsCorrupted ?? false;
        public static bool Hook_Item_get_IsMirrored(Item i) => GetDef(i)?.IsMirrored ?? false;
        public static Vector2i Hook_Item_get_Size(Item i) => GetDef(i)?.Size ?? new Vector2i(1, 1);
        public static Dictionary<StatTypeGGG, int> Hook_Item_get_Stats(Item i) => GetDef(i)?.Stats ?? new Dictionary<StatTypeGGG, int>();
        public static EntityComponentInformation Hook_Item_get_Components(Item i) => null;

        public static Item CreateMockItem(MockItemDef def)
        {
            MockRegistry[def.Address] = def;
            var item = (Item)RuntimeHelpers.GetUninitializedObject(typeof(Item));
            s_addrField?.SetValue(item, def.Address);
            return item;
        }

        public static int s_passed = 0;
        public static int s_total = 0;

        static void Main(string[] args)
        {
            Console.WriteLine("================================================================================");
            Console.WriteLine("  CHALLENGER 1: EMPIRICAL AND ADVERSARIAL TEST HARNESS");
            Console.WriteLine("================================================================================");

            MockSpirit = MakeSpirit(100, 80);
            if (s_addrField == null)
            {
                Console.WriteLine("[WARN] RemoteMemoryObject Int64 address field not found via reflection!");
            }
            else
            {
                Console.WriteLine($"[INFO] Resolved RemoteMemoryObject address field: '{s_addrField.Name}' ({s_addrField.FieldType})");
                s_addrField.SetValue(MockPlayerComp, 0x8888L);
            }

            // Install Hooks
            InstallHooks();

            if (args != null && args.Contains("--only-expedition-gate", StringComparer.OrdinalIgnoreCase))
            {
                TestExpeditionRuneshapeProximityGate();
                Console.WriteLine($"\n  EXPEDITION GATE TEST SUMMARY: {s_passed} / {s_total} PASSED");
                Environment.ExitCode = s_passed == s_total ? 0 : 1;
                return;
            }

            if (args != null && args.Contains("--only-exploration-efficiency", StringComparer.OrdinalIgnoreCase))
            {
                TestExplorationEfficiencyFixes();
                Console.WriteLine($"\n  EXPLORATION EFFICIENCY TEST SUMMARY: {s_passed} / {s_total} PASSED");
                Environment.ExitCode = s_passed == s_total ? 0 : 1;
                return;
            }

            if (args != null && args.Contains("--only-town-stash-guard", StringComparer.OrdinalIgnoreCase))
            {
                TestTownStashBlockingUiGuard();
                Console.WriteLine($"\n  TOWN STASH GUARD TEST SUMMARY: {s_passed} / {s_total} PASSED");
                Environment.ExitCode = s_passed == s_total ? 0 : 1;
                return;
            }

            if (args != null && args.Contains("--only-auto-crafting", StringComparer.OrdinalIgnoreCase))
            {
                TestMilestone6AutoCraftingEngine();
                Console.WriteLine($"\n  AUTO CRAFTING ENGINE TEST SUMMARY: {s_passed} / {s_total} PASSED");
                Environment.ExitCode = s_passed == s_total ? 0 : 1;
                return;
            }

            // Run Verification Suites
            TestCullingStrikeThresholds();
            TestIsIgnoredNonGear();
            TestClassifyBackpackItem();
            TestEvaluateUpgradeWithConstraints();
            TestConcurrencyAndHookSafety();
            TestPoe2RadarAwareness();
            TestExiledBot2V0110bIntegration();
            TestDiscordAndPickitGeneratorInsights();
            TestBossEncyclopediaAndCombatUpgrades();
            TestNovember2026EcosystemUpgrades();
            TestMilestone2ArchitectureAndMovement();
            TestMilestone3ItemEvaluationAndTrade();
            TestMilestone4CraftingAndTownLogistics();
            TestMilestone5EndgameMappingSuite();
            TestTownStashBlockingUiGuard();
            TestMilestone6AutoCraftingEngine();
            TestCurrencyExchangeMarketRatios();
            TestLootTriageAndTier3MarketLifecycle();
            TestTradeSellerAndNonGearPricing();
            TestBotLearnerService();
            TestAtlasProgressionAndQuestAutomation();
            TestPoiAndDeliriumBossRushTelemetry();
            TestDeliriumLifecycleFixes();
            TestLichDecayRoutineAnd31668Fixes();
            TestPoe2_1_0GuardrailsSlotMinGatesAndCharms();
            TestCampaignHooksPinnaclesAndAtlas1_0();
            TestItemFiltersMarketAlertsAndDeploymentSync();

            Console.WriteLine("\n================================================================================");
            Console.WriteLine($"  FINAL TEST SUMMARY: {s_passed} / {s_total} TEST ASSERTIONS PASSED");
            Console.WriteLine("================================================================================");
            Environment.ExitCode = s_passed == s_total ? 0 : 1;
        }

        static void InstallHooks()
        {
            // Monster
            JitterHook.Hook(typeof(DreamPoeBot.Loki.Game.Objects.Actor).GetProperty("HealthPercent").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_get_HealthPercent)));
            JitterHook.Hook(typeof(DreamPoeBot.Loki.Game.Objects.Monster).GetProperty("Rarity").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_get_Rarity)));

            // Player
            JitterHook.Hook(typeof(LokiPoe).GetProperty("Me").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_LokiPoe_get_Me)));
            JitterHook.Hook(typeof(LocalPlayer).GetProperty("Components").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_LocalPlayer_get_Components)));
            JitterHook.Hook(typeof(LocalPlayer).GetProperty("Level").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_LocalPlayer_get_Level)));
            JitterHook.Hook(typeof(LocalPlayer).GetProperty("Spirit").GetGetMethod(), typeof(SpiritHookHost).GetMethod(nameof(SpiritHookHost.Hook_get_Spirit)));
            JitterHook.Hook(typeof(EntityComponentInformation).GetProperty("PlayerComponent").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_EntityInfo_get_PlayerComponent)));
            JitterHook.Hook(typeof(DreamPoeBot.Loki.Components.Player).GetProperty("Strength").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Player_get_Strength)));
            JitterHook.Hook(typeof(DreamPoeBot.Loki.Components.Player).GetProperty("Dexterity").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Player_get_Dexterity)));
            JitterHook.Hook(typeof(DreamPoeBot.Loki.Components.Player).GetProperty("Intelligence").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Player_get_Intelligence)));

            // Item
            JitterHook.Hook(typeof(Item).GetProperty("IsValid").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Item_get_IsValid)));
            JitterHook.Hook(typeof(Item).GetProperty("Name").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Item_get_Name)));
            JitterHook.Hook(typeof(Item).GetProperty("FullName").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Item_get_FullName)));
            JitterHook.Hook(typeof(Item).GetProperty("Class").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Item_get_Class)));
            JitterHook.Hook(typeof(Item).GetProperty("Metadata").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Item_get_Metadata)));
            JitterHook.Hook(typeof(Item).GetProperty("IsIdentified").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Item_get_IsIdentified)));
            JitterHook.Hook(typeof(Item).GetProperty("FitsEquipRequirements").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Item_get_FitsEquipRequirements)));
            JitterHook.Hook(typeof(Item).GetProperty("Rarity").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Item_get_Rarity)));
            JitterHook.Hook(typeof(Item).GetProperty("RequiredStr").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Item_get_RequiredStr)));
            JitterHook.Hook(typeof(Item).GetProperty("RequiredDex").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Item_get_RequiredDex)));
            JitterHook.Hook(typeof(Item).GetProperty("RequiredInt").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Item_get_RequiredInt)));
            JitterHook.Hook(typeof(Item).GetProperty("RequiredLevel").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Item_get_RequiredLevel)));
            JitterHook.Hook(typeof(Item).GetProperty("ItemLevel").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Item_get_ItemLevel)));
            JitterHook.Hook(typeof(Item).GetProperty("BaseEnergyShield").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Item_get_BaseEnergyShield)));
            JitterHook.Hook(typeof(Item).GetProperty("ArmorValue").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Item_get_ArmorValue)));
            JitterHook.Hook(typeof(Item).GetProperty("BaseEvasion").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Item_get_BaseEvasion)));
            JitterHook.Hook(typeof(Item).GetProperty("SocketCount").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Item_get_SocketCount)));
            JitterHook.Hook(typeof(Item).GetProperty("Quality").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Item_get_Quality)));
            if (typeof(Item).GetProperty("MapTier")?.GetGetMethod() is MethodInfo mapTierGetter)
                JitterHook.Hook(mapTierGetter, typeof(Program).GetMethod(nameof(Hook_Item_get_MapTier)));
            if (typeof(Item).GetProperty("IsCorrupted")?.GetGetMethod() is MethodInfo isCorruptedGetter)
                JitterHook.Hook(isCorruptedGetter, typeof(Program).GetMethod(nameof(Hook_Item_get_IsCorrupted)));
            if (typeof(Item).GetProperty("IsMirrored")?.GetGetMethod() is MethodInfo isMirroredGetter)
                JitterHook.Hook(isMirroredGetter, typeof(Program).GetMethod(nameof(Hook_Item_get_IsMirrored)));
            JitterHook.Hook(typeof(Item).GetProperty("Stats").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Item_get_Stats)));
            var sizeGetter = typeof(Item).GetProperty("Size")?.GetGetMethod();
            if (sizeGetter != null)
                JitterHook.Hook(sizeGetter, typeof(Program).GetMethod(nameof(Hook_Item_get_Size)));
            JitterHook.Hook(typeof(Item).GetProperty("Components").GetGetMethod(), typeof(Program).GetMethod(nameof(Hook_Item_get_Components)));
        }

        static void TestCullingStrikeThresholds()
        {
            Console.WriteLine("\n--- TEST SUITE 1: Culling Strike Thresholds ---");
            var monster = (DreamPoeBot.Loki.Game.Objects.Monster)RuntimeHelpers.GetUninitializedObject(typeof(DreamPoeBot.Loki.Game.Objects.Monster));

            void AssertCull(Rarity r, float hpPass, float hpFail, string name)
            {
                s_total++;
                MockRarity = r;
                MockHealth = hpPass;
                bool p = ForbiddenRitesRoutine.IsInCullRange(monster);
                MockHealth = hpFail;
                bool f = ForbiddenRitesRoutine.IsInCullRange(monster);
                bool pass = (p == true && f == false);
                if (pass) s_passed++;
                Console.WriteLine($"[{(pass ? "PASS" : "FAIL")}] {name}: {hpPass}%={p} (Exp:True), {hpFail}%={f} (Exp:False)");
            }

            AssertCull(Rarity.Normal, 35.0f, 36.0f, "Normal Monster (Threshold = 35%)");
            AssertCull(Rarity.Magic, 20.0f, 21.0f, "Magic Monster (Threshold = 20%)");
            AssertCull(Rarity.Rare, 10.0f, 11.0f, "Rare Monster (Threshold = 10%)");
            AssertCull(Rarity.Unique, 5.0f, 6.0f, "Unique Monster (Threshold = 5%)");

            s_total++;
            bool nullCull = ForbiddenRitesRoutine.IsInCullRange(null);
            bool nullPass = (nullCull == false);
            if (nullPass) s_passed++;
            Console.WriteLine($"[{(nullPass ? "PASS" : "FAIL")}] Null Monster: IsInCullRange(null)={nullCull} (Exp:False)");
        }

        static void TestIsIgnoredNonGear()
        {
            Console.WriteLine("\n--- TEST SUITE 2: IsIgnoredNonGear ---");

            s_total++;
            bool nullRes = AutoIdentifyAndEquipTask.IsIgnoredNonGear(null);
            if (nullRes) s_passed++;
            Console.WriteLine($"[{(nullRes ? "PASS" : "FAIL")}] Null Item: IsIgnoredNonGear=True");

            s_total++;
            var invItem = CreateMockItem(new MockItemDef { Address = 0x9999, IsValid = false });
            bool invRes = AutoIdentifyAndEquipTask.IsIgnoredNonGear(invItem);
            if (invRes) s_passed++;
            Console.WriteLine($"[{(invRes ? "PASS" : "FAIL")}] Invalid Item: IsIgnoredNonGear=True");

            long addr = 0x1000;
            void AssertItem(string testName, string name, string cls, string meta, bool expected)
            {
                s_total++;
                var it = CreateMockItem(new MockItemDef
                {
                    Address = ++addr,
                    Name = name,
                    FullName = name,
                    Class = cls,
                    Metadata = meta,
                    IsValid = true
                });
                bool res = AutoIdentifyAndEquipTask.IsIgnoredNonGear(it);
                bool pass = (res == expected);
                if (pass) s_passed++;
                Console.WriteLine($"[{(pass ? "PASS" : "FAIL")}] {testName}: IsIgnoredNonGear={res} (Expected: {expected})");
            }

            AssertItem("Uncut Skill Gem", "Uncut Skill Gem", "Skill Gem", "Metadata/Items/Gems/SkillGem", true);
            AssertItem("Uncut Spirit Gem", "Uncut Spirit Gem", "Skill Gem", "Metadata/Items/Gems/SpiritGem", true);
            AssertItem("Uncut Support Gem", "Uncut Support Gem", "Support Gem", "Metadata/Items/Gems/SupportGem", true);
            AssertItem("Scroll of Wisdom", "Scroll of Wisdom", "StackableCurrency", "Metadata/Items/Currency/CurrencyIdentification", true);
            AssertItem("Gold", "Gold", "Currency", "Metadata/Items/Currency/Gold", true);
            AssertItem("Flask", "Life Flask", "LifeFlask", "Metadata/Items/Flasks/FlaskLife1", true);
            AssertItem("Charm", "Thaw Charm", "Charm", "Metadata/Items/Charms/ThawCharm", true);
            AssertItem("Jewel", "Ruby Jewel", "Jewel", "Metadata/Items/Jewels/JewelRuby", true);
            AssertItem("Relic", "Urn Relic", "Relic", "Metadata/Items/Relics/Relic1", true);
            AssertItem("Waystone", "Waystone (Tier 1)", "Map", "Metadata/Items/Maps/Waystone1", true);
            AssertItem("Tablet", "Precursor Tablet", "Tablet", "Metadata/Items/Tablets/Tablet1", true);
            AssertItem("Inscribed Ultimatum", "Inscribed Ultimatum", "Ultimatum", "Metadata/Items/Ultimatum/UltimatumKey", true);
            AssertItem("Djinn Barya", "Djinn Barya", "QuestItem", "Metadata/Items/Quest/Barya", true);

            // Valid gear items should NOT be ignored
            AssertItem("Driftwood Wand", "Driftwood Wand", "Wand", "Metadata/Items/Weapons/OneHandWeapons/Wands/Wand1", false);
            AssertItem("Silk Robe", "Silk Robe", "Body Armour", "Metadata/Items/Armours/BodyArmours/BodyInt1", false);
            AssertItem("Gold Ring", "Gold Ring", "Ring", "Metadata/Items/Armours/Rings/RingGold", false);
        }

        static void TestClassifyBackpackItem()
        {
            Console.WriteLine("\n--- TEST SUITE 3: ClassifyBackpackItem (6x Gold Multiplier Preservation) ---");
            var settings = (ForbiddenRitesSettings)RuntimeHelpers.GetUninitializedObject(typeof(ForbiddenRitesSettings));
            MockStr = 14;
            MockDex = 14;
            MockInt = 50;

            // 1. Off-archetype pure Strength Armour (requires Str 40, Int 0)
            s_total++;
            var pureStrArmour = CreateMockItem(new MockItemDef
            {
                Address = 0x3001,
                Name = "Plate Vest",
                FullName = "Plate Vest",
                Class = "Body Armour",
                Metadata = "Metadata/Items/Armours/BodyArmours/BodyStr1",
                IsIdentified = false,
                RequiredStr = 40,
                RequiredDex = 0,
                RequiredInt = 0,
                SocketCount = 0,
                Quality = 0
            });
            var dispStr = Poe2LootTriageEngine.ClassifyBackpackItem(pureStrArmour, settings);
            bool passStr = (dispStr == ItemTriageDisposition.DisenchantOrVendorTrash);
            if (passStr) s_passed++;
            Console.WriteLine($"[{(passStr ? "PASS" : "FAIL")}] Unidentified Pure Str Armour (ReqStr=40, ReqInt=0) -> {dispStr} (Expected: DisenchantOrVendorTrash)");

            // 2. Off-archetype pure Dexterity Armour (requires Dex 40, Int 0)
            s_total++;
            var pureDexArmour = CreateMockItem(new MockItemDef
            {
                Address = 0x3002,
                Name = "Rawhide Boots",
                FullName = "Rawhide Boots",
                Class = "Boots",
                Metadata = "Metadata/Items/Armours/Boots/BootsDex1",
                IsIdentified = false,
                RequiredStr = 0,
                RequiredDex = 40,
                RequiredInt = 0,
                SocketCount = 0,
                Quality = 0
            });
            var dispDex = Poe2LootTriageEngine.ClassifyBackpackItem(pureDexArmour, settings);
            bool passDex = (dispDex == ItemTriageDisposition.DisenchantOrVendorTrash);
            if (passDex) s_passed++;
            Console.WriteLine($"[{(passDex ? "PASS" : "FAIL")}] Unidentified Pure Dex Boots (ReqDex=40, ReqInt=0) -> {dispDex} (Expected: DisenchantOrVendorTrash)");

            // 3. Off-archetype armour requiring attributes Witch lacks (ReqStr=20 > PlayerStr=14)
            s_total++;
            var hybridArmourExcess = CreateMockItem(new MockItemDef
            {
                Address = 0x3003,
                Name = "Chainmail Vest",
                FullName = "Chainmail Vest",
                Class = "Body Armour",
                Metadata = "Metadata/Items/Armours/BodyArmours/BodyStrInt1",
                IsIdentified = false,
                RequiredStr = 20,
                RequiredDex = 0,
                RequiredInt = 20,
                SocketCount = 0,
                Quality = 0
            });
            var dispHybridExcess = Poe2LootTriageEngine.ClassifyBackpackItem(hybridArmourExcess, settings);
            bool passHybrid = (dispHybridExcess == ItemTriageDisposition.DisenchantOrVendorTrash);
            if (passHybrid) s_passed++;
            Console.WriteLine($"[{(passHybrid ? "PASS" : "FAIL")}] Unidentified Str/Int Armour exceeding Player Str (ReqStr=20 > PlayerStr=14) -> {dispHybridExcess} (Expected: DisenchantOrVendorTrash)");

            // 4. Class-relevant Witch gear (ReqInt=20 <= PlayerInt=50, ReqStr=0, ReqDex=0) -> Should be kept for identification
            s_total++;
            var witchRobe = CreateMockItem(new MockItemDef
            {
                Address = 0x3004,
                Name = "Silk Robe",
                FullName = "Silk Robe",
                Class = "Body Armour",
                Metadata = "Metadata/Items/Armours/BodyArmours/BodyInt1",
                IsIdentified = false,
                RequiredStr = 0,
                RequiredDex = 0,
                RequiredInt = 20,
                SocketCount = 0,
                Quality = 0
            });
            var dispWitch = Poe2LootTriageEngine.ClassifyBackpackItem(witchRobe, settings);
            bool passWitch = (dispWitch == ItemTriageDisposition.UnidentifiedCandidate);
            if (passWitch) s_passed++;
            Console.WriteLine($"[{(passWitch ? "PASS" : "FAIL")}] Unidentified Witch Silk Robe (ReqInt=20 <= PlayerInt=50) -> {dispWitch} (Expected: UnidentifiedCandidate)");
        }

        static void TestEvaluateUpgradeWithConstraints()
        {
            Console.WriteLine("\n--- TEST SUITE 4: EvaluateUpgradeWithConstraints ---");

            MockLevel = 25;
            MockStr = 50;
            MockDex = 50;
            MockInt = 100;
            MockSpirit = MakeSpirit(100, 80);

            // -------------------------------------------------------------
            // SUB-TEST A: Resistance Cap Floor (resLoss >= 30%)
            // -------------------------------------------------------------
            Console.WriteLine("\n[Sub-Test A] Resistance Cap Floor (resLoss >= 30%):");

            var equippedRes = CreateMockItem(new MockItemDef
            {
                Address = 0x4001,
                Name = "Equipped Ring with High Resistances",
                Class = "Ring",
                IsIdentified = true,
                FitsEquipRequirements = true,
                Stats = new Dictionary<StatTypeGGG, int>
                {
                    { StatTypeGGG.FireDamageResistancePct, 20 },
                    { StatTypeGGG.ColdDamageResistancePct, 20 } // Total Resistance = 40%
                }
            });

            var candDrop35Res = CreateMockItem(new MockItemDef
            {
                Address = 0x4002,
                Name = "Candidate Ring with Low Resistance (Loss = 35%)",
                Class = "Ring",
                IsIdentified = true,
                FitsEquipRequirements = true,
                Stats = new Dictionary<StatTypeGGG, int>
                {
                    { StatTypeGGG.FireDamageResistancePct, 5 }, // Loss = 35%
                    { StatTypeGGG.SpellDamagePosPct, 150 }
                }
            });

            // Case A1: Player Level >= 20 (Level 25)
            s_total++;
            MockLevel = 25;
            var resA1 = Poe2LootTriageEngine.EvaluateUpgradeWithConstraints(candDrop35Res, equippedRes, "Ring");
            bool passA1 = (resA1.PassedResistanceCapFloor == false && resA1.IsValidUpgrade == false);
            if (passA1) s_passed++;
            Console.WriteLine($"[{(passA1 ? "PASS" : "FAIL")}] Level=25 >= 20, ResLoss=35%: PassedResistanceCapFloor={resA1.PassedResistanceCapFloor}, IsValidUpgrade={resA1.IsValidUpgrade} (Swap Rejected)");

            // Case A2: ADVERSARIAL CHALLENGE — Player Level < 20 (Level 2, Act 1 Town!)
            s_total++;
            MockLevel = 2;
            var resA2 = Poe2LootTriageEngine.EvaluateUpgradeWithConstraints(candDrop35Res, equippedRes, "Ring");
            bool obsA2 = (resA2.PassedResistanceCapFloor == true);
            if (obsA2) s_passed++;
            Console.WriteLine($"[INFO] Adversarial Level=2 < 20, ResLoss=35%: PassedResistanceCapFloor={resA2.PassedResistanceCapFloor}, IsValidUpgrade={resA2.IsValidUpgrade}");
            Console.WriteLine($"       Summary: {resA2.Summary}");

            // Case A3: Small resistance drop (Loss = 10% < 30%) at Level 25
            s_total++;
            MockLevel = 25;
            var candDrop10Res = CreateMockItem(new MockItemDef
            {
                Address = 0x4003,
                Name = "Candidate Ring with Small Resistance Loss (Loss = 10%)",
                Class = "Ring",
                IsIdentified = true,
                FitsEquipRequirements = true,
                Stats = new Dictionary<StatTypeGGG, int>
                {
                    { StatTypeGGG.FireDamageResistancePct, 30 }, // Loss = 10%
                    { StatTypeGGG.SpellDamagePosPct, 150 }
                }
            });
            var resA3 = Poe2LootTriageEngine.EvaluateUpgradeWithConstraints(candDrop10Res, equippedRes, "Ring");
            bool passA3 = (resA3.PassedResistanceCapFloor == true);
            if (passA3) s_passed++;
            Console.WriteLine($"[{(passA3 ? "PASS" : "FAIL")}] Level=25, ResLoss=10% < 30%: PassedResistanceCapFloor={resA3.PassedResistanceCapFloor} (Cap Floor Preserved)");

            // -------------------------------------------------------------
            // SUB-TEST B: Attribute Floor Violation
            // -------------------------------------------------------------
            Console.WriteLine("\n[Sub-Test B] Attribute Floor Violation (Str/Dex/Int loss):");
            MockLevel = 25;
            MockStr = 40; // Player total Strength is 40

            var equippedWithStr = CreateMockItem(new MockItemDef
            {
                Address = 0x4010,
                Name = "Equipped Belt with +30 Strength",
                Class = "Belt",
                IsIdentified = true,
                FitsEquipRequirements = true,
                Stats = new Dictionary<StatTypeGGG, int>
                {
                    { StatTypeGGG.Strength, 30 }
                }
            });

            var candWithNoStr = CreateMockItem(new MockItemDef
            {
                Address = 0x4011,
                Name = "Candidate Heavy Belt requiring 30 Str with 0 Str",
                Class = "Belt",
                IsIdentified = true,
                FitsEquipRequirements = true,
                RequiredStr = 30,
                Stats = new Dictionary<StatTypeGGG, int>
                {
                    { StatTypeGGG.SpellDamagePosPct, 100 }
                }
            });

            s_total++;
            var resB1 = Poe2LootTriageEngine.EvaluateUpgradeWithConstraints(candWithNoStr, equippedWithStr, "Belt");
            bool passB1 = (resB1.PassedAttributeFloor == false && resB1.IsValidUpgrade == false);
            if (passB1) s_passed++;
            Console.WriteLine($"[{(passB1 ? "PASS" : "FAIL")}] Str loss drops below candidate RequiredStr: PassedAttributeFloor={resB1.PassedAttributeFloor}, IsValidUpgrade={resB1.IsValidUpgrade} (Swap Rejected)");

            // -------------------------------------------------------------
            // SUB-TEST C: Spirit Reservation Budget Violation
            // -------------------------------------------------------------
            Console.WriteLine("\n[Sub-Test C] Spirit Reservation Budget (PostSwapSpirit < Spirit.Reserved):");
            MockSpirit = MakeSpirit(100, 80);

            var equippedWithSpirit = CreateMockItem(new MockItemDef
            {
                Address = 0x4020,
                Name = "Equipped Sceptre with +40 Spirit",
                Class = "Sceptre",
                IsIdentified = true,
                FitsEquipRequirements = true,
                Stats = new Dictionary<StatTypeGGG, int>
                {
                    { StatTypeGGG.BaseSpirit, 40 }
                }
            });

            var candWithNoSpirit = CreateMockItem(new MockItemDef
            {
                Address = 0x4021,
                Name = "Candidate Wand with 0 Spirit",
                Class = "Wand",
                IsIdentified = true,
                FitsEquipRequirements = true,
                Stats = new Dictionary<StatTypeGGG, int>
                {
                    { StatTypeGGG.SpellDamagePosPct, 200 }
                }
            });

            s_total++;
            var resC1 = Poe2LootTriageEngine.EvaluateUpgradeWithConstraints(candWithNoSpirit, equippedWithSpirit, "Weapon");
            bool passC1 = (resC1.PassedSpiritConstraint == false && resC1.IsValidUpgrade == false);
            if (passC1) s_passed++;
            Console.WriteLine($"[{(passC1 ? "PASS" : "FAIL")}] PostSwapSpirit (60) < Reserved (80): PassedSpiritConstraint={resC1.PassedSpiritConstraint}, IsValidUpgrade={resC1.IsValidUpgrade} (Swap Rejected)");

            s_total++;
            var candWithAmpleSpirit = CreateMockItem(new MockItemDef
            {
                Address = 0x4022,
                Name = "Candidate Sceptre with +50 Spirit",
                Class = "Sceptre",
                IsIdentified = true,
                FitsEquipRequirements = true,
                Stats = new Dictionary<StatTypeGGG, int>
                {
                    { StatTypeGGG.BaseSpirit, 50 },
                    { StatTypeGGG.SpellDamagePosPct, 200 }
                }
            });

            var resC2 = Poe2LootTriageEngine.EvaluateUpgradeWithConstraints(candWithAmpleSpirit, equippedWithSpirit, "Weapon");
            bool passC2 = (resC2.PassedSpiritConstraint == true);
            if (passC2) s_passed++;
            Console.WriteLine($"[{(passC2 ? "PASS" : "FAIL")}] PostSwapSpirit (110) >= Reserved (80): PassedSpiritConstraint={resC2.PassedSpiritConstraint} (Spirit Satisfied)");
        }

        static void TestConcurrencyAndHookSafety()
        {
            Console.WriteLine("\n--- TEST SUITE 5: Concurrency, Thread Safety & Anti-Loop Scan ---");

            string suiteDir = Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite");
            var csFiles = Directory.GetFiles(suiteDir, "*.cs", SearchOption.AllDirectories);

            int threadSleepCount = 0;
            int taskRunCount = 0;

            foreach (var file in csFiles)
            {
                string text = File.ReadAllText(file);
                var sleepMatches = Regex.Matches(text, @"\bThread\.Sleep\s*\(");
                var runMatches = Regex.Matches(text, @"\bTask\.Run\s*\(");

                threadSleepCount += sleepMatches.Count;
                taskRunCount += runMatches.Count;
            }

            s_total++;
            bool passSleep = (threadSleepCount == 0);
            if (passSleep) s_passed++;
            Console.WriteLine($"[{(passSleep ? "PASS" : "FAIL")}] Thread.Sleep calls across suite: {threadSleepCount} (Expected: 0)");

            s_total++;
            bool passRun = (taskRunCount == 0);
            if (passRun) s_passed++;
            Console.WriteLine($"[{(passRun ? "PASS" : "FAIL")}] Task.Run calls across suite: {taskRunCount} (Expected: 0)");

            // Verify _failedEquipItemIds presence and usage in Task.AutoIdentifyAndEquip.cs
            string equipTaskFile = Path.Combine(suiteDir, @"ForbiddenRitesBot\Task.AutoIdentifyAndEquip.cs");
            string equipTaskText = File.ReadAllText(equipTaskFile);

            s_total++;
            bool hasFailedSet = equipTaskText.Contains("HashSet<int> _failedEquipItemIds = new HashSet<int>()");
            if (hasFailedSet) s_passed++;
            Console.WriteLine($"[{(hasFailedSet ? "PASS" : "FAIL")}] HashSet<int> _failedEquipItemIds field defined: {hasFailedSet}");

            s_total++;
            bool checksFailedSet = equipTaskText.Contains("_failedEquipItemIds.Contains(item.LocalId)") &&
                                   equipTaskText.Contains("_failedEquipItemIds.Contains(i.LocalId)");
            if (checksFailedSet) s_passed++;
            Console.WriteLine($"[{(checksFailedSet ? "PASS" : "FAIL")}] Candidate equip loop guard (_failedEquipItemIds.Contains): {checksFailedSet}");

            s_total++;
            bool addsOnFailure = equipTaskText.Contains("_failedEquipItemIds.Add(item.LocalId)");
            if (addsOnFailure) s_passed++;
            Console.WriteLine($"[{(addsOnFailure ? "PASS" : "FAIL")}] Candidate blacklisting on swap failure (_failedEquipItemIds.Add): {addsOnFailure}");
        }

        static void TestPoe2RadarAwareness()
        {
            Console.WriteLine("\n--- TEST SUITE 6: POE2Radar Spatial & Tactical Awareness Integration ---");

            // 1. Landmark Matching (CustomLandmarks.json + built-in fallback)
            s_total++;
            string beira = Poe2RadarLandmarkScanner.TryMatchLandmark("G1_2", "Metadata/Terrain/Woods/Slash/HagWitchArena_01.tdtx:5-y:0");
            bool passBeira = beira != null && beira.Contains("Beira", StringComparison.OrdinalIgnoreCase);
            if (passBeira) s_passed++;
            Console.WriteLine($"[{(passBeira ? "PASS" : "FAIL")}] G1_2 Beira Landmark Match: '{beira}'");

            s_total++;
            string grelwood = Poe2RadarLandmarkScanner.TryMatchLandmark("G1_2", "Metadata/Terrain/Woods/AreaTransitions/Clearfell_OldForest_Transition_01.tdt");
            bool passGrelwood = grelwood == "The Grelwood";
            if (passGrelwood) s_passed++;
            Console.WriteLine($"[{(passGrelwood ? "PASS" : "FAIL")}] G1_2 Forward Exit Landmark Match: '{grelwood}'");

            s_total++;
            string kingMists = Poe2RadarLandmarkScanner.TryMatchLandmark("G1_12", "Metadata/Terrain/Woods/Canopy/Features/CanopyArena.tdtx:8-y:8");
            bool passKing = kingMists != null && kingMists.Contains("30 Spirit", StringComparison.OrdinalIgnoreCase);
            if (passKing) s_passed++;
            Console.WriteLine($"[{(passKing ? "PASS" : "FAIL")}] G1_12 King in the Mists (+30 Spirit) Match: '{kingMists}'");

            // 2. Landmark Classification (QuestOrBossBonus vs ForwardExit vs BackwardOrIgnored vs OptionalOrSide)
            s_total++;
            var catBeira = Poe2RadarLandmarkScanner.ClassifyLandmark("G1_2", beira);
            var catGrelwood = Poe2RadarLandmarkScanner.ClassifyLandmark("G1_2", grelwood);
            var catMudBurrow = Poe2RadarLandmarkScanner.ClassifyLandmark("G1_2", "Mud Burrow");
            var catBackClearfell = Poe2RadarLandmarkScanner.ClassifyLandmark("G1_4", "Clearfell");
            bool passClassify = catBeira == Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus &&
                                catGrelwood == Poe2RadarLandmarkScanner.LandmarkCategory.ForwardExit &&
                                catMudBurrow == Poe2RadarLandmarkScanner.LandmarkCategory.OptionalOrSide &&
                                catBackClearfell == Poe2RadarLandmarkScanner.LandmarkCategory.BackwardOrIgnored;
            if (passClassify) s_passed++;
            Console.WriteLine($"[{(passClassify ? "PASS" : "FAIL")}] Landmark Classification: Beira={catBeira}, Grelwood={catGrelwood}, MudBurrow={catMudBurrow}, G1_4->Clearfell={catBackClearfell}");

            // 3. Chebyshev BFS Tile Clustering (gap = 2)
            s_total++;
            var sampleTiles = new List<(int x, int y)>
            {
                (10, 10), (11, 10), (12, 11), // Cluster 1 (connected within Chebyshev gap <= 2)
                (40, 40), (41, 42)            // Cluster 2 (connected within Chebyshev gap <= 2)
            };
            var clusters = Poe2RadarLandmarkScanner.ClusterTiles(sampleTiles, gap: 2);
            bool passClusters = clusters.Count == 2 && clusters[0].Count == 3 && clusters[1].Count == 2;
            if (passClusters) s_passed++;
            Console.WriteLine($"[{(passClusters ? "PASS" : "FAIL")}] Chebyshev BFS Tile Clustering (gap=2): Clusters={clusters.Count} (Sizes: {clusters[0].Count}, {clusters[1].Count})");

            // 4. Smart Runeshape Recipe Scoring Hierarchy
            s_total++;
            int scoreDivine = ExpeditionRuneshapeTask.ScoreRuneshapeRewardText("Divine Orb", "Currency", 1, 0);
            int scoreExalt = ExpeditionRuneshapeTask.ScoreRuneshapeRewardText("Exalted Orb", "Currency", 1, 0);
            int scoreSpiritGem = ExpeditionRuneshapeTask.ScoreRuneshapeRewardText("Uncut Spirit Gem", "Gem", 1, 4);
            int scoreSkillGem = ExpeditionRuneshapeTask.ScoreRuneshapeRewardText("Uncut Skill Gem", "Gem", 1, 4);
            int scoreRegal = ExpeditionRuneshapeTask.ScoreRuneshapeRewardText("Regal Orb", "Currency", 1, 0);
            int scoreGold = ExpeditionRuneshapeTask.ScoreRuneshapeRewardText("Gold", "Gold", 50, 0);
            bool passRecipeOrder = scoreDivine > scoreExalt &&
                                   scoreExalt > scoreSpiritGem &&
                                   scoreSpiritGem > scoreSkillGem &&
                                   scoreSkillGem > scoreRegal &&
                                   scoreRegal > scoreGold;
            if (passRecipeOrder) s_passed++;
            Console.WriteLine($"[{(passRecipeOrder ? "PASS" : "FAIL")}] Runeshape Recipe Scoring Hierarchy: Divine({scoreDivine}) > Exalt({scoreExalt}) > SpiritGem({scoreSpiritGem}) > SkillGem({scoreSkillGem}) > Regal({scoreRegal}) > Gold({scoreGold})");

            // 5. Routine Combat Immunity & 22-Pattern JunkFilter Verification
            string routineFile = Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite", "ForbiddenRitesRoutine", "ForbiddenRitesRoutine.cs");
            string routineText = ReadPartialSources(Path.GetDirectoryName(routineFile), "ForbiddenRitesRoutine");
            s_total++;
            bool hasImmunityAndJunk = routineText.Contains("IsDamageImmune(Monster m)") &&
                                      routineText.Contains("essencemoddaemons") &&
                                      routineText.Contains("bossroomminimapicon") &&
                                      routineText.Contains("(StatTypeGGG)136") &&
                                      routineText.Contains("(StatTypeGGG)18186");
            if (hasImmunityAndJunk) s_passed++;
            Console.WriteLine($"[{(hasImmunityAndJunk ? "PASS" : "FAIL")}] Routine IsDamageImmune (Stats 136/871/18186/18189) & POE2Radar JunkFilter 22 Patterns Integrated: {hasImmunityAndJunk}");
        }

        static void TestExiledBot2V0110bIntegration()
        {
            Console.WriteLine("\n--- TEST SUITE 7: ExiledBot2 v0.11.0b Feature & Knowledge Integration ---");

            // 1. Priority Target Archetypes (River Hag +45, Necromancer/RaiseUndead +35, Normal 0)
            s_total++;
            double riverHagBonus = ForbiddenRitesRoutine.GetPriorityTargetBonus("Foul River Hag", "Metadata/Monsters/WaterHag/RiverHag1");
            double necroBonus = ForbiddenRitesRoutine.GetPriorityTargetBonus("Bone Cultist", "Metadata/Monsters/Skeletons/SkeletonRaiseUndead1");
            double normalBonus = ForbiddenRitesRoutine.GetPriorityTargetBonus("Prowling Shade", "Metadata/Monsters/Ghost/Ghost1");
            bool passTargetBonus = (riverHagBonus == 45.0 && necroBonus == 35.0 && normalBonus == 0.0);
            if (passTargetBonus) s_passed++;
            Console.WriteLine($"[{(passTargetBonus ? "PASS" : "FAIL")}] Priority Target Archetypes: RiverHag=+{riverHagBonus}, Necromancer/RaiseUndead=+{necroBonus}, Normal=+{normalBonus}");

            // 2. ExiledBot2 v0.11.0b Runeshape Named Boons / Sagas / Relics (runeshape_rewards.txt)
            s_total++;
            int olrothScore = ExpeditionRuneshapeTask.ScoreRuneshapeRewardText("Olroth's Boon", "Runeshape", 1, 0);
            int aldurScore = ExpeditionRuneshapeTask.ScoreRuneshapeRewardText("Aldur's Legacy", "Runeshape", 1, 0);
            int astridScore = ExpeditionRuneshapeTask.ScoreRuneshapeRewardText("Astrid's Creativity", "Runeshape", 1, 0);
            int celestialScore = ExpeditionRuneshapeTask.ScoreRuneshapeRewardText("Celestial Alloy", "Runeshape", 1, 0);
            bool passRuneshapeBoons = (olrothScore == 1000 && aldurScore == 1000 && astridScore == 650 && celestialScore == 650);
            if (passRuneshapeBoons) s_passed++;
            Console.WriteLine($"[{(passRuneshapeBoons ? "PASS" : "FAIL")}] Runeshape v0.11.0b Boons & Relics: Olroth={olrothScore}, Aldur={aldurScore}, Astrid={astridScore}, CelestialAlloy={celestialScore}");

            // 3. ExiledBot2 v0.11.0b Updated 37-Node Endgame Atlas Blacklist (Sinkhole/Molten Vault ignored; Mire/Riverside permitted)
            s_total++;
            bool ignoreSinkhole = Poe2LootTriageEngine.IsIgnoredEndgameAtlasNode("Sinkhole");
            bool ignoreMoltenVault = Poe2LootTriageEngine.IsIgnoredEndgameAtlasNode("The Molten Vault");
            bool ignoreKingsmarch = Poe2LootTriageEngine.IsIgnoredEndgameAtlasNode("Ruins of Kingsmarch");
            bool allowMire = !Poe2LootTriageEngine.IsIgnoredEndgameAtlasNode("Mire");
            bool allowRiverside = !Poe2LootTriageEngine.IsIgnoredEndgameAtlasNode("Riverside");
            bool passAtlasBlacklist = ignoreSinkhole && ignoreMoltenVault && ignoreKingsmarch && allowMire && allowRiverside;
            if (passAtlasBlacklist) s_passed++;
            Console.WriteLine($"[{(passAtlasBlacklist ? "PASS" : "FAIL")}] v0.11.0b Atlas Node Filter: Sinkhole={ignoreSinkhole}, MoltenVault={ignoreMoltenVault}, Kingsmarch={ignoreKingsmarch}, AllowMire={allowMire}, AllowRiverside={allowRiverside}");

            // 4. ExiledBot2 v0.11.0b Interactive World Objects (AtlasPointDoodad, Ancient Gateway Lift/Levers, Crypt Switch)
            s_total++;
            bool matchAtlasDoodad = LootAndInteractTask.IsPriorityInteractiveMetadataOrName("Atlas Skill Book", "Metadata/MiscellaneousObjects/AtlasPointDoodad");
            bool matchReactorLift = LootAndInteractTask.IsPriorityInteractiveMetadataOrName("Lift", "Metadata/Terrain/Maps/UniqueReactor_01/Objects/Lifts/LiftLower_Transition");
            bool matchDoryani = LootAndInteractTask.IsPriorityInteractiveMetadataOrName("Console", "Metadata/Terrain/Maps/UniqueReactor_02/Objects/SummonDoryani");
            bool matchCryptSwitch = LootAndInteractTask.IsPriorityInteractiveMetadataOrName("Switch", "Metadata/Terrain/Maps/Crypt/Objects/CryptSecretDoorSwitch");
            bool rejectNailStake = !LootAndInteractTask.IsPriorityInteractiveMetadataOrName("NailStake", "Metadata/Effects/NailStake");
            bool passInteractive = matchAtlasDoodad && matchReactorLift && matchDoryani && matchCryptSwitch && rejectNailStake;
            if (passInteractive) s_passed++;
            Console.WriteLine($"[{(passInteractive ? "PASS" : "FAIL")}] v0.11.0b Interactive World Objects: AtlasPointDoodad={matchAtlasDoodad}, ReactorLift={matchReactorLift}, SummonDoryani={matchDoryani}, CryptSwitch={matchCryptSwitch}");

            // 5. Routine Adaptive Positioning, Boss Circling & Invincible Entity Verification
            string routineFile = Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite", "ForbiddenRitesRoutine", "ForbiddenRitesRoutine.cs");
            string routineText = ReadPartialSources(Path.GetDirectoryName(routineFile), "ForbiddenRitesRoutine");
            s_total++;
            bool hasAdaptiveAndCircling = routineText.Contains("TryGetBossCirclingPosition") &&
                                          routineText.Contains("TryGetWigglePosition") &&
                                          routineText.Contains("RecordPlayerHitWindow") &&
                                          routineText.Contains("CaptainRothBossCannon") &&
                                          routineText.Contains("SpiritOfTheOwl") &&
                                          routineText.Contains("AbyssFish");
            if (hasAdaptiveAndCircling) s_passed++;
            Console.WriteLine($"[{(hasAdaptiveAndCircling ? "PASS" : "FAIL")}] Routine Adaptive 3-Mode Positioning, Boss Circling & v0.11.0b Invincible Entities Integrated: {hasAdaptiveAndCircling}");
        }

        static void TestDiscordAndPickitGeneratorInsights()
        {
            Console.WriteLine("\n--- TEST SUITE 8: Discord (#eb2-general / #eb2-pickit / #eb2-bug-report) & c4Luffy Pickit v4.57.3 Insights ---");
            var settings = (ForbiddenRitesSettings)RuntimeHelpers.GetUninitializedObject(typeof(ForbiddenRitesSettings));

            // 1. Unidentified-Premium Unique Jewel Protection (Voices / Megalomaniac / From Nothing / Sapphire Jewel)
            s_total++;
            var unidUniqueJewel = CreateMockItem(new MockItemDef
            {
                Address = 0x8001,
                Name = "Sapphire",
                FullName = "Voices",
                Class = "Jewel",
                Metadata = "Metadata/Items/Jewels/JewelSapphire",
                Rarity = Rarity.Unique,
                IsIdentified = false,
                IsValid = true
            });
            bool isStashUnid = Poe2LootTriageEngine.IsStashUnidUnique(unidUniqueJewel);
            bool ignoredForIdentify = AutoIdentifyAndEquipTask.IsIgnoredNonGear(unidUniqueJewel);
            bool shouldStashUnid = TownVendorAndStashTask.ShouldStashItem(unidUniqueJewel);
            bool shouldVendorUnid = TownVendorAndStashTask.ShouldVendorItem(unidUniqueJewel);
            bool passStashUnid = isStashUnid && ignoredForIdentify && shouldStashUnid && !shouldVendorUnid;
            if (passStashUnid) s_passed++;
            Console.WriteLine($"[{(passStashUnid ? "PASS" : "FAIL")}] Unid Unique Jewel Protection (Voices/Sapphire): IsStashUnid={isStashUnid}, IgnoredByAutoIdentify={ignoredForIdentify}, ShouldStash={shouldStashUnid}, ShouldVendor={shouldVendorUnid}");

            // 2. 31 Exotic Crafting Bases (any rarity) & 4 Rarity.Normal Chance Bases (c4Luffy/exiled-bot-pickit-generator)
            s_total++;
            var normalBiostatic = CreateMockItem(new MockItemDef
            {
                Address = 0x8002,
                Name = "Biostatic Ring",
                FullName = "Biostatic Ring",
                Class = "Ring",
                Metadata = "Metadata/Items/Rings/RingExotic1",
                Rarity = Rarity.Normal,
                IsIdentified = true,
                IsValid = true
            });
            var normalStellar = CreateMockItem(new MockItemDef
            {
                Address = 0x8003,
                Name = "Stellar Amulet",
                FullName = "Stellar Amulet",
                Class = "Amulet",
                Metadata = "Metadata/Items/Amulets/AmuletStellar",
                Rarity = Rarity.Normal,
                IsIdentified = true,
                IsValid = true
            });
            bool matchBiostatic = Poe2LootTriageEngine.IsExoticOrChanceBase(normalBiostatic) &&
                                  Poe2LootTriageEngine.ClassifyBackpackItem(normalBiostatic, settings) == ItemTriageDisposition.KeepValuableGearOrUnique &&
                                  TownVendorAndStashTask.ShouldStashItem(normalBiostatic) &&
                                  !TownVendorAndStashTask.ShouldVendorItem(normalBiostatic);
            bool matchStellarNormal = Poe2LootTriageEngine.IsExoticOrChanceBase(normalStellar) &&
                                      Poe2LootTriageEngine.ClassifyBackpackItem(normalStellar, settings) == ItemTriageDisposition.KeepValuableGearOrUnique &&
                                      TownVendorAndStashTask.ShouldStashItem(normalStellar) &&
                                      !TownVendorAndStashTask.ShouldVendorItem(normalStellar);
            bool rejectMagicStellarChance = !Poe2LootTriageEngine.IsExoticOrChanceBaseName("Stellar Amulet", Rarity.Magic);
            bool matchMagicBreachRing = Poe2LootTriageEngine.IsExoticOrChanceBaseName("Breach Ring", Rarity.Magic);
            bool matchSacrificialRegalia = Poe2LootTriageEngine.IsExoticOrChanceBaseName("Sacrificial Regalia", Rarity.Normal);
            bool passExoticAndChance = matchBiostatic && matchStellarNormal && rejectMagicStellarChance && matchMagicBreachRing && matchSacrificialRegalia;
            if (passExoticAndChance) s_passed++;
            Console.WriteLine($"[{(passExoticAndChance ? "PASS" : "FAIL")}] 31 Exotic & 4 Chance Bases: BiostaticRing={matchBiostatic}, NormalStellar={matchStellarNormal}, MagicBreachRing={matchMagicBreachRing}, SacrificialRegalia={matchSacrificialRegalia}");

            // 3. Unpriced Pinnacle Keys, Breach Wombgifts, Reliquary Keys & Emergent Runes (corrections.py)
            s_total++;
            bool matchRavensReflection = Poe2LootTriageEngine.IsHighValueSpecialDrop("Raven's Reflection", "PinnacleKeyStackable", "Metadata/Items/PinnacleKeys/RavensReflection");
            bool matchWombgift = Poe2LootTriageEngine.IsHighValueSpecialDrop("Lavish Wombgift", "BreachWombgift", "Metadata/Items/Breach/Wombgift2");
            bool matchReliquary = Poe2LootTriageEngine.IsHighValueSpecialDrop("Zarokh's Reliquary Key: Against the Darkness", "VaultKey", "Metadata/Items/VaultKeys/ReliquaryKey");
            bool matchEmergentRune = Poe2LootTriageEngine.IsHighValueSpecialDrop("Emergent Vigour", "Socketable", "Metadata/Items/Runes/EmergentVigour");
            bool passSpecialDrops = matchRavensReflection && matchWombgift && matchReliquary && matchEmergentRune;
            if (passSpecialDrops) s_passed++;
            Console.WriteLine($"[{(passSpecialDrops ? "PASS" : "FAIL")}] Special Pinnacle Keys, Wombgifts & Emergent Runes: RavensReflection={matchRavensReflection}, Wombgift={matchWombgift}, ReliquaryKey={matchReliquary}, EmergentRune={matchEmergentRune}");

            // 4. Runeshape Click-Loop Guard & Checkpoint UI Interlock Verification
            string expRuneshapeFile = Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.ExpeditionRuneshape.cs");
            string expRuneshapeText = File.ReadAllText(expRuneshapeFile);
            s_total++;
            bool hasRuneshapeLoopGuard = expRuneshapeText.Contains("IsRemnantCompletedOrBlacklisted") &&
                                         expRuneshapeText.Contains("_completedOrBlacklistedRemnantIds") &&
                                         expRuneshapeText.Contains("remTries > 6");
            if (hasRuneshapeLoopGuard) s_passed++;
            Console.WriteLine($"[{(hasRuneshapeLoopGuard ? "PASS" : "FAIL")}] Runeshape Click-Loop Guard (Max 6 Attempts + Remnant Blacklist + CheckPointUi Interlock): {hasRuneshapeLoopGuard}");
        }

        static void TestBossEncyclopediaAndCombatUpgrades()
        {
            Console.WriteLine("\n--- TEST SUITE 9: Complete 99-Boss Encyclopedia & 8-Pillar DPB2 Boss-Killing Engine ---");

            // 1. Boss Tactical Profiles (Close-Hug 13f, Lateral-Only 15f, Wide-Orbit 29f, Standard 24f)
            s_total++;
            var profQueen = ForbiddenRitesRoutine.GetBossTacticalProfile("The Queen of Filth", "Metadata/Monsters/Bosses/QueenOfFilth");
            var profZalmarath = ForbiddenRitesRoutine.GetBossTacticalProfile("Zalmarath, the Colossus", "Metadata/Monsters/Bosses/ColossusBoss");
            var profSilverfist = ForbiddenRitesRoutine.GetBossTacticalProfile("Mighty Silverfist", "Metadata/Monsters/Bosses/Silverfist");
            var profBeira = ForbiddenRitesRoutine.GetBossTacticalProfile("Beira of the Rotten Pack", "Metadata/Monsters/Bosses/HagWitch");
            var profArbiter = ForbiddenRitesRoutine.GetBossTacticalProfile("The Arbiter of Ash", "Metadata/Monsters/Bosses/ArbiterOfAsh");
            var profDoryani = ForbiddenRitesRoutine.GetBossTacticalProfile("Doryani, Royal Thaumaturge", "Metadata/Monsters/Bosses/Doryani");

            bool passProfiles = profQueen.PreferredOrbitRadius == 13 && profQueen.DisableCloseBackKite && !profQueen.LateralDodgeOnly &&
                                profZalmarath.PreferredOrbitRadius == 35 && profZalmarath.LateralDodgeOnly && !profZalmarath.DisableCloseBackKite &&
                                profSilverfist.PreferredOrbitRadius == 34 && profSilverfist.LateralDodgeOnly && !profSilverfist.DisableCloseBackKite && profSilverfist.ContinuousOrbit &&
                                profBeira.PreferredOrbitRadius == 32 && !profBeira.DisableCloseBackKite &&
                                profArbiter.PreferredOrbitRadius == 32 &&
                                profDoryani.PreferredOrbitRadius == 24 && !profDoryani.LateralDodgeOnly && !profDoryani.DisableCloseBackKite;
            if (passProfiles) s_passed++;
            Console.WriteLine($"[{(passProfiles ? "PASS" : "FAIL")}] Boss Tactical Profiles: Queen={profQueen.PreferredOrbitRadius}f(Hug), Zalmarath={profZalmarath.PreferredOrbitRadius}f(Pit), Silverfist={profSilverfist.PreferredOrbitRadius}f(Lateral), Beira={profBeira.PreferredOrbitRadius}f(Wide), Doryani={profDoryani.PreferredOrbitRadius}f(Std)");

            // 2. Priority Sub-Target Hierarchy (ChimeraPillar +80 > Lythara/Mektul +65 > KaruiTotem +60 > RiverHag +45 > Iktab/Isolde +40 > Necromancer +35 > Larva +25)
            s_total++;
            double pillarBonus = ForbiddenRitesRoutine.GetPriorityTargetBonus("Stone Pillar", "Metadata/Monsters/Chimera/ChimeraPillar");
            double lytharaBonus = ForbiddenRitesRoutine.GetPriorityTargetBonus("Lythara, the Wayward Spear", "Metadata/Monsters/Bosses/WaywardSpear");
            double totemBonus = ForbiddenRitesRoutine.GetPriorityTargetBonus("Karui Totem", "Metadata/Monsters/Totems/CageTotem");
            double iktabBonus = ForbiddenRitesRoutine.GetPriorityTargetBonus("Iktab, the Deathlord", "Metadata/Monsters/Bosses/Deathlord");
            double larvaBonus = ForbiddenRitesRoutine.GetPriorityTargetBonus("Flesh Larva", "Metadata/Monsters/MudBurrow/FleshLarva");
            bool passSubTargets = pillarBonus == 80.0 && lytharaBonus == 65.0 && totemBonus == 60.0 && iktabBonus == 40.0 && larvaBonus == 25.0;
            if (passSubTargets) s_passed++;
            Console.WriteLine($"[{(passSubTargets ? "PASS" : "FAIL")}] Boss Priority Sub-Targets: ChimeraPillar=+{pillarBonus}, Lythara=+{lytharaBonus}, KaruiTotem=+{totemBonus}, Iktab=+{iktabBonus}, FleshLarva=+{larvaBonus}");

            // 3. Ritual Curse Directive Solver (King in the Mists / Queen in the Mists Red vs. Purple Curse)
            s_total++;
            bool hasRed = ForbiddenRitesRoutine.TryGetRitualCurseDirective(new[] { "grace_period", "ritual_meditation_debuff" }, out bool redStop, out bool redMove);
            bool hasPurple = ForbiddenRitesRoutine.TryGetRitualCurseDirective(new[] { "purple_ritual_curse" }, out bool purpStop, out bool purpMove);
            bool hasNone = ForbiddenRitesRoutine.TryGetRitualCurseDirective(new[] { "infusion", "chilled" }, out bool noneStop, out bool noneMove);
            bool passRitual = hasRed && redStop && !redMove &&
                              hasPurple && !purpStop && purpMove &&
                              !hasNone && !noneStop && !noneMove;
            if (passRitual) s_passed++;
            Console.WriteLine($"[{(passRitual ? "PASS" : "FAIL")}] King/Queen in the Mists Ritual Curses: Red(StandStill={redStop})={hasRed}, Purple(KeepMoving={purpMove})={hasPurple}, Normal={hasNone}");

            // 4. ThreatSense Boss Telegraph Markers, Arena Ballistas & Boss Ailment Triggers
            s_total++;
            bool hasSharkTelegraph = ForbiddenRitesRoutine.ThreatSenseExplosionSubstrings.Contains("EAASharkBossBurrowedFinSinkTelegraph");
            bool hasColossusSlam = ForbiddenRitesRoutine.ThreatSenseExplosionSubstrings.Contains("GAVaalColossusBossMarkerSlam");
            bool hasTangmazuStorm = ForbiddenRitesRoutine.ThreatSenseExplosionSubstrings.Contains("SOTangmazuStormCallMarker");
            bool hasArbiterFlame = ForbiddenRitesRoutine.ThreatSenseExplosionSubstrings.Contains("flame_lane_warning");
            bool matchArenaBallista = LootAndInteractTask.IsPriorityInteractiveMetadataOrName("Mounted Ballista", "Metadata/Terrain/Prison/Objects/MountedBallista");
            bool hasTaintedViscera = FlaskAndDefenseTask.LethalAilmentAndDegenBuffIds.Contains("tainted_viscera");
            bool hasGammaRay = FlaskAndDefenseTask.LethalAilmentAndDegenBuffIds.Contains("gamma_ray");
            bool passTelegraphsAndBallista = hasSharkTelegraph && hasColossusSlam && hasTangmazuStorm && hasArbiterFlame &&
                                             matchArenaBallista && hasTaintedViscera && hasGammaRay;
            if (passTelegraphsAndBallista) s_passed++;
            Console.WriteLine($"[{(passTelegraphsAndBallista ? "PASS" : "FAIL")}] Boss Telegraphs, Prisoner Ballista & Boss Ailments: Telegraphs={hasSharkTelegraph && hasColossusSlam && hasArbiterFlame}, Ballista={matchArenaBallista}, BossDegens={hasTaintedViscera && hasGammaRay}");

            // 5. Complete 99-Boss Evidence Catalog & Knowledgebase Module 09 Verification
            s_total++;
            string catalogPath = Path.Combine(ResolveWorkspaceRoot(), "evidence", "poe2-complete-boss-catalog.json");
            string kbPath = Path.Combine(ResolveWorkspaceRoot(), "knowledgebase", "09-poe2-complete-boss-encyclopedia-and-bot-combat-guide.md");
            bool catalogExists = File.Exists(catalogPath) && File.ReadAllText(catalogPath).Contains("\"total_unique_bosses\": 99");
            bool kbExists = File.Exists(kbPath) && new FileInfo(kbPath).Length > 40000;
            bool passCatalogAndKb = catalogExists && kbExists;
            if (passCatalogAndKb) s_passed++;
            Console.WriteLine($"[{(passCatalogAndKb ? "PASS" : "FAIL")}] Evidence Catalog (99 Bosses, 67 Route Steps) & Knowledgebase 09 (>40KB): Catalog={catalogExists}, KB={kbExists}");
        }

        static void TestNovember2026EcosystemUpgrades()
        {
            Console.WriteLine("\n--- TEST SUITE 10: November 2026 Ecosystem Upgrades (AutoExpedition, RitualRollRanges, WellWise, AzmeriWisp, SpiritGems, LocalUiInspector) ---");

            // 1. Priority 1: Expedition Build-Bricking Immunity Guard (bnc-anonymous/AutoExpedition MustAvoidMods.cs)
            s_total++;
            bool brickChaos = ExpeditionRuneshapeTask.IsMustAvoidExpeditionMod("ExpeditionRelicDownsideImmuneChaosDamage");
            bool brickCurse = ExpeditionRuneshapeTask.IsMustAvoidExpeditionMod("Monsters are Immune to Curses");
            bool brickRegen = ExpeditionRuneshapeTask.IsMustAvoidExpeditionMod("ExpeditionRelicDownsideRegenerateLifeEveryFourSeconds");
            bool safePackSize = ExpeditionRuneshapeTask.IsMustAvoidExpeditionMod("30% increased Pack Size");
            bool passExpeditionGuard = brickChaos && brickCurse && brickRegen && !safePackSize;
            if (passExpeditionGuard) s_passed++;
            Console.WriteLine($"[{(passExpeditionGuard ? "PASS" : "FAIL")}] Expedition Immunity Guard: ChaosImmune={brickChaos}, CurseImmune={brickCurse}, Regen4s={brickRegen}, SafeMod={safePackSize}");

            // 2. Priority 2: Precursor Tablet Scorer & 3-to-1 Reforge Classifier (bnc-anonymous/AutoExpedition TabletModifierTable)
            s_total++;
            double highTabletScore = Poe2LootTriageEngine.EvaluatePrecursorTabletMods(
                new[] { "TabletAdditionalBreach", "TabletRareMonsterPackSize" },
                new Dictionary<string, int> { { "AffectedMaps", 10 }, { "Quantity", 12 } },
                2,
                out bool keepHigh, out bool craftHigh, out bool reforgeHigh);

            double junkTabletScore = Poe2LootTriageEngine.EvaluatePrecursorTabletMods(
                new[] { "TabletChestRarity" },
                new Dictionary<string, int> { { "AffectedMaps", 1 } },
                2,
                out bool keepJunk, out bool craftJunk, out bool reforgeJunk);

            bool passTablet = keepHigh && !reforgeHigh && highTabletScore >= 150.0 &&
                              !keepJunk && !craftJunk && reforgeJunk && junkTabletScore < 25.0;
            if (passTablet) s_passed++;
            Console.WriteLine($"[{(passTablet ? "PASS" : "FAIL")}] Precursor Tablet Scorer: HighTablet(Score={highTabletScore:F1}, Keep={keepHigh}), JunkTablet(Score={junkTabletScore:F1}, Reforge3To1={reforgeJunk})");

            // 3. Priority 3A: Unique Roll-Percentile Scorer (bnc-anonymous/RitualRollRanges Rolls.cs)
            s_total++;
            int nearPerfPct = Poe2LootTriageEngine.EvaluateUniqueRollQualityFromRanges(
                new[] { (19, 10, 20, false), (95, 50, 100, false), (10, 10, 30, true) }, // 90%, 90%, 100% (inverted drawback) -> avg 93%
                out bool isNearPerf, out bool isPerf);
            int lowRollPct = Poe2LootTriageEngine.EvaluateUniqueRollQualityFromRanges(
                new[] { (11, 10, 20, false), (55, 50, 100, false) }, // 10%, 10% -> avg 10%
                out bool isLowNearPerf, out _);
            bool passRollRanges = nearPerfPct >= 90 && isNearPerf && !isPerf && lowRollPct == 10 && !isLowNearPerf;
            if (passRollRanges) s_passed++;
            Console.WriteLine($"[{(passRollRanges ? "PASS" : "FAIL")}] RitualRollRanges Unique Percentile Scorer: NearPerfect={nearPerfPct}% (Flag={isNearPerf}), LowRoll={lowRollPct}% (Flag={isLowNearPerf})");

            // 4. Priority 3B: Azmeri Wisp Escorting & Spirit-Possessed Rare Scoring (ParogDev/WhatsAnAzmeriWisp)
            s_total++;
            double possessedBonus = ForbiddenRitesRoutine.GetAzmeriSpiritBonusFromModsAndBuffs(
                new[] { "SpiritPossessedBear", "MonsterModRare" },
                new[] { "tormented_spirit_power", "tormented_spirit_power" });
            double touchedBonus = ForbiddenRitesRoutine.GetAzmeriSpiritBonusFromModsAndBuffs(
                new[] { "SpiritTouchedStag" },
                Array.Empty<string>());
            bool isRoamingWisp = ZoneExplorerTask.IsRoamingAzmeriWispMetadata("Metadata/Monsters/TormentedSpirits/TormentedSpiritoftheBear", "Azmeri Spirit");
            bool isPossessedDaemon = ZoneExplorerTask.IsRoamingAzmeriWispMetadata("Metadata/Monsters/TormentedSpirits/TormentedSpiritPossesedDaemon", "Daemon");
            bool passAzmeri = possessedBonus == 65.0 && touchedBonus == 25.0 && isRoamingWisp && !isPossessedDaemon;
            if (passAzmeri) s_passed++;
            Console.WriteLine($"[{(passAzmeri ? "PASS" : "FAIL")}] Azmeri Wisp Classifier & Combat Priority: PossessedBonus=+{possessedBonus}, TouchedBonus=+{touchedBonus}, RoamingWisp={isRoamingWisp}, RidingDaemonIgnored={!isPossessedDaemon}");

            // 5. Priority 3C, 4 & 5: Well of Souls Unveiling Scorer (devklex/WellWise), Uncut Spirit Gems, & LocalUiAndEntityInspector
            s_total++;
            double chaosGemUnveil = Poe2LootTriageEngine.ScoreWellOfSoulsUnveilOption("+2 to Level of all Chaos Spell Skills", "Wand");
            double spiritUnveil = Poe2LootTriageEngine.ScoreWellOfSoulsUnveilOption("+45 to Spirit", "Body Armour");
            double basicResUnveil = Poe2LootTriageEngine.ScoreWellOfSoulsUnveilOption("+18% to Cold Resistance", "Ring");
            bool hasSpiritGems = EngraveUncutGemTask.PreferredSpiritSkills.Contains("Withering Presence") &&
                                 EngraveUncutGemTask.PreferredSpiritSkills.Contains("Grim Feast");
            string snapPath = LocalUiAndEntityInspector.DumpUiAndEntitySnapshotToJson("EmpiricalTestSuite10");
            bool snapCreated = !string.IsNullOrEmpty(snapPath) && File.Exists(snapPath);
            bool passWellSpiritInspector = chaosGemUnveil > spiritUnveil && spiritUnveil > basicResUnveil && hasSpiritGems && snapCreated;
            if (passWellSpiritInspector) s_passed++;
            Console.WriteLine($"[{(passWellSpiritInspector ? "PASS" : "FAIL")}] WellWise Unveil Scorer (+2Chaos={chaosGemUnveil:F1} > +45Spirit={spiritUnveil:F1} > ColdRes={basicResUnveil:F1}), SpiritGems={hasSpiritGems}, LocalUiSnapshot={snapCreated}");
        }

        static void TestMilestone2ArchitectureAndMovement()
        {
            Console.WriteLine("\n--- TEST SUITE 11: Milestone 2 Core Bot Architecture, Thread Safety & Movement ---");

            string suiteDir = Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite");
            string botFile = Path.Combine(suiteDir, @"ForbiddenRitesBot\ForbiddenRitesBot.cs");
            string routineFile = Path.Combine(suiteDir, @"ForbiddenRitesRoutine\ForbiddenRitesRoutine.cs");
            string moverFile = Path.Combine(suiteDir, @"ForbiddenRitesMover\ForbiddenRitesMover.cs");

            string botText = File.ReadAllText(botFile);
            string routineText = ReadPartialSources(Path.GetDirectoryName(routineFile), "ForbiddenRitesRoutine");
            string moverText = File.ReadAllText(moverFile);

            // Feature 7: [ThreadStatic] private static bool _isHandlingMessage
            s_total++;
            var field = typeof(ForbiddenRitesSuite.Bot.ForbiddenRitesBot).GetField("_isHandlingMessage", BindingFlags.Static | BindingFlags.NonPublic);
            bool passF7 = field != null && field.IsStatic && field.GetCustomAttribute<ThreadStaticAttribute>() != null;
            if (passF7) s_passed++;
            Console.WriteLine($"[{(passF7 ? "PASS" : "FAIL")}] Feature 7: [ThreadStatic] recursion guard on _isHandlingMessage: {passF7}");

            // Feature 8: Complete key release in Stop() before hook disable
            s_total++;
            bool passF8 = botText.Contains("LokiPoe.Input.ResetKeysState()") &&
                          botText.Contains("LokiPoe.Input.ReleaseAllKeys");
            if (passF8) s_passed++;
            Console.WriteLine($"[{(passF8 ? "PASS" : "FAIL")}] Feature 8: LokiPoe.Input key release in ForbiddenRitesBot.Stop(): {passF8}");

            // Feature 9: ThreatSense explosion hazard dodge roll threshold expanded to <= 16f
            s_total++;
            bool passF9 = (routineText.Contains("urgentExplosion = obj.Distance <= 16f;") ||
                           routineText.Contains("float urgentExplosionDist = 16f")) &&
                          !routineText.Contains("urgentExplosion = obj.Distance <= 14f;");
            if (passF9) s_passed++;
            Console.WriteLine($"[{(passF9 ? "PASS" : "FAIL")}] Feature 9: ThreatSense explosion dodge radius threshold <= 16f: {passF9}");

            // Feature 10: Daemon ignore filter across non-combat tasks (10+ integrations across ForbiddenRitesBot/*.cs)
            s_total++;
            string botDir = Path.Combine(suiteDir, "ForbiddenRitesBot");
            string allBotFilesText = string.Join("\n", Directory.GetFiles(botDir, "*.cs").Select(File.ReadAllText));
            string lootTaskText11 = File.ReadAllText(Path.Combine(botDir, "Task.LootAndInteract.cs"));
            string engraveTaskText11 = File.ReadAllText(Path.Combine(botDir, "Task.EngraveUncutGem.cs"));
            string explorerTaskText11 = ReadPartialSources(botDir, "Task.ZoneExplorer");

            int daemonFilterOccurrences = Regex.Matches(allBotFilesText, @"!(?:ForbiddenRitesSuite\.Routine\.)?ForbiddenRitesRoutine\.IsIgnoredDaemonEntity\(m\)").Count;
            bool hasRitualAltarFilter = lootTaskText11.Contains("m.Position.Distance(ritualAltar.Position) <= 55f") &&
                                       lootTaskText11.Contains("!ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m)");
            bool hasGemcuttingFilter = engraveTaskText11.Contains("!area.IsTown && !area.IsHideoutArea") &&
                                       engraveTaskText11.Contains("area.IsTown || area.IsHideoutArea");
            bool hasEssenceFilter = lootTaskText11.Contains("m.Distance <= 35f && !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m)");
            bool hasRedValeFilter = explorerTaskText11.Contains("m.Distance < 30f && !ForbiddenRitesRoutine.IsIgnoredDaemonEntity(m)");
            bool passF10 = daemonFilterOccurrences >= 10 && hasRitualAltarFilter && hasGemcuttingFilter && hasEssenceFilter && hasRedValeFilter;
            if (passF10) s_passed++;
            Console.WriteLine($"[{(passF10 ? "PASS" : "FAIL")}] Feature 10: Cross-cutting daemon filter integrated in non-combat tasks ({daemonFilterOccurrences} occurrences, RitualAltar={hasRitualAltarFilter}, Gemcut={hasGemcuttingFilter}, Essence={hasEssenceFilter}, RedVale={hasRedValeFilter}): {passF10}");

            // Feature 11: Smooth movement key handling with HasCurrentMoveAction state tracking
            s_total++;
            bool hasMoveActionSdk = moverText.Contains("LokiPoe.Me.HasCurrentMoveAction");
            bool hasSmoothCondition = moverText.Contains("(LokiPoe.Me.HasCurrentMoveAction || (LokiPoe.Me.HasCurrentAction && LokiPoe.Me.CurrentAction?.Skill != null) || _isMoving)");
            bool passF11 = moverText.Contains("_isMoving") && moverText.Contains("isActivelyMoving") &&
                           hasMoveActionSdk && hasSmoothCondition &&
                           moverText.Contains("MouseManager.SetMousePos(\"ForbiddenRitesMover.MoveTowards\", point, false);");
            if (passF11) s_passed++;
            Console.WriteLine($"[{(passF11 ? "PASS" : "FAIL")}] Feature 11: Movement state tracking with HasCurrentMoveAction (HasCurrentMoveAction={hasMoveActionSdk}, SmoothCond={hasSmoothCondition}): {passF11}");

            // Feature 12: Native door interaction with 500ms debounce and stuck recovery
            s_total++;
            bool hasDoorDebounce = moverText.Contains("_doorClickSw") && moverText.Contains("ElapsedMilliseconds < 500");
            bool hasDoorStuckRecovery = moverText.Contains("_doorClosedTicks") || moverText.Contains("_doorAttempts");
            bool passF12 = moverText.Contains("LokiPoe.ObjectManager.Doors") &&
                           moverText.Contains("MouseManager.ClickLMB(0, 0);") &&
                           hasDoorDebounce && hasDoorStuckRecovery &&
                           !moverText.Contains("LokiPoe.InGameState.SkillBarHud.UseAt(moveSlot, false, door.Position);");
            if (passF12) s_passed++;
            Console.WriteLine($"[{(passF12 ? "PASS" : "FAIL")}] Feature 12: Door interaction with 500ms debounce and stuck recovery (Debounce={hasDoorDebounce}, StuckRecovery={hasDoorStuckRecovery}): {passF12}");

            // Feature 13: Single-click interactive ingestion (clean LootAndInteractTask & ResurrectionTask)
            s_total++;
            string rezTaskText11 = File.ReadAllText(Path.Combine(botDir, "Task.Resurrection.cs"));
            bool lootNoDuplicate = !lootTaskText11.Contains("MouseManager.ClickLMB(sx, sy);\r\n                                LokiPoe.Input.ClickLMB(sx, sy);") &&
                                   !lootTaskText11.Contains("MouseManager.ClickLMB(sx, sy);\n                                LokiPoe.Input.ClickLMB(sx, sy);");
            bool rezNoDuplicate1 = !rezTaskText11.Contains("MouseManager.ClickLMB(pos.X, pos.Y);\r\n                        LokiPoe.Input.ClickLMB(pos.X, pos.Y);") &&
                                   !rezTaskText11.Contains("MouseManager.ClickLMB(pos.X, pos.Y);\n                        LokiPoe.Input.ClickLMB(pos.X, pos.Y);");
            bool rezNoDuplicate2 = !rezTaskText11.Contains("MouseManager.ClickLMB(clickX, clickY);\r\n                LokiPoe.Input.ClickLMB(clickX, clickY);") &&
                                   !rezTaskText11.Contains("MouseManager.ClickLMB(clickX, clickY);\n                LokiPoe.Input.ClickLMB(clickX, clickY);");
            bool passF13 = lootNoDuplicate && rezNoDuplicate1 && rezNoDuplicate2;
            if (passF13) s_passed++;
            Console.WriteLine($"[{(passF13 ? "PASS" : "FAIL")}] Feature 13: Single-click interactive ingestion (LootTask={lootNoDuplicate}, RezTaskTier1={rezNoDuplicate1}, RezTaskTier3={rezNoDuplicate2}): {passF13}");

            // Feature 14: Transition blacklist recovery on zone change and quest progression
            s_total++;
            bool passF14 = explorerTaskText11.Contains("Quest progression detected") &&
                           explorerTaskText11.Contains("_lastQuestTargetAreaId") &&
                           explorerTaskText11.Contains("_transitionAttempts.Clear()");
            if (passF14) s_passed++;
            Console.WriteLine($"[{(passF14 ? "PASS" : "FAIL")}] Feature 14: Area transition blacklist recovery on zone change / quest progression: {passF14}");
        }

        static void TestMilestone3ItemEvaluationAndTrade()
        {
            Console.WriteLine("\n--- TEST SUITE 12: Milestone 3 Item Evaluation, RePoE Normalization & Trade Systems ---");

            // Feature 15: RePoE stat_value_handlers Normalization
            s_total++;
            double regenPerSec = Poe2LootTriageEngine.NormalizeStatValue("BaseLifeRegenerationRatePerMinute", 120);
            double presenceRegen = Poe2LootTriageEngine.NormalizeStatValue("PresenceLifeRegeneration", 180);
            double ratePreserved = Poe2LootTriageEngine.NormalizeStatValue("IncreasedLifeRegenerationRate", 25);
            double basisPoint = Poe2LootTriageEngine.NormalizeStatValue("StatInBasisPoint", 500);
            double critHigh = Poe2LootTriageEngine.NormalizeStatValue("BaseCriticalStrikeChance", 600);
            double critLow = Poe2LootTriageEngine.NormalizeStatValue("BaseCriticalStrikeChance", 50);
            double strRaw = Poe2LootTriageEngine.NormalizeStatValue("Strength", 45);

            bool passF15 = Math.Abs(regenPerSec - 2.0) < 0.001 &&
                           Math.Abs(presenceRegen - 3.0) < 0.001 &&
                           Math.Abs(ratePreserved - 25.0) < 0.001 &&
                           Math.Abs(basisPoint - 5.0) < 0.001 &&
                           Math.Abs(critHigh - 6.0) < 0.001 &&
                           Math.Abs(critLow - 50.0) < 0.001 &&
                           Math.Abs(strRaw - 45.0) < 0.001;
            if (passF15) s_passed++;
            Console.WriteLine($"[{(passF15 ? "PASS" : "FAIL")}] Feature 15: RePoE stat normalization (/60 per-min={regenPerSec:F1}, Rate preserved={ratePreserved:F1}, /100 basis={basisPoint:F1}, crit scaling={critHigh:F1}/{critLow:F1}): {passF15}");

            // Feature 16: Giant's Blood 3x Martial Scaling (including Quarterstaves)
            s_total++;
            var bow = CreateMockItem(new MockItemDef { Address = 0x5001, Class = "Bow", IsValid = true });
            var qstaff = CreateMockItem(new MockItemDef { Address = 0x5002, Class = "Quarterstaff", IsValid = true });
            var wand = CreateMockItem(new MockItemDef { Address = 0x5003, Class = "Wand", IsValid = true });
            var sceptre = CreateMockItem(new MockItemDef { Address = 0x5004, Class = "Sceptre", IsValid = true });
            var armour = CreateMockItem(new MockItemDef { Address = 0x5005, Class = "Body Armour", IsValid = true });

            bool isBowMartial = Poe2LootTriageEngine.IsMartialWeapon(bow);
            bool isQstaffMartial = Poe2LootTriageEngine.IsMartialWeapon(qstaff);
            bool isWandMartial = Poe2LootTriageEngine.IsMartialWeapon(wand);
            bool isSceptreMartial = Poe2LootTriageEngine.IsMartialWeapon(sceptre);
            bool isArmourMartial = Poe2LootTriageEngine.IsMartialWeapon(armour);

            bool passF16 = isBowMartial && isQstaffMartial && !isWandMartial && !isSceptreMartial && !isArmourMartial;
            if (passF16) s_passed++;
            Console.WriteLine($"[{(passF16 ? "PASS" : "FAIL")}] Feature 16: Giant's Blood martial classification (Bow={isBowMartial}, Quarterstaff={isQstaffMartial}, Wand={isWandMartial}, Armour={isArmourMartial}): {passF16}");

            // Feature 17 & 18: Combat Zone Resistance Cap Floor & Penalty Curve
            s_total++;
            int pen1 = Poe2LootTriageEngine.GetCombatZoneResistancePenalty(10);
            int pen2 = Poe2LootTriageEngine.GetCombatZoneResistancePenalty(20);
            int pen3 = Poe2LootTriageEngine.GetCombatZoneResistancePenalty(35);
            int pen4 = Poe2LootTriageEngine.GetCombatZoneResistancePenalty(48);
            int pen5 = Poe2LootTriageEngine.GetCombatZoneResistancePenalty(56);
            int pen6 = Poe2LootTriageEngine.GetCombatZoneResistancePenalty(62);
            int pen7 = Poe2LootTriageEngine.GetCombatZoneResistancePenalty(75);

            bool passF18 = pen1 == 0 && pen2 == 10 && pen3 == 20 && pen4 == 30 && pen5 == 40 && pen6 == 50 && pen7 == 60;
            if (passF18) s_passed++;
            Console.WriteLine($"[{(passF18 ? "PASS" : "FAIL")}] Feature 18: Combat zone resistance penalty curve (L10={pen1}%, L20={pen2}%, L35={pen3}%, L48={pen4}%, L56={pen5}%, L62={pen6}%, L75={pen7}%): {passF18}");

            // Feature 19: Sceptre Spirit Contribution & Unique Roll Quality Helpers
            s_total++;
            var sceptreSpirit = CreateMockItem(new MockItemDef { Address = 0x5010, Class = "Sceptre", IsValid = true });
            int sceptreBaseSpirit = Poe2LootTriageEngine.GetItemSpiritContribution(sceptreSpirit);
            int fixedUniquePct = Poe2LootTriageEngine.EvaluateUniqueRollQualityFromRanges(new[] { (10, 10, 10, false) }, out bool isNearPerfFixed, out bool isPerfFixed);

            bool passF19 = sceptreBaseSpirit >= 100 && fixedUniquePct == 100 && isPerfFixed && isNearPerfFixed;
            if (passF19) s_passed++;
            Console.WriteLine($"[{(passF19 ? "PASS" : "FAIL")}] Feature 19: Sceptre Spirit (+100={sceptreBaseSpirit}) and fixed unique roll quality ({fixedUniquePct}%, Perf={isPerfFixed}): {passF19}");

            // Feature 20: Trade2 Instant Buyout Attribute Filtering
            s_total++;
            string queryJson = Poe2MarketAndMerchantEngine.BuildSecurableSlotQueryJson("Body Armour", 75, 40, 50, 100, 20);
            bool hasSecurable = queryJson.Contains("\"option\":\"securable\"") || queryJson.Contains("\"option\": \"securable\"");
            bool hasStrMax = queryJson.Contains("\"str\":{\"max\":40}") || queryJson.Contains("\"str\": {\"max\": 40}");
            bool hasDexMax = queryJson.Contains("\"dex\":{\"max\":50}") || queryJson.Contains("\"dex\": {\"max\": 50}");
            bool hasIntMax = queryJson.Contains("\"int\":{\"max\":100}") || queryJson.Contains("\"int\": {\"max\": 100}");

            bool passF20 = hasSecurable && hasStrMax && hasDexMax && hasIntMax;
            if (passF20) s_passed++;
            Console.WriteLine($"[{(passF20 ? "PASS" : "FAIL")}] Feature 20: Trade2 securable buyout attribute injection (Securable={hasSecurable}, Str={hasStrMax}, Dex={hasDexMax}, Int={hasIntMax}): {passF20}");

            // Feature 21: Ange Merchant 3-Tier Currency Ladder & Repricing Decay
            s_total++;
            string merchantCode = File.ReadAllText(Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite", "ForbiddenRitesBot", "Poe2MarketAndMerchantEngine.cs"));
            bool hasDivineTier = merchantCode.Contains("PriceCurrencyEnum.DivineOrb") && merchantCode.Contains("exaltsPerDivine");
            bool hasExaltTier = merchantCode.Contains("PriceCurrencyEnum.ExaltedOrb");
            bool hasChaosTier = merchantCode.Contains("PriceCurrencyEnum.ChaosOrb");
            bool hasDecayLadder = merchantCode.Contains("ApplyDecayLadderAndJackpotHold") && merchantCode.Contains("0.60") && merchantCode.Contains("0.30") && merchantCode.Contains("0.10");

            bool passF21 = hasDivineTier && hasExaltTier && hasChaosTier && hasDecayLadder;
            if (passF21) s_passed++;
            Console.WriteLine($"[{(passF21 ? "PASS" : "FAIL")}] Feature 21: Ange merchant 3-tier currency ladder (Divine={hasDivineTier}, Exalt={hasExaltTier}, Chaos={hasChaosTier}, Decay={hasDecayLadder}): {passF21}");

            // Feature 22: Strict Seller Hideout Vendoring Safety Guard
            s_total++;
            bool hasHideoutGuard = merchantCode.Contains("IsInSellerHideout()") &&
                                   merchantCode.Contains("LokiPoe.InGameState.IsLeaveHideoutButtonShowing") &&
                                   merchantCode.Contains("LokiPoe.InGameState.LeaveHideout()");
            bool passF22 = hasHideoutGuard;
            if (passF22) s_passed++;
            Console.WriteLine($"[{(passF22 ? "PASS" : "FAIL")}] Feature 22: Seller hideout vendor isolation guard: {hasHideoutGuard}");
        }

        static void TestMilestone4CraftingAndTownLogistics()
        {
            Console.WriteLine("\n--- TEST SUITE 13: Milestone 4 Crafting Pipelines, Town Logistics & SDK Features ---");

            // Feature 23: Reforging Bench Recipe Pipeline
            s_total++;
            var recipeField = typeof(Poe2CraftingAndTownLogistics).GetField("RegisteredRecipes", BindingFlags.NonPublic | BindingFlags.Static);
            var recipes = recipeField?.GetValue(null) as System.Collections.IList;
            int recipeCount = recipes?.Count ?? 0;

            string craftCode = File.ReadAllText(Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite", "ForbiddenRitesBot", "Poe2CraftingAndTownLogistics.cs"));
            bool hasStackSum = craftCode.Contains("Math.Max(1, it.StackCount)");
            bool hasReforgeCast = craftCode.Contains("ReforgingBenchUi.ReforgeSlotType)slotIdx");
            bool hasCanReforge = craftCode.Contains("ReforgingBenchUi.CanReforge()");
            bool hasCursorRecovery = craftCode.Contains("CursorItemOverlay.IsOpened") && craftCode.Contains("PlaceCursorInto");

            bool passF23 = recipeCount >= 160 && hasStackSum && hasReforgeCast && hasCanReforge && hasCursorRecovery;
            if (passF23) s_passed++;
            Console.WriteLine($"[{(passF23 ? "PASS" : "FAIL")}] Feature 23: Reforging bench recipe registry ({recipeCount} recipes >= 160, StackSum={hasStackSum}, SlotCast={hasReforgeCast}, CursorSafe={hasCursorRecovery}): {passF23}");

            // Feature 24: General Multi-Act Town Navigation
            s_total++;
            int routeCount = Poe2CampaignSpeedrunRouter.AllActsRoute.Count;
            var posAct1 = Poe2CampaignSpeedrunRouter.GetTownVendorDefaultPosition("G1_town");
            var posAct2 = Poe2CampaignSpeedrunRouter.GetTownVendorDefaultPosition("G2_town");
            var posAct3 = Poe2CampaignSpeedrunRouter.GetTownVendorDefaultPosition("G3_town");
            var posAct4 = Poe2CampaignSpeedrunRouter.GetTownVendorDefaultPosition("G4_town");

            string routerCode = File.ReadAllText(Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite", "ForbiddenRitesBot", "Poe2CampaignSpeedrunRouter.cs"));
            bool hasNullNameGuard = routerCode.Contains("!string.IsNullOrEmpty(o.Name)");
            bool hasHoldCtrlFalse = routerCode.Contains("Coroutines.InteractWith(transition, false)");
            bool hasZigguratUpperCoord = routerCode.Contains("new Vector2i(509, 949)");

            bool passF24 = routeCount == 91 &&
                           posAct1.X == 401 && posAct1.Y == 369 &&
                           posAct2.X == 375 && posAct2.Y == 250 &&
                           posAct3.X == 452 && posAct3.Y == 746 &&
                           hasZigguratUpperCoord &&
                           posAct4.X == 250 && posAct4.Y == 250 &&
                           hasNullNameGuard && hasHoldCtrlFalse;
            if (passF24) s_passed++;
            Console.WriteLine($"[{(passF24 ? "PASS" : "FAIL")}] Feature 24: Multi-act town navigation (91 nodes={routeCount == 91}, Act1=({posAct1.X},{posAct1.Y}), Act2=({posAct2.X},{posAct2.Y}), Act3=({posAct3.X},{posAct3.Y})+Upper509/949={hasZigguratUpperCoord}, Act4=({posAct4.X},{posAct4.Y}), NullNameGuard={hasNullNameGuard}, HoldCtrlFalse={hasHoldCtrlFalse}): {passF24}");

            // Feature 25: Stash Dump Normal Fallback & Wisdom Restock
            s_total++;
            bool hasDumpSafeAbort = craftCode.Contains("No Quad or Normal tab found for dump fallback! Aborting dump.");
            bool hasWisdomRestock = craftCode.Contains("RestockWisdomScrollsFromStashAsync") &&
                                    craftCode.Contains("StashUi.CurrencyTab.ScrollOfWisdom");

            bool passF25 = hasDumpSafeAbort && hasWisdomRestock;
            if (passF25) s_passed++;
            Console.WriteLine($"[{(passF25 ? "PASS" : "FAIL")}] Feature 25: Stash dump fallback & Wisdom restock (SafeAbort={hasDumpSafeAbort}, WisdomRestock={hasWisdomRestock}): {passF25}");

            // Feature 26: DPB2 0.4.5.104+ SDK Feature Integrations
            s_total++;
            var urnItem = CreateMockItem(new MockItemDef { Address = 0x5020, Class = "Relic", Name = "Coffer Relic", Metadata = "Metadata/Items/Relics/RelicCoffer", IsValid = true });
            var cofferCat = Poe2CraftingAndTownLogistics.ResolveRelicCategory(urnItem);

            bool hasUltimatumScoring = craftCode.Contains("ScoreInscribedUltimatum") && craftCode.Contains("UltimatumKeyComponent");
            bool hasRelicTabSwitch = craftCode.Contains("InventoryTabType.RelicStash") && craftCode.Contains("SwitchToTabMouse");
            bool hasAtlas4thSlot = craftCode.Contains("IsTableSlot4Enabled") && craftCode.Contains("prioritizedTablets.Count < emptySlots.Count");

            bool passF26 = cofferCat == RelicStashCategory.CofferRelic &&
                           hasUltimatumScoring && hasRelicTabSwitch && hasAtlas4thSlot;
            if (passF26) s_passed++;
            Console.WriteLine($"[{(passF26 ? "PASS" : "FAIL")}] Feature 26: DPB2 0.4.5.104+ SDK features (RelicCat={cofferCat}, UltimatumKey={hasUltimatumScoring}, Atlas4thSlot={hasAtlas4thSlot}): {passF26}");
        }

        static void TestMilestone5EndgameMappingSuite()
        {
            Console.WriteLine("\n--- TEST SUITE 14: Milestone 5 Autonomous Endgame Mapping, Sustain, Death Forensics & Watchdogs ---");

            // 1. Precursor Tower Whitelist & Waystone MapTier Extraction (with regex fallback & null boundary)
            s_total++;
            bool towerAllowed = !Poe2LootTriageEngine.IsIgnoredEndgameAtlasNode("Precursor Tower") &&
                                !Poe2LootTriageEngine.IsIgnoredEndgameAtlasNode("Lost Tower");
            var wsNativeTier7 = CreateMockItem(new MockItemDef
            {
                Address = 0x7101,
                Name = "Waystone",
                FullName = "Dread Waystone",
                Class = "Map",
                MapTier = 7,
                Rarity = Rarity.Rare,
                IsIdentified = true,
                IsValid = true
            });
            var wsRegexTier4 = CreateMockItem(new MockItemDef
            {
                Address = 0x7102,
                Name = "Waystone (Tier 4)",
                FullName = "Waystone (Tier 4)",
                Class = "Map",
                MapTier = 0,
                Rarity = Rarity.Normal,
                IsIdentified = true,
                IsValid = true
            });
            int tier7 = WaystoneManager.GetWaystoneTier(wsNativeTier7);
            int tier4 = WaystoneManager.GetWaystoneTier(wsRegexTier4);
            int tierNull = WaystoneManager.GetWaystoneTier(null);
            bool passM5_1 = towerAllowed && tier7 == 7 && tier4 == 4 && tierNull == 0;
            if (passM5_1) s_passed++;
            Console.WriteLine($"[{(passM5_1 ? "PASS" : "FAIL")}] M5.1 Precursor Tower Whitelist & MapTier Extraction: TowerAllowed={towerAllowed}, NativeT7={tier7}, RegexT4={tier4}, Null={tierNull}");

            // 2. Waystone Identification, Corrupted Unidentified Rejection & StatTypeGGG Lethal / Runtime Death Blacklist
            s_total++;
            WaystoneManager.ClearRuntimeBlacklistedStats();
            var wsUnidNormal = CreateMockItem(new MockItemDef
            {
                Address = 0x7110, Name = "Waystone (Tier 2)", Class = "Map", MapTier = 2,
                Rarity = Rarity.Normal, IsIdentified = false, IsCorrupted = true, IsValid = true
            });
            var wsUnidRareClean = CreateMockItem(new MockItemDef
            {
                Address = 0x7111, Name = "Waystone (Tier 3)", Class = "Map", MapTier = 3,
                Rarity = Rarity.Rare, IsIdentified = false, IsCorrupted = false, IsValid = true
            });
            var wsUnidRareCorrupted = CreateMockItem(new MockItemDef
            {
                Address = 0x7112, Name = "Waystone (Tier 3)", Class = "Map", MapTier = 3,
                Rarity = Rarity.Rare, IsIdentified = false, IsCorrupted = true, IsValid = true
            });

            var allStats = Enum.GetValues<StatTypeGGG>();
            StatTypeGGG maxResStat = StatTypeGGG.AdditionalMaximumAllResistancesPct;
            StatTypeGGG lessRecovStat = StatTypeGGG.MapPlayerLifeAndEsRecoverySpeedPosPctFinal;
            StatTypeGGG noEsStat = StatTypeGGG.MapPlayerNoEnergyShield;
            StatTypeGGG extraLightStat = StatTypeGGG.MapMonstersPctAllDamageToGainAsLightning;
            StatTypeGGG monsterCritStat = StatTypeGGG.MapMonstersCriticalStrikeChancePosPct;

            var wsLethalMaxRes = CreateMockItem(new MockItemDef
            {
                Address = 0x7113, Name = "Waystone (Tier 5)", Class = "Map", MapTier = 5,
                Rarity = Rarity.Rare, IsIdentified = true, IsValid = true,
                Stats = new Dictionary<StatTypeGGG, int> { { maxResStat, -12 } }
            });
            var wsLethalRecovAndNoEs = CreateMockItem(new MockItemDef
            {
                Address = 0x7115, Name = "Waystone (Tier 5)", Class = "Map", MapTier = 5,
                Rarity = Rarity.Rare, IsIdentified = true, IsValid = true,
                Stats = new Dictionary<StatTypeGGG, int> { { lessRecovStat, -40 }, { noEsStat, 1 } }
            });
            var wsExtraLightning = CreateMockItem(new MockItemDef
            {
                Address = 0x7114, Name = "Waystone (Tier 5)", Class = "Map", MapTier = 5,
                Rarity = Rarity.Rare, IsIdentified = true, IsValid = true,
                Stats = new Dictionary<StatTypeGGG, int> { { extraLightStat, 35 }, { monsterCritStat, 150 } }
            });

            bool normalDirectOk = WaystoneManager.CanUseDirectlyInMapDevice(wsUnidNormal);
            bool unidRareNeedsId = !WaystoneManager.CanUseDirectlyInMapDevice(wsUnidRareClean) &&
                                   !WaystoneManager.CanIdentifyOrUseInMapDevice(wsUnidRareClean, false) &&
                                   WaystoneManager.CanIdentifyOrUseInMapDevice(wsUnidRareClean, true);
            bool corruptedUnidBlocked = !WaystoneManager.CanUseDirectlyInMapDevice(wsUnidRareCorrupted) &&
                                        !WaystoneManager.CanIdentifyOrUseInMapDevice(wsUnidRareCorrupted, true) &&
                                        WaystoneManager.HasLethalModifier(wsUnidRareCorrupted);
            bool inherentLethalCaught = WaystoneManager.HasLethalModifier(wsLethalMaxRes) &&
                                        WaystoneManager.HasLethalModifier(wsLethalRecovAndNoEs);
            bool safeBeforeDeath = !WaystoneManager.HasLethalModifier(wsExtraLightning);
            int nullDeathRecorded = WaystoneManager.RecordFatalMapDeathMods(null);
            int deathRecorded = WaystoneManager.RecordFatalMapDeathMods(new Dictionary<StatTypeGGG, int> { { extraLightStat, 35 }, { monsterCritStat, 150 } });
            bool blockedAfterDeath = WaystoneManager.HasLethalModifier(wsExtraLightning);
            WaystoneManager.ClearRuntimeBlacklistedStats();

            bool passM5_2 = normalDirectOk && unidRareNeedsId && corruptedUnidBlocked &&
                            inherentLethalCaught && safeBeforeDeath && nullDeathRecorded == 0 &&
                            deathRecorded == 2 && blockedAfterDeath;
            if (passM5_2) s_passed++;
            Console.WriteLine($"[{(passM5_2 ? "PASS" : "FAIL")}] M5.2 Waystone Guards & Runtime Death Blacklist: NormalDirect={normalDirectOk}, UnidRareGated={unidRareNeedsId}, CorruptedUnidBlocked={corruptedUnidBlocked}, MaxResBlocked={inherentLethalCaught}, DeathBlacklist={blockedAfterDeath}");

            // 3. TabletManager TowerAugment Class, 4-Slot Distinct Type Selection & Fewest Remaining Uses Priority
            s_total++;
            StatTypeGGG usesStat = allStats.FirstOrDefault(s => s.ToString().Contains("Remaining", StringComparison.OrdinalIgnoreCase));
            var tabBreach8 = CreateMockItem(new MockItemDef
            {
                Address = 0x7120, Name = "Breach Precursor Tablet", FullName = "Breach Precursor Tablet",
                Class = "TowerAugment", Rarity = Rarity.Magic, IsIdentified = true, IsValid = true,
                Stats = usesStat != default ? new Dictionary<StatTypeGGG, int> { { usesStat, 8 } } : new Dictionary<StatTypeGGG, int>()
            });
            var tabBreach3 = CreateMockItem(new MockItemDef
            {
                Address = 0x7121, Name = "Breach Precursor Tablet", FullName = "Breach Precursor Tablet",
                Class = "TowerAugment", Rarity = Rarity.Magic, IsIdentified = true, IsValid = true,
                Stats = usesStat != default ? new Dictionary<StatTypeGGG, int> { { usesStat, 3 } } : new Dictionary<StatTypeGGG, int>()
            });
            var tabRitual = CreateMockItem(new MockItemDef
            {
                Address = 0x7122, Name = "Ritual Precursor Tablet", FullName = "Ritual Precursor Tablet",
                Class = "TowerAugment", Rarity = Rarity.Magic, IsIdentified = true, IsValid = true
            });
            var tabOverseer = CreateMockItem(new MockItemDef
            {
                Address = 0x7123, Name = "Overseer Precursor Tablet", FullName = "Overseer Precursor Tablet",
                Class = "TowerAugment", Rarity = Rarity.Magic, IsIdentified = true, IsValid = true
            });
            var tabExpedition = CreateMockItem(new MockItemDef
            {
                Address = 0x7124, Name = "Expedition Precursor Tablet", FullName = "Expedition Precursor Tablet",
                Class = "TowerAugment", Rarity = Rarity.Magic, IsIdentified = true, IsValid = true
            });
            var tabUnidDelirium = CreateMockItem(new MockItemDef
            {
                Address = 0x7125, Name = "Delirium Precursor Tablet", FullName = "Delirium Precursor Tablet",
                Class = "TowerAugment", Rarity = Rarity.Magic, IsIdentified = false, IsValid = true
            });

            bool isTowerAugmentTablet = TabletManager.IsTablet(tabBreach3) && AutoIdentifyAndEquipTask.IsIgnoredNonGear(tabBreach3);
            var selected4 = TabletManager.SelectTabletsForRun(
                new[] { tabBreach8, tabBreach3, tabRitual, tabOverseer, tabExpedition, tabUnidDelirium },
                AtlasProgressionPhase.FortressRush,
                unlockedSlots: 4);
            var emptySlotsRes = TabletManager.SelectTabletsForRun(new[] { tabBreach3 }, AtlasProgressionPhase.FortressRush, 0);
            bool pickedFewestUsesBreach = usesStat == default || selected4.Contains(tabBreach3) && !selected4.Contains(tabBreach8);
            bool pickedOverseerFirst = selected4.Count == 4 && selected4[0] == tabOverseer && !selected4.Contains(tabUnidDelirium);
            bool passM5_3 = isTowerAugmentTablet && pickedOverseerFirst && pickedFewestUsesBreach && emptySlotsRes.Count == 0;
            if (passM5_3) s_passed++;
            Console.WriteLine($"[{(passM5_3 ? "PASS" : "FAIL")}] M5.3 TabletManager TowerAugment & 4-Slot Distinct Selection: IsTablet={isTowerAugmentTablet}, Count={selected4.Count}, OverseerFirst={pickedOverseerFirst}, FewestUses={pickedFewestUsesBreach}");

            // 4. AtlasProgressionService Node Scoring Hierarchy & Idempotent 2-Map Death Tier Step-Down
            s_total++;
            double scNexus = AtlasProgressionService.ScoreAtlasNodeAttributes(2, true, false, true, true, false, true, 0, false, 10.0);
            double scTower = AtlasProgressionService.ScoreAtlasNodeAttributes(0, false, true, false, false, false, false, 0, false, 10.0);
            double scBoss = AtlasProgressionService.ScoreAtlasNodeAttributes(0, false, false, true, true, false, false, 0, false, 10.0);
            double scIrradCorr = AtlasProgressionService.ScoreAtlasNodeAttributes(0, false, false, false, false, true, true, 0, false, 10.0);
            double scLeague = AtlasProgressionService.ScoreAtlasNodeAttributes(0, false, false, false, false, false, false, 1, false, 10.0);
            double scPlain = AtlasProgressionService.ScoreAtlasNodeAttributes(0, false, false, false, false, false, false, 0, false, 10.0);
            double scHideout = AtlasProgressionService.ScoreAtlasNodeAttributes(0, false, false, false, false, false, false, 0, true, 10.0);
            bool strictNodeOrder = scNexus > scTower && scTower > scBoss && scBoss > scIrradCorr &&
                                   scIrradCorr > scLeague && scLeague > scPlain && scPlain > scHideout;

            double scEzomyteCity = AtlasProgressionService.ScoreAtlasNodeAttributes(0, false, false, false, false, false, false, 0, false, 10.0, biome: DreamPoeBot.Loki.Elements.AtlasPanel2.BiomeEnum.EzomyteCity, phase: AtlasProgressionPhase.FullFarm);
            double scGrassFarm = AtlasProgressionService.ScoreAtlasNodeAttributes(0, false, false, false, false, false, false, 0, false, 10.0, biome: DreamPoeBot.Loki.Elements.AtlasPanel2.BiomeEnum.Grass, phase: AtlasProgressionPhase.FullFarm);
            double scForestFarm = AtlasProgressionService.ScoreAtlasNodeAttributes(0, false, false, false, false, false, false, 0, false, 10.0, biome: DreamPoeBot.Loki.Elements.AtlasPanel2.BiomeEnum.Forest, phase: AtlasProgressionPhase.FullFarm);
            double scDesertFarm = AtlasProgressionService.ScoreAtlasNodeAttributes(0, false, false, false, false, false, false, 0, false, 10.0, biome: DreamPoeBot.Loki.Elements.AtlasPanel2.BiomeEnum.Desert, phase: AtlasProgressionPhase.FullFarm);
            strictNodeOrder &= AtlasProgressionService.IsCityBiome(DreamPoeBot.Loki.Elements.AtlasPanel2.BiomeEnum.EzomyteCity) &&
                               !AtlasProgressionService.IsCityBiome(DreamPoeBot.Loki.Elements.AtlasPanel2.BiomeEnum.Grass) &&
                               AtlasProgressionService.IsCurrencyRichBiome(DreamPoeBot.Loki.Elements.AtlasPanel2.BiomeEnum.Swamp) &&
                               scEzomyteCity > scGrassFarm && scGrassFarm > scForestFarm && scForestFarm > scDesertFarm;

            AtlasProgressionService.ResetDeathTierStepDown();
            AtlasProgressionService.CurrentPhase = AtlasProgressionPhase.FortressRush;
            AtlasProgressionService.LastOpenedWaystoneTier = 4;
            AtlasProgressionService.ApplyDeathTierStepDown("TestDeath", 4);
            var (minStep1, maxStep1) = AtlasProgressionService.GetTargetTierRange();

            // Simulate entering Map #1 and calling NotifyActiveMapCompleted twice (OpenPortal + InteractWith) -> must decrement only once!
            MapDeviceTask.NotifyEnteredMapInstance();
            MapDeviceTask.NotifyActiveMapCompleted();
            MapDeviceTask.NotifyActiveMapCompleted();
            int remAfterMap1 = AtlasProgressionService.DeathTierStepDownMapsRemaining;

            // Simulate entering Map #2 and completing -> step-down cap lifts!
            MapDeviceTask.NotifyEnteredMapInstance();
            MapDeviceTask.NotifyActiveMapCompleted();
            int remAfterMap2 = AtlasProgressionService.DeathTierStepDownMapsRemaining;
            var (_, maxRestored) = AtlasProgressionService.GetTargetTierRange();

            // Boundary: T1 death clamps to T1 (never T0)
            AtlasProgressionService.ApplyDeathTierStepDown("BoundaryT1", 1);
            var (_, maxFloorT1) = AtlasProgressionService.GetTargetTierRange();
            AtlasProgressionService.ResetDeathTierStepDown();

            bool passM5_4 = strictNodeOrder && minStep1 == 1 && maxStep1 == 3 &&
                            remAfterMap1 == 1 && remAfterMap2 == 0 && maxRestored == 10 && maxFloorT1 == 1;
            if (passM5_4) s_passed++;
            Console.WriteLine($"[{(passM5_4 ? "PASS" : "FAIL")}] M5.4 Atlas Node Priority & 2-Map Step-Down: Order={strictNodeOrder}, T4->T{maxStep1}, AfterMap1(2xCall)={remAfterMap1}, Restored=T{maxRestored}, T1Floor=T{maxFloorT1}");

            // 5. Town Reforge Trigger & Atlas Passive Priority Scorer (Keystones Blocked)
            s_total++;
            var t2a = CreateMockItem(new MockItemDef { Address = 0x7130, Name = "Waystone (Tier 2)", Class = "Map", MapTier = 2, Rarity = Rarity.Normal, IsIdentified = true, IsValid = true });
            var t2b = CreateMockItem(new MockItemDef { Address = 0x7131, Name = "Waystone (Tier 2)", Class = "Map", MapTier = 2, Rarity = Rarity.Normal, IsIdentified = true, IsValid = true });
            var t2c = CreateMockItem(new MockItemDef { Address = 0x7132, Name = "Waystone (Tier 2)", Class = "Map", MapTier = 2, Rarity = Rarity.Normal, IsIdentified = true, IsValid = true });
            AtlasProgressionService.ApplyDeathTierStepDown("ReforgeTierUpTest", 4); // targetMaxTier = 3
            bool reforgeTierUp = TownVendorAndStashTask.ShouldRunEndgameBenchReforge(new[] { t2a, t2b, t2c }, out string reforgeReason);
            bool reforgeEmpty = TownVendorAndStashTask.ShouldRunEndgameBenchReforge(Array.Empty<Item>(), out _);
            bool reforgeNull = TownVendorAndStashTask.ShouldRunEndgameBenchReforge(null, out _);
            AtlasProgressionService.ResetDeathTierStepDown();

            double apKeystone = AutoAllocatePassivesTask.ScoreAtlasPassiveNode("Keystone", "atlas_keystone_1", new[] { "20% increased Waystones found" }, isKeystoneOrMastery: true);
            double apWaystone = AutoAllocatePassivesTask.ScoreAtlasPassiveNode("Waystone Sustain", "atlas_ws_1", new[] { "15% increased Waystones found in Areas", "10% chance for Waystones to be a tier higher" }, false);
            double apPackRare = AutoAllocatePassivesTask.ScoreAtlasPassiveNode("Deadly Evolution", "atlas_pack_1", new[] { "8% increased Pack Size", "15% increased number of Rare Monsters" }, false);
            double apTabletShrine = AutoAllocatePassivesTask.ScoreAtlasPassiveNode("Precursor Echo", "atlas_tab_1", new[] { "20% increased Precursor Tablets found", "Areas contain an additional Shrine" }, false);
            double apRarity = AutoAllocatePassivesTask.ScoreAtlasPassiveNode("Treasure", "atlas_rar_1", new[] { "10% increased Rarity of Items found" }, false);
            double apTravel = AutoAllocatePassivesTask.ScoreAtlasPassiveNode("Atlas Travel", "atlas_travel_1", Array.Empty<string>(), false);

            bool passM5_5 = reforgeTierUp && !string.IsNullOrEmpty(reforgeReason) && !reforgeEmpty && !reforgeNull &&
                            apKeystone < 0 && apWaystone > apPackRare && apPackRare > apTabletShrine &&
                            apTabletShrine > apRarity && apRarity > apTravel && apTravel > 0;
            if (passM5_5) s_passed++;
            Console.WriteLine($"[{(passM5_5 ? "PASS" : "FAIL")}] M5.5 3-to-1 Reforge Trigger & Atlas Passive Scorer: ReforgeTierUp={reforgeTierUp}, Keystone={apKeystone:F0}, WS({apWaystone:F0})>Pack({apPackRare:F0})>Tab({apTabletShrine:F0})>Rar({apRarity:F0})>Travel({apTravel:F0})");

            // 5b. Strategy-Driven 7-Tree Atlas Allocator Verification (Delirium identical starters, Geometric Stepping, Variants, Keystone Block)
            s_total++;
            string effDelirium = AutoAllocatePassivesTask.ResolveEffectiveAtlasStrategy("AutoFromFlags", prioritizeDelirium: true);
            string effDefault = AutoAllocatePassivesTask.ResolveEffectiveAtlasStrategy("AutoFromFlags", prioritizeDelirium: false);
            var deliriumStarters = new List<AutoAllocatePassivesTask.AtlasPassiveCandidateInput>
            {
                new() { NodeId = 61491, DatId = "AtlasDeliriumSmall7", Name = "Grand Mirror Chance", StatTexts = new[] { "+5% Grand Mirror Chance" }, CanBeAllocate = true },
                new() { NodeId = 56053, DatId = "AtlasDeliriumSmall5", Name = "Grand Mirror Chance", StatTexts = new[] { "+5% Grand Mirror Chance" }, CanBeAllocate = true },
                new() { NodeId = 55157, DatId = "AtlasDeliriumSmall6_", Name = "Grand Mirror Chance", StatTexts = new[] { "+5% Grand Mirror Chance" }, CanBeAllocate = true },
                new() { NodeId = 52982, DatId = "AtlasDeliriumSmall8", Name = "Grand Mirror Chance", StatTexts = new[] { "+5% Grand Mirror Chance" }, CanBeAllocate = true },
                new() { NodeId = 22753, DatId = "AtlasDeliriumSmall18", Name = "Grand Mirror Chance", StatTexts = new[] { "+5% Grand Mirror Chance" }, CanBeAllocate = true },
                new() { NodeId = 17779, DatId = "AtlasDeliriumSmall3", Name = "Grand Mirror Chance", StatTexts = new[] { "+5% Grand Mirror Chance" }, CanBeAllocate = true }
            };
            var pickDelirium = AutoAllocatePassivesTask.SelectNextAtlasPassiveCandidate(
                AutoAllocatePassivesTask.AtlasSubtreePool.Delirium, deliriumStarters, effDelirium, playerLevel: 76);

            var geoNodes = new List<AutoAllocatePassivesTask.AtlasPassiveCandidateInput>
            {
                new() { NodeId = 40809, DatId = "AtlasGenericNotable16", Name = "Constant Crossroads", StatTexts = new[] { "20% increased Quantity of Waystones found" }, CanBeAllocate = false, HasCoord = true, X = 100f, Y = 100f },
                new() { NodeId = 90001, DatId = "AtlasGenericSmall1", Name = "Small Travel Far", StatTexts = Array.Empty<string>(), CanBeAllocate = true, HasCoord = true, X = -200f, Y = -200f },
                new() { NodeId = 90002, DatId = "AtlasGenericSmall2", Name = "Small Travel Near", StatTexts = Array.Empty<string>(), CanBeAllocate = true, HasCoord = true, X = 90f, Y = 90f },
                new() { NodeId = 29149, DatId = "AtlasGenericKeystone1", Name = "Corrupted Infusion", StatTexts = new[] { "Corrupted Waystones are Corrupted an additional time" }, CanBeAllocate = true, HasCoord = true, X = 99f, Y = 99f }
            };
            var pickGeo = AutoAllocatePassivesTask.SelectNextAtlasPassiveCandidate(
                AutoAllocatePassivesTask.AtlasSubtreePool.Generic, geoNodes, effDefault, playerLevel: 76);

            var breachVariantNodes = new List<AutoAllocatePassivesTask.AtlasPassiveCandidateInput>
            {
                new() { NodeId = 57514, DatId = "AtlasBreachNotable6", Name = "Shape the Chains", StatTexts = new[] { "Breach Monster Bonus" }, CanBeAllocate = true, HasVariantsOrMastery = true }
            };
            var pickBreach = AutoAllocatePassivesTask.SelectNextAtlasPassiveCandidate(
                AutoAllocatePassivesTask.AtlasSubtreePool.Breach, breachVariantNodes, effDelirium, playerLevel: 76);

            var deliriumVariantNodes = new List<AutoAllocatePassivesTask.AtlasPassiveCandidateInput>
            {
                new() { NodeId = 21420, DatId = "AtlasDeliriumNotable10", Name = "Recurring Nightmares", StatTexts = new[] { "Adjust Fog Spread" }, CanBeAllocate = true, HasVariantsOrMastery = true }
            };
            var pickDeliriumVar = AutoAllocatePassivesTask.SelectNextAtlasPassiveCandidate(
                AutoAllocatePassivesTask.AtlasSubtreePool.Delirium, deliriumVariantNodes, effDelirium, playerLevel: 76);

            bool passM5_5b = effDelirium == "DeliriumSimulacrum" &&
                             effDefault == "WaystoneSustainAndDensity" &&
                             pickDelirium?.NodeId == 56053 &&
                             pickGeo?.NodeId == 90002 &&
                             pickBreach?.NodeId == 57514 && pickBreach.VariantMasteryId == 62701 &&
                             pickDeliriumVar?.NodeId == 21420 && pickDeliriumVar.VariantMasteryId == 14911 &&
                             AutoAllocatePassivesTask.IsBlockedAtlasPassive("Unstable Energies", "AtlasGenericKeystone2", 54674, Array.Empty<string>(), false) &&
                             AutoAllocatePassivesTask.ClassifyAtlasSubtree("AtlasIncursionNotable1", 63159) == AutoAllocatePassivesTask.AtlasSubtreePool.Temple;
            if (passM5_5b) s_passed++;
            Console.WriteLine($"[{(passM5_5b ? "PASS" : "FAIL")}] M5.5b 7-Tree Strategy Atlas Allocator: DeliriumStarter={pickDelirium?.NodeId}, GeoStep={pickGeo?.NodeId}, BreachVar={pickBreach?.VariantMasteryId}, DeliriumVar={pickDeliriumVar?.VariantMasteryId}");

            // 6. Elder Madox Unique Scorer & Campaign Collision / Duplicate Backtrack Cleanup Verification
            s_total++;
            var madoxHh = CreateMockItem(new MockItemDef
            {
                Address = 0x7140, Name = "Heavy Belt", FullName = "Headhunter", Class = "Belt",
                Rarity = Rarity.Unique, IsIdentified = true, IsValid = true
            });
            var madoxGhostwrithe = CreateMockItem(new MockItemDef
            {
                Address = 0x7141, Name = "Tattered Robe", FullName = "Ghostwrithe", Class = "Body Armour",
                Rarity = Rarity.Unique, IsIdentified = true, IsValid = true
            });
            var madoxBasic = CreateMockItem(new MockItemDef
            {
                Address = 0x7142, Name = "Rusted Sword", FullName = "Bramblejack", Class = "One Hand Sword",
                Rarity = Rarity.Unique, IsIdentified = true, IsValid = true
            });
            double scHh = NpcDialogTask.ScoreMadoxOrRewardUnique(madoxHh);
            double scGw = NpcDialogTask.ScoreMadoxOrRewardUnique(madoxGhostwrithe);
            double scBasic = NpcDialogTask.ScoreMadoxOrRewardUnique(madoxBasic);
            double scNull = NpcDialogTask.ScoreMadoxOrRewardUnique(null);

            string lootTaskCode = File.ReadAllText(Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.LootAndInteract.cs"));
            string explorerCode = ReadPartialSources(Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite", "ForbiddenRitesBot"), "Task.ZoneExplorer");
            int backtrackHeaderCount = Regex.Matches(
                lootTaskCode,
                @"var\s+eligibleBacktrackPois\s*=\s*_pendingBacktrackPois[\s\S]*?var\s+nextPoi\s*=\s*eligibleBacktrackPois\.FirstOrDefault\(\);",
                RegexOptions.Singleline).Count;
            bool explorerMapIsolated = explorerCode.Contains("bool isEndgameMap = LokiPoe.CurrentWorldArea?.IsMap == true;") &&
                                       explorerCode.Contains("bool isCemetery = !isEndgameMap &&") &&
                                       explorerCode.Contains("bool isRedVale = !isEndgameMap &&") &&
                                       explorerCode.Contains("bool hasDarknessBlocker = !isEndgameMap &&");

            bool passM5_6 = scNull < 0 && scHh > scGw && scGw > scBasic &&
                            backtrackHeaderCount == 1 && explorerMapIsolated;
            if (passM5_6) s_passed++;
            Console.WriteLine($"[{(passM5_6 ? "PASS" : "FAIL")}] M5.6 Elder Madox Scorer & Campaign Collision Guards: HH({scHh:F0})>GW({scGw:F0})>Basic({scBasic:F0}), BacktrackBlocks={backtrackHeaderCount}, ExplorerMapIsolated={explorerMapIsolated}");

            // 7. Sign-Aware Runtime Death Blacklist, Negative-Stat Waystone Scoring & activeLeagueQuest Tablet Priority
            s_total++;
            WaystoneManager.ClearRuntimeBlacklistedStats();
            int posBuffsRecorded = WaystoneManager.RecordFatalMapDeathMods(new Dictionary<StatTypeGGG, int>
            {
                { maxResStat, +2 },
                { lessRecovStat, +25 }
            });
            int negPenaltyRecorded = WaystoneManager.RecordFatalMapDeathMods(new Dictionary<StatTypeGGG, int>
            {
                { maxResStat, -12 }
            });
            var wsPositiveMaxRes = CreateMockItem(new MockItemDef
            {
                Address = 0x7150, Name = "Waystone (Tier 5)", Class = "Map", MapTier = 5,
                Rarity = Rarity.Rare, IsIdentified = true, IsValid = true,
                Stats = new Dictionary<StatTypeGGG, int> { { maxResStat, +3 } }
            });
            bool negMaxResBlocked = WaystoneManager.HasLethalModifier(wsLethalMaxRes);
            bool posMaxResAllowed = !WaystoneManager.HasLethalModifier(wsPositiveMaxRes);
            WaystoneManager.ClearRuntimeBlacklistedStats();

            double negWsScore = Poe2LootTriageEngine.EvaluateWaystoneScore(wsLethalMaxRes, out bool negWsBrick);
            int negWsTier = WaystoneManager.GetWaystoneTier(wsLethalMaxRes);
            var breachQuestTabs = TabletManager.SelectTabletsForRun(
                new[] { tabRitual, tabOverseer, tabBreach3 },
                AtlasProgressionPhase.FortressRush,
                unlockedSlots: 2,
                activeLeagueQuest: "Breach");
            bool breachQuestFirst = breachQuestTabs.Count == 2 && breachQuestTabs[0] == tabBreach3 && breachQuestTabs[1] == tabOverseer;

            bool passM5_7 = posBuffsRecorded == 0 && negPenaltyRecorded == 1 && negMaxResBlocked && posMaxResAllowed &&
                            negWsBrick && negWsTier == 5 && negWsScore < 0 && breachQuestFirst;
            if (passM5_7) s_passed++;
            Console.WriteLine($"[{(passM5_7 ? "PASS" : "FAIL")}] M5.7 Sign-Aware Blacklist, Negative Waystone Brick & League Quest Tablet Priority: PosRec={posBuffsRecorded}, NegRec={negPenaltyRecorded}, PosAllowed={posMaxResAllowed}, NegScore={negWsScore:F0}(Brick={negWsBrick}), BreachFirst={breachQuestFirst}");

            // 8. Sustain Pass Reset Across Maps, Protected 3-to-1 Reforge Trio & Multi-Tab Madox / PasDict Guards
            s_total++;
            TownVendorAndStashTask.ResetEndgameSustainPasses();
            bool sp1 = TownVendorAndStashTask.RequestEndgameSustainPass("Test1", 0xCAFEu);
            // Simulate TownVendorAndStashTask consuming pass #1 then MapDeviceTask requesting pass #2
            var pendingField = typeof(TownVendorAndStashTask).GetField("_pendingEndgameSustainRequest", BindingFlags.NonPublic | BindingFlags.Static);
            pendingField?.SetValue(null, false);
            bool sp2 = TownVendorAndStashTask.RequestEndgameSustainPass("Test2", 0xCAFEu);
            pendingField?.SetValue(null, false);
            bool sp3Blocked = !TownVendorAndStashTask.RequestEndgameSustainPass("Test3", 0xCAFEu);
            // Entering a map resets sustain passes even when returning to the same persistent Refuge/Hideout AreaHash!
            MapDeviceTask.NotifyEnteredMapInstance();
            bool spAfterMap = TownVendorAndStashTask.RequestEndgameSustainPass("AfterMap", 0xCAFEu);
            TownVendorAndStashTask.ResetEndgameSustainPasses();

            AtlasProgressionService.ApplyDeathTierStepDown("SafeReforgeTest", 3); // targetMaxTier = 2
            var t2RunA = CreateMockItem(new MockItemDef { Address = 0x7160, Name = "Waystone (Tier 2)", Class = "Map", MapTier = 2, Rarity = Rarity.Magic, IsIdentified = true, IsValid = true });
            var t2RunB = CreateMockItem(new MockItemDef { Address = 0x7161, Name = "Waystone (Tier 2)", Class = "Map", MapTier = 2, Rarity = Rarity.Magic, IsIdentified = true, IsValid = true });
            var t2RunC = CreateMockItem(new MockItemDef { Address = 0x7162, Name = "Waystone (Tier 2)", Class = "Map", MapTier = 2, Rarity = Rarity.Magic, IsIdentified = true, IsValid = true });
            var t1RunA = CreateMockItem(new MockItemDef { Address = 0x7163, Name = "Waystone (Tier 1)", Class = "Map", MapTier = 1, Rarity = Rarity.Normal, IsIdentified = true, IsValid = true });
            var t1RunB = CreateMockItem(new MockItemDef { Address = 0x7164, Name = "Waystone (Tier 1)", Class = "Map", MapTier = 1, Rarity = Rarity.Normal, IsIdentified = true, IsValid = true });
            var t1RunC = CreateMockItem(new MockItemDef { Address = 0x7165, Name = "Waystone (Tier 1)", Class = "Map", MapTier = 1, Rarity = Rarity.Normal, IsIdentified = true, IsValid = true });

            bool targetRunnableProtected = Poe2CraftingAndTownLogistics.MatchSafeWaystoneReforgeTrio(new[] { t2RunA, t2RunB, t2RunC }, 2) == null;
            var tierUpTrio = Poe2CraftingAndTownLogistics.MatchSafeWaystoneReforgeTrio(new[] { t1RunA, t1RunB, t1RunC }, 1);
            var protectedList = TownVendorAndStashTask.GetProtectedReforgeIngredients(new[] { t1RunA, t1RunB, t1RunC });
            AtlasProgressionService.ResetDeathTierStepDown();

            string stashTaskCode = ReadPartialSources(Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite", "ForbiddenRitesBot"), "Task.TownVendorAndStash");
            string passiveTaskCode = File.ReadAllText(Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.AutoAllocatePassives.cs"));
            bool choresAwaitAllPhases = stashTaskCode.Contains("if (_identifiedAtHoodedOneThisVisit && _stashedThisVisit && _reforgedEndgameThisVisit && _vendoredThisVisit)");
            bool madoxRestoresTab = lootTaskCode.Contains("tabCtrl.SwitchToTabMouse(bestTabIdx)");
            bool pasDictWired = passiveTaskCode.Contains("AtlasSkillPanel?.PasDict");

            bool passM5_8 = sp1 && sp2 && sp3Blocked && spAfterMap &&
                            targetRunnableProtected && tierUpTrio != null && tierUpTrio.Count == 3 &&
                            protectedList.Count == 3 && choresAwaitAllPhases && madoxRestoresTab && pasDictWired;
            if (passM5_8) s_passed++;
            Console.WriteLine($"[{(passM5_8 ? "PASS" : "FAIL")}] M5.8 Sustain Reset, Safe Reforge Trio & Madox/PasDict Wiring: SustainReset={spAfterMap}, ProtectTargetWs={targetRunnableProtected}, TierUpTrio={tierUpTrio?.Count ?? 0}, ChoresGate={choresAwaitAllPhases}, MadoxTab={madoxRestoresTab}, PasDict={pasDictWired}");

            TestExpeditionRuneshapeProximityGate();
            TestExplorationEfficiencyFixes();
        }

        static void TestExpeditionRuneshapeProximityGate()
        {
            Console.WriteLine("\n--- TEST SUITE 15: Expedition -> Runeshape Proximity Gate (250f) ---");
            string lootTaskCode = File.ReadAllText(Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.LootAndInteract.cs"));
            string explorerCode = ReadPartialSources(Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite", "ForbiddenRitesBot"), "Task.ZoneExplorer");

            // 9. Expedition -> Runeshape Proximity Gate (250f), Detonator Navigation Target, Wave Clear & Failure Safety
            s_total++;
            var detPos = new Vector2i(1000, 1000);
            var nearRemPos = new Vector2i(1180, 1000);       // 180f <= 250f
            var standaloneRemPos = new Vector2i(1350, 1000); // 350f > 250f
            var farPlayerPos = new Vector2i(1400, 1000);     // 400f > 250f
            var nearPlayerPos = new Vector2i(1240, 1000);    // 240f <= 250f

            var activeEnc = new[]
            {
                new ExpeditionRuneshapeTask.ClassicEncounterGateInfo(
                    index: 0,
                    detonatorPos: detPos,
                    chainStartPos: detPos,
                    canPlaceExplosives: true,
                    placedExplosivesCount: 0,
                    isMarkedCompletedOrFailed: false,
                    isFailedZeroPlaced: false)
            };

            // (a) Runeshape <= 250f from un-detonated Classic Expedition -> locked + returns detPos
            bool gateBlockedByRemnant = ExpeditionRuneshapeTask.EvaluateRuneshapeExpeditionGate(
                nearRemPos, farPlayerPos, activeEnc, Array.Empty<ExpeditionRuneshapeTask.DetonatorObjectGateInfo>(),
                Array.Empty<Vector2i>(), waveActive: false, waveCenter: Vector2i.Zero, out var outDet1) && outDet1 == detPos;

            // (b) Player <= 250f from un-detonated Classic Expedition -> locked + returns detPos
            bool gateBlockedByPlayer = ExpeditionRuneshapeTask.EvaluateRuneshapeExpeditionGate(
                standaloneRemPos, nearPlayerPos, activeEnc, Array.Empty<ExpeditionRuneshapeTask.DetonatorObjectGateInfo>(),
                Array.Empty<Vector2i>(), waveActive: false, waveCenter: Vector2i.Zero, out var outDet2) && outDet2 == detPos;

            // (c) Unactivated targetable Detonator object even with empty snapshot encounters -> locked + returns detPos
            var unactivatedDetObj = new[] { new ExpeditionRuneshapeTask.DetonatorObjectGateInfo(detPos, isTargetableAndUnactivated: true) };
            bool gateBlockedByDetObj = ExpeditionRuneshapeTask.EvaluateRuneshapeExpeditionGate(
                nearRemPos, farPlayerPos, Array.Empty<ExpeditionRuneshapeTask.ClassicEncounterGateInfo>(), unactivatedDetObj,
                Array.Empty<Vector2i>(), waveActive: false, waveCenter: Vector2i.Zero, out var outDet3) && outDet3 == detPos;

            // (d) Standalone Runeshape > 250f (and player > 250f) -> unlocked
            bool standaloneAllowed = !ExpeditionRuneshapeTask.EvaluateRuneshapeExpeditionGate(
                standaloneRemPos, farPlayerPos, activeEnc, unactivatedDetObj,
                Array.Empty<Vector2i>(), waveActive: false, waveCenter: Vector2i.Zero, out var outDet4) && outDet4 == Vector2i.Zero;

            // (e) Active post-detonation wave -> locked with Vector2i.Zero (wait for wave clear, don't re-click detonator)
            var completedEnc = new[]
            {
                new ExpeditionRuneshapeTask.ClassicEncounterGateInfo(
                    index: 0,
                    detonatorPos: detPos,
                    chainStartPos: detPos,
                    canPlaceExplosives: false,
                    placedExplosivesCount: 0,
                    isMarkedCompletedOrFailed: true,
                    isFailedZeroPlaced: false)
            };
            var activatedDetObj = new[] { new ExpeditionRuneshapeTask.DetonatorObjectGateInfo(detPos, isTargetableAndUnactivated: false) };
            bool waveLocksRuneshape = ExpeditionRuneshapeTask.EvaluateRuneshapeExpeditionGate(
                nearRemPos, nearPlayerPos, completedEnc, activatedDetObj,
                Array.Empty<Vector2i>(), waveActive: true, waveCenter: detPos, out var outDet5) && outDet5 == Vector2i.Zero;

            // (f) Post-detonation wave cleared -> unlocked!
            bool clearedUnlocksRuneshape = !ExpeditionRuneshapeTask.EvaluateRuneshapeExpeditionGate(
                nearRemPos, nearPlayerPos, completedEnc, activatedDetObj,
                Array.Empty<Vector2i>(), waveActive: false, waveCenter: Vector2i.Zero, out _);

            // (g) Failed Phase 1 (0 placed) keeps nearby <= 250f Runeshape locked (with Vector2i.Zero) while standalone > 250f remains unlocked even if player is near failed site!
            var failedEnc = new[]
            {
                new ExpeditionRuneshapeTask.ClassicEncounterGateInfo(
                    index: 0,
                    detonatorPos: detPos,
                    chainStartPos: detPos,
                    canPlaceExplosives: true,
                    placedExplosivesCount: 0,
                    isMarkedCompletedOrFailed: true,
                    isFailedZeroPlaced: true)
            };
            bool failedLocksNear = ExpeditionRuneshapeTask.EvaluateRuneshapeExpeditionGate(
                nearRemPos, nearPlayerPos, failedEnc, unactivatedDetObj,
                new[] { detPos }, waveActive: false, waveCenter: Vector2i.Zero, out var outDet6) && outDet6 == Vector2i.Zero;
            bool failedAllowsStandalone = !ExpeditionRuneshapeTask.EvaluateRuneshapeExpeditionGate(
                standaloneRemPos, nearPlayerPos, failedEnc, Array.Empty<ExpeditionRuneshapeTask.DetonatorObjectGateInfo>(),
                new[] { detPos }, waveActive: false, waveCenter: Vector2i.Zero, out _);

            // (h) All explosives placed (CanPlaceExplosives == false, PlacedExplosivesCount > 0) -> still locked + returns detPos!
            var placedPendingDetEnc = new[]
            {
                new ExpeditionRuneshapeTask.ClassicEncounterGateInfo(
                    index: 0,
                    detonatorPos: detPos,
                    chainStartPos: new Vector2i(1040, 1000),
                    canPlaceExplosives: false,
                    placedExplosivesCount: 3,
                    isMarkedCompletedOrFailed: false,
                    isFailedZeroPlaced: false)
            };
            bool placedPendingLocks = ExpeditionRuneshapeTask.EvaluateRuneshapeExpeditionGate(
                nearRemPos, farPlayerPos, placedPendingDetEnc, Array.Empty<ExpeditionRuneshapeTask.DetonatorObjectGateInfo>(),
                Array.Empty<Vector2i>(), waveActive: false, waveCenter: Vector2i.Zero, out var outDet7) && outDet7 == detPos;

            // (i) Async detonation transition detector (race fix when server clears PlacedExplosives after interact wait)
            var postDetSnapshotEnc = new[]
            {
                new ExpeditionRuneshapeTask.ClassicEncounterGateInfo(
                    index: 0,
                    detonatorPos: detPos,
                    chainStartPos: detPos,
                    canPlaceExplosives: false,
                    placedExplosivesCount: 0,
                    isMarkedCompletedOrFailed: false,
                    isFailedZeroPlaced: false),
                new ExpeditionRuneshapeTask.ClassicEncounterGateInfo(
                    index: 1,
                    detonatorPos: new Vector2i(2000, 2000),
                    chainStartPos: new Vector2i(2000, 2000),
                    canPlaceExplosives: false,
                    placedExplosivesCount: 0,
                    isMarkedCompletedOrFailed: false,
                    isFailedZeroPlaced: false)
            };
            var armedMap = new Dictionary<int, Vector2i> { [0] = detPos };
            var completedSet = new HashSet<int>();
            var newlyDet = ExpeditionRuneshapeTask.DetectNewlyDetonatedEncounters(postDetSnapshotEnc, armedMap, completedSet);
            bool syncDetectsTransition = newlyDet.Count == 1 && newlyDet[0].Index == 0;
            completedSet.Add(0);
            var newlyDetAfter = ExpeditionRuneshapeTask.DetectNewlyDetonatedEncounters(postDetSnapshotEnc, armedMap, completedSet);
            bool syncSkipsCompleted = newlyDetAfter.Count == 0;

            // (j) ShouldDetonatePhase1: do NOT prematurely detonate mid-chain just because UI temporarily dropped, unless wait timed out or no explosives remain!
            bool noPrematureDetonate = !ExpeditionRuneshapeTask.ShouldDetonatePhase1(
                canPlaceExplosives: true, explosivesRemaining: 3, placedCount: 1,
                placementWaitTimedOut: false, triedAndNoCandidates: false, failCount: 0);
            bool detonateWhenOut = ExpeditionRuneshapeTask.ShouldDetonatePhase1(
                canPlaceExplosives: false, explosivesRemaining: 0, placedCount: 5,
                placementWaitTimedOut: false, triedAndNoCandidates: false, failCount: 0);
            bool detonateOnTimeout = ExpeditionRuneshapeTask.ShouldDetonatePhase1(
                canPlaceExplosives: true, explosivesRemaining: 3, placedCount: 2,
                placementWaitTimedOut: true, triedAndNoCandidates: false, failCount: 0);
            bool neverDetonateZero = !ExpeditionRuneshapeTask.ShouldDetonatePhase1(
                canPlaceExplosives: false, explosivesRemaining: 0, placedCount: 0,
                placementWaitTimedOut: true, triedAndNoCandidates: true, failCount: 6);

            // (k) MechanicTracker arrival completion guard: active/un-targetable Runeshape must NOT be marked Completed=true on arrival while still valid/unfinished
            bool runeshapeActiveWaveHold = !LootAndInteractTask.ShouldMarkMechanicArrivalCompleted(
                kind: "Runeshape", hasValidLiveObj: true, isDeliriumInteracted: false, isTargetable: false, isMechanicCompleted: false);
            bool exp2ActiveWaveHold = !LootAndInteractTask.ShouldMarkMechanicArrivalCompleted(
                kind: "Expedition2", hasValidLiveObj: true, isDeliriumInteracted: false, isTargetable: false, isMechanicCompleted: false);
            bool runeshapeDespawnedCompletes = LootAndInteractTask.ShouldMarkMechanicArrivalCompleted(
                kind: "Runeshape", hasValidLiveObj: false, isDeliriumInteracted: false, isTargetable: false, isMechanicCompleted: false);
            bool runeshapeCompletedFlagCompletes = LootAndInteractTask.ShouldMarkMechanicArrivalCompleted(
                kind: "Runeshape", hasValidLiveObj: true, isDeliriumInteracted: false, isTargetable: false, isMechanicCompleted: true);

            string expTaskCode = File.ReadAllText(Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.ExpeditionRuneshape.cs"));
            bool sharedGateEnforced = expTaskCode.Contains("IsRuneshapeBlockedByExpedition(") &&
                                      lootTaskCode.Contains("ExpeditionRuneshapeTask.IsRuneshapeBlockedByExpedition(") &&
                                      lootTaskCode.Contains("ExpeditionRuneshapeTask.IsClassicPostDetonationWaveActive(") &&
                                      lootTaskCode.Contains("ShouldMarkMechanicArrivalCompleted(") &&
                                      explorerCode.Contains("ExpeditionRuneshapeTask.IsRuneshapeBlockedByExpedition(") &&
                                      explorerCode.Contains("ExpeditionRuneshapeTask.IsClassicPostDetonationWaveActive(") &&
                                      expTaskCode.Contains("ClassicWaveMinSettleMs = 8000") &&
                                      expTaskCode.Contains("ClassicWaveHostileClearRadius = 150f") &&
                                      expTaskCode.Contains("ClassicWaveMaxTimeoutMs = 35000");

            bool passM5_9 = gateBlockedByRemnant && gateBlockedByPlayer && gateBlockedByDetObj && standaloneAllowed &&
                            waveLocksRuneshape && clearedUnlocksRuneshape && failedLocksNear && failedAllowsStandalone &&
                            placedPendingLocks && syncDetectsTransition && syncSkipsCompleted &&
                            noPrematureDetonate && detonateWhenOut && detonateOnTimeout && neverDetonateZero &&
                            runeshapeActiveWaveHold && exp2ActiveWaveHold && runeshapeDespawnedCompletes && runeshapeCompletedFlagCompletes &&
                            sharedGateEnforced;
            if (passM5_9) s_passed++;
            Console.WriteLine($"[{(passM5_9 ? "PASS" : "FAIL")}] M5.9 Expedition -> Runeshape Proximity Gate: Rem={gateBlockedByRemnant}, Player={gateBlockedByPlayer}, DetObj={gateBlockedByDetObj}, Standalone={standaloneAllowed}, WaveLock={waveLocksRuneshape}, ClearUnlock={clearedUnlocksRuneshape}, FailLock={failedLocksNear}, FailStandalone={failedAllowsStandalone}, PlacedPending={placedPendingLocks}, SyncDet={syncDetectsTransition}/{syncSkipsCompleted}, DetPhase1={noPrematureDetonate}/{detonateWhenOut}/{detonateOnTimeout}/{neverDetonateZero}, ArrivalHold={runeshapeActiveWaveHold}/{exp2ActiveWaveHold}/{runeshapeDespawnedCompletes}/{runeshapeCompletedFlagCompletes}, Wiring={sharedGateEnforced}");
        }

        static void TestExplorationEfficiencyFixes()
        {
            Console.WriteLine("\n--- TEST SUITE 16: Exploration Efficiency Fixes (Checkpoint Cooldown, Anti-PingPong, Sprint Hysteresis, TownQuest/MapDevice Priority) ---");

            string explorerCode = ReadPartialSources(Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite", "ForbiddenRitesBot"), "Task.ZoneExplorer");
            string lootCode = File.ReadAllText(Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.LootAndInteract.cs"));
            string moverCode = File.ReadAllText(Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite", "ForbiddenRitesMover", "ForbiddenRitesMover.cs"));
            string townQuestCode = ReadPartialSources(Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite", "ForbiddenRitesBot"), "Task.TownQuest");
            string npcDialogCode = File.ReadAllText(Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.NpcDialog.cs"));
            string mapDeviceCode = File.ReadAllText(Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite", "ForbiddenRitesBot", "MapDeviceTask.cs"));

            // 1. CheckPointUi No-Warp Per-Checkpoint Cooldown
            s_total++;
            ZoneExplorerTask.ClearCheckpointNoWarpCooldownsForTests();
            uint testAreaHash = 0x6B451CADu;
            var cpPos = new Vector2i(1404, 1241);
            var playerAtCp = new Vector2i(1391, 1239);
            var westTarget = new Vector2i(976, 1100);
            var farNewTarget = new Vector2i(2000, 2000);

            ZoneExplorerTask.RecordCheckpointNoWarpCooldown(testAreaHash, 55, cpPos, Vector2i.Zero, playerAtCp, nowMsOverride: 1000L);
            bool suppressImmediate046s = ZoneExplorerTask.ShouldSuppressCheckpointReopen(testAreaHash, 55, cpPos, westTarget, playerAtCp, nowMsOverride: 1460L);
            ZoneExplorerTask.RecordCheckpointNoWarpCooldown(testAreaHash, 55, cpPos, westTarget, playerAtCp, nowMsOverride: 2000L);
            bool suppressAt8sSame = ZoneExplorerTask.ShouldSuppressCheckpointReopen(testAreaHash, 55, cpPos, westTarget, playerAtCp, nowMsOverride: 10000L);
            bool suppressAt12sSame = ZoneExplorerTask.ShouldSuppressCheckpointReopen(testAreaHash, 55, cpPos, westTarget, playerAtCp, nowMsOverride: 14000L);
            bool allowAt12sTargetShift = !ZoneExplorerTask.ShouldSuppressCheckpointReopen(testAreaHash, 55, cpPos, farNewTarget, playerAtCp, nowMsOverride: 14000L);
            bool allowAt12sPlayerMoved = !ZoneExplorerTask.ShouldSuppressCheckpointReopen(testAreaHash, 55, cpPos, westTarget, new Vector2i(1150, 1239), nowMsOverride: 14000L);
            // Re-recording no-warp for farNewTarget at 14000ms must immediately suppress farNewTarget 0.46s later (never match older record)
            ZoneExplorerTask.RecordCheckpointNoWarpCooldown(testAreaHash, 0, new Vector2i(1430, 1241), farNewTarget, playerAtCp, nowMsOverride: 14000L);
            bool suppressShiftedTarget046s = ZoneExplorerTask.ShouldSuppressCheckpointReopen(testAreaHash, 55, cpPos, farNewTarget, playerAtCp, nowMsOverride: 14460L);
            bool allowAfter25sExpiry = !ZoneExplorerTask.ShouldSuppressCheckpointReopen(testAreaHash, 55, cpPos, westTarget, playerAtCp, nowMsOverride: 40000L);
            bool allowOtherAreaSameCpId = !ZoneExplorerTask.ShouldSuppressCheckpointReopen(0x99249F4u, 55, cpPos, westTarget, playerAtCp, nowMsOverride: 3000L);
            bool cpWiring = explorerCode.Contains("RecordCheckpointNoWarpCooldown(") &&
                            explorerCode.Contains("ShouldSuppressCheckpointReopen(") &&
                            explorerCode.Contains("ExilePather.PathDistance(myPos, w) <= maxNearbyCpSearch + 25f") &&
                            lootCode.Contains("ZoneExplorerTask.RecordActivatedCheckpoint(currentHash, interactiveObj.Position);");
            ZoneExplorerTask.ClearCheckpointNoWarpCooldownsForTests();

            bool passCp = suppressImmediate046s && suppressAt8sSame && suppressAt12sSame &&
                          allowAt12sTargetShift && suppressShiftedTarget046s && allowAt12sPlayerMoved && allowAfter25sExpiry &&
                          allowOtherAreaSameCpId && cpWiring;
            if (passCp) s_passed++;
            Console.WriteLine($"[{(passCp ? "PASS" : "FAIL")}] E1 CheckPointUi No-Warp Cooldown: Imm046s={suppressImmediate046s}, Hard10s={suppressAt8sSame}, Same25s={suppressAt12sSame}, ShiftAllow={allowAt12sTargetShift}, ShiftReopenSupp={suppressShiftedTarget046s}, MovedAllow={allowAt12sPlayerMoved}, Expire={allowAfter25sExpiry}, CrossAreaId={allowOtherAreaSameCpId}, Wiring={cpWiring}");

            // 2. ZoneExplorerTask Contiguous Frontier Sweeps, Micro-Waypoint Pruning & Anti-PingPong Hysteresis
            s_total++;
            var tourStart = new Vector2i(1000, 1000);
            var mixedBranchCandidates = new List<Vector2i>
            {
                new Vector2i(920, 1000),   // West (opposite!)
                new Vector2i(1080, 1000),  // East 1
                new Vector2i(840, 1000),   // West 2 (opposite!)
                new Vector2i(1160, 1000),  // East 2
                new Vector2i(1240, 1000),  // East 3
                new Vector2i(1320, 1000),  // East 4
            };
            var orderedTour = ZoneExplorerTask.OrderFrontierTourWithMomentum(
                tourStart,
                new Vector2i(700, 1000),
                Vector2i.Zero,
                new Vector2i(1, 0),
                mixedBranchCandidates,
                isFarmZone: false);
            bool sweepsEastBranchFirst = orderedTour.Count == 6 &&
                                         orderedTour[0] == new Vector2i(1080, 1000) &&
                                         orderedTour[1] == new Vector2i(1160, 1000) &&
                                         orderedTour[2] == new Vector2i(1240, 1000) &&
                                         orderedTour[3] == new Vector2i(1320, 1000);

            var microChain = new List<Vector2i>
            {
                new Vector2i(1065, 1000),
                new Vector2i(1130, 1000),
                new Vector2i(1195, 1000),
                new Vector2i(1260, 1070), // corner turn
                new Vector2i(1260, 1150),
            };
            var prunedOpen = ZoneExplorerTask.PruneMicroWaypoints(
                tourStart, microChain, protectedLandmarks: null,
                minStepDist: 110f, maxMergedSpan: 210f, minCollinearCos: 0.82f,
                canRaycast: (_, _) => true);
            bool prunesCollinearMicroHops = prunedOpen.Count < microChain.Count &&
                                            prunedOpen.Contains(new Vector2i(1260, 1070)) &&
                                            prunedOpen[^1] == new Vector2i(1260, 1150);

            var protectedSet = new HashSet<Vector2i> { new Vector2i(1065, 1000) };
            var prunedProtected = ZoneExplorerTask.PruneMicroWaypoints(
                tourStart, microChain, protectedLandmarks: protectedSet,
                minStepDist: 110f, maxMergedSpan: 210f, minCollinearCos: 0.82f,
                canRaycast: (_, _) => true);
            bool keepsProtectedLandmark = prunedProtected.Contains(new Vector2i(1065, 1000));

            var prunedBlockedWall = ZoneExplorerTask.PruneMicroWaypoints(
                tourStart, microChain, protectedLandmarks: null,
                minStepDist: 110f, maxMergedSpan: 210f, minCollinearCos: 0.82f,
                canRaycast: (_, _) => false);
            bool respectsWallRaycast = prunedBlockedWall.Count == microChain.Count;

            var activeBranchWps = new List<Vector2i>
            {
                new Vector2i(1180, 1000), // East committed target (180f away)
                new Vector2i(940, 1000),  // West opposite target (60f away)
            };
            int committedIdx = ZoneExplorerTask.SelectNextWaypointIndexWithHysteresis(
                tourStart, activeBranchWps, currentIndex: 0, activeSweepDir: new Vector2i(1, 0),
                branchSwitchThreshold: 220f, forceReselect: false);
            int reselectForwardIdx = ZoneExplorerTask.SelectNextWaypointIndexWithHysteresis(
                tourStart,
                new List<Vector2i> { new Vector2i(910, 1000), new Vector2i(1150, 1000) },
                currentIndex: 0,
                activeSweepDir: new Vector2i(1, 0),
                branchSwitchThreshold: 220f,
                forceReselect: true);
            int distantIncumbentIdx = ZoneExplorerTask.SelectNextWaypointIndexWithHysteresis(
                tourStart,
                new List<Vector2i> { new Vector2i(1320, 1000), new Vector2i(1000, 1290) },
                currentIndex: 0,
                activeSweepDir: Vector2i.Zero,
                branchSwitchThreshold: 220f,
                forceReselect: false);
            var shiftTestWps = new List<Vector2i>
            {
                new Vector2i(900, 1000),   // 0: earlier visited waypoint to prune
                new Vector2i(1100, 1000),  // 1: other unvisited waypoint
                new Vector2i(1180, 1000),  // 2: active incumbent target!
                new Vector2i(1260, 1000),  // 3: next east waypoint
            };
            int preservedAfterEarlierPrune = ZoneExplorerTask.PruneAndPreserveWaypointIndex(
                tourStart,
                shiftTestWps,
                currentIndex: 2,
                activeSweepDir: new Vector2i(1, 0),
                shouldPrune: w => w.X == 900);
            bool preservesIndexOnEarlierPrune = preservedAfterEarlierPrune == 1 &&
                                                shiftTestWps[preservedAfterEarlierPrune] == new Vector2i(1180, 1000);
            int reselectAfterIncumbentPrune = ZoneExplorerTask.PruneAndPreserveWaypointIndex(
                tourStart,
                new List<Vector2i> { new Vector2i(910, 1000), new Vector2i(1150, 1000), new Vector2i(1260, 1000) },
                currentIndex: 1,
                activeSweepDir: new Vector2i(1, 0),
                shouldPrune: w => w.X == 1150);
            bool reselectsForwardOnIncumbentPrune = reselectAfterIncumbentPrune == 1;

            // Timeout / MoveTowards==false removal must reselect with hysteresis rather than shifting into an opposite-branch slot or wrapping to 0
            var shiftRemoveWps = new List<Vector2i>
            {
                new Vector2i(910, 1000),  // 0: West opposite branch
                new Vector2i(1150, 1000), // 1: Failed East target being removed
                new Vector2i(900, 1000),  // 2: West opposite branch (would shift into index 1!)
                new Vector2i(1260, 1000), // 3: Forward East continuation
            };
            int afterMidRemoveIdx = ZoneExplorerTask.RemoveAtAndReselectWaypointIndex(
                tourStart,
                shiftRemoveWps,
                removeIndex: 1,
                activeSweepDir: new Vector2i(1, 0));
            bool midRemoveReselectsForward = shiftRemoveWps.Count == 3 &&
                                             afterMidRemoveIdx == 2 &&
                                             shiftRemoveWps[afterMidRemoveIdx] == new Vector2i(1260, 1000);

            var tailRemoveWps = new List<Vector2i>
            {
                new Vector2i(910, 1000),  // 0: West opposite branch (would wrap to 0!)
                new Vector2i(1260, 1000), // 1: Forward East continuation
                new Vector2i(1150, 1000), // 2: Failed East target at tail
            };
            int afterTailRemoveIdx = ZoneExplorerTask.RemoveAtAndReselectWaypointIndex(
                tourStart,
                tailRemoveWps,
                removeIndex: 2,
                activeSweepDir: new Vector2i(1, 0));
            bool tailRemoveReselectsForward = tailRemoveWps.Count == 2 &&
                                              afterTailRemoveIdx == 1 &&
                                              tailRemoveWps[afterTailRemoveIdx] == new Vector2i(1260, 1000);

            bool noBlindIndexResetOnRemove = !explorerCode.Contains("if (_currentWaypointIndex >= _waypoints.Count) _currentWaypointIndex = 0;") &&
                                             !explorerCode.Contains("if (_currentWaypointIndex >= _waypoints.Count)\r\n                    _currentWaypointIndex = 0;") &&
                                             !explorerCode.Contains("if (_currentWaypointIndex >= _waypoints.Count)\n                    _currentWaypointIndex = 0;") &&
                                             !explorerCode.Contains("if (_currentWaypointIndex >= _waypoints.Count)\r\n                        _currentWaypointIndex = 0;") &&
                                             !explorerCode.Contains("if (_currentWaypointIndex >= _waypoints.Count)\n                        _currentWaypointIndex = 0;") &&
                                             explorerCode.Contains("RemoveAtAndReselectWaypointIndex(");

            bool savannahCheckpointFixed = !explorerCode.Contains(".OrderByDescending(w => myPos.Distance(w))") &&
                                           explorerCode.Contains("OrderFrontierTourWithMomentum(") &&
                                           explorerCode.Contains("PruneMicroWaypoints(") &&
                                           explorerCode.Contains("SelectNextWaypointIndexWithHysteresis(") &&
                                           explorerCode.Contains("PruneAndPreserveWaypointIndex(") &&
                                           noBlindIndexResetOnRemove &&
                                           !explorerCode.Contains("_waypoints.RemoveAll(w => myPos.Distance(w) <= 36") &&
                                           !explorerCode.Contains(".OrderBy(p => p.Distance(origin))\r\n                    .Take(16)") &&
                                           !explorerCode.Contains(".OrderBy(p => p.Distance(origin)).Take(16)");

            bool passExplorer = sweepsEastBranchFirst && prunesCollinearMicroHops && keepsProtectedLandmark &&
                                respectsWallRaycast && committedIdx == 0 && reselectForwardIdx == 1 &&
                                distantIncumbentIdx == 0 && preservesIndexOnEarlierPrune &&
                                reselectsForwardOnIncumbentPrune && midRemoveReselectsForward &&
                                tailRemoveReselectsForward && savannahCheckpointFixed;
            if (passExplorer) s_passed++;
            Console.WriteLine($"[{(passExplorer ? "PASS" : "FAIL")}] E2 ZoneExplorer Frontier Sweep & Hysteresis: EastFirst={sweepsEastBranchFirst}, PruneMicro={prunesCollinearMicroHops}, KeepProt={keepsProtectedLandmark}, WallSafe={respectsWallRaycast}, Commit={committedIdx == 0}, ForwardReselect={reselectForwardIdx == 1}, DistantIncumbent={distantIncumbentIdx == 0}, PrunePreserve={preservesIndexOnEarlierPrune}/{reselectsForwardOnIncumbentPrune}, RemoveReselect={midRemoveReselectsForward}/{tailRemoveReselectsForward}, SavannahFix={savannahCheckpointFixed}");

            // 3. ForbiddenRitesMover Sprint Sharp-Turn Smoothing & Minimum Hold Hysteresis
            s_total++;
            bool lookaheadOk = ForbiddenRitesMover.TryComputeLookaheadTangent(
                new Vector2i(1000, 1000),
                new[] { new Vector2i(1008, 1004), new Vector2i(1045, 1000), new Vector2i(1090, 1000) },
                new Vector2i(1008, 1004),
                minLookaheadDist: 24f,
                out float lx,
                out float ly) && lx > 0.99f && Math.Abs(ly) < 0.05f;

            // 1-tick 90 deg spike does NOT drop Sprint
            var spikeTick1 = ForbiddenRitesMover.EvaluateSprintTurnAndHysteresis(
                isSprinting: true, sprintHeldMs: 850L, inSharpTurnPivotWindow: false,
                hasFwdDir: true, fwdX: 0f, fwdY: 1f,
                hasPrevAnchorDir: true, prevAnchorX: 1f, prevAnchorY: 0f, prevConsecutiveSharpTicks: 0,
                destDist: 200f, steerDist: 80f, nearFinalNode: false,
                stopForFinalSingleClick: false, hasBlockingHostile: false, inTownOrHideout: false);
            var spikeRecoverTick2 = ForbiddenRitesMover.EvaluateSprintTurnAndHysteresis(
                isSprinting: true, sprintHeldMs: 900L, inSharpTurnPivotWindow: false,
                hasFwdDir: true, fwdX: 1f, fwdY: 0f,
                hasPrevAnchorDir: spikeTick1.NextHasSmoothedDir, prevAnchorX: spikeTick1.NextSmoothedDirX, prevAnchorY: spikeTick1.NextSmoothedDirY,
                prevConsecutiveSharpTicks: spikeTick1.NextConsecutiveSharpTurnTicks,
                destDist: 200f, steerDist: 80f, nearFinalNode: false,
                stopForFinalSingleClick: false, hasBlockingHostile: false, inTownOrHideout: false);
            bool immuneTo1TickSpike = !spikeTick1.TriggerSharpTurnPivot && spikeTick1.SafeToSprint &&
                                     !spikeRecoverTick2.TriggerSharpTurnPivot && spikeRecoverTick2.SafeToSprint &&
                                     spikeRecoverTick2.NextConsecutiveSharpTurnTicks == 0;

            // Gentle 68 deg bend (cos=0.37) keeps Sprint active across consecutive ticks
            float cos68 = 0.37f;
            float sin68 = (float)Math.Sqrt(1.0 - cos68 * cos68);
            var bend68T1 = ForbiddenRitesMover.EvaluateSprintTurnAndHysteresis(
                true, 900L, false, true, cos68, sin68, true, 1f, 0f, 0,
                200f, 80f, false, false, false, false);
            var bend68T2 = ForbiddenRitesMover.EvaluateSprintTurnAndHysteresis(
                true, 950L, false, true, cos68, sin68, bend68T1.NextHasSmoothedDir, bend68T1.NextSmoothedDirX, bend68T1.NextSmoothedDirY, bend68T1.NextConsecutiveSharpTurnTicks,
                200f, 80f, false, false, false, false);
            bool immuneTo68DegBend = !bend68T1.TriggerSharpTurnPivot && bend68T1.SafeToSprint &&
                                     !bend68T2.TriggerSharpTurnPivot && bend68T2.SafeToSprint;

            // Sustained 90 deg turn (2 consecutive ticks) triggers clean pivot release
            var turn90T1 = ForbiddenRitesMover.EvaluateSprintTurnAndHysteresis(
                true, 800L, false, true, 0f, 1f, true, 1f, 0f, 0,
                200f, 80f, false, false, false, false);
            var turn90T2 = ForbiddenRitesMover.EvaluateSprintTurnAndHysteresis(
                true, 850L, false, true, 0f, 1f, turn90T1.NextHasSmoothedDir, turn90T1.NextSmoothedDirX, turn90T1.NextSmoothedDirY, turn90T1.NextConsecutiveSharpTurnTicks,
                200f, 80f, false, false, false, false);
            bool sustained90TriggersPivot = !turn90T1.TriggerSharpTurnPivot && turn90T2.TriggerSharpTurnPivot && !turn90T2.SafeToSprint;

            // Minimum sprint hold (300ms < 700ms) resists soft dist dip, while hostile/singleClick drops immediately
            var minHoldKeep = ForbiddenRitesMover.EvaluateSprintTurnAndHysteresis(
                true, 300L, false, true, 1f, 0f, true, 1f, 0f, 0,
                destDist: 30f, steerDist: 25f, nearFinalNode: false,
                stopForFinalSingleClick: false, hasBlockingHostile: false, inTownOrHideout: false);
            var hostileImmediateDrop = ForbiddenRitesMover.EvaluateSprintTurnAndHysteresis(
                true, 300L, false, true, 1f, 0f, true, 1f, 0f, 0,
                destDist: 200f, steerDist: 80f, nearFinalNode: false,
                stopForFinalSingleClick: false, hasBlockingHostile: true, inTownOrHideout: false);
            bool moverWiring = moverCode.Contains("TryComputeLookaheadTangent(") &&
                               moverCode.Contains("EvaluateSprintTurnAndHysteresis(") &&
                               moverCode.Contains("_sprintActiveSw");

            bool passMover = lookaheadOk && immuneTo1TickSpike && immuneTo68DegBend &&
                             sustained90TriggersPivot && minHoldKeep.SafeToSprint &&
                             !hostileImmediateDrop.SafeToSprint && moverWiring;
            if (passMover) s_passed++;
            Console.WriteLine($"[{(passMover ? "PASS" : "FAIL")}] E3 ForbiddenRitesMover Sprint Hysteresis: Lookahead={lookaheadOk}, Spike1Tick={immuneTo1TickSpike}, Bend68={immuneTo68DegBend}, Sustained90={sustained90TriggersPivot}, MinHold={minHoldKeep.SafeToSprint}, HostileDrop={!hostileImmediateDrop.SafeToSprint}, Wiring={moverWiring}");

            // 4. TownQuestTask vs MapDeviceTask Re-entry Priority & Dannig Cooldown
            s_total++;
            bool yieldOnUnfinishedFlag = TownQuestTask.ShouldYieldToMapPortalReentry(true, true, false);
            bool yieldOnOpenPortal = TownQuestTask.ShouldYieldToMapPortalReentry(true, false, true);
            bool noYieldWhenDone = !TownQuestTask.ShouldYieldToMapPortalReentry(true, false, false);
            bool noYieldInCampaign = !TownQuestTask.ShouldYieldToMapPortalReentry(false, true, true);

            TownQuestTask.ClearNpcNoPendingCooldownsForTests();
            TownQuestTask.NotifyNpcHadNoPendingTopics("Dannig, Warrior Skald", "questSigA", nowMsOverride: 1000L);
            bool dannigSkippedNoIcon = TownQuestTask.IsNpcOnNoPendingTopicsCooldown("Dannig", hasFloatingIcon: false, "questSigA", nowMsOverride: 5000L);
            bool dannigSkippedSameQuest = TownQuestTask.IsNpcOnNoPendingTopicsCooldown("Dannig", hasFloatingIcon: true, "questSigA", nowMsOverride: 5000L);
            bool dannigAllowedNewQuestIcon = !TownQuestTask.IsNpcOnNoPendingTopicsCooldown("Dannig", hasFloatingIcon: true, "questSigB", nowMsOverride: 5000L);
            bool dannigAllowedAfterExpiry = !TownQuestTask.IsNpcOnNoPendingTopicsCooldown("Dannig", hasFloatingIcon: false, "questSigA", nowMsOverride: 602_000L);
            TownQuestTask.ClearNpcNoPendingCooldownsForTests();

            bool townQuestWiring = townQuestCode.Contains("ShouldYieldToMapPortalReentry(") &&
                                   townQuestCode.Contains("IsNpcOnNoPendingTopicsCooldown(") &&
                                   !townQuestCode.Contains("if (isEndgameHub || string.Equals(area.Id, \"G4_town\"") &&
                                   npcDialogCode.Contains("TownQuestTask.NotifyNpcHadNoPendingTopics(") &&
                                   mapDeviceCode.Contains("HasActiveUncompletedMapPortal(") &&
                                   mapDeviceCode.Contains("p.Distance <= 180f") &&
                                   mapDeviceCode.Contains("_returnMoveLogSw");

            bool passTownPriority = yieldOnUnfinishedFlag && yieldOnOpenPortal && noYieldWhenDone && noYieldInCampaign &&
                                    dannigSkippedNoIcon && dannigSkippedSameQuest && dannigAllowedNewQuestIcon &&
                                    dannigAllowedAfterExpiry && townQuestWiring;
            if (passTownPriority) s_passed++;
            Console.WriteLine($"[{(passTownPriority ? "PASS" : "FAIL")}] E4 TownQuest vs MapDevice Priority: YieldUnfinished={yieldOnUnfinishedFlag}, YieldPortal={yieldOnOpenPortal}, NoYieldDone={noYieldWhenDone}, NoYieldCampaign={noYieldInCampaign}, DannigSkip={dannigSkippedNoIcon}/{dannigSkippedSameQuest}, DannigNewIcon={dannigAllowedNewQuestIcon}, DannigExpire={dannigAllowedAfterExpiry}, Wiring={townQuestWiring}");
        }

        static void TestTownStashBlockingUiGuard()
        {
            Console.WriteLine("\n--- TEST SUITE 17: TownVendorAndStashTask Blocking UI Guard (SkillGemPanelUi & Modal Overlays) ---");

            // 1. Exact log repro: SkillGemPanelUi open in Stash and GeneralChores contexts
            s_total++;
            var skillGemOnly = new TownVendorAndStashTask.BlockingTownUiState { SkillGemPanelOpen = true };
            var stashBlockedByGem = TownVendorAndStashTask.GetBlockingUiNamesForContext(
                skillGemOnly, TownVendorAndStashTask.TownInteractionContext.Stash);
            var generalBlockedByGem = TownVendorAndStashTask.GetBlockingUiNamesForContext(
                new TownVendorAndStashTask.BlockingTownUiState { SkillGemPanelOpen = true, WorldOpen = true },
                TownVendorAndStashTask.TownInteractionContext.GeneralChores,
                allowWorldUiYield: true);
            bool passRepro = stashBlockedByGem.Count == 1 && stashBlockedByGem[0] == "SkillGemPanelUi" &&
                             generalBlockedByGem.Contains("SkillGemPanelUi");
            if (passRepro) s_passed++;
            Console.WriteLine($"[{(passRepro ? "PASS" : "FAIL")}] T1 SkillGemPanelUi Incident Repro: StashBlocked={string.Join(",", stashBlockedByGem)}, GeneralWithWorldYield={string.Join(",", generalBlockedByGem)}");

            // 2. Active Stashing safety: StashUi + InventoryUi open must NOT be treated as blocking; pre-Stash InventoryUi alone IS blocking
            s_total++;
            var activeStashing = new TownVendorAndStashTask.BlockingTownUiState { StashOpen = true, InventoryOpen = true };
            var activeStashBlocking = TownVendorAndStashTask.GetBlockingUiNamesForContext(
                activeStashing, TownVendorAndStashTask.TownInteractionContext.Stash);
            var preStashInvOnly = new TownVendorAndStashTask.BlockingTownUiState { StashOpen = false, InventoryOpen = true };
            var preStashInvBlocking = TownVendorAndStashTask.GetBlockingUiNamesForContext(
                preStashInvOnly, TownVendorAndStashTask.TownInteractionContext.Stash);
            var dualStashAndGem = new TownVendorAndStashTask.BlockingTownUiState { StashOpen = true, InventoryOpen = true, SkillGemPanelOpen = true };
            var dualBlocking = TownVendorAndStashTask.GetBlockingUiNamesForContext(
                dualStashAndGem, TownVendorAndStashTask.TownInteractionContext.Stash);
            bool passStashSafety = activeStashBlocking.Count == 0 &&
                                   preStashInvBlocking.SequenceEqual(new[] { "InventoryUi" }) &&
                                   dualBlocking.SequenceEqual(new[] { "SkillGemPanelUi" });
            if (passStashSafety) s_passed++;
            Console.WriteLine($"[{(passStashSafety ? "PASS" : "FAIL")}] T2 Active Stash Safety: ActiveCount={activeStashBlocking.Count}, PreInv=[{string.Join(",", preStashInvBlocking)}], DualGem=[{string.Join(",", dualBlocking)}]");

            // 3. Exhaustive modal blocking UIs in Stash context (WorldUi, CheckPointUi, Atlas/MapDevice, Gemcutting, NpcDialog, Reward, Vendor, Reforge, Market, Other)
            s_total++;
            var allModalsBeforeStash = new TownVendorAndStashTask.BlockingTownUiState
            {
                SkillGemPanelOpen = true,
                WorldOpen = true,
                InstanceManagerOpen = true,
                CheckPointOpen = true,
                AtlasOpen = true,
                AtlasMapDeviceOpen = true,
                AtlasSkillsOpen = true,
                SkillGemcuttingOpen = true,
                SupportGemcuttingOpen = true,
                SpiritGemcuttingOpen = true,
                SkillsOpen = true,
                NpcDialogOpen = true,
                RewardOpen = true,
                GuildStashOpen = true,
                InventoryOpen = true,
                NpcBuyWindowOpen = true,
                DisenchantOpen = true,
                ReforgingBenchOpen = true,
                MerchantOpen = true,
                CurrencyExchangeOpen = true,
                OtherBlockingOpen = true,
                OtherBlockingLabel = "InstillingUi"
            };
            var modalNames = TownVendorAndStashTask.GetBlockingUiNamesForContext(
                allModalsBeforeStash, TownVendorAndStashTask.TownInteractionContext.Stash);
            string[] expectedAll =
            {
                "SkillGemPanelUi", "InstanceManagerUi", "CheckPointUi", "SkillGemcuttingUi",
                "SupportGemcuttingUi", "SpiritGemcuttingUi", "SkillsUi", "GuildStashUi",
                "WorldUi", "AtlasUi", "AtlasMapDeviceUi", "AtlasSkillsUi", "RewardUi",
                "NpcDialogUi", "NPCBuyWindowUi", "DisenchantUi", "ReforgingBenchUi",
                "MerchantUI", "CurrencyExchangeUi", "InventoryUi", "InstillingUi"
            };
            bool passAllModals = expectedAll.All(modalNames.Contains);
            if (passAllModals) s_passed++;
            Console.WriteLine($"[{(passAllModals ? "PASS" : "FAIL")}] T3 All Modal Blocking UIs Flagged Before Stash: Count={modalNames.Count}/{expectedAll.Length}");

            // 4. Context-specific allowances (TownVendor, HoodedIdentify, ReforgingBench, ReturnPortal, GeneralChores WorldUi & Market yield)
            s_total++;
            bool vendorAllowedOk = TownVendorAndStashTask.GetBlockingUiNamesForContext(
                new TownVendorAndStashTask.BlockingTownUiState { NpcBuyWindowOpen = true, InventoryOpen = true },
                TownVendorAndStashTask.TownInteractionContext.TownVendor).Count == 0;
            bool vendorBlocksGemAndStash = TownVendorAndStashTask.GetBlockingUiNamesForContext(
                new TownVendorAndStashTask.BlockingTownUiState { SkillGemPanelOpen = true, StashOpen = true },
                TownVendorAndStashTask.TownInteractionContext.TownVendor).Count == 2;
            bool hoodedDialogAllowed = TownVendorAndStashTask.GetBlockingUiNamesForContext(
                new TownVendorAndStashTask.BlockingTownUiState { NpcDialogOpen = true },
                TownVendorAndStashTask.TownInteractionContext.HoodedIdentify,
                allowVendorOrHoodedNpcDialog: true).Count == 0;
            bool hoodedPreClickBlocksDialog = TownVendorAndStashTask.GetBlockingUiNamesForContext(
                new TownVendorAndStashTask.BlockingTownUiState { NpcDialogOpen = true },
                TownVendorAndStashTask.TownInteractionContext.HoodedIdentify,
                allowVendorOrHoodedNpcDialog: false).SequenceEqual(new[] { "NpcDialogUi" });
            bool reforgeAllowedOk = TownVendorAndStashTask.GetBlockingUiNamesForContext(
                new TownVendorAndStashTask.BlockingTownUiState { ReforgingBenchOpen = true, InventoryOpen = true },
                TownVendorAndStashTask.TownInteractionContext.ReforgingBench).Count == 0;
            bool portalBlocksEverything = TownVendorAndStashTask.GetBlockingUiNamesForContext(
                new TownVendorAndStashTask.BlockingTownUiState
                {
                    StashOpen = true,
                    InventoryOpen = true,
                    WorldOpen = true,
                    SkillGemPanelOpen = true,
                    NpcDialogOpen = true
                },
                TownVendorAndStashTask.TownInteractionContext.ReturnPortal).Count == 5;
            bool worldYieldPreserved = TownVendorAndStashTask.GetBlockingUiNamesForContext(
                new TownVendorAndStashTask.BlockingTownUiState { WorldOpen = true },
                TownVendorAndStashTask.TownInteractionContext.GeneralChores,
                allowWorldUiYield: true).Count == 0;
            bool worldBlockedWhenDirty = TownVendorAndStashTask.GetBlockingUiNamesForContext(
                new TownVendorAndStashTask.BlockingTownUiState { WorldOpen = true },
                TownVendorAndStashTask.TownInteractionContext.GeneralChores,
                allowWorldUiYield: false).SequenceEqual(new[] { "WorldUi" });
            bool marketAllowedInGeneral = TownVendorAndStashTask.GetBlockingUiNamesForContext(
                new TownVendorAndStashTask.BlockingTownUiState { MerchantOpen = true, CurrencyExchangeOpen = true, InventoryOpen = true },
                TownVendorAndStashTask.TownInteractionContext.GeneralChores,
                allowMarketUis: true).Count == 0;

            bool passContexts = vendorAllowedOk && vendorBlocksGemAndStash && hoodedDialogAllowed &&
                                hoodedPreClickBlocksDialog && reforgeAllowedOk && portalBlocksEverything &&
                                worldYieldPreserved && worldBlockedWhenDirty && marketAllowedInGeneral;
            if (passContexts) s_passed++;
            Console.WriteLine($"[{(passContexts ? "PASS" : "FAIL")}] T4 Context Allowances: Vendor={vendorAllowedOk}/{vendorBlocksGemAndStash}, Hooded={hoodedDialogAllowed}/{hoodedPreClickBlocksDialog}, Reforge={reforgeAllowedOk}, Portal={portalBlocksEverything}, WorldYield={worldYieldPreserved}/{worldBlockedWhenDirty}, Market={marketAllowedInGeneral}");

            // 5. Source wiring checks across Task.TownVendorAndStash.cs & Task.EngraveUncutGem.cs
            s_total++;
            string townStashCode = ReadPartialSources(Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite", "ForbiddenRitesBot"), "Task.TownVendorAndStash");
            string engraveGemCode = File.ReadAllText(Path.Combine(ResolveWorkspaceRoot(), "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.EngraveUncutGem.cs"));

            bool stashGuardWired = townStashCode.Contains("CloseBlockingTownUisAsync(TownInteractionContext.Stash, \"TownVendorAndStashTask.StashPreInteract\")") &&
                                   (townStashCode.Contains("TownInteractionContext.Stash,\r\n                                    \"TownVendorAndStashTask.PostStashInteractFail\"") ||
                                    townStashCode.Contains("TownInteractionContext.Stash,\n                                    \"TownVendorAndStashTask.PostStashInteractFail\""));
            bool keysGFallbackWired = townStashCode.Contains("SkillGemPanelUi still open after Escape/CloseBlockingWindows") &&
                                      townStashCode.Contains("LokiPoe.Input.SimulateKeyEvent(Keys.G, true, false, false)") &&
                                      townStashCode.Contains("Coroutines.CloseBlockingWindows()");
            bool otherSitesWired = townStashCode.Contains("TownVendorAndStashTask.BlockingTownUi") &&
                                   townStashCode.Contains("TownVendorAndStashTask.HoodedPreInteract") &&
                                   townStashCode.Contains("TownVendorAndStashTask.HoodedPostInteractFail") &&
                                   townStashCode.Contains("TownVendorAndStashTask.VendorPreInteract") &&
                                   townStashCode.Contains("TownVendorAndStashTask.VendorPostInteractFail") &&
                                   townStashCode.Contains("TownVendorAndStashTask.ReforgePreInteract") &&
                                   townStashCode.Contains("TownVendorAndStashTask.ReforgePostInteractFail") &&
                                   townStashCode.Contains("TownVendorAndStashTask.ReturnPortalPreInteract") &&
                                   townStashCode.Contains("TownVendorAndStashTask.PastGatewayPreInteract");
            bool engraveLeakFixed = engraveGemCode.Contains("CloseSkillGemPanelIfNeededAsync(") &&
                                    engraveGemCode.Contains("_lastJewellerCheckHash") &&
                                    engraveGemCode.Contains("EngraveUncutGemTask.CooldownClose") &&
                                    engraveGemCode.Contains("EngraveUncutGemTask.NoTargetSkillPanel");

            bool passWiring = stashGuardWired && keysGFallbackWired && otherSitesWired && engraveLeakFixed;
            if (passWiring) s_passed++;
            Console.WriteLine($"[{(passWiring ? "PASS" : "FAIL")}] T5 Source Wiring: StashGuard={stashGuardWired}, KeysGFallback={keysGFallbackWired}, OtherSites={otherSitesWired}, EngraveLeakFix={engraveLeakFixed}");
        }

        static void TestMilestone6AutoCraftingEngine()
        {
            Console.WriteLine("\n--- TEST SUITE 18: Milestone 6 Autonomous PoE2 Crafting Engine (Safety Guards, 0-RNG Flux, Triage, CraftPlans & EV Gate) ---");

            // 1. Tiered Orb L_min Cutoffs & T1 Spirit / Jewel Safety Guards
            s_total++;
            var spiritAugTier = Poe2AutoCraftingEngine.SelectSafeOrbTier(54, OrbFamily.Augmentation, CraftCurrencyTier.Tier2EvAndBankrollGated, isJewel: false);
            var wand75AugTier = Poe2AutoCraftingEngine.SelectSafeOrbTier(75, OrbFamily.Augmentation, CraftCurrencyTier.Tier2EvAndBankrollGated, isJewel: false);
            var jewelAugTier = Poe2AutoCraftingEngine.SelectSafeOrbTier(82, OrbFamily.Augmentation, CraftCurrencyTier.Tier2EvAndBankrollGated, isJewel: true);
            var tier1ExaltCap = Poe2AutoCraftingEngine.SelectSafeOrbTier(80, OrbFamily.Exalted, CraftCurrencyTier.Tier1Autonomous, isJewel: false);
            var tier2ExaltPerfect = Poe2AutoCraftingEngine.SelectSafeOrbTier(80, OrbFamily.Exalted, CraftCurrencyTier.Tier2EvAndBankrollGated, isJewel: false);

            var amuletSpiritPerfAugOdds = Poe2AutoCraftingEngine.ComputeExactOrbHitOdds(
                "Amulets", 82, OrbFamily.Augmentation, OrbQualityTier.Perfect, "prefix", "to Spirit");
            var wandSpellPerfExOdds = Poe2AutoCraftingEngine.ComputeExactOrbHitOdds(
                "Wands", 82, OrbFamily.Exalted, OrbQualityTier.Perfect, "suffix", "Spell Skills");

            bool passOrbGuards =
                spiritAugTier == OrbQualityTier.Greater &&        // Perfect Augment (70) blocked on ModLevel 54 Spirit -> Greater (44)!
                wand75AugTier == OrbQualityTier.Perfect &&        // ModLevel 75+ safely uses Perfect Augment (70)
                jewelAugTier == OrbQualityTier.Normal &&          // Jewels strictly forced to Normal (L_min = 0)
                tier1ExaltCap == OrbQualityTier.Greater &&        // Tier 1 caps Exalt at Greater (Perfect Exalt is Tier 2)
                tier2ExaltPerfect == OrbQualityTier.Perfect &&    // Tier 2 unlocks Perfect Exalt (50)
                amuletSpiritPerfAugOdds.HitProbability == 0.0 &&  // Empirical proof from 82 corpora: Perfect Augment gives 0% on Spirit
                wandSpellPerfExOdds.HitProbability > 0.05 &&      // Empirical proof: Perfect Exalt hits +Spell Skills on iLvl 82 Wand
                wandSpellPerfExOdds.Attempts90thPercentile >= 10;
            if (passOrbGuards) s_passed++;
            Console.WriteLine($"[{(passOrbGuards ? "PASS" : "FAIL")}] C1 Tiered Orb Safety & 82-Corpus Odds: SpiritAug={spiritAugTier}, JewelAug={jewelAugTier}, AmuletPerfAugSpirit={amuletSpiritPerfAugOdds.HitProbability:P2}, WandPerfExSpell={wandSpellPerfExOdds.HitProbability:P2} (90%={wandSpellPerfExOdds.Attempts90thPercentile})");

            // 2. Desecration Slot Exclusions, Whittling Placeholder Blocker & Focus +Spirit Guard
            s_total++;
            bool armourPrefixBlocked = !Poe2AutoCraftingEngine.CanDesecrateSide("Body Armour", isPrefix: true) &&
                                       !Poe2AutoCraftingEngine.CanDesecrateSide("Boots", isPrefix: true) &&
                                       !Poe2AutoCraftingEngine.CanDesecrateSide("Helmet", isPrefix: true) &&
                                       !Poe2AutoCraftingEngine.CanDesecrateSide("Gloves", isPrefix: true);
            bool armourSuffixAllowed = Poe2AutoCraftingEngine.CanDesecrateSide("Body Armour", isPrefix: false);
            bool sceptreAbyssalBlocked = !Poe2AutoCraftingEngine.CanDesecrateSide("Sceptre", isPrefix: true, requireExclusiveAbyssalMod: true);
            bool wandPrefixAllowed = Poe2AutoCraftingEngine.CanDesecrateSide("Wand", isPrefix: true, requireExclusiveAbyssalMod: true);
            bool focusSpiritBlocked = !Poe2AutoCraftingEngine.CanRollSpiritOnItemClass("Focus") &&
                                      Poe2AutoCraftingEngine.CanRollSpiritOnItemClass("Amulet") &&
                                      Poe2AutoCraftingEngine.CanRollSpiritOnItemClass("Body Armour");
            bool specialTabRoutingOk =
                Poe2AutoCraftingEngine.ResolvePreferredTabTypeForMaterial("Preserved Jawbone") == InventoryTabType.AbyssStash &&
                Poe2AutoCraftingEngine.ResolvePreferredTabTypeForMaterial("Omen of Sinistral Exaltation") == InventoryTabType.RitualStash &&
                Poe2AutoCraftingEngine.ResolvePreferredTabTypeForMaterial("Liquid Paranoia") == InventoryTabType.Delirium &&
                Poe2AutoCraftingEngine.ResolvePreferredTabTypeForMaterial("Neural Catalyst") == InventoryTabType.BreachStash &&
                Poe2AutoCraftingEngine.ResolvePreferredTabTypeForMaterial("Greater Iron Rune") == InventoryTabType.SocketableStash &&
                Poe2AutoCraftingEngine.ResolvePreferredTabTypeForMaterial("Greater Essence of Sorcery") == InventoryTabType.Essence &&
                Poe2AutoCraftingEngine.ResolvePreferredTabTypeForMaterial("Chilling Flux") == InventoryTabType.Currency;
            bool passSlotExclusions = armourPrefixBlocked && armourSuffixAllowed && sceptreAbyssalBlocked &&
                                      wandPrefixAllowed && focusSpiritBlocked && specialTabRoutingOk;
            if (passSlotExclusions) s_passed++;
            Console.WriteLine($"[{(passSlotExclusions ? "PASS" : "FAIL")}] C2 Desecration & Slot Exclusions: ArmourPrefixBlocked={armourPrefixBlocked}, ArmourSuffixOk={armourSuffixAllowed}, SceptreExclBlocked={sceptreAbyssalBlocked}, FocusSpiritBlocked={focusSpiritBlocked}");

            // 3. 0-RNG Flux Resistance-Swap Rescue Solver (-60% Endgame Zone Penalty)
            s_total++;
            var fluxRescue = Poe2AutoCraftingEngine.TryPlanFluxResistanceRescue(
                otherEquippedRes: (Fire: 130, Cold: 105, Lightning: 140),
                replacedItemRes: (Fire: 10, Cold: 35, Lightning: 0),   // Pre-swap Cold = 140 - 60 = 80% (capped)
                candidateItemRes: (Fire: 40, Cold: 0, Lightning: 0),   // Post-swap Cold drops to 45% (-35%), Fire overcaps at 110%
                combatZonePenalty: 60,
                candidateRawScore: 210.0,
                equippedRawScore: 145.0);
            bool passFluxRescue = fluxRescue.IsViableRescue &&
                                  fluxRescue.SurplusElement == ResistElementKind.Fire &&
                                  fluxRescue.DeficitElement == ResistElementKind.Cold &&
                                  fluxRescue.RequiredFluxCurrencyName == "Chilling Flux" &&
                                  fluxRescue.PostSwapFireNet >= 70 &&
                                  fluxRescue.PostSwapColdNet >= 75 &&
                                  fluxRescue.PostSwapLightningNet >= 75;
            if (passFluxRescue) s_passed++;
            Console.WriteLine($"[{(passFluxRescue ? "PASS" : "FAIL")}] C3 0-RNG Flux Rescue Solver: Viable={fluxRescue.IsViableRescue}, Flux='{fluxRescue.RequiredFluxCurrencyName}', PostF/C/L={fluxRescue.PostSwapFireNet}/{fluxRescue.PostSwapColdNet}/{fluxRescue.PostSwapLightningNet}");

            // 4. Pre-Vendor Intercept (Chase Base & Near-Miss Rare Protected From ShouldVendorItem) + 3-Tier Bankroll Gate
            s_total++;
            int savedMockLvl = MockLevel;
            MockLevel = 78;
            ForbiddenRitesSettings.Instance.EnableAutoCrafting = true;
            var chaseWand = CreateMockItem(new MockItemDef
            {
                Address = 0x9901,
                Name = "Withered Wand",
                FullName = "Withered Wand",
                Class = "Wand",
                Rarity = Rarity.Normal,
                IsIdentified = true,
                ItemLevel = 82,
                IsValid = true
            });
            var basicJewel = CreateMockItem(new MockItemDef
            {
                Address = 0x9902,
                Name = "Sapphire",
                FullName = "Sapphire",
                Class = "Jewel",
                Rarity = Rarity.Magic,
                IsIdentified = true,
                ItemLevel = 75,
                IsValid = true
            });
            bool chaseDetected = Poe2AutoCraftingEngine.IsHighIlvlChaseCraftingBase(chaseWand, ForbiddenRitesSettings.Instance) &&
                                 Poe2AutoCraftingEngine.IsHighIlvlChaseCraftingBase(basicJewel, ForbiddenRitesSettings.Instance);
            bool chaseProtectedFromVendor = !TownVendorAndStashTask.ShouldVendorItem(chaseWand) &&
                                            !TownVendorAndStashTask.ShouldVendorItem(basicJewel) &&
                                            TownVendorAndStashTask.ShouldStashItem(chaseWand);

            var richBankroll = new StashBankrollSnapshot { ExaltedOrbs = 100, Gold = 80000, StashScanned = true };
            var poorBankroll = new StashBankrollSnapshot { ExaltedOrbs = 30, Gold = 80000, StashScanned = true };
            bool tier2PassWhenEvGood = Poe2AutoCraftingEngine.CanSpendTier2Currency(ForbiddenRitesSettings.Instance, richBankroll, 15.0, 25.0);
            bool tier2BlockOver20Pct = !Poe2AutoCraftingEngine.CanSpendTier2Currency(ForbiddenRitesSettings.Instance, richBankroll, 25.0, 60.0);
            bool tier2BlockBadEv = !Poe2AutoCraftingEngine.CanSpendTier2Currency(ForbiddenRitesSettings.Instance, richBankroll, 18.0, 20.0);
            bool tier2BlockLowReserve = !Poe2AutoCraftingEngine.CanSpendTier2Currency(ForbiddenRitesSettings.Instance, poorBankroll, 5.0, 20.0);
            MockLevel = savedMockLvl;

            bool passTriageAndBankroll = chaseDetected && chaseProtectedFromVendor &&
                                         tier2PassWhenEvGood && tier2BlockOver20Pct && tier2BlockBadEv && tier2BlockLowReserve;
            if (passTriageAndBankroll) s_passed++;
            Console.WriteLine($"[{(passTriageAndBankroll ? "PASS" : "FAIL")}] C4 Pre-Vendor Chase Intercept & Tier-2 Bankroll Gate: Chase={chaseDetected}, Protected={chaseProtectedFromVendor}, T2Good={tier2PassWhenEvGood}, Block20Pct={tier2BlockOver20Pct}, BlockEv={tier2BlockBadEv}, BlockLowEx={tier2BlockLowReserve}");

            // 5. EconTrade crafter-trade.craft-plan JSON Import & 3-to-1 Reforging EV Spread Gate
            s_total++;
            string samplePlanJson = @"{
                ""schema"": ""crafter-trade.craft-plan"",
                ""enabled"": true,
                ""planName"": ""Stellar_Spirit_Caster"",
                ""gameEdition"": ""poe2"",
                ""corpus"": ""Amulets"",
                ""baseTypes"": [""Stellar Amulet""],
                ""minItemLevel"": 80,
                ""poolTargetCount"": 2,
                ""undercutPct"": 15.0,
                ""desiredMods"": [""to Spirit"", ""All Spell Skills""],
                ""combos"": [{ ""name"": ""+3 Spell + Spirit"", ""mods"": [""Spell Skills"", ""Spirit""], ""undercutDivine"": 2.5 }]
            }";
            var parsedPlan = Poe2AutoCraftingEngine.ParseCraftPlanJson(samplePlanJson);
            bool planParsedOk = parsedPlan != null &&
                                parsedPlan.Enabled &&
                                parsedPlan.PlanName == "Stellar_Spirit_Caster" &&
                                parsedPlan.Corpus == "Amulets" &&
                                parsedPlan.Combos.Count == 1 &&
                                Math.Abs(parsedPlan.Combos[0].UndercutDivine - 2.5) < 0.001;

            Poe2AutoCraftingEngine.SetCurrencyExaltRateForTesting("Essence of Sorcery", 2.0);
            Poe2AutoCraftingEngine.SetCurrencyExaltRateForTesting("Greater Essence of Sorcery", 4.5); // 4.5 < 3 * 2.0 (6.0) -> NEGATIVE EV!
            bool negSpreadBlocked = !Poe2AutoCraftingEngine.IsThreeToOneUpgradeEvPositive("Essence of Sorcery", "Greater Essence of Sorcery", 3);

            Poe2AutoCraftingEngine.SetCurrencyExaltRateForTesting("Essence of Sorcery", 1.0);
            Poe2AutoCraftingEngine.SetCurrencyExaltRateForTesting("Greater Essence of Sorcery", 4.5); // 4.5 > 3 * 1.0 (3.06) -> POSITIVE EV!
            bool posSpreadAllowed = Poe2AutoCraftingEngine.IsThreeToOneUpgradeEvPositive("Essence of Sorcery", "Greater Essence of Sorcery", 3);

            bool passPlanAndEv = planParsedOk && negSpreadBlocked && posSpreadAllowed;
            if (passPlanAndEv) s_passed++;
            Console.WriteLine($"[{(passPlanAndEv ? "PASS" : "FAIL")}] C5 EconTrade CraftPlan JSON & 3-to-1 EV Spread Gate: PlanOk={planParsedOk}, NegSpreadBlocked={negSpreadBlocked}, PosSpreadAllowed={posSpreadAllowed}");
        }

        static void TestCurrencyExchangeMarketRatios()
        {
            Console.WriteLine("\n--- TEST SUITE 19: Currency Exchange MarketRatios, Spread Math & 3-to-1 Reforge Wiring ---");

            // 1. InspectLiveMarketRatios null/empty guard & ComputeLiveBookSpreadPct
            s_total++;
            var emptyBook = Poe2MarketAndMerchantEngine.InspectLiveMarketRatios(null);
            double spreadPos = Poe2MarketAndMerchantEngine.ComputeLiveBookSpreadPct(1m / 69m, 36m); // 69/36 - 1 = +91.67%
            double spreadZero = Poe2MarketAndMerchantEngine.ComputeLiveBookSpreadPct(0m, 1m);
            bool passBookMath = !emptyBook.HasLiveBook &&
                                Math.Abs(spreadPos - 91.67) < 0.1 &&
                                spreadZero == 0.0;
            if (passBookMath) s_passed++;
            Console.WriteLine($"[{(passBookMath ? "PASS" : "FAIL")}] CE1 LiveMarketRatios Guard & Spread Math: EmptyFalse={!emptyBook.HasLiveBook}, SpreadPos={spreadPos:0.00}%, SpreadZero={spreadZero}");

            // 2. Source wiring checks across Poe2MarketAndMerchantEngine, MarketBridgeService & FlipScannerService
            s_total++;
            string rootDir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string enginePath = Path.Combine(rootDir, "ForbiddenRitesSuite", "ForbiddenRitesBot", "Poe2MarketAndMerchantEngine.cs");
            string bridgePath = Path.Combine(rootDir, "ForbiddenRitesSuite", "ForbiddenRitesBot", "MarketBridgeService.cs");
            string scannerPath = Path.Combine(rootDir, "ForbiddenRitesMarketApp", "Services", "FlipScannerService.cs");

            string engineCode = File.Exists(enginePath) ? File.ReadAllText(enginePath) : string.Empty;
            string bridgeCode = File.Exists(bridgePath) ? File.ReadAllText(bridgePath) : string.Empty;
            string scannerCode = File.Exists(scannerPath) ? File.ReadAllText(scannerPath) : string.Empty;

            bool engineWired = engineCode.Contains("InspectLiveMarketRatios") &&
                               engineCode.Contains("HandleLiveMarketScanAsync") &&
                               engineCode.Contains("activeOrderCount >= 10") &&
                               engineCode.Contains("if (!placeRes)");
            bool bridgeWired = bridgeCode.Contains("/api/live-market-ratios") &&
                               bridgeCode.Contains("/api/scan-market-ratios");
            bool scannerWired = scannerCode.Contains("EstimateCurrencyExchangeGoldFee") &&
                                scannerCode.Contains("ScanReforgeArbitrage") &&
                                scannerCode.Contains("Cross-Currency Maker:");

            bool passCeWiring = engineWired && bridgeWired && scannerWired;
            if (passCeWiring) s_passed++;
            Console.WriteLine($"[{(passCeWiring ? "PASS" : "FAIL")}] CE2 Currency Exchange Upgrades Wiring: Engine={engineWired}, Bridge={bridgeWired}, Scanner={scannerWired}");
        }

        static void TestLootTriageAndTier3MarketLifecycle()
        {
            Console.WriteLine("\n--- TEST SUITE 20: Dynamic Min-Keep, Batched Field-ID/Drop, Tier 3 Trade2 & Decay-Ladder ---");

            // 1. Dynamic Min-Keep Thresholds & Gold Reserve
            s_total++;
            var settings = ForbiddenRitesSettings.Instance;
            int savedMinFloor = settings.MinGoldReserveFloor;
            int savedMinUniqueEx = settings.MinUniqueExaltValue;
            int savedMinRareScore = settings.MinKeepRareScore;
            settings.MinGoldReserveFloor = 30_000;
            settings.MinUniqueExaltValue = 5;
            settings.MinKeepRareScore = 135;

            int reserveCampaign = Poe2LootTriageEngine.GetEffectiveGoldReserve(15, settings);
            int reserveMaps = Poe2LootTriageEngine.GetEffectiveGoldReserve(70, settings);

            Poe2LootTriageEngine.GetDynamicMinKeepThreshold(20, false, 400.0, settings, out double campEx, out double campScore);
            Poe2LootTriageEngine.GetDynamicMinKeepThreshold(70, true, 400.0, settings, out double earlyEx, out double earlyScore);
            Poe2LootTriageEngine.GetDynamicMinKeepThreshold(85, true, 400.0, settings, out double highEx, out double highScore);

            settings.MinGoldReserveFloor = savedMinFloor;
            settings.MinUniqueExaltValue = savedMinUniqueEx;
            settings.MinKeepRareScore = savedMinRareScore;

            bool passDynamic = reserveCampaign == 2000 &&
                               reserveMaps == 30000 &&
                               Math.Abs(campEx - 5.0) < 0.01 && Math.Abs(campScore - 135.0) < 0.01 &&
                               Math.Abs(earlyEx - 6.0) < 0.01 && Math.Abs(earlyScore - 390.0) < 0.01 &&
                               Math.Abs(highEx - 20.0) < 0.01 && Math.Abs(highScore - 430.0) < 0.01;
            if (passDynamic) s_passed++;
            Console.WriteLine($"[{(passDynamic ? "PASS" : "FAIL")}] LT1 Dynamic Min-Keep & Gold Reserve: CampRes={reserveCampaign}, MapRes={reserveMaps}, Camp=({campEx}/{campScore}), Early=({earlyEx}/{earlyScore}), High=({highEx}/{highScore})");

            // 2. Batched Backpack Fill Ratio, 6x unID Gold Preservation & Field-Drop Trash Gate
            s_total++;
            var bpItems = new List<Item>();
            for (int i = 0; i < 12; i++)
            {
                bpItems.Add(CreateMockItem(new MockItemDef
                {
                    Address = 0xA100 + i,
                    Name = "Iron Greaves",
                    FullName = "Iron Greaves",
                    Class = "Boots",
                    Rarity = Rarity.Normal,
                    Size = new Vector2i(2, 2),
                    IsValid = true
                }));
            }
            int cells12 = Poe2LootTriageEngine.ComputeBackpackUsedCells(bpItems);
            bool full12 = Poe2LootTriageEngine.IsBackpackNearlyFull(bpItems, 0.80, 60);
            bool full11 = Poe2LootTriageEngine.IsBackpackNearlyFull(bpItems.Take(11), 0.80, 60);

            var unidOffAttrRare = CreateMockItem(new MockItemDef
            {
                Address = 0xA201,
                Name = "Plate Vest",
                FullName = "Plate Vest",
                Class = "Body Armour",
                Rarity = Rarity.Rare,
                IsIdentified = false,
                RequiredStr = 80,
                RequiredDex = 0,
                RequiredInt = 0,
                Size = new Vector2i(2, 3),
                IsValid = true
            });
            var uniqueItem = CreateMockItem(new MockItemDef
            {
                Address = 0xA202,
                Name = "Goldrim",
                FullName = "Goldrim",
                Class = "Helmet",
                Rarity = Rarity.Unique,
                IsIdentified = false,
                Size = new Vector2i(2, 2),
                IsValid = true
            });

            bool preserveLowGold = Poe2LootTriageEngine.ShouldPreserveUnidForSixXGold(unidOffAttrRare, 15, 500, settings);
            bool keepUnidWhenGoldLow = !Poe2LootTriageEngine.IsFieldDropTrashCandidate(unidOffAttrRare, 15, 500, settings);
            bool dropUnidWhenGoldHigh = Poe2LootTriageEngine.IsFieldDropTrashCandidate(unidOffAttrRare, 15, 5000, settings);
            bool neverDropUnique = !Poe2LootTriageEngine.IsFieldDropTrashCandidate(uniqueItem, 15, 5000, settings);

            bool passFieldBatch = cells12 == 48 && full12 && !full11 &&
                                  preserveLowGold && keepUnidWhenGoldLow && dropUnidWhenGoldHigh && neverDropUnique;
            if (passFieldBatch) s_passed++;
            Console.WriteLine($"[{(passFieldBatch ? "PASS" : "FAIL")}] LT2 Backpack >=80% & 6x unID Gold Gate: Cells={cells12}, Full12={full12}, Full11={full11}, PreserveLowG={preserveLowGold}, DropHighG={dropUnidWhenGoldHigh}, SafeUnique={neverDropUnique}");

            // 3. Tier 3 Trade2 Affix Trimming, 2nd/3rd-Floor Anti-Bait & Cache/Category Helpers
            s_total++;
            var statDict = new Dictionary<string, double>
            {
                ["ChaosSpellSkillGemLevel"] = 3,
                ["Spirit"] = 45,
                ["FireResistance"] = 40,
                ["ColdResistance"] = 35,
                ["MaximumLife"] = 85,
                ["CastSpeedPct"] = 22
            };
            var trimmed = Poe2MarketAndMerchantEngine.TrimToTopValueDrivingAffixes(statDict, 3);
            double floorNormal = Poe2MarketAndMerchantEngine.SelectConservativeFloorPriceEx(10.0, 14.0, 16.0);
            double floorAntiBait = Poe2MarketAndMerchantEngine.SelectConservativeFloorPriceEx(1.0, 5.0, 50.0);
            string catWand = Poe2MarketAndMerchantEngine.MapItemClassToTrade2Category("Wand");
            string catChest = Poe2MarketAndMerchantEngine.MapItemClassToTrade2Category("Body Armour");

            Poe2MarketAndMerchantEngine.ClearTier3PriceCache();
            Poe2MarketAndMerchantEngine.SetCachedTier3Price("FP|TestWand", new Tier3PriceCheckResult
            {
                Success = true,
                FromProxy = true,
                SecondFloorEx = 25.0,
                ThirdFloorEx = 30.0,
                CheckedAtUtc = DateTime.UtcNow
            });
            bool cacheHit = Poe2MarketAndMerchantEngine.TryGetCachedTier3Price("FP|TestWand", out var cachedRes) &&
                            Math.Abs(cachedRes.SecondFloorEx - 25.0) < 0.01;
            Poe2MarketAndMerchantEngine.ClearTier3PriceCache();

            bool passTier3Helpers = trimmed.Count == 3 &&
                                    trimmed.Any(t => t.StatId == "explicit.stat_4226189338") &&
                                    trimmed.Any(t => t.StatId == "explicit.stat_3981240776") &&
                                    trimmed[0].WeightedScore >= trimmed[1].WeightedScore &&
                                    trimmed[1].WeightedScore >= trimmed[2].WeightedScore &&
                                    Math.Abs(floorNormal - 15.0) < 0.01 &&
                                    Math.Abs(floorAntiBait - 50.0) < 0.01 &&
                                    catWand == "weapon.wand" &&
                                    catChest == "armour.chest" &&
                                    cacheHit;
            if (passTier3Helpers) s_passed++;
            Console.WriteLine($"[{(passTier3Helpers ? "PASS" : "FAIL")}] T3-1 Affix Trim & 2nd/3rd-Floor Anti-Bait: Trimmed={trimmed.Count}, Top={trimmed[0].Label}, NormalFloor={floorNormal}, AntiBait={floorAntiBait}, CacheHit={cacheHit}");

            // 4. Decay-Ladder Repricing (10 Div -> 6 Div -> 3 Div -> 1 Div) & Outlier Jackpot Hold (>= 1.5 Div floored at >= 1 Div)
            s_total++;
            double divEx = 380.0;
            var s0 = Poe2MarketAndMerchantEngine.ApplyDecayLadderAndJackpotHold(3800.0, divEx, 0.03, 0, false, 0, 0, true, 60);
            var s1 = Poe2MarketAndMerchantEngine.ApplyDecayLadderAndJackpotHold(3800.0, divEx, 0.03, 60, false, 0, 0, true, 60);
            var s2 = Poe2MarketAndMerchantEngine.ApplyDecayLadderAndJackpotHold(3800.0, divEx, 0.03, 120, false, 0, 0, true, 60);
            var s3 = Poe2MarketAndMerchantEngine.ApplyDecayLadderAndJackpotHold(3800.0, divEx, 0.03, 240, false, 0, 0, true, 60);
            var s4Jackpot = Poe2MarketAndMerchantEngine.ApplyDecayLadderAndJackpotHold(3800.0, divEx, 0.03, 480, false, 0, 0, true, 60);
            var nonJackpotS4 = Poe2MarketAndMerchantEngine.ApplyDecayLadderAndJackpotHold(200.0, divEx, 0.03, 480, false, 0, 0, true, 60);

            bool passDecay = s0.Currency == LokiPoe.InGameState.PriceCurrencyEnum.DivineOrb && s0.Quantity == 10 && s0.DecayStage == 0 && s0.IsJackpotHold &&
                             s1.Currency == LokiPoe.InGameState.PriceCurrencyEnum.DivineOrb && s1.Quantity == 6 && s1.DecayStage == 1 &&
                             s2.Currency == LokiPoe.InGameState.PriceCurrencyEnum.DivineOrb && s2.Quantity == 3 && s2.DecayStage == 2 &&
                             s3.Currency == LokiPoe.InGameState.PriceCurrencyEnum.DivineOrb && s3.Quantity == 1 && s3.DecayStage == 3 &&
                             s4Jackpot.Currency == LokiPoe.InGameState.PriceCurrencyEnum.DivineOrb && s4Jackpot.Quantity == 1 && s4Jackpot.DecayStage == 4 && s4Jackpot.IsJackpotHold &&
                             nonJackpotS4.Currency == LokiPoe.InGameState.PriceCurrencyEnum.ExaltedOrb && nonJackpotS4.Quantity == 10 && !nonJackpotS4.IsJackpotHold;
            if (passDecay) s_passed++;
            Console.WriteLine($"[{(passDecay ? "PASS" : "FAIL")}] T3-2 Decay-Ladder & Jackpot Hold: 10d->{s1.Quantity}d->{s2.Quantity}d->{s3.Quantity}d->S4Hold={s4Jackpot.Quantity}{s4Jackpot.Currency}, NonJackpotS4={nonJackpotS4.Quantity}{nonJackpotS4.Currency}");

            // 5. Cross-Component Source Wiring Checks (Bot + MarketApp)
            s_total++;
            string rootDir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string autoIdCode = File.ReadAllText(Path.Combine(rootDir, "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.AutoIdentifyAndEquip.cs"));
            string townStashCode = ReadPartialSources(Path.Combine(rootDir, "ForbiddenRitesSuite", "ForbiddenRitesBot"), "Task.TownVendorAndStash");
            string marketEngCode = File.ReadAllText(Path.Combine(rootDir, "ForbiddenRitesSuite", "ForbiddenRitesBot", "Poe2MarketAndMerchantEngine.cs"));
            string rateLimiterCode = File.ReadAllText(Path.Combine(rootDir, "ForbiddenRitesMarketApp", "Services", "Trade2RateLimiter.cs"));
            string trade2ClientCode = File.ReadAllText(Path.Combine(rootDir, "ForbiddenRitesMarketApp", "Services", "Trade2Client.cs"));
            string proxyServerCode = File.ReadAllText(Path.Combine(rootDir, "ForbiddenRitesMarketApp", "Services", "LocalTradeProxyServer.cs"));

            bool botBatchWired = autoIdCode.Contains("IsBackpackNearlyFull") &&
                                 autoIdCode.Contains("NearbyHostiles == 0") &&
                                 autoIdCode.Contains("IsFieldDropTrashCandidate") &&
                                 autoIdCode.Contains("RegisterDroppedTrashId") &&
                                 townStashCode.Contains("ComputeBackpackUsedCells");
            bool tier3AppWired = marketEngCode.Contains("TryQueryTier3Trade2PriceCheckAsync") &&
                                 marketEngCode.Contains("ProxyOfflineCooldownSw") &&
                                 marketEngCode.Contains("ApplyDecayLadderAndJackpotHold") &&
                                 rateLimiterCode.Contains("GetBlockedRemainingSeconds") &&
                                 trade2ClientCode.Contains("PriceCheckItemAsync") &&
                                 proxyServerCode.Contains("/api/trade2/price-check");

            bool passWiring = botBatchWired && tier3AppWired;
            if (passWiring) s_passed++;
            Console.WriteLine($"[{(passWiring ? "PASS" : "FAIL")}] LT/T3 Source Wiring: BotBatch={botBatchWired}, Tier3App={tier3AppWired}");
        }

        static void TestTradeSellerAndNonGearPricing()
        {
            Console.WriteLine("\n--- TEST SUITE 21: Whisper Trade Seller, MapPortalSafetyGuard, Anti-Scam & poe2pricer-extracts ---");

            // 1. Both PoE2 trade whisper regex variants + self/non-trade rejection
            s_total++;
            bool parsedLeague = WhisperTradeListener.TryParseTradeWhisper(
                "BuyerOne",
                "Hi, I would like to buy your Headhunter Heavy Belt listed for 15 divine in Rise of the Abyssal (stash tab \"Sell\"; position: left 3, top 7)",
                out var reqLeague);
            bool parsedLeagueless = WhisperTradeListener.TryParseTradeWhisper(
                "BuyerTwo",
                "Hi, I would like to buy your Breach Tablet listed for 25 exalted in stash tab \"~b/o 25 exalted\" (stash position: left 12, top 4)",
                out var reqLeagueless);
            bool rejectedSelf = !WhisperTradeListener.TryParseTradeWhisper(
                "MyChar",
                "@To BuyerOne: Hi, I would like to buy your Item listed for 20 exalted in Standard (stash tab \"Sell\"; position: left 1, top 1)",
                out _);
            bool rejectedChat = !WhisperTradeListener.TryParseTradeWhisper("Friend", "hey wanna run maps?", out _);

            bool passWhisperRegex = parsedLeague &&
                                    reqLeague.BuyerName == "BuyerOne" &&
                                    reqLeague.ItemName == "Headhunter Heavy Belt" &&
                                    Math.Abs(reqLeague.ListedAmount - 15.0) < 0.01 &&
                                    reqLeague.CanonicalCurrency == "Divine Orb" &&
                                    reqLeague.League == "Rise of the Abyssal" &&
                                    reqLeague.StashTabName == "Sell" &&
                                    reqLeague.Left == 3 && reqLeague.Top == 7 &&
                                    parsedLeagueless &&
                                    reqLeagueless.BuyerName == "BuyerTwo" &&
                                    reqLeagueless.CanonicalCurrency == "Exalted Orb" &&
                                    reqLeagueless.League == string.Empty &&
                                    reqLeagueless.Left == 12 && reqLeagueless.Top == 4 &&
                                    rejectedSelf && rejectedChat;
            if (passWhisperRegex) s_passed++;
            Console.WriteLine($"[{(passWhisperRegex ? "PASS" : "FAIL")}] TS1 Trade Whisper Regex (League & Leagueless): League={parsedLeague}, Leagueless={parsedLeagueless}, SelfRej={rejectedSelf}, ChatRej={rejectedChat}");

            // 2. MapPortalSafetyGuard (MapContainsPosPortals=-5 free portal-out vs deaths bricking + boss/trial/sprint)
            s_total++;
            var safeNeg5ZeroDeaths = MapPortalSafetyGuard.EvaluateSafety(
                isInGame: true, isTownOrHideout: false, isBossArenaOrTrialOrAbyss: false,
                isDeliriumSprintActive: false, disablePlayerPortals: false, canOpenTownPortal: true,
                mapDisablePortalUse: false, mapPinnaclesHave1Portal: false,
                mapContainsPosPortals: -5, deathsInCurrentMap: 0, anyHostileWithin55f: false);
            var brickedNeg5OneDeath = MapPortalSafetyGuard.EvaluateSafety(
                isInGame: true, isTownOrHideout: false, isBossArenaOrTrialOrAbyss: false,
                isDeliriumSprintActive: false, disablePlayerPortals: false, canOpenTownPortal: true,
                mapDisablePortalUse: false, mapPinnaclesHave1Portal: false,
                mapContainsPosPortals: -5, deathsInCurrentMap: 1, anyHostileWithin55f: false);
            var blockedBoss = MapPortalSafetyGuard.EvaluateSafety(
                isInGame: true, isTownOrHideout: false, isBossArenaOrTrialOrAbyss: true,
                isDeliriumSprintActive: false, disablePlayerPortals: false, canOpenTownPortal: true,
                mapDisablePortalUse: false, mapPinnaclesHave1Portal: false,
                mapContainsPosPortals: 0, deathsInCurrentMap: 0, anyHostileWithin55f: false);
            var blockedHostile = MapPortalSafetyGuard.EvaluateSafety(
                isInGame: true, isTownOrHideout: false, isBossArenaOrTrialOrAbyss: false,
                isDeliriumSprintActive: false, disablePlayerPortals: false, canOpenTownPortal: true,
                mapDisablePortalUse: false, mapPinnaclesHave1Portal: false,
                mapContainsPosPortals: 0, deathsInCurrentMap: 0, anyHostileWithin55f: true);
            var blockedPinnacle = MapPortalSafetyGuard.EvaluateSafety(
                isInGame: true, isTownOrHideout: false, isBossArenaOrTrialOrAbyss: false,
                isDeliriumSprintActive: false, disablePlayerPortals: false, canOpenTownPortal: true,
                mapDisablePortalUse: false, mapPinnaclesHave1Portal: true,
                mapContainsPosPortals: 0, deathsInCurrentMap: 1, anyHostileWithin55f: false);

            bool passPortalGuard = safeNeg5ZeroDeaths.IsSafeToPortalOut && safeNeg5ZeroDeaths.RemainingAttempts == 1 &&
                                   !brickedNeg5OneDeath.IsSafeToPortalOut && brickedNeg5OneDeath.RemainingAttempts == 0 &&
                                   !blockedBoss.IsSafeToPortalOut &&
                                   !blockedHostile.IsSafeToPortalOut &&
                                   !blockedPinnacle.IsSafeToPortalOut;
            if (passPortalGuard) s_passed++;
            Console.WriteLine($"[{(passPortalGuard ? "PASS" : "FAIL")}] TS2 MapPortalSafetyGuard: Neg5/0Deaths={safeNeg5ZeroDeaths.IsSafeToPortalOut}(rem={safeNeg5ZeroDeaths.RemainingAttempts}), Neg5/1Death={!brickedNeg5OneDeath.IsSafeToPortalOut}(rem={brickedNeg5OneDeath.RemainingAttempts}), BossBlk={!blockedBoss.IsSafeToPortalOut}, HostileBlk={!blockedHostile.IsSafeToPortalOut}");

            // 3. Anti-scam OtherOffer verification + underpay note verification
            s_total++;
            bool exactOk = TradeSellerTask.VerifyOtherOfferItems(
                new[] { ("Exalted Orb", 10), ("Exalted Orb", 10) }, "Exalted Orb", 20, out _);
            bool underpayReject = !TradeSellerTask.VerifyOtherOfferItems(
                new[] { ("Exalted Orb", 19) }, "Exalted Orb", 20, out _);
            bool currencySwapScamReject = !TradeSellerTask.VerifyOtherOfferItems(
                new[] { ("Exalted Orb", 10), ("Regal Orb", 10) }, "Exalted Orb", 20, out _);
            bool emptyOfferReject = !TradeSellerTask.VerifyOtherOfferItems(
                Array.Empty<(string, int)>(), "Exalted Orb", 20, out _);
            bool noteUnderpayReject = !TradeSellerTask.VerifyListedPriceMatchesOffer(
                "~b/o 50 exalted", "Sell", "Exalted Orb", 20, out _);
            bool tabFallbackUnderpayReject = !TradeSellerTask.VerifyListedPriceMatchesOffer(
                "good roll", "~b/o 50 exalted", "Exalted Orb", 20, out _);
            bool noteMatchOk = TradeSellerTask.VerifyListedPriceMatchesOffer(
                "~b/o 20 exalted", "Sell", "Exalted Orb", 20, out _);

            bool passAntiScam = exactOk && underpayReject && currencySwapScamReject && emptyOfferReject &&
                                noteUnderpayReject && tabFallbackUnderpayReject && noteMatchOk;
            if (passAntiScam) s_passed++;
            Console.WriteLine($"[{(passAntiScam ? "PASS" : "FAIL")}] TS3 Anti-Scam OtherOffer & PriceNote: Exact={exactOk}, UnderpayRej={underpayReject}, SwapScamRej={currencySwapScamReject}, NoteRej={noteUnderpayReject}, TabFallbackRej={tabFallbackUnderpayReject}");

            // 4. TradeSellerMode defaults & task suppression wiring
            s_total++;
            var s = ForbiddenRitesSettings.Instance;
            bool defaultsOk = s.TradeSellerMode == TradeSellerMode.DryRunLogOnly &&
                              s.TradeSellerMinValueEx == 20 &&
                              s.TradeSellerBuyerTimeoutSeconds == 35 &&
                              s.TradeSellerNaturalReplies;
            string rootDir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string botCode = File.ReadAllText(Path.Combine(rootDir, "ForbiddenRitesSuite", "ForbiddenRitesBot", "ForbiddenRitesBot.cs"));
            string stashCode = ReadPartialSources(Path.Combine(rootDir, "ForbiddenRitesSuite", "ForbiddenRitesBot"), "Task.TownVendorAndStash");
            string mapDevCode = File.ReadAllText(Path.Combine(rootDir, "ForbiddenRitesSuite", "ForbiddenRitesBot", "MapDeviceTask.cs"));
            string sellerCode = File.ReadAllText(Path.Combine(rootDir, "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.TradeSeller.cs"));

            int flaskIdx = botCode.IndexOf("new FlaskAndDefenseTask()", StringComparison.Ordinal);
            int sellerIdx = botCode.IndexOf("new TradeSellerTask()", StringComparison.Ordinal);
            bool wiringOk = flaskIdx > 0 && sellerIdx > flaskIdx &&
                            stashCode.Contains("TradeSellerTask.HasActiveTrade") &&
                            mapDevCode.Contains("TradeSellerTask.HasActiveTrade") &&
                            sellerCode.Contains("DryRunStageVerify") &&
                            sellerCode.Contains("LiveAutoAccept") &&
                            sellerCode.Contains("VerifyOtherOfferItems") &&
                            sellerCode.Contains("MapDeviceTask.FindActiveUncompletedMapPortal");

            bool passGates = defaultsOk && wiringOk;
            if (passGates) s_passed++;
            Console.WriteLine($"[{(passGates ? "PASS" : "FAIL")}] TS4 TradeSellerMode Gates & Wiring: Defaults={defaultsOk}, Wiring={wiringOk}");

            // 5. poe2pricer-extracts non-gear pricing (Waystones T15-16, Tablets, Jewels, Runes/Soul Cores, Inscribed Ultimatums)
            s_total++;
            var counts = Poe2MarketAndMerchantEngine.GetLoadedPricerExtractCounts();
            var t16Waystone = CreateMockItem(new MockItemDef
            {
                Address = 0x21001, Name = "Waystone", FullName = "Waystone (Tier 16)", Class = "Waystone",
                Metadata = "Metadata/Items/Maps/MapTier16", Rarity = Rarity.Rare, IsIdentified = true, MapTier = 16,
                Stats = new Dictionary<StatTypeGGG, int> { { StatTypeGGG.MaximumLife, 1 }, { StatTypeGGG.MaximumMana, 1 }, { StatTypeGGG.Strength, 1 }, { StatTypeGGG.Intelligence, 1 } }
            });
            var t14Waystone = CreateMockItem(new MockItemDef
            {
                Address = 0x21002, Name = "Waystone", FullName = "Waystone (Tier 14)", Class = "Waystone",
                Metadata = "Metadata/Items/Maps/MapTier14", Rarity = Rarity.Rare, IsIdentified = true, MapTier = 14
            });
            var breachTablet = CreateMockItem(new MockItemDef
            {
                Address = 0x21003, Name = "Breach Tablet", FullName = "Breach Tablet", Class = "Tablet",
                Metadata = "Metadata/Items/TowerAugment/BreachAugment", Rarity = Rarity.Magic, IsIdentified = true,
                Stats = new Dictionary<StatTypeGGG, int> { { StatTypeGGG.MaximumLife, 10 }, { StatTypeGGG.MaximumMana, 10 } }
            });
            var soulCore = CreateMockItem(new MockItemDef
            {
                Address = 0x21004, Name = "Soul Core of Azcapa", FullName = "Soul Core of Azcapa", Class = "SoulCore",
                Metadata = "Metadata/Items/SoulCores/SoulCoreAzcapa", Rarity = Rarity.Normal, IsIdentified = true
            });
            var jewel = CreateMockItem(new MockItemDef
            {
                Address = 0x21005, Name = "Sapphire", FullName = "Sapphire", Class = "Jewel",
                Metadata = "Metadata/Items/Jewels/JewelInt", Rarity = Rarity.Rare, IsIdentified = true,
                Stats = new Dictionary<StatTypeGGG, int> { { StatTypeGGG.MaximumEnergyShield, 15 }, { StatTypeGGG.SpellDamagePosPct, 12 }, { StatTypeGGG.FireDamageResistancePct, 10 } }
            });
            var ultimatum = CreateMockItem(new MockItemDef
            {
                Address = 0x21006, Name = "Inscribed Ultimatum", FullName = "Inscribed Ultimatum", Class = "Inscribed Ultimatum",
                Metadata = "Metadata/Items/Ultimatum/UltimatumKey", Rarity = Rarity.Normal, IsIdentified = true
            });

            double pT16 = Poe2MarketAndMerchantEngine.EstimateNonGearExaltValue(t16Waystone, out _);
            double pT14 = Poe2MarketAndMerchantEngine.EstimateNonGearExaltValue(t14Waystone, out _);
            double pTab = Poe2MarketAndMerchantEngine.EstimateNonGearExaltValue(breachTablet, out _);
            double pCore = Poe2MarketAndMerchantEngine.EstimateNonGearExaltValue(soulCore, out _);
            double pJewel = Poe2MarketAndMerchantEngine.EstimateNonGearExaltValue(jewel, out _);
            double pUlt = Poe2MarketAndMerchantEngine.EstimateNonGearExaltValue(ultimatum, out _);
            var qCore = Poe2MarketAndMerchantEngine.ComputeMerchantPrice(soulCore, s);

            bool passPricer = counts.Runes >= 33 && counts.TabletKinds >= 8 && counts.TabletMods >= 75 && counts.WaystoneMods >= 32 &&
                              pT16 >= 25.0 && pT14 == 0.0 && pTab >= 18.0 && pCore >= 100.0 && pJewel >= 10.0 && pUlt >= 4.0 &&
                              qCore.ShouldListInMerchant;
            if (passPricer) s_passed++;
            Console.WriteLine($"[{(passPricer ? "PASS" : "FAIL")}] TS5 poe2pricer-extracts Non-Gear Pricing: Extracts=({counts.Runes}/{counts.TabletKinds}/{counts.TabletMods}/{counts.WaystoneMods}), T16={pT16}, T14={pT14}, Tab={pTab}, Core={pCore}, Jewel={pJewel}, Ult={pUlt}, MerchantList={qCore.ShouldListInMerchant}");
        }

        static void TestBotLearnerService()
        {
            Console.WriteLine("\n--- TEST SUITE 22: BotLearnerService (Phase 1 + Phase 2 Clamps, Invariants & Persistence) ---");
            string tempDir = Path.Combine(Path.GetTempPath(), "BotLearnerTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                BotLearnerService.Initialize(tempDir);

                // 1. ShouldBlockSixModOrVaal (N < 5 cold-start, N >= 5 high death EWMA, T15 < 4 Vaal) & GetDynamicStepDownMapCount
                s_total++;
                for (int i = 0; i < 4; i++)
                {
                    BotLearnerService.RecordMapOutcome(new MapOutcomeRecord
                    {
                        WaystoneTier = 15,
                        IsSixMod = true,
                        DeathsInMap = 1,
                        FarmingProfitExDelta = 10.0
                    });
                }
                bool coldStartAllowsSixMod = !BotLearnerService.ShouldBlockSixModOrVaal(10);
                bool lowT15BlocksVaal = BotLearnerService.ShouldBlockSixModOrVaal(3);
                int stepDownDefault = BotLearnerService.GetDynamicStepDownMapCount(false);
                int stepDownBackToBack = BotLearnerService.GetDynamicStepDownMapCount(true);

                BotLearnerService.RecordMapOutcome(new MapOutcomeRecord
                {
                    WaystoneTier = 15,
                    IsSixMod = true,
                    DeathsInMap = 1,
                    FarmingProfitExDelta = 10.0
                });
                bool highDeathBlocksSixMod = BotLearnerService.ShouldBlockSixModOrVaal(10);
                int stepDownHighRisk = BotLearnerService.GetDynamicStepDownMapCount(false);
                bool passSixMod = coldStartAllowsSixMod && lowT15BlocksVaal &&
                                  stepDownDefault == 2 && stepDownBackToBack == 3 &&
                                  highDeathBlocksSixMod && stepDownHighRisk == 3 &&
                                  BotLearnerService.GetSixModSampleCount() == 5 &&
                                  BotLearnerService.GetSixModDeathEwma() >= 0.25;
                if (passSixMod) s_passed++;
                Console.WriteLine($"[{(passSixMod ? "PASS" : "FAIL")}] BL1 SixMod/Vaal Gate & StepDown: ColdAllow={coldStartAllowsSixMod}, LowT15Blk={lowT15BlocksVaal}, HighRiskBlk={highDeathBlocksSixMod}, StepDown=({stepDownDefault}/{stepDownBackToBack}/{stepDownHighRisk})");

                // 2. GetAtlasFarmMultipliers (1.0 until N >= 10, clamped [0.65, 1.40]) & ScoreAtlasNodeAttributes ordering
                s_total++;
                var coldMults = BotLearnerService.GetAtlasFarmMultipliers();
                bool coldMultsDefault = Math.Abs(coldMults.BossMult - 1.0) < 1e-9 &&
                                        Math.Abs(coldMults.IrradiatedMult - 1.0) < 1e-9 &&
                                        Math.Abs(coldMults.CorruptedMult - 1.0) < 1e-9 &&
                                        Math.Abs(coldMults.LeagueMult - 1.0) < 1e-9;

                for (int i = 0; i < 12; i++)
                {
                    BotLearnerService.RecordMapOutcome(new MapOutcomeRecord
                    {
                        WaystoneTier = 15,
                        HasBoss = true,
                        IsIrradiated = true,
                        IsCorrupted = false,
                        LeagueMechanicCount = 2,
                        FarmingProfitExDelta = 1e9,
                        T15PlusWaystonesDropped = 100,
                        DeathsInMap = 0
                    });
                    BotLearnerService.RecordMapOutcome(new MapOutcomeRecord
                    {
                        WaystoneTier = 15,
                        HasBoss = false,
                        IsIrradiated = false,
                        IsCorrupted = true,
                        LeagueMechanicCount = 0,
                        FarmingProfitExDelta = double.NaN,
                        DeathsInMap = 3
                    });
                }

                var warmMults = BotLearnerService.GetAtlasFarmMultipliers();
                bool multsBounded = double.IsFinite(warmMults.BossMult) && warmMults.BossMult >= 0.65 && warmMults.BossMult <= 1.40 &&
                                    double.IsFinite(warmMults.IrradiatedMult) && warmMults.IrradiatedMult >= 0.65 && warmMults.IrradiatedMult <= 1.40 &&
                                    double.IsFinite(warmMults.CorruptedMult) && warmMults.CorruptedMult >= 0.65 && warmMults.CorruptedMult <= 1.40 &&
                                    double.IsFinite(warmMults.LeagueMult) && warmMults.LeagueMult >= 0.65 && warmMults.LeagueMult <= 1.40;

                double nexusScore = AtlasProgressionService.ScoreAtlasNodeAttributes(1, true, false, false, false, false, false, 0, false, 100.0);
                double towerScore = AtlasProgressionService.ScoreAtlasNodeAttributes(0, false, true, false, false, false, false, 0, false, 100.0);
                double bossScore = AtlasProgressionService.ScoreAtlasNodeAttributes(0, false, false, true, false, false, false, 0, false, 100.0);
                bool orderingPreserved = nexusScore > towerScore && towerScore > bossScore;

                bool passAtlas = coldMultsDefault && multsBounded && orderingPreserved;
                if (passAtlas) s_passed++;
                Console.WriteLine($"[{(passAtlas ? "PASS" : "FAIL")}] BL2 Atlas Multipliers & Ordering: ColdDefault={coldMultsDefault}, Bounded={multsBounded}, Order(Nexus={nexusScore:F0}>Tower={towerScore:F0}>Boss={bossScore:F0})={orderingPreserved}");

                // 3. SelectUndercutPercent, GetRareCalibrationMultiplier (NaN/Inf safe & clamped), ScoreFaustusPairThompson
                s_total++;
                int coldUndercut = BotLearnerService.SelectUndercutPercent("Unique");
                double coldRareMult = BotLearnerService.GetRareCalibrationMultiplier("Body Armour", "High");

                int[] arms = { 5, 10, 15, 20, 25 };
                for (int i = 0; i < 10; i++)
                {
                    int arm = arms[i % arms.Length];
                    BotLearnerService.RecordMerchantSaleOrExpiry("Unique", arm, i == 0 ? double.NaN : 25.0 + arm, sold: true);
                }
                int warmUndercut = BotLearnerService.SelectUndercutPercent("Unique");
                bool validArm = Array.IndexOf(arms, warmUndercut) >= 0;

                BotLearnerService.RecordRareValuationSample("Body Armour", "High", double.NaN, 10.0);
                BotLearnerService.RecordRareValuationSample("Body Armour", "High", double.PositiveInfinity, 10.0);
                BotLearnerService.RecordRareValuationSample("Body Armour", "High", -5.0, 10.0);
                for (int i = 0; i < 6; i++)
                {
                    BotLearnerService.RecordRareValuationSample("Body Armour", "High", 1000.0, 5.0);
                }
                double warmRareMult = BotLearnerService.GetRareCalibrationMultiplier("Body Armour", "High");

                BotLearnerService.RecordFaustusPairOutcome("Divine Orb<-Exalted Orb", true, double.NaN);
                BotLearnerService.RecordFaustusPairOutcome("Divine Orb<-Exalted Orb", false, 30.0);
                double faustusScore = BotLearnerService.ScoreFaustusPairThompson("Divine Orb<-Exalted Orb");

                bool passMarket = coldUndercut == 15 && Math.Abs(coldRareMult - 1.0) < 1e-9 &&
                                  validArm &&
                                  double.IsFinite(warmRareMult) && warmRareMult >= 0.6 && warmRareMult <= 1.8 &&
                                  double.IsFinite(faustusScore) && faustusScore >= 0.0 && faustusScore <= 1.0;
                if (passMarket) s_passed++;
                Console.WriteLine($"[{(passMarket ? "PASS" : "FAIL")}] BL3 Market Bandits & Clamps: ColdUndercut={coldUndercut}, WarmUndercut={warmUndercut}, RareMult={warmRareMult:F2}, Faustus={faustusScore:F3}");

                // 4. SaveListedMerchantItems / LoadListedMerchantItems + FlushToDisk round-trip & corrupt-JSON fallback
                s_total++;
                var nowUtc = new DateTime(2026, 12, 6, 0, 15, 0, DateTimeKind.Utc);
                var tsIn = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase) { { "item_key_1", nowUtc } };
                var stIn = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { { "item_key_1", 2 } };
                BotLearnerService.SaveListedMerchantItems(tsIn, stIn);
                BotLearnerService.FlushToDisk();

                string learnerSubdir = Path.Combine(tempDir, "Learner");
                bool filesExist = File.Exists(Path.Combine(learnerSubdir, "MapOutcomes.jsonl")) &&
                                  File.Exists(Path.Combine(learnerSubdir, "WaystoneLearnerState.json")) &&
                                  File.Exists(Path.Combine(learnerSubdir, "MarketLearnerState.json")) &&
                                  File.Exists(Path.Combine(learnerSubdir, "ListedMerchantItems.json"));

                BotLearnerService.LoadFromDisk();
                BotLearnerService.LoadListedMerchantItems(out var tsOut, out var stOut);
                bool roundTripOk = filesExist &&
                                   tsOut.TryGetValue("item_key_1", out var dtOut) && dtOut == nowUtc &&
                                   stOut.TryGetValue("item_key_1", out var stageOut) && stageOut == 2;

                // Corrupt JSON fallback
                File.WriteAllText(Path.Combine(learnerSubdir, "WaystoneLearnerState.json"), "{corrupt_json");
                File.WriteAllText(Path.Combine(learnerSubdir, "MarketLearnerState.json"), "{corrupt_json");
                File.WriteAllText(Path.Combine(learnerSubdir, "ListedMerchantItems.json"), "{corrupt_json");
                BotLearnerService.LoadFromDisk();
                BotLearnerService.LoadListedMerchantItems(out var corruptTs, out var corruptSt);
                var corruptMults = BotLearnerService.GetAtlasFarmMultipliers();
                bool corruptFallbackOk = corruptTs.Count == 0 && corruptSt.Count == 0 &&
                                         Math.Abs(corruptMults.BossMult - 1.0) < 1e-9 &&
                                         BotLearnerService.SelectUndercutPercent("Unique") == 15 &&
                                         Math.Abs(BotLearnerService.GetRareCalibrationMultiplier("Body Armour", "High") - 1.0) < 1e-9;

                bool passPersistence = roundTripOk && corruptFallbackOk;
                if (passPersistence) s_passed++;
                Console.WriteLine($"[{(passPersistence ? "PASS" : "FAIL")}] BL4 Persistence & Corrupt Fallback: RoundTrip={roundTripOk}, CorruptFallback={corruptFallbackOk}");
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }

        static void TestAtlasProgressionAndQuestAutomation()
        {
            Console.WriteLine("\n--- TEST SUITE 23: Atlas Progression, Fog-Frontier, Boss Key Policy & Hub/MapDevice Wiring ---");

            // 1. Fog-Frontier outward scoring
            s_total++;
            double fog3 = AtlasProgressionService.ScoreFogFrontierBonus(3, fogFrontierMode: true, distanceToAnchor: 50.0);
            double fog0 = AtlasProgressionService.ScoreFogFrontierBonus(0, fogFrontierMode: true, distanceToAnchor: 10.0);
            double fogDisabled = AtlasProgressionService.ScoreFogFrontierBonus(3, fogFrontierMode: false, distanceToAnchor: 50.0);
            double attrFog = AtlasProgressionService.ScoreAtlasNodeAttributes(
                0, false, false, false, false, false, false, 0, false, 100.0,
                fogFrontierMode: true, unrevealedConnectedCount: 2);
            double attrAnchored = AtlasProgressionService.ScoreAtlasNodeAttributes(
                0, false, false, false, false, false, false, 0, false, 100.0,
                fogFrontierMode: false, unrevealedConnectedCount: 2);
            bool passFog = fog3 > fog0 && Math.Abs(fogDisabled) < 1e-9 && attrFog > attrAnchored + 5000.0;
            if (passFog) s_passed++;
            Console.WriteLine($"[{(passFog ? "PASS" : "FAIL")}] AP1 Fog-Frontier Scoring: Fog3={fog3:F0}, Fog0={fog0:F0}, AttrFog={attrFog:F0} > AttrAnchored={attrAnchored:F0}");

            // 2. Boss Key 1st-completion vs Duplicate policy
            s_total++;
            bool defaultFarmDupes = ForbiddenRitesSettings.Instance.FarmDuplicateBossKeys;
            bool questWithdraw = TownVendorAndStashTask.ShouldWithdrawBossKey("Breachstone", true, false, false);
            bool dupeHold = !TownVendorAndStashTask.ShouldWithdrawBossKey("Breachstone", false, false, false);
            bool farmWithdraw = TownVendorAndStashTask.ShouldWithdrawBossKey("Breachstone", false, true, false);
            bool alreadyHeldSkip = !TownVendorAndStashTask.ShouldWithdrawBossKey("Breachstone", true, true, true);
            bool passBossKey = !defaultFarmDupes && questWithdraw && dupeHold && farmWithdraw && alreadyHeldSkip;
            if (passBossKey) s_passed++;
            Console.WriteLine($"[{(passBossKey ? "PASS" : "FAIL")}] AP2 Boss Key Policy: DefaultFarmDupes={defaultFarmDupes}, Quest1st={questWithdraw}, DupeHold={dupeHold}, FarmMode={farmWithdraw}, HeldSkip={alreadyHeldSkip}");

            // 3. Source & Wiring Invariants (Withered Willow fix, Multi-Goal BFS, EndgameHubUnlockTask, MapDeviceTask, Telemetry)
            s_total++;
            string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            string atlasSrc = File.ReadAllText(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot", "AtlasProgressionService.cs"));
            string hubSrc = File.ReadAllText(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot", "Task.EndgameHubUnlock.cs"));
            string mapDevSrc = File.ReadAllText(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot", "MapDeviceTask.cs"));
            string mcpSrc = File.ReadAllText(Path.Combine(root, "DPBMcpEval", "McpHttpServer.cs"));
            string snapSrc = File.ReadAllText(Path.Combine(root, "Dpb2Supervisor", "Dpb2Supervisor.Core", "Models", "HealthSnapshot.cs"));

            bool willowFixed = atlasSrc.Contains("never conflate \"The Withered Willow\"") &&
                               atlasSrc.Contains("ComputeAtlasHopDistancesToGoals") &&
                               atlasSrc.Contains("IsExpeditionCalderaNode") &&
                               atlasSrc.Contains("GetActiveEndgameQuestsSummary");
            bool hubFixed = hubSrc.Contains("if (res == LokiPoe.InGameState.TakeWaypointResult.None)") &&
                            !hubSrc.Contains("if (LokiPoe.InGameState.AtlasUi.IsOpened)\r\n            {\r\n                _attemptedHubs.Add(targetHub);") &&
                            !hubSrc.Contains("if (LokiPoe.InGameState.AtlasUi.IsOpened)\n            {\n                _attemptedHubs.Add(targetHub);");
            bool mapDevWired = mapDevSrc.Contains("TryActivateTowerRelaysAsync") &&
                               mapDevSrc.Contains("TryRevealEndgameContentIconAsync") &&
                               mapDevSrc.Contains("TryAllocateMasterPointsAsync") &&
                               mapDevSrc.Contains("\"Doryani\"") &&
                               mapDevSrc.Contains("\"Jado\"");
            bool telemetryWired = mcpSrc.Contains("[\"AtlasPhase\"]") &&
                                  mcpSrc.Contains("[\"TargetTierRange\"]") &&
                                  mcpSrc.Contains("[\"CurrentAtlasGoal\"]") &&
                                  mcpSrc.Contains("[\"ActiveEndgameQuests\"]") &&
                                  snapSrc.Contains("AtlasPhase") &&
                                  snapSrc.Contains("ActiveEndgameQuests");

            string stashSrc = ReadPartialSources(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot"), "Task.TownVendorAndStash");
            bool bossKeyIndependent = stashSrc.Contains("// 2b. Boss/Pinnacle Key 1st-completion withdrawal (independent of tablet count)") &&
                                      stashSrc.Contains("bool anyBossKeyNeeded =");
            bool masterAllocResetFixed = !mapDevSrc.Contains("return true;\r\n            }\r\n\r\n            if (!LokiPoe.InGameState.AtlasUi.IsOpened)\r\n                _hildaAllocAttemptedThisOpen = false;") &&
                                         !mapDevSrc.Contains("return true;\n            }\n\n            if (!LokiPoe.InGameState.AtlasUi.IsOpened)\n                _hildaAllocAttemptedThisOpen = false;");

            bool passWiring = willowFixed && hubFixed && mapDevWired && telemetryWired && bossKeyIndependent && masterAllocResetFixed;
            if (passWiring) s_passed++;
            Console.WriteLine($"[{(passWiring ? "PASS" : "FAIL")}] AP3 Full-Stack Wiring: Willow+MultiBfs={willowFixed}, HubFix={hubFixed}, MapDev(Relay/Icons/Masters+Reset)={mapDevWired && masterAllocResetFixed}, BossKeyIndep={bossKeyIndependent}, Telemetry={telemetryWired}");
        }

        static void TestPoiAndDeliriumBossRushTelemetry()
        {
            Console.WriteLine("\n--- TEST SUITE 24: DeliriumBossRush False-Arena Pivot, POI Scorecard & Live Telemetry ---");

            // 1. DeliriumBossRush landmark matching (BossLeaguePrecursorBeacon + MapBossArena + non-boss exclusion)
            s_total++;
            var beaconLm = new Poe2RadarLandmarkScanner.DiscoveredLandmark
            {
                Label = "SleepingPOI:Precursor Beacon",
                TilePath = "Metadata/MiscellaneousObjects/BossLeaguePrecursorBeacon",
                Category = Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus,
                WalkablePosition = new Vector2i(473, 1640)
            };
            var arenaLm = new Poe2RadarLandmarkScanner.DiscoveredLandmark
            {
                Label = "MapBossArena",
                TilePath = "Metadata/Terrain/Galleries/MapBossArena",
                Category = Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus,
                WalkablePosition = new Vector2i(1194, 1368)
            };
            var strongboxLm = new Poe2RadarLandmarkScanner.DiscoveredLandmark
            {
                Label = "SleepingPOI:Strongbox",
                TilePath = "Metadata/Chests/StrongBoxes/Strongbox",
                Category = Poe2RadarLandmarkScanner.LandmarkCategory.OptionalOrSide,
                WalkablePosition = new Vector2i(200, 200)
            };
            bool passLmMatch = ZoneExplorerTask.IsDeliriumBossRushLandmark(beaconLm) &&
                               ZoneExplorerTask.IsDeliriumBossRushLandmark(arenaLm) &&
                               !ZoneExplorerTask.IsDeliriumBossRushLandmark(strongboxLm) &&
                               !ZoneExplorerTask.IsDeliriumBossRushLandmark(null);
            if (passLmMatch) s_passed++;
            Console.WriteLine($"[{(passLmMatch ? "PASS" : "FAIL")}] POI1 DeliriumBossRush Landmarks: Beacon={ZoneExplorerTask.IsDeliriumBossRushLandmark(beaconLm)}, Arena={ZoneExplorerTask.IsDeliriumBossRushLandmark(arenaLm)}, StrongboxExcluded={!ZoneExplorerTask.IsDeliriumBossRushLandmark(strongboxLm)}");

            // 2. False MapBossArena arrival detection (Caldera repro: {1194, 1368} empty while boss is at {483, 1644})
            s_total++;
            var emptyBossList = new[] { new Vector2i(483, 1644) };
            var nearbyBossList = new[] { new Vector2i(1180, 1350) };
            bool falseArenaDismissed = ZoneExplorerTask.IsFalseMapBossArenaArrival(arenaLm, new Vector2i(1130, 1368), emptyBossList);
            bool realArenaKept = !ZoneExplorerTask.IsFalseMapBossArenaArrival(arenaLm, new Vector2i(1130, 1368), nearbyBossList);
            bool farArenaNotDismissed = !ZoneExplorerTask.IsFalseMapBossArenaArrival(arenaLm, new Vector2i(900, 1368), emptyBossList);
            bool beaconNotDismissed = !ZoneExplorerTask.IsFalseMapBossArenaArrival(beaconLm, new Vector2i(470, 1640), Array.Empty<Vector2i>());
            bool passFalseArena = falseArenaDismissed && realArenaKept && farArenaNotDismissed && beaconNotDismissed;
            if (passFalseArena) s_passed++;
            Console.WriteLine($"[{(passFalseArena ? "PASS" : "FAIL")}] POI2 False MapBossArena Guard: EmptyDismiss={falseArenaDismissed}, RealKept={realArenaKept}, FarKept={farArenaNotDismissed}, BeaconKept={beaconNotDismissed}");

            // 3. Per-map POI & Delirium Scorecard state transitions
            s_total++;
            const uint testHash1 = 0xDEAD0001u;
            const uint testHash2 = 0xDEAD0002u;
            AtlasProgressionService.ResetPoiScorecard(testHash1);
            AtlasProgressionService.ResetPoiScorecard(testHash2);

            AtlasProgressionService.RecordPoiDiscovered(testHash1, 101, "Delirium");
            bool stateActive = AtlasProgressionService.GetDeliriumState(testHash1) == DeliriumMapState.Active;
            AtlasProgressionService.MarkTimedDeliriumMirrorActivated(testHash1, new Vector2i(100, 200));
            bool stateBossRush = AtlasProgressionService.GetDeliriumState(testHash1) == DeliriumMapState.BossRush;
            AtlasProgressionService.RecordPoiDiscovered(testHash1, 102, "Breach");
            AtlasProgressionService.RecordPoiDeferred(testHash1, 102);
            AtlasProgressionService.RecordPoiCompleted(testHash1, 101);
            AtlasProgressionService.RecordPoiFailed(testHash1, 103);
            AtlasProgressionService.RecordPoiFailed(testHash1, 104);
            AtlasProgressionService.RecordPoiCompleted(testHash1, 104); // Completing a previously failed POI clears FailedIds
            AtlasProgressionService.MarkDeliriumCompleted(testHash1);
            string summary1 = AtlasProgressionService.GetMapPoiSummary(testHash1);
            AtlasProgressionService.MarkDeliriumTimedOut(testHash2);
            bool stateTimedOut = AtlasProgressionService.GetDeliriumState(testHash2) == DeliriumMapState.TimedOut;

            // Verify non-Delirium node travel BossRush does not falsely mark DeliriumState=BossRush
            const uint testHash3 = 0xDEAD0003u;
            AtlasProgressionService.ResetPoiScorecard(testHash3);
            var rushProp = typeof(AtlasProgressionService).GetProperty(
                "IsActiveNodeTravelBossRush",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            bool prevNodeTravelRush = AtlasProgressionService.IsActiveNodeTravelBossRush;
            bool nonDeliriumRushUnmarked = false;
            try
            {
                rushProp?.SetValue(null, true, null);
                AtlasProgressionService.RefreshDeliriumScorecardState(testHash3);
                nonDeliriumRushUnmarked = AtlasProgressionService.GetDeliriumState(testHash3) == DeliriumMapState.None;
            }
            finally
            {
                rushProp?.SetValue(null, prevNodeTravelRush, null);
                AtlasProgressionService.ResetPoiScorecard(testHash3);
            }

            // Verify BossLeaguePrecursorBeacon landmark priority matches both Label and TilePath
            var labelOnlyBeacon = new Poe2RadarLandmarkScanner.DiscoveredLandmark
            {
                Label = "SleepingPOI:BossLeaguePrecursorBeacon",
                TilePath = string.Empty,
                Category = Poe2RadarLandmarkScanner.LandmarkCategory.QuestOrBossBonus,
                WalkablePosition = new Vector2i(10, 10)
            };
            bool beaconLabelMatched = ZoneExplorerTask.IsBossLeaguePrecursorBeaconLandmark(labelOnlyBeacon);

            var counts1 = AtlasProgressionService.GetPoiCounts(testHash1);
            bool passScorecard = stateActive && stateBossRush && stateTimedOut &&
                                 nonDeliriumRushUnmarked && beaconLabelMatched &&
                                 counts1 == (4, 2, 1, 1) &&
                                 summary1 == "Delirium=Completed | Disc=4 Comp=2 Def=1 Fail=1";
            AtlasProgressionService.ResetPoiScorecard(testHash1);
            AtlasProgressionService.ResetPoiScorecard(testHash2);
            if (passScorecard) s_passed++;
            Console.WriteLine($"[{(passScorecard ? "PASS" : "FAIL")}] POI3 Scorecard: Active={stateActive}, BossRush={stateBossRush}, TimedOut={stateTimedOut}, NonDeliriumUnmarked={nonDeliriumRushUnmarked}, BeaconLabel={beaconLabelMatched}, Summary='{summary1}'");

            // 4. Live Telemetry & Dashboard Wiring
            s_total++;
            string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            string mcpSrc = File.ReadAllText(Path.Combine(root, "DPBMcpEval", "McpHttpServer.cs"));
            string snapSrc = File.ReadAllText(Path.Combine(root, "Dpb2Supervisor", "Dpb2Supervisor.Core", "Models", "HealthSnapshot.cs"));
            string htmlSrc = File.ReadAllText(Path.Combine(root, "Dpb2Supervisor", "Dpb2Supervisor.App", "wwwroot", "index.html"));
            string appJsPath = Path.Combine(root, "Dpb2Supervisor", "Dpb2Supervisor.App", "wwwroot", "app.js");
            string assetsDir = Path.Combine(root, "Dpb2Supervisor", "Dpb2Supervisor.App", "wwwroot", "assets");
            string jsSrc = File.Exists(appJsPath)
                ? File.ReadAllText(appJsPath)
                : (Directory.Exists(assetsDir)
                    ? string.Join("\n", Directory.GetFiles(assetsDir, "*.js").Select(File.ReadAllText))
                    : string.Empty);
            string endgameSrc = File.ReadAllText(Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot", "EndgameMapTask.cs"));

            bool mcpWired = mcpSrc.Contains("[\"MonstersRemaining\"]") &&
                            mcpSrc.Contains("[\"DeliriumActive\"]") &&
                            mcpSrc.Contains("[\"DeliriumBossRushActive\"]") &&
                            mcpSrc.Contains("[\"MapPoiSummary\"]");
            bool snapWired = snapSrc.Contains("MonstersRemaining") &&
                             snapSrc.Contains("DeliriumActive") &&
                             snapSrc.Contains("DeliriumBossRushActive") &&
                             snapSrc.Contains("MapPoiSummary");
            bool uiWired = File.Exists(appJsPath)
                ? (htmlSrc.Contains("monsters-remaining") &&
                   htmlSrc.Contains("delirium-state") &&
                   htmlSrc.Contains("map-poi-summary") &&
                   jsSrc.Contains("monstersRemaining") &&
                   jsSrc.Contains("deliriumBossRushActive") &&
                   jsSrc.Contains("mapPoiSummary"))
                : (htmlSrc.Contains("/assets/") &&
                   Directory.Exists(assetsDir) &&
                   Directory.GetFiles(assetsDir, "*.js").Length > 0);
            bool scorecardLogged = endgameSrc.Contains("LogPoiScorecard");
            bool passTelemetry = mcpWired && snapWired && uiWired && scorecardLogged;
            if (passTelemetry) s_passed++;
            Console.WriteLine($"[{(passTelemetry ? "PASS" : "FAIL")}] POI4 Telemetry & UI Wiring: Mcp={mcpWired}, Snapshot={snapWired}, Dashboard={uiWired}, EndgameScorecard={scorecardLogged}");
        }

        static void TestDeliriumLifecycleFixes()
        {
            Console.WriteLine("\n--- TEST SUITE 25: Delirium Lifecycle, Bounded Retry, Pathing & Sprint Suppression ---");

            // 1. Timeout sync & TimedOut -> Completed recovery
            s_total++;
            const uint hRecover = 0xDEAD0099u;
            AtlasProgressionService.ResetPoiScorecard(hRecover);
            AtlasProgressionService.MarkTimedDeliriumMirrorActivated(hRecover, new Vector2i(10, 10));
            AtlasProgressionService.MarkDeliriumTimedOut(hRecover);
            bool wasTimedOut = AtlasProgressionService.GetDeliriumState(hRecover) == DeliriumMapState.TimedOut;
            MapSessionStateStore.RecordDeliriumFinished(hRecover);
            AtlasProgressionService.RefreshDeliriumScorecardState(hRecover);
            bool recoveredToCompleted = AtlasProgressionService.GetDeliriumState(hRecover) == DeliriumMapState.Completed;
            AtlasProgressionService.ResetPoiScorecard(hRecover);
            bool passTimeoutSync = AtlasProgressionService.TimedDeliriumMirrorSprintTimeoutMs == 45000 &&
                                   wasTimedOut && recoveredToCompleted;
            if (passTimeoutSync) s_passed++;
            Console.WriteLine($"[{(passTimeoutSync ? "PASS" : "FAIL")}] DEL1 Timeout Sync & Recovery: TimeoutMs={AtlasProgressionService.TimedDeliriumMirrorSprintTimeoutMs}, WasTimedOut={wasTimedOut}, Recovered={recoveredToCompleted}");

            // 2. EndgameMapTask bounded retry & latch verification
            s_total++;
            var attempt1Fail = EndgameMapTask.EvaluateDeliriumFinishOutcome(deliriumStillActive: true, attemptCount: 1);
            var attempt2Fail = EndgameMapTask.EvaluateDeliriumFinishOutcome(deliriumStillActive: true, attemptCount: 2);
            var attempt3Fail = EndgameMapTask.EvaluateDeliriumFinishOutcome(deliriumStillActive: true, attemptCount: 3);
            var attempt1Pass = EndgameMapTask.EvaluateDeliriumFinishOutcome(deliriumStillActive: false, attemptCount: 1);
            bool holdOnRetry1 = EndgameMapTask.ShouldHoldExitForDeliriumRetry(0xDEAD0098u, 0u, 1);
            bool holdOnRetry2 = EndgameMapTask.ShouldHoldExitForDeliriumRetry(0xDEAD0098u, 0u, 2);
            bool releaseAtMax = !EndgameMapTask.ShouldHoldExitForDeliriumRetry(0xDEAD0098u, 0u, 3);
            bool releaseWhenLatched = !EndgameMapTask.ShouldHoldExitForDeliriumRetry(0xDEAD0098u, 0xDEAD0098u, 1);
            bool passRetryLatch = !attempt1Fail.ShouldLatchAreaHash && !attempt1Fail.ShouldMarkCompleted &&
                                  !attempt2Fail.ShouldLatchAreaHash && !attempt2Fail.ShouldMarkCompleted &&
                                  attempt3Fail.ShouldLatchAreaHash && !attempt3Fail.ShouldMarkCompleted &&
                                  attempt1Pass.ShouldLatchAreaHash && attempt1Pass.ShouldMarkCompleted &&
                                  holdOnRetry1 && holdOnRetry2 && releaseAtMax && releaseWhenLatched;
            if (passRetryLatch) s_passed++;
            Console.WriteLine($"[{(passRetryLatch ? "PASS" : "FAIL")}] DEL2 Bounded Retry Latch: A1Fail={attempt1Fail}, A3Fail={attempt3Fail}, A1Pass={attempt1Pass}");

            // 3. Fracturing Mirror on-path restriction & Augury lever whitelist
            s_total++;
            Vector2i origin = new Vector2i(10, 10);
            Vector2i myPos = new Vector2i(110, 10);
            bool pointBlankBehindOk = LootAndInteractTask.IsFracturingMirrorOnPath(myPos, new Vector2i(95, 10), origin, 15f);
            bool behind30Rejected = !LootAndInteractTask.IsFracturingMirrorOnPath(myPos, new Vector2i(80, 10), origin, 30f);
            bool ahead25Ok = LootAndInteractTask.IsFracturingMirrorOnPath(myPos, new Vector2i(135, 10), origin, 25f);
            bool far50Rejected = !LootAndInteractTask.IsFracturingMirrorOnPath(myPos, new Vector2i(160, 10), origin, 50f);
            bool unknownOrigin25Rejected = !LootAndInteractTask.IsFracturingMirrorOnPath(myPos, new Vector2i(135, 10), Vector2i.Zero, 25f);
            bool leversWhitelisted = LootAndInteractTask.IsWhitelistedInDeliriumFogSprint("Lever", "Metadata/Terrain/Galleries/DoorLever") &&
                                     LootAndInteractTask.IsWhitelistedInDeliriumFogSprint("Waterways Lever", "Metadata/Terrain/WaterLevelLever") &&
                                     LootAndInteractTask.IsWhitelistedInDeliriumFogSprint("Prison Lever", "Metadata/Objects/PrisonLever") &&
                                     LootAndInteractTask.IsWhitelistedInDeliriumFogSprint("Switch", "Metadata/Objects/CryptSecretDoorSwitch") &&
                                     !LootAndInteractTask.IsWhitelistedInDeliriumFogSprint("Strongbox", "Metadata/Chests/StrongBoxes/Strongbox");
            bool passLootGuards = pointBlankBehindOk && behind30Rejected && ahead25Ok && far50Rejected && unknownOrigin25Rejected && leversWhitelisted;
            if (passLootGuards) s_passed++;
            Console.WriteLine($"[{(passLootGuards ? "PASS" : "FAIL")}] DEL3 Mirror On-Path & Levers: PointBlank={pointBlankBehindOk}, Behind30Rej={behind30Rejected}, Ahead25={ahead25Ok}, Far50Rej={far50Rejected}, UnknownOrig25Rej={unknownOrigin25Rejected}, Levers={leversWhitelisted}");

            // 4. Minimap boss icon filter & DeliriumFogSprint combat pull suppression
            s_total++;
            bool iconPass = ZoneExplorerTask.IsLiveBossMinimapIconName("MapBoss") &&
                            !ZoneExplorerTask.IsLiveBossMinimapIconName("BossCheckpoint") &&
                            !ZoneExplorerTask.IsLiveBossMinimapIconName("BossCheckpointActive") &&
                            !ZoneExplorerTask.IsLiveBossMinimapIconName("BossArena") &&
                            !ZoneExplorerTask.IsLiveBossMinimapIconName("BossDoor");
            bool pullPass = CombatTask.IsDeliriumFogSprintPullEligible(Rarity.Unique, 60f, isRogueExile: false) &&
                            !CombatTask.IsDeliriumFogSprintPullEligible(Rarity.Unique, 30f, isRogueExile: true) &&
                            !CombatTask.IsDeliriumFogSprintPullEligible(Rarity.Rare, 20f, isRogueExile: false) &&
                            !CombatTask.IsDeliriumFogSprintPullEligible(Rarity.Normal, 15f, isRogueExile: false) &&
                            CombatTask.IsDeliriumFogSprintPullEligible(Rarity.Normal, 11f, isRogueExile: false);
            bool passIconAndPull = iconPass && pullPass;
            if (passIconAndPull) s_passed++;
            Console.WriteLine($"[{(passIconAndPull ? "PASS" : "FAIL")}] DEL4 Boss Icon & Pull Suppression: IconFilter={iconPass}, PullFilter={pullPass}");
        }

        static string ReadPartialSources(string dir, string baseNameWithoutExt)
        {
            string exact = Path.Combine(dir, baseNameWithoutExt + ".cs");
            var files = Directory.Exists(dir)
                ? Directory.GetFiles(dir, baseNameWithoutExt + ".*.cs").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList()
                : new List<string>();
            if (File.Exists(exact)) files.Insert(0, exact);
            return string.Join(Environment.NewLine, files.Select(File.ReadAllText));
        }

        static string ResolveWorkspaceRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "ForbiddenRitesSuite")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "DPB2_Live")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            return Directory.GetCurrentDirectory();
        }

        static StatTypeGGG FindBestStat(params string[] preferredNames)
        {
            var all = Enum.GetValues(typeof(StatTypeGGG)).Cast<StatTypeGGG>().ToArray();
            foreach (string pref in preferredNames)
            {
                var exact = all.FirstOrDefault(s => s.ToString().Equals(pref, StringComparison.OrdinalIgnoreCase));
                if (!EqualityComparer<StatTypeGGG>.Default.Equals(exact, default))
                    return exact;
            }
            foreach (string pref in preferredNames)
            {
                var match = all.FirstOrDefault(s =>
                {
                    string n = s.ToString();
                    return n.Contains(pref, StringComparison.OrdinalIgnoreCase) &&
                           !n.Contains("Enemy", StringComparison.OrdinalIgnoreCase) &&
                           !n.Contains("Minion", StringComparison.OrdinalIgnoreCase) &&
                           !n.Contains("Monster", StringComparison.OrdinalIgnoreCase) &&
                           !n.Contains("Neg", StringComparison.OrdinalIgnoreCase) &&
                           !n.Contains("Less", StringComparison.OrdinalIgnoreCase) &&
                           !n.Contains("Leech", StringComparison.OrdinalIgnoreCase) &&
                           !n.Contains("Permyriad", StringComparison.OrdinalIgnoreCase);
                });
                if (!EqualityComparer<StatTypeGGG>.Default.Equals(match, default))
                    return match;
            }
            return default;
        }

        static void TestLichDecayRoutineAnd31668Fixes()
        {
            Console.WriteLine("\n--- TEST SUITE 26: LichDecayRoutine, Config-Driven Soul Extraction & DreamPoeBot 31668 Survival ---");
            string root = ResolveWorkspaceRoot();
            string routineDir = Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesRoutine");
            string botDir = Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot");

            // 1. LichDecayRoutineConfig.json & Runtime Config Contract
            s_total++;
            string cfgJsonPath = Path.Combine(routineDir, "LichDecayRoutineConfig.json");
            bool cfgExists = File.Exists(cfgJsonPath);
            var loadedCfg = LichDecayRoutineConfig.LoadFromFile(cfgJsonPath);
            var prevCfg = LichDecayRoutineConfig.Current;
            bool cfgValuesOk = false;
            bool cfgHelpersOk = false;
            try
            {
                LichDecayRoutineConfig.SetCurrentForTesting(loadedCfg);
                var cur = LichDecayRoutineConfig.Current;
                cfgValuesOk = cur != null &&
                              cur.SoulExtractionMinCharLevel == 41 &&
                              Math.Abs(cur.EnergyShieldEscapePercent - 55f) < 0.01f &&
                              Math.Abs(cur.BlinkTriggerEsPercent - 40f) < 0.01f &&
                              Math.Abs(cur.ProximalIntangibilityMinDist - 10f) < 0.01f &&
                              Math.Abs(cur.ProximalIntangibilityMaxDist - 14f) < 0.01f &&
                              cur.BossBeelineSuppressNormalEffigy;

                cfgHelpersOk = cur != null &&
                               cur.IsSoulExtractionName("Soul Extraction") &&
                               cur.IsSoulExtractionName("SoulExtraction") &&
                               !cur.IsSoulExtractionName("Essence Drain") &&
                               cur.IsDecaySupportName("Decay") &&
                               cur.IsDecaySupportName("  Decay  ") &&
                               !cur.IsDecaySupportName("Decaying Hex") &&
                               cur.IsDecayAura("skill_decay_debuff") &&
                               !cur.DecayAuraSubstrings.Any(a => a.Contains("soul_extraction", StringComparison.OrdinalIgnoreCase)) &&
                               !new LichDecayRoutineConfig().DecayAuraSubstrings.Any(a => a.Contains("soul_extraction", StringComparison.OrdinalIgnoreCase)) &&
                               cur.IsBeamHazardAura("twilightsorceror_fire_beam_damage");
            }
            finally
            {
                LichDecayRoutineConfig.SetCurrentForTesting(prevCfg);
            }
            bool passCfg = cfgExists && cfgValuesOk && cfgHelpersOk;
            if (passCfg) s_passed++;
            Console.WriteLine($"[{(passCfg ? "PASS" : "FAIL")}] LR1 LichDecayRoutineConfig: Exists={cfgExists}, Values={cfgValuesOk}, Helpers={cfgHelpersOk}");

            // 2. Dark Effigy Boss-Beeline Normal-Pack Suppression (still allows Rare/Unique/non-beeline)
            s_total++;
            object prevBeeline = AppDomain.CurrentDomain.GetData("ForbiddenRites_BossBeelineActive");
            bool beelineFlagRoundTrip = false;
            try
            {
                AppDomain.CurrentDomain.SetData("ForbiddenRites_BossBeelineActive", true);
                bool activeTrue = ForbiddenRitesRoutine.IsBossBeelineFlagActive();
                AppDomain.CurrentDomain.SetData("ForbiddenRites_BossBeelineActive", false);
                bool activeFalse = !ForbiddenRitesRoutine.IsBossBeelineFlagActive();
                beelineFlagRoundTrip = activeTrue && activeFalse;
            }
            finally
            {
                AppDomain.CurrentDomain.SetData("ForbiddenRites_BossBeelineActive", prevBeeline);
            }

            bool normalSuppressedOnBeeline = !ForbiddenRitesRoutine.ShouldDeployDarkEffigyForPack(
                autoDeployEnabled: true, hasRareOrBoss: false, isRitualActive: false,
                isDeliriumFogSprintActive: false, isBossBeelineActive: true,
                bossBeelineSuppressNormalEffigy: true, hostileCount: 6, manaPercent: 85f);
            bool rareAllowedOnBeeline = ForbiddenRitesRoutine.ShouldDeployDarkEffigyForPack(
                autoDeployEnabled: true, hasRareOrBoss: true, isRitualActive: false,
                isDeliriumFogSprintActive: false, isBossBeelineActive: true,
                bossBeelineSuppressNormalEffigy: true, hostileCount: 1, manaPercent: 85f);
            bool normalAllowedOffBeeline = ForbiddenRitesRoutine.ShouldDeployDarkEffigyForPack(
                autoDeployEnabled: true, hasRareOrBoss: false, isRitualActive: false,
                isDeliriumFogSprintActive: false, isBossBeelineActive: false,
                bossBeelineSuppressNormalEffigy: true, hostileCount: 5, manaPercent: 85f);
            string endgameMapSrc = File.ReadAllText(Path.Combine(botDir, "EndgameMapTask.cs"));
            string explorerSrc = ReadPartialSources(botDir, "Task.ZoneExplorer");
            bool beelineWritersWired = endgameMapSrc.Contains("SetData(\"ForbiddenRites_BossBeelineActive\"") &&
                                      explorerSrc.Contains("SetData(\"ForbiddenRites_BossBeelineActive\"");

            bool passEffigy = beelineFlagRoundTrip && normalSuppressedOnBeeline && rareAllowedOnBeeline && normalAllowedOffBeeline && beelineWritersWired;
            if (passEffigy) s_passed++;
            Console.WriteLine($"[{(passEffigy ? "PASS" : "FAIL")}] LR2 Dark Effigy Boss-Beeline Suppression: Flag={beelineFlagRoundTrip}, NormalSupp={normalSuppressedOnBeeline}, RareAllowed={rareAllowedOnBeeline}, OffBeelineNormal={normalAllowedOffBeeline}, Writers={beelineWritersWired}");

            // 3. DreamPoeBot 31668 Survival Fixes (ES <= 55% Convalescence/Blink, twilightsorceror_fire_beam_damage, healthy bypass, Proximal Intangibility 10f-14f)
            s_total++;
            ForbiddenRitesRoutine.EvaluateEsDefenseTrigger(5000, 55f, 1, loadedCfg, out bool esc55, out bool blk55);
            ForbiddenRitesRoutine.EvaluateEsDefenseTrigger(5000, 55f, 4, loadedCfg, out bool esc55Swarm, out bool blk55Swarm);
            ForbiddenRitesRoutine.EvaluateEsDefenseTrigger(5000, 40f, 1, loadedCfg, out bool esc40, out bool blk40);
            ForbiddenRitesRoutine.EvaluateEsDefenseTrigger(5000, 60f, 4, loadedCfg, out bool esc60, out bool blk60);

            bool convAt55 = FlaskAndDefenseTask.ShouldTriggerEmergencyConvalescence(false, 55f, true, 100f, loadedCfg) &&
                            !FlaskAndDefenseTask.ShouldTriggerEmergencyConvalescence(false, 56f, true, 100f, loadedCfg);
            bool hasFireBeamThreat = ForbiddenRitesRoutine.ThreatSenseExplosionSubstrings.Any(s =>
                s.Contains("twilightsorceror_fire_beam", StringComparison.OrdinalIgnoreCase));
            bool detectsFireBeamAura = ForbiddenRitesRoutine.HasBeamOrGroundDegenAura(new[] { "twilightsorceror_fire_beam_damage" }, loadedCfg);

            bool bypassOnBeamAt100Es = !ForbiddenRitesRoutine.ShouldSuppressGroundHazardEscape(
                urgentExplosion: false, isCiHazard: true, healthPercent: 100f, energyShieldMax: 8000,
                energyShieldPercent: 100f, castsSinceLastKite: 2, isExternalPoiInteractionActive: false,
                hasActiveBeamOrGroundDegen: true);
            bool bypassBelow80Es = !ForbiddenRitesRoutine.ShouldSuppressGroundHazardEscape(
                urgentExplosion: false, isCiHazard: true, healthPercent: 100f, energyShieldMax: 8000,
                energyShieldPercent: 79f, castsSinceLastKite: 2, isExternalPoiInteractionActive: false,
                hasActiveBeamOrGroundDegen: false);
            bool suppressHealthy85Es = ForbiddenRitesRoutine.ShouldSuppressGroundHazardEscape(
                urgentExplosion: false, isCiHazard: true, healthPercent: 100f, energyShieldMax: 8000,
                energyShieldPercent: 85f, castsSinceLastKite: 2, isExternalPoiInteractionActive: false,
                hasActiveBeamOrGroundDegen: false);
            bool taskBypassOnDegen = !FlaskAndDefenseTask.ShouldSuppressNonUrgentHazardInTask(
                urgentExplosion: false, hasActiveDegenOrBeam: true, energyShieldMax: 8000,
                energyShieldPercent: 95f, healthPercent: 100f, isActivelyInteractingWithPoi: false);

            var proxTarget = new Vector2i(125, 100);
            var proxCloseSpot = ForbiddenRitesRoutine.ComputeProximalIntangibilityPosition(new Vector2i(100, 100), proxTarget, 10f, 14f);
            float proxDist = proxCloseSpot.Distance(proxTarget);

            string routineSrc = ReadPartialSources(routineDir, "ForbiddenRitesRoutine");
            int proxCheckIdx = routineSrc.IndexOf("bool bossHasProximal", StringComparison.Ordinal);
            int emergDodgeIdx = routineSrc.IndexOf("Emergency Boss Dodge Roll", StringComparison.Ordinal);
            bool proximalGuardsEmergencyRoll = proxCheckIdx > 0 && emergDodgeIdx > proxCheckIdx &&
                                               routineSrc.Contains("!bossHasProximal");

            bool settingsEs55 = File.ReadAllText(Path.Combine(botDir, "ForbiddenRitesSettings.cs")).Contains("_energyShieldSkillPercent = 55");
            bool pass31668 = settingsEs55 &&
                             esc55 && !blk55 && esc55Swarm && blk55Swarm && esc40 && blk40 && !esc60 && !blk60 &&
                             convAt55 && hasFireBeamThreat && detectsFireBeamAura &&
                             bypassOnBeamAt100Es && bypassBelow80Es && suppressHealthy85Es && taskBypassOnDegen &&
                             proxDist >= 10f && proxDist <= 14f && proximalGuardsEmergencyRoll;
            if (pass31668) s_passed++;
            Console.WriteLine($"[{(pass31668 ? "PASS" : "FAIL")}] LR3 DreamPoeBot 31668 Survival: Es55={esc55}/{blk55Swarm}/{blk40}, Conv55={convAt55}, BeamThreat={hasFireBeamThreat && detectsFireBeamAura}, Bypass={bypassOnBeamAt100Es}/{bypassBelow80Es}/{taskBypassOnDegen}, ProxDist={proxDist:F1}, ProxEmergGuard={proximalGuardsEmergencyRoll}");

            // 4. Soul Extraction, Profane Ritual, Decay Support & Bounty II Removal
            s_total++;
            bool seBurstGate = ForbiddenRitesRoutine.ShouldCastSoulExtraction(Rarity.Rare, true, true, 3500) &&
                               !ForbiddenRitesRoutine.ShouldCastSoulExtraction(Rarity.Normal, true, true, 3500) &&
                               !ForbiddenRitesRoutine.ShouldCastSoulExtraction(Rarity.Rare, false, true, 3500) &&
                               !ForbiddenRitesRoutine.ShouldCastSoulExtraction(Rarity.Rare, true, false, 3500) &&
                               !ForbiddenRitesRoutine.ShouldCastSoulExtraction(Rarity.Rare, true, true, 2000);

            bool minLevelsOk = EngraveUncutGemTask.GetSkillMinLevel("Soul Extraction") == 41 &&
                               EngraveUncutGemTask.GetSkillMinLevel("Essence Drain") == 6 &&
                               EngraveUncutGemTask.GetSkillMinLevel("Despair") == 22 &&
                               EngraveUncutGemTask.GetSkillMinLevel("Profane Ritual") == 22;

            bool decayCompatOk = EngraveUncutGemTask.IsSupportCompatibleWithHostName("Decay", "Contagion") &&
                                 EngraveUncutGemTask.IsSupportCompatibleWithHostName("Decay", "Essence Drain") &&
                                 EngraveUncutGemTask.ScoreHostGemForSupport("Decay", "Contagion") > int.MinValue;

            bool soulExtPriorityHigher = EngraveUncutGemTask.GetGemBuildPriority("Soul Extraction") > EngraveUncutGemTask.GetGemBuildPriority("Temporal Chains");

            string engraveSrc = File.ReadAllText(Path.Combine(botDir, "Task.EngraveUncutGem.cs"));
            var matchAliasMethod = typeof(EngraveUncutGemTask).GetMethod("MatchesSkillOrConfiguredAlias", BindingFlags.Static | BindingFlags.NonPublic);
            bool decayNotBlockedByDecayingHex = matchAliasMethod != null &&
                                                !(bool)matchAliasMethod.Invoke(null, new object[] { "Decaying Hex", "Decay" }) &&
                                                (bool)matchAliasMethod.Invoke(null, new object[] { "Decay Support", "Decay" });
            bool engraveCallsFallbackCat = engraveSrc.Contains("ResolveSpiritFallbackCategory(");

            var bindHelperType = typeof(Poe2BuildProfileEngine).Assembly.GetType("ForbiddenRitesSuite.Bot.SkillBarBindHelper");
            var hasSpecMethod = bindHelperType?.GetMethod("HasPrioritySpec", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            bool bindSpecsOk = hasSpecMethod != null &&
                               (bool)hasSpecMethod.Invoke(null, new object[] { "Soul Extraction" }) &&
                               (bool)hasSpecMethod.Invoke(null, new object[] { "Profane Ritual" });

            bool passSoulExtraction = seBurstGate && minLevelsOk && decayCompatOk && soulExtPriorityHigher &&
                                      !engraveSrc.Contains("\"Bounty II\"") && bindSpecsOk &&
                                      decayNotBlockedByDecayingHex && engraveCallsFallbackCat;
            if (passSoulExtraction) s_passed++;
            Console.WriteLine($"[{(passSoulExtraction ? "PASS" : "FAIL")}] LR4 Soul Extraction, Profane Ritual & Decay Support: BurstGate={seBurstGate}, MinLvs={minLevelsOk}, DecayCompat={decayCompatOk}, DecayingHexSafe={decayNotBlockedByDecayingHex}, FallbackCat={engraveCallsFallbackCat}, BindSpecs={bindSpecsOk}");
        }

        static void TestPoe2_1_0GuardrailsSlotMinGatesAndCharms()
        {
            Console.WriteLine("\n--- TEST SUITE 27: PoE2 1.0.0 Guardrails (Withering Disintegration, Atziri's Disdain, Convalescence, SlotMinGates, 6 Charms, Forgemaster) ---");
            string root = ResolveWorkspaceRoot();
            string botDir = Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot");
            var settings = ForbiddenRitesSettings.Instance;
            string savedProfileName = settings.ActiveBuildProfileName;
            bool savedAutoLoad = settings.AutoLoadBuildProfile;

            // 1. Withering Disintegration Exclusion & Stage-Aware Lv70+ / CI Gate
            s_total++;
            bool exclByName = AutoAllocatePassivesTask.IsExcludedPassiveNode("Withering Disintegration", "") &&
                              AutoAllocatePassivesTask.IsExcludedPassiveNode("Withering   Disintegration", "") &&
                              AutoAllocatePassivesTask.IsExcludedPassiveNode("Withering\tDisintegration", "") &&
                              AutoAllocatePassivesTask.IsExcludedPassiveNode("Withering_Disintegration", "");
            bool exclByStat = AutoAllocatePassivesTask.IsExcludedPassiveNode("Unknown Keystone", "You deal no Damage over Time") &&
                              AutoAllocatePassivesTask.IsExcludedPassiveNode("Unknown Keystone", "You deal no Damage\nover Time");
            bool allowEternalLife = !AutoAllocatePassivesTask.IsExcludedPassiveNode("Eternal Life", "Your Life cannot change while you have Energy Shield");
            bool allowCi = !AutoAllocatePassivesTask.IsExcludedPassiveNode("Chaos Inoculation", "Maximum Life becomes 1, Immune to Chaos Damage");

            bool ciGatedBehavior = !AutoAllocatePassivesTask.CanAllocateChaosInoculation(false, 9000, 7500) &&
                                   !AutoAllocatePassivesTask.CanAllocateChaosInoculation(true, 7400, 7500) &&
                                   AutoAllocatePassivesTask.CanAllocateChaosInoculation(true, 7500, 7500);

            bool lv85AllowedWithStage3 = false;
            try
            {
                settings.AutoLoadBuildProfile = true;
                settings.ActiveBuildProfileName = "Witch_ED_Contagion_Lich_1_0";
                var prof = Poe2BuildProfileEngine.GetActiveProfile(settings);
                var stage3 = prof?.Stages?.FirstOrDefault(st => st.StageName == "Endgame_CI_Decay_Lich");
                lv85AllowedWithStage3 = AutoAllocatePassivesTask.ShouldAllowPassiveAllocationAtLevel(85, settings, prof, stage3);
            }
            finally
            {
                settings.ActiveBuildProfileName = savedProfileName;
                settings.AutoLoadBuildProfile = savedAutoLoad;
            }

            string passivesSrc = File.ReadAllText(Path.Combine(botDir, "Task.AutoAllocatePassives.cs"));
            bool passPassives = exclByName && exclByStat && allowEternalLife && allowCi &&
                                ciGatedBehavior && lv85AllowedWithStage3 &&
                                passivesSrc.Contains("IsExcludedPassiveNode") &&
                                passivesSrc.Contains("IsEternalLifeAllocated()");
            if (passPassives) s_passed++;
            Console.WriteLine($"[{(passPassives ? "PASS" : "FAIL")}] G1 Withering Disintegration & CI/Lv70+ Gates: Excl={exclByName}/{exclByStat}, CiGate={ciGatedBehavior}, Lv85Stage={lv85AllowedWithStage3}");

            // 2. Atziri's Disdain Blocked Without Eternal Life & Allowed With Eternal Life
            s_total++;
            bool eternalNotAllocated = !AutoAllocatePassivesTask.IsEternalLifeAllocated();
            bool staticBlocked = !Poe2LootTriageEngine.IsAtzirisDisdainEquipAllowed("Atziri's Disdain", "Atziri's Disdain Gold Circlet", false);
            bool staticAllowed = Poe2LootTriageEngine.IsAtzirisDisdainEquipAllowed("Atziri's Disdain", "Atziri's Disdain Gold Circlet", true);

            var atziriHelm = CreateMockItem(new MockItemDef
            {
                Address = 0x27001,
                Name = "Atziri's Disdain",
                FullName = "Atziri's Disdain Gold Circlet",
                Class = "Helmet",
                Rarity = Rarity.Unique,
                IsIdentified = true,
                FitsEquipRequirements = true,
                RequiredLevel = 60,
                RequiredInt = 60,
                BaseEnergyShield = 350,
                IsValid = true
            });
            var atziriBlockedCheck = Poe2LootTriageEngine.EvaluateUpgradeWithConstraints(atziriHelm, null, "Head", eternalLifeAllocatedOverride: false);
            var atziriAllowedCheck = Poe2LootTriageEngine.EvaluateUpgradeWithConstraints(atziriHelm, null, "Head", eternalLifeAllocatedOverride: true);

            string autoEquipSrc = File.ReadAllText(Path.Combine(botDir, "Task.AutoIdentifyAndEquip.cs"));
            string npcDialogSrc = File.ReadAllText(Path.Combine(botDir, "Task.NpcDialog.cs"));
            bool equipGatesAtziri = autoEquipSrc.Contains("IsEternalLifeAllocated") && npcDialogSrc.Contains("IsEternalLifeAllocated");

            bool passAtziri = eternalNotAllocated && staticBlocked && staticAllowed &&
                              !atziriBlockedCheck.IsValidUpgrade && atziriAllowedCheck.IsValidUpgrade &&
                              equipGatesAtziri;
            if (passAtziri) s_passed++;
            Console.WriteLine($"[{(passAtziri ? "PASS" : "FAIL")}] G2 Atziri's Disdain Eternal Life Gate: Static={staticBlocked}/{staticAllowed}, EvalBlocked={!atziriBlockedCheck.IsValidUpgrade}, EvalAllowed={atziriAllowedCheck.IsValidUpgrade}");

            // 3. Convalescence Sorceress / All Gems Tab Routing
            s_total++;
            var searchOrder = EngraveUncutGemTask.GetSpiritCategorySearchOrder("Convalescence");
            string resolvedFallback = EngraveUncutGemTask.ResolveSpiritFallbackCategory(new[] { "Witch", "Sorceress", "All" }, "Convalescence");
            bool convalescenceSorceressTab = searchOrder.Any(c => c.Equals("All", StringComparison.OrdinalIgnoreCase)) &&
                                             searchOrder.Any(c => c.Equals("Sorceress", StringComparison.OrdinalIgnoreCase)) &&
                                             string.Equals(resolvedFallback, "Sorceress", StringComparison.OrdinalIgnoreCase);
            if (convalescenceSorceressTab) s_passed++;
            Console.WriteLine($"[{(convalescenceSorceressTab ? "PASS" : "FAIL")}] G3 Convalescence Sorceress/All Tab Routing: Order=[{string.Join(",", searchOrder)}], Fallback={resolvedFallback}");

            // 4. SlotMinGates (Witch_ED_Contagion_Lich_1_0.json & Poe2BuildProfileEngine.MeetsStageSlotMinGates)
            s_total++;
            bool passSlotGates = false;
            try
            {
                settings.AutoLoadBuildProfile = true;
                settings.ActiveBuildProfileName = "Witch_ED_Contagion_Lich_1_0";
                var profile = Poe2BuildProfileEngine.GetActiveProfile(settings);
                var stage1 = profile?.Stages?.FirstOrDefault(st => st.StageName == "Campaign_Acts1_6_ED");
                var stage2 = profile?.Stages?.FirstOrDefault(st => st.StageName == "Transition_EarlyMaps_Lich");
                var stage3 = profile?.Stages?.FirstOrDefault(st => st.StageName == "Endgame_CI_Decay_Lich");

                bool profileShapeOk = profile != null &&
                                      profile.Stages.Count == 3 &&
                                      stage1 != null && stage2 != null && stage3 != null &&
                                      stage1.SlotMinGates.ContainsKey("Boots") && stage1.SlotMinGates.ContainsKey("Wand") &&
                                      stage2.SlotMinGates.ContainsKey("BodyArmour") &&
                                      stage3.SlotMinGates.ContainsKey("Boots") && stage3.SlotMinGates.ContainsKey("BodyArmour") &&
                                      stage3.SlotMinGates.ContainsKey("Gloves") && stage3.SlotMinGates.ContainsKey("Focus");

                var moveStat = FindBestStat("BaseMovementVelocityPct", "MovementVelocityPct", "MovementVelocity", "MovementSpeed");
                var allSpellStat = FindBestStat("AllSpellSkillGemLevel", "SpellSkillGemLevel", "AllSkillGemLevel", "ChaosSpellSkillGemLevel", "AllSpell", "ChaosSpell");
                var localEsStat = FindBestStat("LocalEnergyShield", "LocalBaseEnergyShield");
                var localEsPctStat = FindBestStat("LocalEnergyShieldPosPct", "LocalIncreasedEnergyShield");

                var slowBoots = CreateMockItem(new MockItemDef
                {
                    Address = 0x27010,
                    Name = "Slow ES Boots",
                    FullName = "Slow ES Boots",
                    Class = "Boots",
                    Rarity = Rarity.Rare,
                    IsIdentified = true,
                    FitsEquipRequirements = true,
                    BaseEnergyShield = 220,
                    Stats = moveStat != default ? new Dictionary<StatTypeGGG, int> { { moveStat, 20 } } : new Dictionary<StatTypeGGG, int>(),
                    IsValid = true
                });
                var fastBoots = CreateMockItem(new MockItemDef
                {
                    Address = 0x27011,
                    Name = "Fast ES Boots",
                    FullName = "Fast ES Boots",
                    Class = "Boots",
                    Rarity = Rarity.Rare,
                    IsIdentified = true,
                    FitsEquipRequirements = true,
                    BaseEnergyShield = 200,
                    Stats = moveStat != default ? new Dictionary<StatTypeGGG, int> { { moveStat, 30 } } : new Dictionary<StatTypeGGG, int>(),
                    IsValid = true
                });
                var lowEsChest = CreateMockItem(new MockItemDef
                {
                    Address = 0x27012,
                    Name = "Low ES Robe",
                    FullName = "Low ES Robe",
                    Class = "Body Armour",
                    Rarity = Rarity.Rare,
                    IsIdentified = true,
                    FitsEquipRequirements = true,
                    BaseEnergyShield = 600,
                    IsValid = true
                });
                var highEsChest = CreateMockItem(new MockItemDef
                {
                    Address = 0x27013,
                    Name = "High ES Regalia",
                    FullName = "High ES Regalia",
                    Class = "Body Armour",
                    Rarity = Rarity.Rare,
                    IsIdentified = true,
                    FitsEquipRequirements = true,
                    BaseEnergyShield = 950,
                    IsValid = true
                });
                var wandNoSpell = CreateMockItem(new MockItemDef
                {
                    Address = 0x27014,
                    Name = "Blank Wand",
                    FullName = "Blank Wand",
                    Class = "Wand",
                    Rarity = Rarity.Rare,
                    IsIdentified = true,
                    FitsEquipRequirements = true,
                    Stats = new Dictionary<StatTypeGGG, int> { { StatTypeGGG.SpellDamagePosPct, 60 } },
                    IsValid = true
                });
                var wandPlusSpell = CreateMockItem(new MockItemDef
                {
                    Address = 0x27015,
                    Name = "Caster Wand",
                    FullName = "Caster Wand",
                    Class = "Wand",
                    Rarity = Rarity.Rare,
                    IsIdentified = true,
                    FitsEquipRequirements = true,
                    Stats = allSpellStat != default ? new Dictionary<StatTypeGGG, int> { { allSpellStat, 1 } } : new Dictionary<StatTypeGGG, int>(),
                    IsValid = true
                });

                var chestScaled900 = CreateMockItem(new MockItemDef
                {
                    Address = 0x27016,
                    Name = "Scaled ES Regalia 900",
                    FullName = "Scaled ES Regalia 900",
                    Class = "Body Armour",
                    Rarity = Rarity.Rare,
                    IsIdentified = true,
                    FitsEquipRequirements = true,
                    BaseEnergyShield = 300,
                    Stats = (localEsStat != default && localEsPctStat != default)
                        ? new Dictionary<StatTypeGGG, int> { { localEsStat, 150 }, { localEsPctStat, 100 } }
                        : new Dictionary<StatTypeGGG, int>(),
                    IsValid = true
                });
                var chestScaled375 = CreateMockItem(new MockItemDef
                {
                    Address = 0x27017,
                    Name = "Scaled ES Robe 375",
                    FullName = "Scaled ES Robe 375",
                    Class = "Body Armour",
                    Rarity = Rarity.Rare,
                    IsIdentified = true,
                    FitsEquipRequirements = true,
                    BaseEnergyShield = 200,
                    Stats = (localEsStat != default && localEsPctStat != default)
                        ? new Dictionary<StatTypeGGG, int> { { localEsStat, 50 }, { localEsPctStat, 50 } }
                        : new Dictionary<StatTypeGGG, int>(),
                    IsValid = true
                });

                bool slowBootsFail = stage3 != null && !Poe2BuildProfileEngine.MeetsStageSlotMinGates(slowBoots, "Boots", stage3, out _);
                bool fastBootsPass = stage3 != null && moveStat != default && Poe2BuildProfileEngine.MeetsStageSlotMinGates(fastBoots, "Boots", stage3, out _);
                bool lowChestFail = stage3 != null && !Poe2BuildProfileEngine.MeetsStageSlotMinGates(lowEsChest, "BodyArmour", stage3, out _);
                bool highChestPass = stage3 != null && Poe2BuildProfileEngine.MeetsStageSlotMinGates(highEsChest, "BodyArmour", stage3, out _);
                bool scaledChest900Pass = stage3 != null && localEsStat != default && localEsPctStat != default && Poe2BuildProfileEngine.MeetsStageSlotMinGates(chestScaled900, "BodyArmour", stage3, out _);
                bool scaledChest375Fail = stage3 != null && !Poe2BuildProfileEngine.MeetsStageSlotMinGates(chestScaled375, "BodyArmour", stage3, out _);
                bool wandFail = stage1 != null && !Poe2BuildProfileEngine.MeetsStageSlotMinGates(wandNoSpell, "Wand", stage1, out _);
                bool wandPass = stage1 != null && allSpellStat != default && Poe2BuildProfileEngine.MeetsStageSlotMinGates(wandPlusSpell, "Wand", stage1, out _);
                bool tryScoreAlwaysTrue = Poe2BuildProfileEngine.TryScoreItem(slowBoots, settings, out double scSlow) && scSlow > 0;

                int savedLvl = MockLevel;
                MockLevel = 10;
                var downgradeBlocked = Poe2LootTriageEngine.EvaluateUpgradeWithConstraints(wandNoSpell, wandPlusSpell, "PrimaryMainHand", null, stage1);
                var stage3BootDowngrade = Poe2LootTriageEngine.EvaluateUpgradeWithConstraints(slowBoots, fastBoots, "Boots", null, stage3);
                var stage3BootFromEmpty = Poe2LootTriageEngine.EvaluateUpgradeWithConstraints(slowBoots, null, "Boots", null, stage3);
                MockLevel = savedLvl;

                passSlotGates = profileShapeOk && slowBootsFail && fastBootsPass &&
                                lowChestFail && highChestPass && scaledChest900Pass && scaledChest375Fail &&
                                wandFail && wandPass &&
                                tryScoreAlwaysTrue && !downgradeBlocked.IsValidUpgrade &&
                                !stage3BootDowngrade.IsValidUpgrade && stage3BootFromEmpty.IsValidUpgrade;
                if (!passSlotGates)
                {
                    Console.WriteLine($"       [G4 DIAG] Shape={profileShapeOk}, MoveStat={moveStat}, SpellStat={allSpellStat}, LocalEs={localEsStat}, LocalEsPct={localEsPctStat}, SlowFail={slowBootsFail}, FastPass={fastBootsPass}, LowChestFail={lowChestFail}, HighChestPass={highChestPass}, Scaled900={scaledChest900Pass}, Scaled375Fail={scaledChest375Fail}, WandFail={wandFail}, WandPass={wandPass}, TryScore={tryScoreAlwaysTrue}, DowngradeBlk={!downgradeBlocked.IsValidUpgrade}, BootDowngradeBlk={!stage3BootDowngrade.IsValidUpgrade}, BootEmptyPass={stage3BootFromEmpty.IsValidUpgrade}");
                }
            }
            finally
            {
                settings.ActiveBuildProfileName = savedProfileName;
                settings.AutoLoadBuildProfile = savedAutoLoad;
            }
            if (passSlotGates) s_passed++;
            Console.WriteLine($"[{(passSlotGates ? "PASS" : "FAIL")}] G4 SlotMinGates Enforcement & TryScoreItem No-Fallback: {passSlotGates}");

            // 5. 6 Charm Slots & Forgemaster's Bench Resilience
            s_total++;
            int cap6 = AutoIdentifyAndEquipTask.ComputeUnlockedCharmSlotCapacity(8, 3, 2, true);
            int cap3 = AutoIdentifyAndEquipTask.ComputeUnlockedCharmSlotCapacity(5, 0, 0, false);
            int beltCol7 = AutoIdentifyAndEquipTask.ResolveBeltSlotIndex(7);
            int beltCol8Oob = AutoIdentifyAndEquipTask.ResolveBeltSlotIndex(8);
            var occupiedFirst3 = new Dictionary<int, (int LocalId, string Name, int RequiredLevel, Rarity Rarity)>
            {
                [0] = (1, "Thawing Charm", 10, Rarity.Magic),
                [1] = (2, "Ruby Charm", 10, Rarity.Magic),
                [2] = (3, "Topaz Charm", 10, Rarity.Magic)
            };
            var slot4Plan = AutoIdentifyAndEquipTask.SelectCharmTargetSlot("Golden Charm", 30, Rarity.Magic, true, occupiedFirst3, 6);
            bool charmPlanOk = cap6 == 6 && cap3 == 3 && beltCol7 == 7 && beltCol8Oob == -1 &&
                               slot4Plan.ShouldEquip && slot4Plan.IsEmptySlot && slot4Plan.TargetSlotIndex == 3 && slot4Plan.BeltColumnX == 5;

            bool forgemasterEverywhere = Poe2CraftingAndTownLogistics.IsForgemasterOrReforgingBench("Forgemaster's Bench") &&
                                         Poe2CraftingAndTownLogistics.IsForgemasterOrReforgingBench("Reforging Bench") &&
                                         !TownVendorAndStashTask.IsTownVendorNpcName("Forgemaster's Bench") &&
                                         !TownVendorAndStashTask.IsTownVendorNpcName("Reforging Bench");
            bool passCharmsAndBench = charmPlanOk && forgemasterEverywhere;
            if (passCharmsAndBench) s_passed++;
            Console.WriteLine($"[{(passCharmsAndBench ? "PASS" : "FAIL")}] G5 6 Charm Slots & Forgemaster's Bench Resilience: 6Charms={charmPlanOk}, Forgemaster={forgemasterEverywhere}");
        }

        static void TestCampaignHooksPinnaclesAndAtlas1_0()
        {
            Console.WriteLine("\n--- TEST SUITE 28: Acts 5-6 Campaign Hooks, Interlude Suppression, Zero-Revive Pinnacles & Atlas 1.0.0 ---");
            string root = ResolveWorkspaceRoot();
            string botDir = Path.Combine(root, "ForbiddenRitesSuite", "ForbiddenRitesBot");

            // 1. poe2_1_0_campaign_hooks.json Verified Acts 5-6 IDs (Zero Fabricated Placeholders) & Interlude Suppression
            s_total++;
            string hooksPath = Path.Combine(botDir, "poe2_1_0_campaign_hooks.json");
            bool hooksExist = File.Exists(hooksPath);
            bool zeroFabricatedIds = false;
            if (hooksExist)
            {
                try
                {
                    string raw = File.ReadAllText(hooksPath);
                    var jo = JObject.Parse(raw);
                    var parsedHooks = Poe2CampaignSpeedrunRouter.ParseCampaign1_0HooksJson(raw);
                    bool noPlaceholderText = !Regex.IsMatch(raw, @"\b(?:TestAct|Placeholder|Fabricated|Dummy|TBD|TODO)\b", RegexOptions.IgnoreCase);
                    bool validNodeIds = parsedHooks != null &&
                                        parsedHooks.VerifiedOnDec11 &&
                                        parsedHooks.Acts5And6Nodes.Count >= 26 &&
                                        parsedHooks.Acts5And6Nodes.All(n =>
                                            n != null &&
                                            !string.IsNullOrWhiteSpace(n.AreaId) &&
                                            !Poe2CampaignSpeedrunRouter.IsLegacyInterludeAreaId(n.AreaId) &&
                                            (string.Equals(n.AreaId, "G5_town", StringComparison.OrdinalIgnoreCase) ||
                                             string.Equals(n.AreaId, "G6_town", StringComparison.OrdinalIgnoreCase) ||
                                             Regex.IsMatch(n.AreaId, @"^G[56]_\d+(?:_\d+)?$")));
                    bool hasRequiredAct5And6Nodes = parsedHooks != null &&
                                                    parsedHooks.Acts5And6Nodes.Any(n => string.Equals(n.AreaId, "G5_town", StringComparison.OrdinalIgnoreCase)) &&
                                                    parsedHooks.Acts5And6Nodes.Any(n => string.Equals(n.AreaId, "G5_7", StringComparison.OrdinalIgnoreCase)) &&
                                                    parsedHooks.Acts5And6Nodes.Any(n => string.Equals(n.AreaId, "G6_town", StringComparison.OrdinalIgnoreCase)) &&
                                                    parsedHooks.Acts5And6Nodes.Any(n => string.Equals(n.AreaId, "G6_6_2", StringComparison.OrdinalIgnoreCase));
                    bool validTownIds = parsedHooks != null &&
                                        parsedHooks.Acts5And6TownAreaIds.Contains("G5_town", StringComparer.OrdinalIgnoreCase) &&
                                        parsedHooks.Acts5And6TownAreaIds.Contains("G6_town", StringComparer.OrdinalIgnoreCase) &&
                                        parsedHooks.Acts5And6TownAreaIds.Contains("G_Endgame_Town", StringComparer.OrdinalIgnoreCase);
                    zeroFabricatedIds = noPlaceholderText && validNodeIds && hasRequiredAct5And6Nodes && validTownIds;
                }
                catch { }
            }

            bool allActsPreserved91 = Poe2CampaignSpeedrunRouter.AllActsRoute.Count == 91;
            bool interludesDisabledDefault = !Poe2CampaignSpeedrunRouter.EnableLegacyInterludeRoutes;
            var activeRouteNodes = Poe2CampaignSpeedrunRouter.GetActiveCampaignRouteNodes();
            bool activeExcludesInterludes = activeRouteNodes.Count > 0 &&
                                            activeRouteNodes.Any(n => string.Equals(n.AreaId, "G5_7", StringComparison.OrdinalIgnoreCase)) &&
                                            activeRouteNodes.Any(n => string.Equals(n.AreaId, "G6_town", StringComparison.OrdinalIgnoreCase)) &&
                                            !activeRouteNodes.Any(n => Poe2CampaignSpeedrunRouter.IsLegacyInterludeAreaId(n.AreaId));

            // Config-driven Act 5/6 hook resolution & Act 1-5 waypoint isolation tests (restoring hooks in finally)
            var prevHooks = Poe2CampaignSpeedrunRouter.Loaded1_0Hooks;
            bool hookResolveOk = false;
            bool transitionResolveOk = false;
            bool act6WpBranchIsolated = false;
            try
            {
                var syntheticHooks = Poe2CampaignSpeedrunRouter.ParseCampaign1_0HooksJson(
                    "{\"Acts5And6QuestOverrides\":{\"Travel to the Frontier\":\"TestAct5Area\"},\"Acts5And6Nodes\":[{\"StepIndex\":500,\"Act\":5,\"AreaId\":\"TestAct5Landing\",\"AreaName\":\"Test Act 5 Landing\",\"QuestKeywords\":[]}],\"TransitionKeywordsAfterG4\":[\"Sail East from Kingsmarch\"]}");
                Poe2CampaignSpeedrunRouter.SetCampaign1_0HooksForTests(syntheticHooks);
                var resolved = Poe2CampaignSpeedrunRouter.TryResolveAct5Or6HookTarget(
                    new[] { "Travel to the Frontier" }, null, new HashSet<string>(), "G4_town", 5, false);
                hookResolveOk = resolved != null && resolved.AreaId == "TestAct5Area";

                var transitionResolved = Poe2CampaignSpeedrunRouter.TryResolveAct5Or6HookTarget(
                    new[] { "Sail East from Kingsmarch" }, null, new HashSet<string>(), "G4_town", 4, false);
                transitionResolveOk = transitionResolved != null && transitionResolved.AreaId == "TestAct5Landing";

                var act6Target = new Poe2CampaignSpeedrunRouter.SpeedrunNode
                {
                    StepIndex = 601,
                    Act = 6,
                    AreaId = "TestAct6Area",
                    AreaName = "Test Act 6"
                };
                act6WpBranchIsolated = !Poe2CampaignSpeedrunRouter.IsUnlockedWaypointOnTargetBranch(act6Target, "G1_2") &&
                                       !Poe2CampaignSpeedrunRouter.IsUnlockedWaypointOnTargetBranch(act6Target, "G4_11_1b");
            }
            finally
            {
                Poe2CampaignSpeedrunRouter.SetCampaign1_0HooksForTests(prevHooks);
            }

            bool passCampaign = hooksExist && zeroFabricatedIds && allActsPreserved91 &&
                                interludesDisabledDefault && activeExcludesInterludes &&
                                hookResolveOk && transitionResolveOk && act6WpBranchIsolated;
            if (passCampaign) s_passed++;
            Console.WriteLine($"[{(passCampaign ? "PASS" : "FAIL")}] C1 Acts 5-6 Config Hooks & Interlude Suppression: Hooks={hooksExist}/{zeroFabricatedIds}, AllActs91={allActsPreserved91}, ActiveCount={activeRouteNodes.Count}, InterludesExcluded={activeExcludesInterludes}, HookResolve={hookResolveOk}/{transitionResolveOk}, Act6WpIso={act6WpBranchIsolated}");

            // 2. Act 1 Finding the Forge Renly Reference (and removed from Ogham Village G1_13_2)
            s_total++;
            var g1TownNode = Poe2CampaignSpeedrunRouter.AllActsRoute.FirstOrDefault(n => n.AreaId == "G1_town");
            var g1_13_2Node = Poe2CampaignSpeedrunRouter.AllActsRoute.FirstOrDefault(n => n.AreaId == "G1_13_2");
            bool oghamClean = g1_13_2Node != null &&
                              (g1_13_2Node.QuestKeywords == null ||
                               !g1_13_2Node.QuestKeywords.Any(k => k.Contains("Finding the Forge", StringComparison.OrdinalIgnoreCase)));
            bool renlyFindingTheForge = g1TownNode != null &&
                                        g1TownNode.QuestKeywords != null &&
                                        g1TownNode.QuestKeywords.Any(k => k.Contains("Finding the Forge", StringComparison.OrdinalIgnoreCase)) &&
                                        g1TownNode.QuestKeywords.Any(k => k.Contains("Renly", StringComparison.OrdinalIgnoreCase)) &&
                                        oghamClean;
            if (renlyFindingTheForge) s_passed++;
            Console.WriteLine($"[{(renlyFindingTheForge ? "PASS" : "FAIL")}] C2 Act 1 'Finding the Forge' Renly Reference (OghamClean={oghamClean}): {renlyFindingTheForge}");

            // 3. Doryani's Head of the Snake Zero-Revive Pinnacle Detection
            s_total++;
            bool pinnacleSafeWhenOffline = !MapPortalSafetyGuard.IsPinnacleNoReviveEncounter();
            bool doryaniNoRevive = MapPortalSafetyGuard.IsPinnacleNoReviveEncounter(
                areaId: "MapUberBossDoryani", areaName: "Doryani's Head of the Snake",
                disablePlayerPortals: false, mapDisablePortalUse: false, mapPinnaclesHave1Portal: true,
                mapContainsPosPortals: 0, deathsInCurrentMap: 0);
            bool doryaniAreaBypassNoRevive = MapPortalSafetyGuard.IsPinnacleNoReviveEncounter(
                areaId: "MapUberBossDoryani", areaName: "Doryani's Head of the Snake",
                disablePlayerPortals: false, mapDisablePortalUse: false, mapPinnaclesHave1Portal: false,
                mapContainsPosPortals: 0, deathsInCurrentMap: 0,
                hasPinnacleModOrOption: false, hasVisibleResurrectButton: true, isTownOrHideout: false);
            bool normalMapAllowsRevive = !MapPortalSafetyGuard.IsPinnacleNoReviveEncounter(
                areaId: "G1_2", areaName: "Clearfell",
                disablePlayerPortals: false, mapDisablePortalUse: false, mapPinnaclesHave1Portal: false,
                mapContainsPosPortals: 0, deathsInCurrentMap: 0);
            bool abortRezTrue = ResurrectionTask.ShouldAbortResurrectionForPinnacle(doryaniNoRevive, out string rezReason) &&
                                !string.IsNullOrWhiteSpace(rezReason);
            bool abortRezFalse = !ResurrectionTask.ShouldAbortResurrectionForPinnacle(!normalMapAllowsRevive, out _);

            bool passPinnacle = pinnacleSafeWhenOffline && doryaniNoRevive && doryaniAreaBypassNoRevive &&
                                normalMapAllowsRevive && abortRezTrue && abortRezFalse;
            if (passPinnacle) s_passed++;
            Console.WriteLine($"[{(passPinnacle ? "PASS" : "FAIL")}] C3 Doryani's Head of the Snake No-Revive Pinnacle Guard: OfflineSafe={pinnacleSafeWhenOffline}, Doryani={doryaniNoRevive}/{doryaniAreaBypassNoRevive}, Normal={normalMapAllowsRevive}, AbortRez={abortRezTrue}/{abortRezFalse}");

            // 4. Atlas 75-Pt Tree, 3-Pt Pinnacles, 6 Failable Anomaly Maps & Sekhemas Ward
            s_total++;
            bool all6AnomalyMaps = AtlasProgressionService.IsJadoAnomalyNode("Sealed Vault") &&
                                   AtlasProgressionService.IsJadoAnomalyNode("The Jade Isles") &&
                                   AtlasProgressionService.IsJadoAnomalyNode("Sacred Reservoir") &&
                                   AtlasProgressionService.IsJadoAnomalyNode("Derelict Mansion") &&
                                   AtlasProgressionService.IsJadoAnomalyNode("The Patriarch Halls") &&
                                   AtlasProgressionService.IsJadoAnomalyNode("The Matriarch Halls") &&
                                   !AtlasProgressionService.IsJadoAnomalyNode("Mire");
            bool atlas75And3 = AtlasProgressionService.CoreAtlasMaxPoints == 75 &&
                               AtlasProgressionService.LeaguePinnacleAtlasPoints == 3 &&
                               AtlasProgressionService.GetLeaguePinnacleAtlasPointsReward("Conquerors of Wraeclast") == 3;
            bool sekhemaWardGuard = SekhemasRoomScorer.WardDamageCausesHonourLoss &&
                                    !SekhemasRoomScorer.IsWardHonourSafe &&
                                    SekhemasTrialTask.WardDamageCausesHonourLoss &&
                                    SekhemasRoomScorer.IsWardMitigationRiskyForHonour("Gain Ward on Hit") &&
                                    !SekhemasRoomScorer.IsWardMitigationRiskyForHonour("Reward Room") &&
                                    SekhemasTrialTask.ShouldEvadeTrapOrHazard(hasWardProtection: true, hasActiveHazardWithinRange: true);
            bool passAtlasSekhemas = all6AnomalyMaps && atlas75And3 && sekhemaWardGuard;
            if (passAtlasSekhemas) s_passed++;
            Console.WriteLine($"[{(passAtlasSekhemas ? "PASS" : "FAIL")}] C4 Atlas 75-Pt / 3-Pt Pinnacles / 6 Anomaly Maps & Sekhemas Ward: Maps6={all6AnomalyMaps}, Atlas75_3={atlas75And3}, SekhemasWard={sekhemaWardGuard}");

            // 5. G5_7 <-> G5_town Non-Oscillation Hook & Transition Hysteresis Guard
            s_total++;
            var g5TownNode = new Poe2CampaignSpeedrunRouter.SpeedrunNode
            {
                StepIndex = 500,
                Act = 5,
                AreaId = "G5_town",
                AreaName = "The Hideaway",
                ParentWaypointAreaId = "G5_town",
                IsTown = true
            };
            var g57Node = new Poe2CampaignSpeedrunRouter.SpeedrunNode
            {
                StepIndex = 506,
                Act = 5,
                AreaId = "G5_7",
                AreaName = "Eternal Pantheon",
                ParentWaypointAreaId = "G5_7",
                QuestKeywords = new[] { "Eternal Pantheon" },
                IsTown = false
            };

            // 5a: TryResolveAct5Or6HookTarget must never bounce G5_7 -> G5_town via TransitionKeywordsAfterG4 even if curAct == 0 transiently
            var hookInG57Act0 = Poe2CampaignSpeedrunRouter.TryResolveAct5Or6HookTarget(
                new[] { "Eternal Pantheon: Speak to Innocence" },
                new[] { "Eternal Pantheon: Speak to Innocence" },
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "G5_town", "G5_7" },
                "G5_7",
                0,
                false);
            var hookSpeakOnlyInG57 = Poe2CampaignSpeedrunRouter.TryResolveAct5Or6HookTarget(
                new[] { "The Hideaway: Talk to Cedrus" },
                new[] { "The Hideaway: Talk to Cedrus" },
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "G5_town", "G5_7" },
                "G5_7",
                0,
                false);
            bool hookNoTownBounce = (hookInG57Act0 == null || !hookInG57Act0.IsTown) &&
                                    (hookSpeakOnlyInG57 == null || !hookSpeakOnlyInG57.IsTown);

            // 5b: Transition guard blocks G5_7 -> G5_town -> G5_7 -> G5_town oscillation while allowing genuine quest progression & normal TP visits
            var guardState = new Poe2CampaignSpeedrunRouter.TownFieldTransitionGuardState();
            var qField = new[] { "Eternal Pantheon: Defeat the guardian" };
            var qTown = new[] { "The Hideaway: Speak to Cedrus" };
            var qNewProgress = new[] { "The Hideaway: Return to Innocence after Pantheon victory" };
            Poe2CampaignSpeedrunRouter.SpeedrunNode ResolveStub(string id) =>
                string.Equals(id, "G5_town", StringComparison.OrdinalIgnoreCase) ? g5TownNode :
                string.Equals(id, "G5_7", StringComparison.OrdinalIgnoreCase) ? g57Node : null;

            // Step 1: In G5_7, router picks G5_town (first time) -> allowed
            var r1 = Poe2CampaignSpeedrunRouter.ApplyTownFieldTransitionGuard(guardState, "G5_7", false, g5TownNode, qField, 1000, ResolveStub);
            // Step 2: Arrived in G5_town 2s later, candidate flips to G5_7 under unchanged quest -> held in G5_town during dwell window
            var r2 = Poe2CampaignSpeedrunRouter.ApplyTownFieldTransitionGuard(guardState, "G5_town", true, g57Node, qField, 3000, ResolveStub);
            // Step 3: Dwell expires at +35s -> G5_town allows returning to G5_7
            var r3 = Poe2CampaignSpeedrunRouter.ApplyTownFieldTransitionGuard(guardState, "G5_town", true, g57Node, qField, 36000, ResolveStub);
            // Step 4: Arrived back in G5_7 at +37s; candidate flips back to G5_town (even with flickering town quest text) -> suppressed, stays in G5_7!
            var r4 = Poe2CampaignSpeedrunRouter.ApplyTownFieldTransitionGuard(guardState, "G5_7", false, g5TownNode, qTown, 37000, ResolveStub);
            // Step 4b: Still in G5_7 past 120s window (nowMs = 125000L) with unchanged quest -> stays latched on G5_7 (does not re-arm oscillation)
            var r4b = Poe2CampaignSpeedrunRouter.ApplyTownFieldTransitionGuard(guardState, "G5_7", false, g5TownNode, qField, 125000L, ResolveStub);
            // Step 5: Genuine brand-new quest progression in G5_7 -> allowed to go to G5_town
            var r5 = Poe2CampaignSpeedrunRouter.ApplyTownFieldTransitionGuard(guardState, "G5_7", false, g5TownNode, qNewProgress, 126000L, ResolveStub);

            // 5c: Non-router-directed Town Portal (G5_7 targeted G5_7, player TP'd to G5_town for vendor/stash) -> returns to G5_7 immediately without dwell block
            var tpState = new Poe2CampaignSpeedrunRouter.TownFieldTransitionGuardState();
            var tp1 = Poe2CampaignSpeedrunRouter.ApplyTownFieldTransitionGuard(tpState, "G5_7", false, g57Node, qField, 1000, ResolveStub);
            var tp2 = Poe2CampaignSpeedrunRouter.ApplyTownFieldTransitionGuard(tpState, "G5_town", true, g57Node, qField, 2500, ResolveStub);

            bool guardNonOscillating =
                r1?.AreaId == "G5_town" &&
                r2?.AreaId == "G5_town" &&
                r3?.AreaId == "G5_7" &&
                r4?.AreaId == "G5_7" &&
                r4b?.AreaId == "G5_7" &&
                r5?.AreaId == "G5_town" &&
                tp1?.AreaId == "G5_7" &&
                tp2?.AreaId == "G5_7";

            bool passG57NonOscillation = hookNoTownBounce && guardNonOscillating;
            if (passG57NonOscillation) s_passed++;
            Console.WriteLine($"[{(passG57NonOscillation ? "PASS" : "FAIL")}] C5 G5_7 <-> G5_town Non-Oscillation Hook & Hysteresis Guard: HookGuard={hookNoTownBounce}, HysteresisGuard={guardNonOscillating}");
        }

        static bool ValidatePoe2FilterFile(string path, out string error)
        {
            error = string.Empty;
            if (!File.Exists(path))
            {
                error = "File missing";
                return false;
            }

            string[] lines = File.ReadAllLines(path);
            bool inBlock = false;
            int blockCount = 0;

            var allowedKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Class", "BaseType", "ItemLevel", "DropLevel", "AreaLevel", "Rarity", "Quality",
                "Sockets", "LinkedSockets", "SocketGroup", "StackSize", "WaystoneTier", "Height", "Width",
                "Corrupted", "Mirrored", "Identified", "HasExplicitMod", "HasInfluence", "FracturedItem",
                "SynthesisedItem", "Replica", "TransfiguredGem", "GemLevel", "BaseArmour", "BaseEvasion",
                "BaseEnergyShield", "BaseWard", "HasCruciblePassiveTree", "AnyEnchantment", "ElderItem",
                "ShaperItem", "BlightedMap", "UberBlightedMap", "SetFontSize", "SetTextColor",
                "SetBorderColor", "SetBackgroundColor", "PlayAlertSound", "PlayAlertSoundPositional",
                "CustomAlertSound", "CustomAlertSoundOptional", "DisableDropSound", "EnableDropSound",
                "DisableDropSoundIfAlertSound", "EnableDropSoundIfAlertSound", "MinimapIcon", "PlayEffect",
                "Continue"
            };

            for (int idx = 0; idx < lines.Length; idx++)
            {
                string rawLine = lines[idx];
                int hashIdx = rawLine.IndexOf('#');
                string clean = (hashIdx >= 0 ? rawLine.Substring(0, hashIdx) : rawLine).TrimEnd();
                if (string.IsNullOrWhiteSpace(clean))
                    continue;

                bool indented = char.IsWhiteSpace(clean[0]);
                string trimmed = clean.Trim();

                if (!indented)
                {
                    if (trimmed.Equals("Show", StringComparison.OrdinalIgnoreCase) ||
                        trimmed.Equals("Hide", StringComparison.OrdinalIgnoreCase) ||
                        trimmed.Equals("Minimal", StringComparison.OrdinalIgnoreCase))
                    {
                        inBlock = true;
                        blockCount++;
                        continue;
                    }
                    error = $"Line {idx + 1}: unexpected top-level token '{trimmed}'";
                    return false;
                }

                if (!inBlock)
                {
                    error = $"Line {idx + 1}: indented rule outside Show/Hide block";
                    return false;
                }

                string kw = trimmed.Split(new[] { ' ', '\t' }, 2, StringSplitOptions.RemoveEmptyEntries)[0];
                if (!allowedKeywords.Contains(kw))
                {
                    error = $"Line {idx + 1}: unknown filter keyword '{kw}'";
                    return false;
                }

                if (kw.Equals("SetFontSize", StringComparison.OrdinalIgnoreCase))
                {
                    var parts = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 2 || !int.TryParse(parts[1], out int fs) || fs < 18 || fs > 38)
                    {
                        error = $"Line {idx + 1}: invalid SetFontSize '{trimmed}' (must be 18..38)";
                        return false;
                    }
                }
            }

            if (blockCount < 3)
            {
                error = $"Only {blockCount} Show/Hide blocks found";
                return false;
            }
            return true;
        }

        static void TestItemFiltersMarketAlertsAndDeploymentSync()
        {
            Console.WriteLine("\n--- TEST SUITE 29: Staged Item Filters, MarketApp Upgrade Alerts, Settings/Runbook & Live Sync ---");
            string root = ResolveWorkspaceRoot();

            // 1. Staged .filter Files Parse Validation & Windows Filter Folder Sync
            s_total++;
            string[] filterNames =
            {
                "Witch_ED_Lich_1_0_Campaign.filter",
                "Witch_ED_Lich_1_0_Transition.filter",
                "Witch_ED_Lich_1_0_Endgame_CI.filter"
            };
            string winFilterDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Path of Exile 2");
            bool allFiltersValid = true;
            bool allFiltersSynced = true;
            bool noBounty2InFilters = true;
            bool fociClassAndNoPantheon = true;

            foreach (string fn in filterNames)
            {
                string wsPath = Path.Combine(root, "ItemFilters", fn);
                string winPath = Path.Combine(winFilterDir, fn);
                if (!ValidatePoe2FilterFile(wsPath, out string fErr))
                {
                    Console.WriteLine($"       [FILTER ERR] {fn}: {fErr}");
                    allFiltersValid = false;
                }
                else
                {
                    string rawContent = File.ReadAllText(wsPath);
                    if (rawContent.Contains("Pantheon Soul", StringComparison.OrdinalIgnoreCase))
                        fociClassAndNoPantheon = false;

                    string[] filterLines = File.ReadAllLines(wsPath);
                    bool sawFoci = false;
                    foreach (string fl in filterLines)
                    {
                        int h = fl.IndexOf('#');
                        string activeRule = (h >= 0 ? fl.Substring(0, h) : fl).Trim();
                        if (activeRule.Contains("Bounty II", StringComparison.OrdinalIgnoreCase))
                            noBounty2InFilters = false;
                        if (Regex.IsMatch(activeRule, @"^Class\b", RegexOptions.IgnoreCase))
                        {
                            if (Regex.IsMatch(activeRule, @"\bFocus\b", RegexOptions.IgnoreCase))
                                fociClassAndNoPantheon = false;
                            if (activeRule.Contains("Foci", StringComparison.OrdinalIgnoreCase))
                                sawFoci = true;
                        }
                    }
                    if (!sawFoci)
                        fociClassAndNoPantheon = false;
                }

                if (!File.Exists(wsPath) || !File.Exists(winPath) ||
                    !File.ReadAllBytes(wsPath).SequenceEqual(File.ReadAllBytes(winPath)))
                {
                    allFiltersSynced = false;
                }
            }
            bool syncScriptExists = File.Exists(Path.Combine(root, "scripts", "Sync-ItemFilters.ps1"));
            bool passFilters = allFiltersValid && allFiltersSynced && noBounty2InFilters && fociClassAndNoPantheon && syncScriptExists;
            if (passFilters) s_passed++;
            Console.WriteLine($"[{(passFilters ? "PASS" : "FAIL")}] F1 Staged Item Filters & Sync: Valid={allFiltersValid}, WindowsSynced={allFiltersSynced}, NoBountyII={noBounty2InFilters}, FociClean={fociClassAndNoPantheon}, Script={syncScriptExists}");

            // 2. ForbiddenRitesMarketApp UpgradeEvaluator (Budget Caps, Eternal Life Gate, SlotMinGates)
            s_total++;
            var evaluator = new MarketServices.UpgradeEvaluator();
            var rates = new MarketServices.EconomyRateService();
            var snapshot = new MarketModels.LiveCharacterSnapshot
            {
                CharacterName = "TestLich",
                League = "Conquerors of Wraeclast",
                Level = 92,
                TotalFireRes = 135,
                TotalColdRes = 135,
                TotalLightningRes = 135,
                CombatZoneResPenalty = 60,
                EffectiveGoldReserveFloor = 30000,
                EternalLifeAllocated = false,
                ChaosInoculationAllocated = true,
                ActiveSlotMinGates = new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Boots"] = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["MovementSpeed"] = 30,
                        ["EnergyShield"] = 180
                    }
                },
                TargetUniques = new List<string> { "Atziri's Disdain", "Windscream", "Enfolding Dawn" },
                Bankroll = new MarketModels.StashBankrollSnapshot
                {
                    Gold = 500000,
                    ExaltedOrbs = 1000,
                    DivineOrbs = 10,
                    MaxSingleItemExaltBudget = 100,
                    StashScanned = true
                }
            };

            var helmSlot = new MarketModels.EquippedSlotSnapshot
            {
                SlotName = "Head",
                TradeCategory = "armour.helmet",
                EquippedScore = 150,
                MaxUsableStr = 50,
                MaxUsableDex = 50,
                MaxUsableInt = 200
            };
            var atziriListing = new MarketModels.Trade2ListingItem
            {
                Id = "atziri-1",
                Name = "Atziri's Disdain",
                TypeLine = "Gold Circlet",
                Rarity = "Unique",
                ItemLevel = 80,
                ReqLevel = 60,
                ReqInt = 60,
                BaseEnergyShield = 320,
                PriceAmount = 25,
                PriceCurrency = "exalted",
                GoldFee = 5000,
                HideoutToken = "tok-atziri",
                AllMods = new List<string> { "+120 to maximum Energy Shield" }
            };

            var evalOptions = new MarketModels.UpgradeEvaluationOptions
            {
                MaxExaltBudget = 100,
                MaxDivineBudget = 1,
                MinScoreDelta = 5,
                MinRoiPerExalt = 0.5
            };

            var atziriNoEl = evaluator.EvaluateAndRank(snapshot, helmSlot, new[] { atziriListing }, rates, evalOptions);
            snapshot.EternalLifeAllocated = true;
            var atziriWithEl = evaluator.EvaluateAndRank(snapshot, helmSlot, new[] { atziriListing }, rates, evalOptions);

            var bootsSlot = new MarketModels.EquippedSlotSnapshot
            {
                SlotName = "Boots",
                TradeCategory = "armour.boots",
                EquippedScore = 140,
                MaxUsableStr = 50,
                MaxUsableDex = 50,
                MaxUsableInt = 200
            };
            var slowBootListing = new MarketModels.Trade2ListingItem
            {
                Id = "boots-slow",
                Name = "Slow Slippers",
                TypeLine = "Silk Slippers",
                Rarity = "Rare",
                ItemLevel = 80,
                ReqLevel = 65,
                ReqInt = 80,
                BaseEnergyShield = 240,
                PriceAmount = 15,
                PriceCurrency = "exalted",
                GoldFee = 2000,
                HideoutToken = "tok-slow",
                AllMods = new List<string> { "20% increased Movement Speed", "+150 to maximum Energy Shield" }
            };
            var fastExpensiveBootListing = new MarketModels.Trade2ListingItem
            {
                Id = "boots-expensive",
                Name = "Expensive Slippers",
                TypeLine = "Silk Slippers",
                Rarity = "Rare",
                ItemLevel = 82,
                ReqLevel = 65,
                ReqInt = 80,
                BaseEnergyShield = 260,
                PriceAmount = 2,
                PriceCurrency = "divine",
                GoldFee = 4000,
                HideoutToken = "tok-exp",
                AllMods = new List<string> { "30% increased Movement Speed", "+180 to maximum Energy Shield" }
            };
            var fastAffordableBootListing = new MarketModels.Trade2ListingItem
            {
                Id = "boots-good",
                Name = "Good Slippers",
                TypeLine = "Silk Slippers",
                Rarity = "Rare",
                ItemLevel = 82,
                ReqLevel = 65,
                ReqInt = 80,
                BaseEnergyShield = 260,
                PriceAmount = 30,
                PriceCurrency = "exalted",
                GoldFee = 3000,
                HideoutToken = "tok-good",
                AllMods = new List<string> { "30% increased Movement Speed", "+180 to maximum Energy Shield" }
            };

            var bootRes = evaluator.EvaluateAndRank(
                snapshot,
                bootsSlot,
                new[] { slowBootListing, fastExpensiveBootListing, fastAffordableBootListing },
                rates,
                evalOptions);

            bool atziriBlockedWithoutEl = atziriNoEl.Count == 1 && !atziriNoEl[0].PassesConstraints;
            bool atziriAllowedWithEl = atziriWithEl.Count == 1 && atziriWithEl[0].PassesConstraints;
            bool slowBootBlocked = bootRes.First(r => r.Listing.Id == "boots-slow").PassesConstraints == false;
            bool expensiveBootBlocked = bootRes.First(r => r.Listing.Id == "boots-expensive").PassesConstraints == false;
            bool affordableBootPasses = bootRes.First(r => r.Listing.Id == "boots-good").PassesConstraints == true;
            var fiftyExListing = new MarketModels.Trade2ListingItem
            {
                Id = "fifty-ex",
                Name = "Fifty Ex Boots",
                TypeLine = "Silk Slippers",
                PriceAmount = 50,
                PriceCurrency = "exalted"
            };
            bool divEquivAccepts50Ex = MarketServices.UpgradeEvaluator.IsWithinBudget(fiftyExListing, 50, 0, 1, out _, divineToExaltRate: 380.0);

            bool staticHelpersOk = MarketServices.UpgradeEvaluator.IsAtzirisDisdainBlocked(atziriListing, new MarketModels.LiveCharacterSnapshot { EternalLifeAllocated = false }) &&
                                   !MarketServices.UpgradeEvaluator.IsWithinBudget(fastExpensiveBootListing, 760, 100, 1, out _) &&
                                   divEquivAccepts50Ex &&
                                   !MarketServices.UpgradeEvaluator.MeetsActiveSlotMinGates(slowBootListing, bootsSlot, snapshot, out _);

            bool passEvaluator = atziriBlockedWithoutEl && atziriAllowedWithEl &&
                                 slowBootBlocked && expensiveBootBlocked && affordableBootPasses && staticHelpersOk;
            if (passEvaluator) s_passed++;
            Console.WriteLine($"[{(passEvaluator ? "PASS" : "FAIL")}] F2 MarketApp UpgradeEvaluator: AtziriGate={atziriBlockedWithoutEl}/{atziriAllowedWithEl}, SlowBootRej={slowBootBlocked}, BudgetRej={expensiveBootBlocked}, ValidBootPass={affordableBootPasses}");

            // 3. Trade2LiveSniper, MainWindow.xaml Auto-Buy Default False, League & Bot Bridge Continuity
            s_total++;
            string xamlSrc = File.ReadAllText(Path.Combine(root, "ForbiddenRitesMarketApp", "MainWindow.xaml"));
            using var sniper = new MarketServices.Trade2LiveSniper(new MarketServices.Trade2Client());
            bool sniperDefaultSafe = !sniper.AutoBuyUpgradesEnabled;
            var staged = sniper.EvaluateAndStageUpgradeListings(
                snapshot,
                bootsSlot,
                new[] { slowBootListing, fastExpensiveBootListing, fastAffordableBootListing },
                rates,
                evalOptions);
            bool sniperStagedOnlyValid = staged.Count == 1 &&
                                         staged[0].ItemId == "boots-good" &&
                                         !sniper.ShouldAutoBuyAlert(staged[0]);

            var blockedOrderNoEl = new MarketModels.MarketBuyOrder
            {
                ItemId = "atziri-1",
                ItemName = "Atziri's Disdain",
                HideoutToken = "tok-1",
                PriceAmount = 20,
                PriceCurrency = "exalted",
                NormalizedPriceEx = 20,
                GoldFee = 2000
            };
            bool bridgeClientGatesAtziri = !MarketServices.BotBridgeClient.ValidateOrderSafety(
                blockedOrderNoEl,
                new MarketModels.LiveCharacterSnapshot { EternalLifeAllocated = false, Bankroll = snapshot.Bankroll, EffectiveGoldReserveFloor = 30000 },
                evalOptions,
                out _);

            var botOrderNoEl = new MarketBuyOrder
            {
                ItemId = "atziri-1",
                ItemName = "Atziri's Disdain",
                HideoutToken = "tok-1",
                PriceAmount = 20,
                PriceCurrency = "exalted",
                NormalizedPriceEx = 20,
                GoldFee = 2000
            };
            var botBankroll = new StashBankrollSnapshot { ExaltedOrbs = 500, DivineOrbs = 5, Gold = 500000, StashScanned = true };
            var oneDivOrder = new MarketBuyOrder
            {
                ItemId = "div-1",
                ItemName = "High ES Boots",
                HideoutToken = "tok-div",
                PriceAmount = 1,
                PriceCurrency = "divine",
                NormalizedPriceEx = 380,
                GoldFee = 4000,
                MaxDivineBudget = 0,
                MaxExaltBudget = 500
            };
            bool divineZeroCapRejects1Div = !MarketBridgeService.ValidateBuyOrderSafety(oneDivOrder, botBankroll, 500000, 30000, 500, 0, true, out _);
            bool botBridgeGatesAtziri = !MarketBridgeService.ValidateBuyOrderSafety(botOrderNoEl, botBankroll, 500000, 30000, 100, 1, false, out _) &&
                                        MarketBridgeService.ValidateBuyOrderSafety(botOrderNoEl, botBankroll, 500000, 30000, 100, 1, true, out _) &&
                                        divineZeroCapRejects1Div;

            string mainWinCs = File.ReadAllText(Path.Combine(root, "ForbiddenRitesMarketApp", "MainWindow.xaml.cs"));
            bool dispatcherWrappedPoller = mainWinCs.Contains("Dispatcher.Invoke(() => ReadUpgradeOptions())") &&
                                           mainWinCs.Contains("Dispatcher.Invoke(GetSelectedLeague)");
            string encodedDefaultUrl = Poe2MarketAndMerchantEngine.EncodeStatelessTrade2Url(string.Empty, "{\"query\":{}}");
            bool statelessUrlDefaults1_0 = encodedDefaultUrl.Contains("/poe2/Conquerors%20of%20Wraeclast/", StringComparison.Ordinal);

            bool defaultLeagueSnap = new MarketModels.LiveCharacterSnapshot().League == "Conquerors of Wraeclast";
            bool xamlHas1_0League = xamlSrc.Contains("Conquerors of Wraeclast") && xamlSrc.Contains("HC Conquerors of Wraeclast");
            bool autoBuyDefaultFalse = !Regex.IsMatch(xamlSrc, @"x:Name=""ChkAutoBuy[^""]*""[^>]*IsChecked=""True""") &&
                                       !Regex.IsMatch(xamlSrc, @"x:Name=""ChkFullAutoFlip""[^>]*IsChecked=""True""");
            bool settingsDefaultsOk = ForbiddenRitesSettings.Instance.EnableAutonomousTrade2HttpBuyer == false &&
                                      ForbiddenRitesSettings.Instance.TradeSellerMode == TradeSellerMode.DryRunLogOnly;
            bool hideoutUniqueAtziriGate = Poe2MarketAndMerchantEngine.IsAtzirisDisdainBlockedByEternalLife("Atziri's Disdain", false, false) &&
                                           !Poe2MarketAndMerchantEngine.IsAtzirisDisdainBlockedByEternalLife("Atziri's Disdain", false, true);

            bool passMarketSafety = defaultLeagueSnap && xamlHas1_0League && autoBuyDefaultFalse &&
                                    sniperDefaultSafe && sniperStagedOnlyValid &&
                                    bridgeClientGatesAtziri && botBridgeGatesAtziri &&
                                    dispatcherWrappedPoller && statelessUrlDefaults1_0 &&
                                    settingsDefaultsOk && hideoutUniqueAtziriGate;
            if (passMarketSafety) s_passed++;
            Console.WriteLine($"[{(passMarketSafety ? "PASS" : "FAIL")}] F3 MarketApp Auto-Buy Safety & League: DefaultLeague={defaultLeagueSnap}, SniperStage={sniperStagedOnlyValid}, AutoBuyFalse={autoBuyDefaultFalse}, OrderSafety={bridgeClientGatesAtziri && botBridgeGatesAtziri}, Dispatcher={dispatcherWrappedPoller}, Url1_0={statelessUrlDefaults1_0}, HideoutAtziriGate={hideoutUniqueAtziriGate}");

            // 4. Standalone Runbook, Directory.Build.props, Live Settings JSON & DPB2_Live Sync
            s_total++;
            string runbookPath = Path.Combine(root, "docs", "PoE2_1_0_Lich_Day1_Runbook.md");
            bool runbookOk = false;
            if (File.Exists(runbookPath))
            {
                string rb = File.ReadAllText(runbookPath);
                int sec6Start = rb.IndexOf("## 6.", StringComparison.Ordinal);
                int sec7Start = sec6Start >= 0 ? rb.IndexOf("## 7.", sec6Start, StringComparison.Ordinal) : -1;
                string sec6 = sec6Start >= 0
                    ? (sec7Start > sec6Start ? rb.Substring(sec6Start, sec7Start - sec6Start) : rb.Substring(sec6Start))
                    : string.Empty;
                bool sec6SafeMcp = sec6.Contains("-CodeFile", StringComparison.Ordinal) &&
                                   !Regex.IsMatch(sec6, @"(?:^|\s)-Code\s+""", RegexOptions.Multiline) &&
                                   sec6.Contains("GetCurrentQuestStates()", StringComparison.Ordinal) &&
                                   sec6.Contains("q.Title", StringComparison.Ordinal) &&
                                   sec6.Contains("s.Id != 0", StringComparison.Ordinal) &&
                                   sec6.Contains("PassiveSkillGraph", StringComparison.Ordinal) &&
                                   !rb.Contains("PassiveSkillTree", StringComparison.Ordinal) &&
                                   !rb.Contains("s.IsValid", StringComparison.Ordinal);
                runbookOk = rb.Length > 2000 &&
                            rb.Contains("Essence Drain") &&
                            rb.Contains("Soul Extraction") &&
                            rb.Contains("Withering Disintegration") &&
                            rb.Contains("Atziri's Disdain") &&
                            rb.Contains("Convalescence") &&
                            rb.Contains("Forgemaster") &&
                            rb.Contains("poe2_1_0_campaign_hooks.json") &&
                            sec6SafeMcp;
            }

            string propsSrc = File.ReadAllText(Path.Combine(root, "ForbiddenRitesSuite", "Directory.Build.props"));
            bool propsSyncsProfilesAndReleaseOnly = propsSrc.Contains("BuildProfiles") &&
                                                    propsSrc.Contains("Release");

            string liveSettingsPath = Path.Combine(root, "DPB2_Live", "Settings", "Default", "ForbiddenRitesBot.json");
            bool liveSettingsOk = false;
            if (File.Exists(liveSettingsPath))
            {
                var ls = JObject.Parse(File.ReadAllText(liveSettingsPath));
                liveSettingsOk = string.Equals(ls["ActiveBuildProfileName"]?.Value<string>(), "Witch_ED_Contagion_Lich_1_0", StringComparison.Ordinal) &&
                                 string.Equals(ls["ActiveTrade2League"]?.Value<string>(), "Conquerors of Wraeclast", StringComparison.Ordinal);
            }

            bool liveFilesSynced =
                File.Exists(Path.Combine(root, "DPB2_Live", "Plugins", "ForbiddenRitesBot", "ForbiddenRitesBot.dll")) &&
                File.Exists(Path.Combine(root, "DPB2_Live", "Plugins", "ForbiddenRitesBot", "BuildProfiles", "Witch_ED_Contagion_Lich_1_0.json")) &&
                File.Exists(Path.Combine(root, "DPB2_Live", "Plugins", "ForbiddenRitesBot", "poe2_1_0_campaign_hooks.json")) &&
                File.Exists(Path.Combine(root, "DPB2_Live", "Plugins", "ForbiddenRitesRoutine", "ForbiddenRitesRoutine.dll")) &&
                File.Exists(Path.Combine(root, "DPB2_Live", "Plugins", "ForbiddenRitesRoutine", "LichDecayRoutineConfig.json"));

            bool passRunbookAndSync = runbookOk && propsSyncsProfilesAndReleaseOnly && liveSettingsOk && liveFilesSynced;
            if (passRunbookAndSync) s_passed++;
            Console.WriteLine($"[{(passRunbookAndSync ? "PASS" : "FAIL")}] F4 Runbook & DPB2_Live Sync: Runbook={runbookOk}, Props={propsSyncsProfilesAndReleaseOnly}, LiveSettings={liveSettingsOk}, LiveFiles={liveFilesSynced}");
        }
    }
}
