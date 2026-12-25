using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using DreamPoeBot.Loki;
using DreamPoeBot.Loki.Common;
using Newtonsoft.Json.Linq;

namespace ForbiddenRitesSuite.Bot
{
    public enum TradeSellerMode
    {
        Disabled = 0,
        DryRunLogOnly = 1,
        DryRunStageVerify = 2,
        LiveAutoAccept = 3
    }

    public enum BotOperatingMode
    {
        SoloCampaignAndMaps = 0,
        HideoutTradeOnly = 1,
        PartyFollowLeader = 2
    }

    public sealed class ForbiddenRitesSettings : JsonSettings
    {
        private static ForbiddenRitesSettings _instance;
        public static ForbiddenRitesSettings Instance => _instance ??= new ForbiddenRitesSettings();

        private ForbiddenRitesSettings()
            : base(GetSettingsFilePath(Configuration.Instance?.Name ?? "Default", "ForbiddenRitesBot.json"))
        {
        }

        private bool _autoExploreZone = true;
        private bool _takeAreaTransitionsWhenExplored = true;
        private bool _autoResurrectAtCheckpoint = true;
        private bool _autoUseFlasksAndConvalescence = true;
        private int _lifeFlaskPercent = 65;
        private int _manaFlaskPercent = 65;
        private int _energyShieldSkillPercent = 55;
        private bool _enableCombat = true;
        private int _combatRange = 55;
        private bool _enableLooting = true;
        private int _lootRange = 42;
        private bool _lootAllMagicDuringEarlyActs = true;
        private bool _activateCheckpointsAndWaypoints = true;
        private bool _openShrinesAndChests = true;
        private bool _autoAdvanceNpcDialogs = true;
        private bool _enablePhilter2UniqueFilter = true;
        private int _minUniqueExaltValue = 5;
        private bool _lootJunkUniquesForChanceShards = false;
        private int _minKeepRareScore = 135;
        private bool _autoDropTrashInZones = true;
        private bool _autoDisenchantTrashWhenWindowOpen = true;
        private string _activeBuildProfileName = "Witch_ED_Contagion_Lich_1_0";
        private bool _autoLoadBuildProfile = true;
        private bool _enableStageAwareProgression = true;
        private bool _enableTrialOfChaos = true;
        private bool _autoRunCampaignChaosAscendancy = true;
        private bool _autoRunEndgameUltimatums = false;
        private bool _chaosSmartCashOut = true;
        private int _chaosMaxTrials = 10;
        private bool _chaosTreatChaosModsAsFree = true;
        private bool _chaosAvoidStalkingShade = true;
        private bool _chaosAvoidReducedRecovery = true;
        private bool _chaosAvoidMonsterCrit = true;
        private double _chaosCashOutMinExaltValue = 15.0;

        // Trial of the Sekhemas (G2_13) Settings
        private bool _enableSekhemasTrial = false;
        private bool _autoRunCampaignSekhemasAscendancy = true;
        private int _sekhemasMaxFloors = 4;
        private bool _sekhemasUseVaseRelic = true;
        private bool _sekhemasAutoInsertRelics = true;
        private bool _sekhemasBuyBoonsFromBalbala = true;
        private int _sekhemasRestoreHonourThresholdPct = 65;
        private bool _sekhemasOpenRewardCaches = true;
        private bool _sekhemasAvoidNoHonourRecovery = true;
        private bool _sekhemasAvoidReducedMoveSpeed = true;
        private bool _sekhemasAvoidExtraMonsterDamage = true;

        // Autonomous PoE2 Crafting Engine Settings (Phases 1-3)
        private bool _enableAutoCrafting = true;
        private bool _enableTier2OmenAndPerfectOrbCrafting = true;
        private bool _enableTier3ProfitPlanHighCurrency = false;
        private bool _autoActivateOmenOfAmelioration = true;
        private int _craftingBatchMapInterval = 5;
        private int _craftingBatchMinCandidates = 6;
        private int _minExaltReserveForTier2Crafting = 50;
        private int _maxCraftBankrollFractionPercent = 20;
        private int _profitStopMinExaltValue = 20;
        private string _targetAmuletInstilNotable = string.Empty;
        private bool _prioritizeDeliriumDecanterUnlock = true;
        private string _atlasStrategyProfile = "AutoFromFlags";
        private bool _farmDuplicateBossKeys = false;
        private bool _lockEquippedGear = false;
        private string _upgradeReviewStashTab = "MyCHar";

        // Autonomous Whisper Trade Seller Settings
        private TradeSellerMode _tradeSellerMode = TradeSellerMode.DryRunLogOnly;
        private int _tradeSellerMinValueEx = 20;
        private int _tradeSellerBuyerTimeoutSeconds = 35;
        private bool _tradeSellerNaturalReplies = true;

        // Operating Mode & Party Follow Settings (default SoloCampaignAndMaps preserves Main behavior)
        private BotOperatingMode _botOperatingMode = BotOperatingMode.SoloCampaignAndMaps;
        private string _partyLeaderCharacterName = string.Empty;
        private int _followDistance = 28;
        private int _followMinDistance = 12;
        private bool _followAutoAcceptInvite = true;
        private bool _followLootEnabled = false;
        private int _marketBridgePort = 17889;

        // Team-chat Campaign Waypoint Taxi Settings (Phase 1 MVP)
        private bool _enableWaypointTaxi = false;
        private int _waypointTaxiWaitTimeoutSeconds = 90;
        private bool _waypointTaxiReplyInPartyChat = true;

        // Silent Bot-to-Bot Team IPC Settings (Loopback /api/team/*)
        private bool _enableTeamIpc = false;
        private string _teamPeerBridgeUrl = string.Empty;
        private string _teamAuthToken = string.Empty;

        [DefaultValue(true)]
        public bool AutoExploreZone
        {
            get => _autoExploreZone;
            set { if (_autoExploreZone != value) { _autoExploreZone = value; NotifyPropertyChanged(() => AutoExploreZone); } }
        }

        [DefaultValue(true)]
        public bool TakeAreaTransitionsWhenExplored
        {
            get => _takeAreaTransitionsWhenExplored;
            set { if (_takeAreaTransitionsWhenExplored != value) { _takeAreaTransitionsWhenExplored = value; NotifyPropertyChanged(() => TakeAreaTransitionsWhenExplored); } }
        }

        [DefaultValue(true)]
        public bool AutoResurrectAtCheckpoint
        {
            get => _autoResurrectAtCheckpoint;
            set { if (_autoResurrectAtCheckpoint != value) { _autoResurrectAtCheckpoint = value; NotifyPropertyChanged(() => AutoResurrectAtCheckpoint); } }
        }

        [DefaultValue(true)]
        public bool AutoUseFlasksAndConvalescence
        {
            get => _autoUseFlasksAndConvalescence;
            set { if (_autoUseFlasksAndConvalescence != value) { _autoUseFlasksAndConvalescence = value; NotifyPropertyChanged(() => AutoUseFlasksAndConvalescence); } }
        }

        [DefaultValue(65)]
        public int LifeFlaskPercent
        {
            get => _lifeFlaskPercent;
            set { if (_lifeFlaskPercent != value) { _lifeFlaskPercent = Math.Clamp(value, 15, 95); NotifyPropertyChanged(() => LifeFlaskPercent); } }
        }

        [DefaultValue(65)]
        public int ManaFlaskPercent
        {
            get => _manaFlaskPercent;
            set { if (_manaFlaskPercent != value) { _manaFlaskPercent = Math.Clamp(value, 10, 90); NotifyPropertyChanged(() => ManaFlaskPercent); } }
        }

        [DefaultValue(55)]
        public int EnergyShieldSkillPercent
        {
            get => _energyShieldSkillPercent;
            set { if (_energyShieldSkillPercent != value) { _energyShieldSkillPercent = Math.Clamp(value, 15, 90); NotifyPropertyChanged(() => EnergyShieldSkillPercent); } }
        }

        [DefaultValue(true)]
        public bool EnableCombat
        {
            get => _enableCombat;
            set { if (_enableCombat != value) { _enableCombat = value; NotifyPropertyChanged(() => EnableCombat); } }
        }

        [DefaultValue(55)]
        public int CombatRange
        {
            get => _combatRange;
            set { if (_combatRange != value) { _combatRange = Math.Clamp(value, 20, 95); NotifyPropertyChanged(() => CombatRange); } }
        }

        [DefaultValue(true)]
        public bool EnableLooting
        {
            get => _enableLooting;
            set { if (_enableLooting != value) { _enableLooting = value; NotifyPropertyChanged(() => EnableLooting); } }
        }

        [DefaultValue(42)]
        public int LootRange
        {
            get => _lootRange;
            set { if (_lootRange != value) { _lootRange = Math.Clamp(value, 15, 85); NotifyPropertyChanged(() => LootRange); } }
        }

        [DefaultValue(true)]
        public bool LootAllMagicDuringEarlyActs
        {
            get => _lootAllMagicDuringEarlyActs;
            set { if (_lootAllMagicDuringEarlyActs != value) { _lootAllMagicDuringEarlyActs = value; NotifyPropertyChanged(() => LootAllMagicDuringEarlyActs); } }
        }

        [DefaultValue(true)]
        public bool ActivateCheckpointsAndWaypoints
        {
            get => _activateCheckpointsAndWaypoints;
            set { if (_activateCheckpointsAndWaypoints != value) { _activateCheckpointsAndWaypoints = value; NotifyPropertyChanged(() => ActivateCheckpointsAndWaypoints); } }
        }

        [DefaultValue(true)]
        public bool OpenShrinesAndChests
        {
            get => _openShrinesAndChests;
            set { if (_openShrinesAndChests != value) { _openShrinesAndChests = value; NotifyPropertyChanged(() => OpenShrinesAndChests); } }
        }

        [DefaultValue(true)]
        public bool AutoAdvanceNpcDialogs
        {
            get => _autoAdvanceNpcDialogs;
            set { if (_autoAdvanceNpcDialogs != value) { _autoAdvanceNpcDialogs = value; NotifyPropertyChanged(() => AutoAdvanceNpcDialogs); } }
        }

        [DefaultValue(true)]
        public bool EnablePhilter2UniqueFilter
        {
            get => _enablePhilter2UniqueFilter;
            set { if (_enablePhilter2UniqueFilter != value) { _enablePhilter2UniqueFilter = value; NotifyPropertyChanged(() => EnablePhilter2UniqueFilter); } }
        }

        [DefaultValue(5)]
        public int MinUniqueExaltValue
        {
            get => _minUniqueExaltValue;
            set { if (_minUniqueExaltValue != value) { _minUniqueExaltValue = Math.Clamp(value, 0, 100000); NotifyPropertyChanged(() => MinUniqueExaltValue); } }
        }

        [DefaultValue(false)]
        public bool LootJunkUniquesForChanceShards
        {
            get => _lootJunkUniquesForChanceShards;
            set { if (_lootJunkUniquesForChanceShards != value) { _lootJunkUniquesForChanceShards = value; NotifyPropertyChanged(() => LootJunkUniquesForChanceShards); } }
        }

        [DefaultValue(135)]
        public int MinKeepRareScore
        {
            get => _minKeepRareScore;
            set { if (_minKeepRareScore != value) { _minKeepRareScore = Math.Clamp(value, 20, 2000); NotifyPropertyChanged(() => MinKeepRareScore); } }
        }

        [DefaultValue(true)]
        public bool AutoDropTrashInZones
        {
            get => _autoDropTrashInZones;
            set { if (_autoDropTrashInZones != value) { _autoDropTrashInZones = value; NotifyPropertyChanged(() => AutoDropTrashInZones); } }
        }

        [DefaultValue(true)]
        public bool AutoDisenchantTrashWhenWindowOpen
        {
            get => _autoDisenchantTrashWhenWindowOpen;
            set { if (_autoDisenchantTrashWhenWindowOpen != value) { _autoDisenchantTrashWhenWindowOpen = value; NotifyPropertyChanged(() => AutoDisenchantTrashWhenWindowOpen); } }
        }

        private bool _autoAllocatePassives = true;
        private bool _autoStashAndVendorInTown = true;
        private bool _rushObjectives = false;

        [DefaultValue(true)]
        public bool AutoAllocatePassives
        {
            get => _autoAllocatePassives;
            set { if (_autoAllocatePassives != value) { _autoAllocatePassives = value; NotifyPropertyChanged(() => AutoAllocatePassives); } }
        }

        [DefaultValue(true)]
        public bool AutoStashAndVendorInTown
        {
            get => _autoStashAndVendorInTown;
            set { if (_autoStashAndVendorInTown != value) { _autoStashAndVendorInTown = value; NotifyPropertyChanged(() => AutoStashAndVendorInTown); } }
        }

        [DefaultValue(false)]
        public bool LockEquippedGear
        {
            get => _lockEquippedGear;
            set { if (_lockEquippedGear != value) { _lockEquippedGear = value; NotifyPropertyChanged(() => LockEquippedGear); } }
        }

        [DefaultValue("MyCHar")]
        public string UpgradeReviewStashTab
        {
            get => _upgradeReviewStashTab;
            set { if (_upgradeReviewStashTab != value) { _upgradeReviewStashTab = value ?? "MyCHar"; NotifyPropertyChanged(() => UpgradeReviewStashTab); } }
        }

        [DefaultValue(false)]
        public bool RushObjectives
        {
            get => _rushObjectives;
            set { if (_rushObjectives != value) { _rushObjectives = value; NotifyPropertyChanged(() => RushObjectives); } }
        }

        private bool _enableDedicatedFarm = false;
        private string _dedicatedFarmAreaId = "G2_9_2";
        private int _dedicatedFarmTargetLevel = 36;
        private int _farmClearPercent = 75;

        [DefaultValue(false)]
        public bool EnableDedicatedFarm
        {
            get => _enableDedicatedFarm;
            set { if (_enableDedicatedFarm != value) { _enableDedicatedFarm = value; NotifyPropertyChanged(() => EnableDedicatedFarm); } }
        }

        [DefaultValue("G2_9_2")]
        public string DedicatedFarmAreaId
        {
            get => _dedicatedFarmAreaId;
            set { if (_dedicatedFarmAreaId != value) { _dedicatedFarmAreaId = string.IsNullOrWhiteSpace(value) ? "G2_9_2" : value.Trim(); NotifyPropertyChanged(() => DedicatedFarmAreaId); } }
        }

        [DefaultValue(36)]
        public int DedicatedFarmTargetLevel
        {
            get => _dedicatedFarmTargetLevel;
            set { int c = Math.Clamp(value, 1, 100); if (_dedicatedFarmTargetLevel != c) { _dedicatedFarmTargetLevel = c; NotifyPropertyChanged(() => DedicatedFarmTargetLevel); } }
        }

        [DefaultValue(75)]
        public int FarmClearPercent
        {
            get => _farmClearPercent;
            set { int c = Math.Clamp(value, 50, 95); if (_farmClearPercent != c) { _farmClearPercent = c; NotifyPropertyChanged(() => FarmClearPercent); } }
        }

        private bool _enableMarketAndMerchantAutomation = true;
        private string _activeTrade2League = "Conquerors of Wraeclast";
        private int _merchantTabIndex = 0;
        private int _uniqueUndercutPercent = 5;
        private int _minGoldReserveFloor = 30000;
        private int _maxSingleItemExaltPercent = 35;
        private int _maxSingleItemExaltHardCap = 25;
        private bool _autoPickupHighlightedInSellerHideout = true;
        private bool _enableAutonomousTrade2HttpBuyer = false;
        private string _trade2PoeSessId = string.Empty;

        // ExPlugins Production Architecture & Repricing Ladders
        private bool _enableShopRepricingLadder = true;
        private int _repriceIntervalMinutes = 60;
        private int _repriceMarkdownPercent = 25;
        private int _listInChaosThreshold = 2;
        private int _listInDivineThreshold = 10;
        private int _maxWaystoneStockPerTier = 3;
        private int _maxTabletStockPerType = 40;
        private bool _autoVendorOverlimitWaystonesAndTablets = true;
        private bool _drainTier1WaystonesFirst = false;
        private bool _runHighestStashWaystonesAfterDrain = false;
        private bool _enableLethalWaystoneModGuard = true;
        private bool _sustainTotemsInRituals = true;
        private bool _totemsIgnoreMomCiManaFloor = true;

        [DefaultValue(true)]
        public bool EnableMarketAndMerchantAutomation
        {
            get => _enableMarketAndMerchantAutomation;
            set { if (_enableMarketAndMerchantAutomation != value) { _enableMarketAndMerchantAutomation = value; NotifyPropertyChanged(() => EnableMarketAndMerchantAutomation); } }
        }

        [DefaultValue("Conquerors of Wraeclast")]
        public string ActiveTrade2League
        {
            get => _activeTrade2League;
            set { if (_activeTrade2League != value) { _activeTrade2League = value ?? "Conquerors of Wraeclast"; NotifyPropertyChanged(() => ActiveTrade2League); } }
        }

        [DefaultValue(0)]
        public int MerchantTabIndex
        {
            get => _merchantTabIndex;
            set { if (_merchantTabIndex != value) { _merchantTabIndex = Math.Clamp(value, 0, 20); NotifyPropertyChanged(() => MerchantTabIndex); } }
        }

        [DefaultValue(5)]
        public int UniqueUndercutPercent
        {
            get => _uniqueUndercutPercent;
            set { if (_uniqueUndercutPercent != value) { _uniqueUndercutPercent = Math.Clamp(value, 0, 50); NotifyPropertyChanged(() => UniqueUndercutPercent); } }
        }

        [DefaultValue(30000)]
        public int MinGoldReserveFloor
        {
            get => _minGoldReserveFloor;
            set { if (_minGoldReserveFloor != value) { _minGoldReserveFloor = Math.Clamp(value, 0, 5000000); NotifyPropertyChanged(() => MinGoldReserveFloor); } }
        }

        [DefaultValue(35)]
        public int MaxSingleItemExaltPercent
        {
            get => _maxSingleItemExaltPercent;
            set { if (_maxSingleItemExaltPercent != value) { _maxSingleItemExaltPercent = Math.Clamp(value, 5, 100); NotifyPropertyChanged(() => MaxSingleItemExaltPercent); } }
        }

        [DefaultValue(25)]
        public int MaxSingleItemExaltHardCap
        {
            get => _maxSingleItemExaltHardCap;
            set { if (_maxSingleItemExaltHardCap != value) { _maxSingleItemExaltHardCap = Math.Clamp(value, 1, 1000); NotifyPropertyChanged(() => MaxSingleItemExaltHardCap); } }
        }

        [DefaultValue(true)]
        public bool AutoPickupHighlightedInSellerHideout
        {
            get => _autoPickupHighlightedInSellerHideout;
            set { if (_autoPickupHighlightedInSellerHideout != value) { _autoPickupHighlightedInSellerHideout = value; NotifyPropertyChanged(() => AutoPickupHighlightedInSellerHideout); } }
        }

        [DefaultValue(false)]
        public bool EnableAutonomousTrade2HttpBuyer
        {
            get => _enableAutonomousTrade2HttpBuyer;
            set { if (_enableAutonomousTrade2HttpBuyer != value) { _enableAutonomousTrade2HttpBuyer = value; NotifyPropertyChanged(() => EnableAutonomousTrade2HttpBuyer); } }
        }

        [DefaultValue("")]
        public string Trade2PoeSessId
        {
            get => _trade2PoeSessId;
            set { if (_trade2PoeSessId != value) { _trade2PoeSessId = value ?? string.Empty; NotifyPropertyChanged(() => Trade2PoeSessId); } }
        }

        [DefaultValue(true)]
        public bool EnableShopRepricingLadder
        {
            get => _enableShopRepricingLadder;
            set { if (_enableShopRepricingLadder != value) { _enableShopRepricingLadder = value; NotifyPropertyChanged(() => EnableShopRepricingLadder); } }
        }

        [DefaultValue(60)]
        public int RepriceIntervalMinutes
        {
            get => _repriceIntervalMinutes;
            set { if (_repriceIntervalMinutes != value) { _repriceIntervalMinutes = Math.Clamp(value, 5, 1440); NotifyPropertyChanged(() => RepriceIntervalMinutes); } }
        }

        [DefaultValue(25)]
        public int RepriceMarkdownPercent
        {
            get => _repriceMarkdownPercent;
            set { if (_repriceMarkdownPercent != value) { _repriceMarkdownPercent = Math.Clamp(value, 1, 90); NotifyPropertyChanged(() => RepriceMarkdownPercent); } }
        }

        [DefaultValue(2)]
        public int ListInChaosThreshold
        {
            get => _listInChaosThreshold;
            set { if (_listInChaosThreshold != value) { _listInChaosThreshold = Math.Max(1, value); NotifyPropertyChanged(() => ListInChaosThreshold); } }
        }

        [DefaultValue(10)]
        public int ListInDivineThreshold
        {
            get => _listInDivineThreshold;
            set { if (_listInDivineThreshold != value) { _listInDivineThreshold = Math.Max(1, value); NotifyPropertyChanged(() => ListInDivineThreshold); } }
        }

        [DefaultValue(3)]
        public int MaxWaystoneStockPerTier
        {
            get => _maxWaystoneStockPerTier;
            set { if (_maxWaystoneStockPerTier != value) { _maxWaystoneStockPerTier = Math.Clamp(value, 1, 100); NotifyPropertyChanged(() => MaxWaystoneStockPerTier); } }
        }

        [DefaultValue(40)]
        public int MaxTabletStockPerType
        {
            get => _maxTabletStockPerType;
            set { if (_maxTabletStockPerType != value) { _maxTabletStockPerType = Math.Clamp(value, 1, 500); NotifyPropertyChanged(() => MaxTabletStockPerType); } }
        }

        [DefaultValue(true)]
        public bool AutoVendorOverlimitWaystonesAndTablets
        {
            get => _autoVendorOverlimitWaystonesAndTablets;
            set { if (_autoVendorOverlimitWaystonesAndTablets != value) { _autoVendorOverlimitWaystonesAndTablets = value; NotifyPropertyChanged(() => AutoVendorOverlimitWaystonesAndTablets); } }
        }

        [DefaultValue(false)]
        public bool DrainTier1WaystonesFirst
        {
            get => _drainTier1WaystonesFirst;
            set { if (_drainTier1WaystonesFirst != value) { _drainTier1WaystonesFirst = value; NotifyPropertyChanged(() => DrainTier1WaystonesFirst); } }
        }

        [DefaultValue(false)]
        public bool RunHighestStashWaystonesAfterDrain
        {
            get => _runHighestStashWaystonesAfterDrain;
            set { if (_runHighestStashWaystonesAfterDrain != value) { _runHighestStashWaystonesAfterDrain = value; NotifyPropertyChanged(() => RunHighestStashWaystonesAfterDrain); } }
        }

        [DefaultValue(true)]
        public bool EnableLethalWaystoneModGuard
        {
            get => _enableLethalWaystoneModGuard;
            set { if (_enableLethalWaystoneModGuard != value) { _enableLethalWaystoneModGuard = value; NotifyPropertyChanged(() => EnableLethalWaystoneModGuard); } }
        }

        [DefaultValue(true)]
        public bool SustainTotemsInRituals
        {
            get => _sustainTotemsInRituals;
            set { if (_sustainTotemsInRituals != value) { _sustainTotemsInRituals = value; NotifyPropertyChanged(() => SustainTotemsInRituals); } }
        }

        [DefaultValue(true)]
        public bool TotemsIgnoreMomCiManaFloor
        {
            get => _totemsIgnoreMomCiManaFloor;
            set { if (_totemsIgnoreMomCiManaFloor != value) { _totemsIgnoreMomCiManaFloor = value; NotifyPropertyChanged(() => TotemsIgnoreMomCiManaFloor); } }
        }

        [DefaultValue("Witch_ED_Contagion_Lich_1_0")]
        public string ActiveBuildProfileName
        {
            get => _activeBuildProfileName;
            set { if (_activeBuildProfileName != value) { _activeBuildProfileName = value ?? "Witch_ED_Contagion_Lich_1_0"; NotifyPropertyChanged(() => ActiveBuildProfileName); } }
        }

        [DefaultValue(true)]
        public bool AutoLoadBuildProfile
        {
            get => _autoLoadBuildProfile;
            set { if (_autoLoadBuildProfile != value) { _autoLoadBuildProfile = value; NotifyPropertyChanged(() => AutoLoadBuildProfile); } }
        }

        [DefaultValue(true)]
        public bool EnableStageAwareProgression
        {
            get => _enableStageAwareProgression;
            set { if (_enableStageAwareProgression != value) { _enableStageAwareProgression = value; NotifyPropertyChanged(() => EnableStageAwareProgression); } }
        }

        [DefaultValue(true)]
        public bool EnableTrialOfChaos
        {
            get => _enableTrialOfChaos;
            set { if (_enableTrialOfChaos != value) { _enableTrialOfChaos = value; NotifyPropertyChanged(() => EnableTrialOfChaos); } }
        }

        [DefaultValue(true)]
        public bool AutoRunCampaignChaosAscendancy
        {
            get => _autoRunCampaignChaosAscendancy;
            set { if (_autoRunCampaignChaosAscendancy != value) { _autoRunCampaignChaosAscendancy = value; NotifyPropertyChanged(() => AutoRunCampaignChaosAscendancy); } }
        }

        [DefaultValue(false)]
        public bool AutoRunEndgameUltimatums
        {
            get => _autoRunEndgameUltimatums;
            set { if (_autoRunEndgameUltimatums != value) { _autoRunEndgameUltimatums = value; NotifyPropertyChanged(() => AutoRunEndgameUltimatums); } }
        }

        [DefaultValue(true)]
        public bool ChaosSmartCashOut
        {
            get => _chaosSmartCashOut;
            set { if (_chaosSmartCashOut != value) { _chaosSmartCashOut = value; NotifyPropertyChanged(() => ChaosSmartCashOut); } }
        }

        [DefaultValue(10)]
        public int ChaosMaxTrials
        {
            get => _chaosMaxTrials;
            set { if (_chaosMaxTrials != value) { _chaosMaxTrials = Math.Clamp(value, 1, 10); NotifyPropertyChanged(() => ChaosMaxTrials); } }
        }

        [DefaultValue(true)]
        public bool ChaosTreatChaosModsAsFree
        {
            get => _chaosTreatChaosModsAsFree;
            set { if (_chaosTreatChaosModsAsFree != value) { _chaosTreatChaosModsAsFree = value; NotifyPropertyChanged(() => ChaosTreatChaosModsAsFree); } }
        }

        [DefaultValue(true)]
        public bool ChaosAvoidStalkingShade
        {
            get => _chaosAvoidStalkingShade;
            set { if (_chaosAvoidStalkingShade != value) { _chaosAvoidStalkingShade = value; NotifyPropertyChanged(() => ChaosAvoidStalkingShade); } }
        }

        [DefaultValue(true)]
        public bool ChaosAvoidReducedRecovery
        {
            get => _chaosAvoidReducedRecovery;
            set { if (_chaosAvoidReducedRecovery != value) { _chaosAvoidReducedRecovery = value; NotifyPropertyChanged(() => ChaosAvoidReducedRecovery); } }
        }

        [DefaultValue(true)]
        public bool ChaosAvoidMonsterCrit
        {
            get => _chaosAvoidMonsterCrit;
            set { if (_chaosAvoidMonsterCrit != value) { _chaosAvoidMonsterCrit = value; NotifyPropertyChanged(() => ChaosAvoidMonsterCrit); } }
        }

        [DefaultValue(15.0)]
        public double ChaosCashOutMinExaltValue
        {
            get => _chaosCashOutMinExaltValue;
            set { if (Math.Abs(_chaosCashOutMinExaltValue - value) > 0.001) { _chaosCashOutMinExaltValue = Math.Max(0.0, value); NotifyPropertyChanged(() => ChaosCashOutMinExaltValue); } }
        }

        [DefaultValue(false)]
        public bool EnableSekhemasTrial
        {
            get => _enableSekhemasTrial;
            set { if (_enableSekhemasTrial != value) { _enableSekhemasTrial = value; NotifyPropertyChanged(() => EnableSekhemasTrial); } }
        }

        [DefaultValue(true)]
        public bool AutoRunCampaignSekhemasAscendancy
        {
            get => _autoRunCampaignSekhemasAscendancy;
            set { if (_autoRunCampaignSekhemasAscendancy != value) { _autoRunCampaignSekhemasAscendancy = value; NotifyPropertyChanged(() => AutoRunCampaignSekhemasAscendancy); } }
        }

        [DefaultValue(4)]
        public int SekhemasMaxFloors
        {
            get => _sekhemasMaxFloors;
            set { if (_sekhemasMaxFloors != value) { _sekhemasMaxFloors = Math.Clamp(value, 1, 4); NotifyPropertyChanged(() => SekhemasMaxFloors); } }
        }

        [DefaultValue(true)]
        public bool SekhemasUseVaseRelic
        {
            get => _sekhemasUseVaseRelic;
            set { if (_sekhemasUseVaseRelic != value) { _sekhemasUseVaseRelic = value; NotifyPropertyChanged(() => SekhemasUseVaseRelic); } }
        }

        [DefaultValue(true)]
        public bool SekhemasAutoInsertRelics
        {
            get => _sekhemasAutoInsertRelics;
            set { if (_sekhemasAutoInsertRelics != value) { _sekhemasAutoInsertRelics = value; NotifyPropertyChanged(() => SekhemasAutoInsertRelics); } }
        }

        [DefaultValue(true)]
        public bool SekhemasBuyBoonsFromBalbala
        {
            get => _sekhemasBuyBoonsFromBalbala;
            set { if (_sekhemasBuyBoonsFromBalbala != value) { _sekhemasBuyBoonsFromBalbala = value; NotifyPropertyChanged(() => SekhemasBuyBoonsFromBalbala); } }
        }

        [DefaultValue(65)]
        public int SekhemasRestoreHonourThresholdPct
        {
            get => _sekhemasRestoreHonourThresholdPct;
            set { if (_sekhemasRestoreHonourThresholdPct != value) { _sekhemasRestoreHonourThresholdPct = Math.Clamp(value, 10, 95); NotifyPropertyChanged(() => SekhemasRestoreHonourThresholdPct); } }
        }

        [DefaultValue(true)]
        public bool SekhemasOpenRewardCaches
        {
            get => _sekhemasOpenRewardCaches;
            set { if (_sekhemasOpenRewardCaches != value) { _sekhemasOpenRewardCaches = value; NotifyPropertyChanged(() => SekhemasOpenRewardCaches); } }
        }

        [DefaultValue(true)]
        public bool SekhemasAvoidNoHonourRecovery
        {
            get => _sekhemasAvoidNoHonourRecovery;
            set { if (_sekhemasAvoidNoHonourRecovery != value) { _sekhemasAvoidNoHonourRecovery = value; NotifyPropertyChanged(() => SekhemasAvoidNoHonourRecovery); } }
        }

        [DefaultValue(true)]
        public bool SekhemasAvoidReducedMoveSpeed
        {
            get => _sekhemasAvoidReducedMoveSpeed;
            set { if (_sekhemasAvoidReducedMoveSpeed != value) { _sekhemasAvoidReducedMoveSpeed = value; NotifyPropertyChanged(() => SekhemasAvoidReducedMoveSpeed); } }
        }

        [DefaultValue(true)]
        public bool SekhemasAvoidExtraMonsterDamage
        {
            get => _sekhemasAvoidExtraMonsterDamage;
            set { if (_sekhemasAvoidExtraMonsterDamage != value) { _sekhemasAvoidExtraMonsterDamage = value; NotifyPropertyChanged(() => SekhemasAvoidExtraMonsterDamage); } }
        }

        [DefaultValue(true)]
        public bool EnableAutoCrafting
        {
            get => _enableAutoCrafting;
            set { if (_enableAutoCrafting != value) { _enableAutoCrafting = value; NotifyPropertyChanged(() => EnableAutoCrafting); } }
        }

        [DefaultValue(true)]
        public bool EnableTier2OmenAndPerfectOrbCrafting
        {
            get => _enableTier2OmenAndPerfectOrbCrafting;
            set { if (_enableTier2OmenAndPerfectOrbCrafting != value) { _enableTier2OmenAndPerfectOrbCrafting = value; NotifyPropertyChanged(() => EnableTier2OmenAndPerfectOrbCrafting); } }
        }

        [DefaultValue(false)]
        public bool EnableTier3ProfitPlanHighCurrency
        {
            get => _enableTier3ProfitPlanHighCurrency;
            set { if (_enableTier3ProfitPlanHighCurrency != value) { _enableTier3ProfitPlanHighCurrency = value; NotifyPropertyChanged(() => EnableTier3ProfitPlanHighCurrency); } }
        }

        [DefaultValue(true)]
        public bool AutoActivateOmenOfAmelioration
        {
            get => _autoActivateOmenOfAmelioration;
            set { if (_autoActivateOmenOfAmelioration != value) { _autoActivateOmenOfAmelioration = value; NotifyPropertyChanged(() => AutoActivateOmenOfAmelioration); } }
        }

        [DefaultValue(5)]
        public int CraftingBatchMapInterval
        {
            get => _craftingBatchMapInterval;
            set { int c = Math.Clamp(value, 1, 50); if (_craftingBatchMapInterval != c) { _craftingBatchMapInterval = c; NotifyPropertyChanged(() => CraftingBatchMapInterval); } }
        }

        [DefaultValue(6)]
        public int CraftingBatchMinCandidates
        {
            get => _craftingBatchMinCandidates;
            set { int c = Math.Clamp(value, 1, 60); if (_craftingBatchMinCandidates != c) { _craftingBatchMinCandidates = c; NotifyPropertyChanged(() => CraftingBatchMinCandidates); } }
        }

        [DefaultValue(50)]
        public int MinExaltReserveForTier2Crafting
        {
            get => _minExaltReserveForTier2Crafting;
            set { int c = Math.Clamp(value, 5, 10000); if (_minExaltReserveForTier2Crafting != c) { _minExaltReserveForTier2Crafting = c; NotifyPropertyChanged(() => MinExaltReserveForTier2Crafting); } }
        }

        [DefaultValue(20)]
        public int MaxCraftBankrollFractionPercent
        {
            get => _maxCraftBankrollFractionPercent;
            set { int c = Math.Clamp(value, 1, 100); if (_maxCraftBankrollFractionPercent != c) { _maxCraftBankrollFractionPercent = c; NotifyPropertyChanged(() => MaxCraftBankrollFractionPercent); } }
        }

        [DefaultValue(20)]
        public int ProfitStopMinExaltValue
        {
            get => _profitStopMinExaltValue;
            set { int c = Math.Clamp(value, 5, 10000); if (_profitStopMinExaltValue != c) { _profitStopMinExaltValue = c; NotifyPropertyChanged(() => ProfitStopMinExaltValue); } }
        }

        [DefaultValue("")]
        public string TargetAmuletInstilNotable
        {
            get => _targetAmuletInstilNotable;
            set { string v = value?.Trim() ?? string.Empty; if (_targetAmuletInstilNotable != v) { _targetAmuletInstilNotable = v; NotifyPropertyChanged(() => TargetAmuletInstilNotable); } }
        }

        [DefaultValue(true)]
        public bool PrioritizeDeliriumDecanterUnlock
        {
            get => _prioritizeDeliriumDecanterUnlock;
            set { if (_prioritizeDeliriumDecanterUnlock != value) { _prioritizeDeliriumDecanterUnlock = value; NotifyPropertyChanged(() => PrioritizeDeliriumDecanterUnlock); } }
        }

        [DefaultValue("AutoFromFlags")]
        public string AtlasStrategyProfile
        {
            get => _atlasStrategyProfile;
            set
            {
                string trimmed = string.IsNullOrWhiteSpace(value) ? "AutoFromFlags" : value.Trim();
                string normalized =
                    string.Equals(trimmed, "DeliriumSimulacrum", StringComparison.OrdinalIgnoreCase) ? "DeliriumSimulacrum" :
                    string.Equals(trimmed, "WaystoneSustainAndDensity", StringComparison.OrdinalIgnoreCase) ? "WaystoneSustainAndDensity" :
                    string.Equals(trimmed, "AbyssAndCurrency", StringComparison.OrdinalIgnoreCase) ? "AbyssAndCurrency" :
                    "AutoFromFlags";
                if (!string.Equals(_atlasStrategyProfile, normalized, StringComparison.Ordinal))
                {
                    _atlasStrategyProfile = normalized;
                    NotifyPropertyChanged(() => AtlasStrategyProfile);
                }
            }
        }

        [DefaultValue(false)]
        public bool FarmDuplicateBossKeys
        {
            get => _farmDuplicateBossKeys;
            set { if (_farmDuplicateBossKeys != value) { _farmDuplicateBossKeys = value; NotifyPropertyChanged(() => FarmDuplicateBossKeys); } }
        }

        [DefaultValue(TradeSellerMode.DryRunLogOnly)]
        public TradeSellerMode TradeSellerMode
        {
            get => _tradeSellerMode;
            set
            {
                if (_tradeSellerMode != value)
                {
                    _tradeSellerMode = value;
                    NotifyPropertyChanged(() => TradeSellerMode);
                }
            }
        }

        [DefaultValue(20)]
        public int TradeSellerMinValueEx
        {
            get => _tradeSellerMinValueEx;
            set
            {
                int c = Math.Clamp(value, 1, 100000);
                if (_tradeSellerMinValueEx != c)
                {
                    _tradeSellerMinValueEx = c;
                    NotifyPropertyChanged(() => TradeSellerMinValueEx);
                }
            }
        }

        [DefaultValue(35)]
        public int TradeSellerBuyerTimeoutSeconds
        {
            get => _tradeSellerBuyerTimeoutSeconds;
            set
            {
                int c = Math.Clamp(value, 10, 300);
                if (_tradeSellerBuyerTimeoutSeconds != c)
                {
                    _tradeSellerBuyerTimeoutSeconds = c;
                    NotifyPropertyChanged(() => TradeSellerBuyerTimeoutSeconds);
                }
            }
        }

        [DefaultValue(true)]
        public bool TradeSellerNaturalReplies
        {
            get => _tradeSellerNaturalReplies;
            set
            {
                if (_tradeSellerNaturalReplies != value)
                {
                    _tradeSellerNaturalReplies = value;
                    NotifyPropertyChanged(() => TradeSellerNaturalReplies);
                }
            }
        }

        [DefaultValue(BotOperatingMode.SoloCampaignAndMaps)]
        public BotOperatingMode BotOperatingMode
        {
            get => _botOperatingMode;
            set
            {
                if (_botOperatingMode != value)
                {
                    _botOperatingMode = value;
                    NotifyPropertyChanged(() => BotOperatingMode);
                }
            }
        }

        [DefaultValue("")]
        public string PartyLeaderCharacterName
        {
            get => _partyLeaderCharacterName;
            set
            {
                string trimmed = value?.Trim() ?? string.Empty;
                if (!string.Equals(_partyLeaderCharacterName, trimmed, StringComparison.Ordinal))
                {
                    _partyLeaderCharacterName = trimmed;
                    NotifyPropertyChanged(() => PartyLeaderCharacterName);
                }
            }
        }

        [DefaultValue(28)]
        public int FollowDistance
        {
            get => _followDistance;
            set
            {
                int c = Math.Clamp(value, 10, 80);
                if (_followDistance != c)
                {
                    _followDistance = c;
                    NotifyPropertyChanged(() => FollowDistance);
                }
            }
        }

        [DefaultValue(12)]
        public int FollowMinDistance
        {
            get => _followMinDistance;
            set
            {
                int c = Math.Clamp(value, 5, 45);
                if (_followMinDistance != c)
                {
                    _followMinDistance = c;
                    NotifyPropertyChanged(() => FollowMinDistance);
                }
            }
        }

        [DefaultValue(true)]
        public bool FollowAutoAcceptInvite
        {
            get => _followAutoAcceptInvite;
            set
            {
                if (_followAutoAcceptInvite != value)
                {
                    _followAutoAcceptInvite = value;
                    NotifyPropertyChanged(() => FollowAutoAcceptInvite);
                }
            }
        }

        [DefaultValue(false)]
        public bool FollowLootEnabled
        {
            get => _followLootEnabled;
            set
            {
                if (_followLootEnabled != value)
                {
                    _followLootEnabled = value;
                    NotifyPropertyChanged(() => FollowLootEnabled);
                }
            }
        }

        [DefaultValue(17889)]
        public int MarketBridgePort
        {
            get => _marketBridgePort;
            set
            {
                if (_marketBridgePort != value)
                {
                    _marketBridgePort = value;
                    NotifyPropertyChanged(() => MarketBridgePort);
                }
            }
        }

        [DefaultValue(false)]
        public bool EnableWaypointTaxi
        {
            get => _enableWaypointTaxi;
            set
            {
                if (_enableWaypointTaxi != value)
                {
                    _enableWaypointTaxi = value;
                    NotifyPropertyChanged(() => EnableWaypointTaxi);
                }
            }
        }

        [DefaultValue(90)]
        public int WaypointTaxiWaitTimeoutSeconds
        {
            get => _waypointTaxiWaitTimeoutSeconds;
            set
            {
                int c = Math.Clamp(value, 15, 300);
                if (_waypointTaxiWaitTimeoutSeconds != c)
                {
                    _waypointTaxiWaitTimeoutSeconds = c;
                    NotifyPropertyChanged(() => WaypointTaxiWaitTimeoutSeconds);
                }
            }
        }

        [DefaultValue(true)]
        public bool WaypointTaxiReplyInPartyChat
        {
            get => _waypointTaxiReplyInPartyChat;
            set
            {
                if (_waypointTaxiReplyInPartyChat != value)
                {
                    _waypointTaxiReplyInPartyChat = value;
                    NotifyPropertyChanged(() => WaypointTaxiReplyInPartyChat);
                }
            }
        }

        [DefaultValue(false)]
        public bool EnableTeamIpc
        {
            get => _enableTeamIpc;
            set
            {
                if (_enableTeamIpc != value)
                {
                    _enableTeamIpc = value;
                    NotifyPropertyChanged(() => EnableTeamIpc);
                }
            }
        }

        [DefaultValue("")]
        public string TeamPeerBridgeUrl
        {
            get => _teamPeerBridgeUrl;
            set
            {
                string norm = value?.Trim() ?? string.Empty;
                if (!string.Equals(_teamPeerBridgeUrl, norm, StringComparison.Ordinal))
                {
                    _teamPeerBridgeUrl = norm;
                    NotifyPropertyChanged(() => TeamPeerBridgeUrl);
                }
            }
        }

        [DefaultValue("")]
        public string TeamAuthToken
        {
            get => _teamAuthToken;
            set
            {
                string norm = value?.Trim() ?? string.Empty;
                if (!string.Equals(_teamAuthToken, norm, StringComparison.Ordinal))
                {
                    _teamAuthToken = norm;
                    NotifyPropertyChanged(() => TeamAuthToken);
                }
            }
        }

        private static bool IsValidAtlasStrategyProfile(string profile)
        {
            return string.Equals(profile, "AutoFromFlags", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(profile, "DeliriumSimulacrum", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(profile, "WaystoneSustainAndDensity", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(profile, "AbyssAndCurrency", StringComparison.OrdinalIgnoreCase);
        }

        public bool Validate(out IReadOnlyList<string> errors)
        {
            var err = new List<string>();

            if (string.IsNullOrWhiteSpace(ActiveTrade2League))
                err.Add("ActiveTrade2League must be non-empty.");
            if (string.IsNullOrWhiteSpace(ActiveBuildProfileName))
                err.Add("ActiveBuildProfileName must be non-empty.");
            if (EnableDedicatedFarm && string.IsNullOrWhiteSpace(DedicatedFarmAreaId))
                err.Add("DedicatedFarmAreaId must be non-empty when EnableDedicatedFarm is true.");
            if (!IsValidAtlasStrategyProfile(AtlasStrategyProfile))
                err.Add($"AtlasStrategyProfile '{AtlasStrategyProfile}' is not a valid profile.");
            if (!Enum.IsDefined(typeof(TradeSellerMode), TradeSellerMode))
                err.Add($"TradeSellerMode '{TradeSellerMode}' is invalid.");
            if (!Enum.IsDefined(typeof(BotOperatingMode), BotOperatingMode))
                err.Add($"BotOperatingMode '{BotOperatingMode}' is invalid.");

            void CheckIntRange(string name, int value, int min, int max)
            {
                if (value < min || value > max)
                    err.Add($"{name} ({value}) must be between {min} and {max}.");
            }

            CheckIntRange(nameof(LifeFlaskPercent), LifeFlaskPercent, 15, 95);
            CheckIntRange(nameof(ManaFlaskPercent), ManaFlaskPercent, 10, 90);
            CheckIntRange(nameof(EnergyShieldSkillPercent), EnergyShieldSkillPercent, 15, 90);
            CheckIntRange(nameof(CombatRange), CombatRange, 20, 95);
            CheckIntRange(nameof(LootRange), LootRange, 15, 85);
            CheckIntRange(nameof(MinUniqueExaltValue), MinUniqueExaltValue, 0, 100000);
            CheckIntRange(nameof(MinKeepRareScore), MinKeepRareScore, 20, 2000);
            CheckIntRange(nameof(DedicatedFarmTargetLevel), DedicatedFarmTargetLevel, 1, 100);
            CheckIntRange(nameof(FarmClearPercent), FarmClearPercent, 50, 95);
            CheckIntRange(nameof(MerchantTabIndex), MerchantTabIndex, 0, 20);
            CheckIntRange(nameof(UniqueUndercutPercent), UniqueUndercutPercent, 0, 50);
            CheckIntRange(nameof(MinGoldReserveFloor), MinGoldReserveFloor, 0, 5000000);
            CheckIntRange(nameof(MaxSingleItemExaltPercent), MaxSingleItemExaltPercent, 5, 100);
            CheckIntRange(nameof(MaxSingleItemExaltHardCap), MaxSingleItemExaltHardCap, 1, 1000);
            CheckIntRange(nameof(RepriceIntervalMinutes), RepriceIntervalMinutes, 5, 1440);
            CheckIntRange(nameof(RepriceMarkdownPercent), RepriceMarkdownPercent, 1, 90);
            CheckIntRange(nameof(MaxWaystoneStockPerTier), MaxWaystoneStockPerTier, 1, 100);
            CheckIntRange(nameof(MaxTabletStockPerType), MaxTabletStockPerType, 1, 500);
            CheckIntRange(nameof(ChaosMaxTrials), ChaosMaxTrials, 1, 10);
            CheckIntRange(nameof(SekhemasMaxFloors), SekhemasMaxFloors, 1, 4);
            CheckIntRange(nameof(SekhemasRestoreHonourThresholdPct), SekhemasRestoreHonourThresholdPct, 10, 95);
            CheckIntRange(nameof(CraftingBatchMapInterval), CraftingBatchMapInterval, 1, 50);
            CheckIntRange(nameof(CraftingBatchMinCandidates), CraftingBatchMinCandidates, 1, 60);
            CheckIntRange(nameof(MinExaltReserveForTier2Crafting), MinExaltReserveForTier2Crafting, 5, 10000);
            CheckIntRange(nameof(MaxCraftBankrollFractionPercent), MaxCraftBankrollFractionPercent, 1, 100);
            CheckIntRange(nameof(ProfitStopMinExaltValue), ProfitStopMinExaltValue, 5, 10000);
            CheckIntRange(nameof(TradeSellerMinValueEx), TradeSellerMinValueEx, 1, 100000);
            CheckIntRange(nameof(TradeSellerBuyerTimeoutSeconds), TradeSellerBuyerTimeoutSeconds, 10, 300);
            CheckIntRange(nameof(FollowDistance), FollowDistance, 10, 80);
            CheckIntRange(nameof(FollowMinDistance), FollowMinDistance, 5, 45);
            CheckIntRange(nameof(WaypointTaxiWaitTimeoutSeconds), WaypointTaxiWaitTimeoutSeconds, 15, 300);

            if (ListInChaosThreshold < 1)
                err.Add($"ListInChaosThreshold ({ListInChaosThreshold}) must be >= 1.");
            if (ListInDivineThreshold < 1)
                err.Add($"ListInDivineThreshold ({ListInDivineThreshold}) must be >= 1.");
            if (!double.IsFinite(ChaosCashOutMinExaltValue) || ChaosCashOutMinExaltValue < 0.0)
                err.Add($"ChaosCashOutMinExaltValue ({ChaosCashOutMinExaltValue}) must be finite and >= 0.");

            errors = err;
            return err.Count == 0;
        }

        public static bool ValidateJson(string json, out IReadOnlyList<string> errors)
        {
            var err = new List<string>();
            if (string.IsNullOrWhiteSpace(json))
            {
                err.Add("Settings JSON payload must not be empty.");
                errors = err;
                return false;
            }

            JObject root;
            try
            {
                root = JObject.Parse(json);
            }
            catch (Exception ex)
            {
                err.Add($"Settings JSON is malformed: {ex.Message}");
                errors = err;
                return false;
            }

            bool TryGetToken(string key, out JToken token)
            {
                foreach (var prop in root.Properties())
                {
                    if (string.Equals(prop.Name, key, StringComparison.OrdinalIgnoreCase))
                    {
                        token = prop.Value;
                        return true;
                    }
                }
                token = null;
                return false;
            }

            void CheckJsonInt(string key, int min, int max)
            {
                if (!TryGetToken(key, out var tok) || tok.Type == JTokenType.Null)
                    return;
                if (tok.Type != JTokenType.Integer)
                {
                    err.Add($"{key} must be an integer.");
                    return;
                }
                if (!long.TryParse(tok.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long raw))
                {
                    err.Add($"{key} ({tok}) is out of Int64 range (must be between {min} and {max}).");
                    return;
                }
                if (raw < min || raw > max)
                    err.Add($"{key} ({raw}) must be between {min} and {max}.");
            }

            void CheckJsonBool(string key, out bool? parsedValue)
            {
                parsedValue = null;
                if (!TryGetToken(key, out var tok) || tok.Type == JTokenType.Null)
                    return;
                if (tok.Type != JTokenType.Boolean)
                {
                    err.Add($"{key} must be a boolean.");
                    return;
                }
                parsedValue = tok.Value<bool>();
            }

            void CheckJsonNonEmptyString(string key, bool requiredIfPresent = true)
            {
                if (!TryGetToken(key, out var tok))
                    return;
                if (tok.Type != JTokenType.String)
                {
                    err.Add($"{key} must be a string.");
                    return;
                }
                if (requiredIfPresent && string.IsNullOrWhiteSpace(tok.Value<string>()))
                    err.Add($"{key} must not be empty or whitespace.");
            }

            CheckJsonInt(nameof(LifeFlaskPercent), 15, 95);
            CheckJsonInt(nameof(ManaFlaskPercent), 10, 90);
            CheckJsonInt(nameof(EnergyShieldSkillPercent), 15, 90);
            CheckJsonInt(nameof(CombatRange), 20, 95);
            CheckJsonInt(nameof(LootRange), 15, 85);
            CheckJsonInt(nameof(MinUniqueExaltValue), 0, 100000);
            CheckJsonInt(nameof(MinKeepRareScore), 20, 2000);
            CheckJsonInt(nameof(DedicatedFarmTargetLevel), 1, 100);
            CheckJsonInt(nameof(FarmClearPercent), 50, 95);
            CheckJsonInt(nameof(MerchantTabIndex), 0, 20);
            CheckJsonInt(nameof(UniqueUndercutPercent), 0, 50);
            CheckJsonInt(nameof(MinGoldReserveFloor), 0, 5000000);
            CheckJsonInt(nameof(MaxSingleItemExaltPercent), 5, 100);
            CheckJsonInt(nameof(MaxSingleItemExaltHardCap), 1, 1000);
            CheckJsonInt(nameof(RepriceIntervalMinutes), 5, 1440);
            CheckJsonInt(nameof(RepriceMarkdownPercent), 1, 90);
            CheckJsonInt(nameof(ListInChaosThreshold), 1, int.MaxValue);
            CheckJsonInt(nameof(ListInDivineThreshold), 1, int.MaxValue);
            CheckJsonInt(nameof(MaxWaystoneStockPerTier), 1, 100);
            CheckJsonInt(nameof(MaxTabletStockPerType), 1, 500);
            CheckJsonInt(nameof(ChaosMaxTrials), 1, 10);
            CheckJsonInt(nameof(SekhemasMaxFloors), 1, 4);
            CheckJsonInt(nameof(SekhemasRestoreHonourThresholdPct), 10, 95);
            CheckJsonInt(nameof(CraftingBatchMapInterval), 1, 50);
            CheckJsonInt(nameof(CraftingBatchMinCandidates), 1, 60);
            CheckJsonInt(nameof(MinExaltReserveForTier2Crafting), 5, 10000);
            CheckJsonInt(nameof(MaxCraftBankrollFractionPercent), 1, 100);
            CheckJsonInt(nameof(ProfitStopMinExaltValue), 5, 10000);
            CheckJsonInt(nameof(TradeSellerMinValueEx), 1, 100000);
            CheckJsonInt(nameof(TradeSellerBuyerTimeoutSeconds), 10, 300);
            CheckJsonInt(nameof(FollowDistance), 10, 80);
            CheckJsonInt(nameof(FollowMinDistance), 5, 45);

            if (TryGetToken(nameof(ChaosCashOutMinExaltValue), out var cashTok) && cashTok.Type != JTokenType.Null)
            {
                if (cashTok.Type != JTokenType.Integer && cashTok.Type != JTokenType.Float)
                {
                    err.Add($"{nameof(ChaosCashOutMinExaltValue)} must be numeric.");
                }
                else
                {
                    try
                    {
                        double v = cashTok.Value<double>();
                        if (!double.IsFinite(v) || v < 0.0)
                            err.Add($"{nameof(ChaosCashOutMinExaltValue)} ({v}) must be finite and >= 0.");
                    }
                    catch
                    {
                        err.Add($"{nameof(ChaosCashOutMinExaltValue)} ({cashTok}) must be finite and >= 0.");
                    }
                }
            }

            CheckJsonBool(nameof(EnableDedicatedFarm), out bool? dedicatedFarmEnabled);
            CheckJsonBool(nameof(EnableLethalWaystoneModGuard), out _);
            CheckJsonBool(nameof(EnableCombat), out _);
            CheckJsonBool(nameof(EnableLooting), out _);
            CheckJsonBool(nameof(EnableAutonomousTrade2HttpBuyer), out _);

            CheckJsonNonEmptyString(nameof(ActiveTrade2League));
            CheckJsonNonEmptyString(nameof(ActiveBuildProfileName));

            if (dedicatedFarmEnabled == true)
            {
                if (!TryGetToken(nameof(DedicatedFarmAreaId), out var dfTok) ||
                    dfTok.Type != JTokenType.String ||
                    string.IsNullOrWhiteSpace(dfTok.Value<string>()))
                {
                    err.Add("DedicatedFarmAreaId must be non-empty when EnableDedicatedFarm is true.");
                }
            }
            else if (TryGetToken(nameof(DedicatedFarmAreaId), out var dfTokOpt) &&
                     dfTokOpt.Type != JTokenType.Null &&
                     dfTokOpt.Type != JTokenType.String)
            {
                err.Add("DedicatedFarmAreaId must be a string.");
            }

            if (TryGetToken(nameof(AtlasStrategyProfile), out var atlasTok) && atlasTok.Type != JTokenType.Null)
            {
                if (atlasTok.Type != JTokenType.String || !IsValidAtlasStrategyProfile(atlasTok.Value<string>()))
                    err.Add($"AtlasStrategyProfile '{atlasTok}' is not a valid profile.");
            }

            if (TryGetToken(nameof(TradeSellerMode), out var modeTok) && modeTok.Type != JTokenType.Null)
            {
                if (modeTok.Type == JTokenType.Integer)
                {
                    int mv = modeTok.Value<int>();
                    if (!Enum.IsDefined(typeof(TradeSellerMode), mv))
                        err.Add($"TradeSellerMode ({mv}) is out of range.");
                }
                else if (modeTok.Type == JTokenType.String)
                {
                    string ms = modeTok.Value<string>();
                    if (!Enum.TryParse<TradeSellerMode>(ms, ignoreCase: true, out var parsedMode) ||
                        !Enum.IsDefined(typeof(TradeSellerMode), parsedMode))
                    {
                        err.Add($"TradeSellerMode '{ms}' is invalid.");
                    }
                }
                else
                {
                    err.Add("TradeSellerMode must be an integer or string.");
                }
            }

            if (TryGetToken(nameof(BotOperatingMode), out var opTok) && opTok.Type != JTokenType.Null)
            {
                if (opTok.Type == JTokenType.Integer)
                {
                    int ov = opTok.Value<int>();
                    if (!Enum.IsDefined(typeof(BotOperatingMode), ov))
                        err.Add($"BotOperatingMode ({ov}) is out of range.");
                }
                else if (opTok.Type == JTokenType.String)
                {
                    string os = opTok.Value<string>();
                    if (!Enum.TryParse<BotOperatingMode>(os, ignoreCase: true, out var parsedOp) ||
                        !Enum.IsDefined(typeof(BotOperatingMode), parsedOp))
                    {
                        err.Add($"BotOperatingMode '{os}' is invalid.");
                    }
                }
                else
                {
                    err.Add("BotOperatingMode must be an integer or string.");
                }
            }

            errors = err;
            return err.Count == 0;
        }
    }
}
