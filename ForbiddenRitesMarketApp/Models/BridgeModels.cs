namespace ForbiddenRitesMarketApp.Models
{
    public sealed class StashBankrollSnapshot
    {
        public int Gold { get; set; }
        public int ExaltedOrbs { get; set; }
        public int DivineOrbs { get; set; }
        public int ChaosOrbs { get; set; }
        public int RegalOrbs { get; set; }
        public int AlchemyOrbs { get; set; }
        public int AnnulmentOrbs { get; set; }
        public int TransmutationOrbs { get; set; }
        public int AugmentationOrbs { get; set; }
        public int VaalOrbs { get; set; }
        public bool StashScanned { get; set; }
        public int MaxSingleItemExaltBudget { get; set; }
        public bool MeetsGoldReserveFloor { get; set; }
        public DateTime LastUpdatedUtc { get; set; }
    }

    public sealed class EquippedSlotSnapshot
    {
        public string SlotName { get; set; } = string.Empty;
        public string TradeCategory { get; set; } = string.Empty;
        public string EquippedItemName { get; set; } = "(Empty)";
        public string BaseType { get; set; } = string.Empty;
        public int ItemLevel { get; set; }
        public int RequiredLevel { get; set; }
        public double EquippedScore { get; set; }
        public int GrantedStr { get; set; }
        public int GrantedDex { get; set; }
        public int GrantedInt { get; set; }
        public int GrantedSpirit { get; set; }
        public int GrantedTotalResist { get; set; }
        public int GrantedFireRes { get; set; }
        public int GrantedColdRes { get; set; }
        public int GrantedLightningRes { get; set; }
        public int MaxUsableStr { get; set; }
        public int MaxUsableDex { get; set; }
        public int MaxUsableInt { get; set; }
        public int RequiredMinSpirit { get; set; }
        public int RequiredMinTotalResist { get; set; }
        public List<string> StatLines { get; set; } = new();
    }

    public sealed class AutoCraftingTelemetrySnapshot
    {
        public int CraftsAttempted { get; set; }
        public int ZeroRngRescuesCompleted { get; set; }
        public double CurrencySpentEx { get; set; }
        public int SelfUpgradesCrafted { get; set; }
        public int ProfitStopHitsListed { get; set; }
        public double EstimatedCraftedValueEx { get; set; }
        public int QueuedDesecratedCount { get; set; }
        public int CompletedMapsSinceLastBatch { get; set; }
        public int ActiveCraftPlansCount { get; set; }
        public string LastCraftSummary { get; set; } = "Idle";
        public DateTime LastUpdatedUtc { get; set; }
    }

    public sealed class LiveCharacterSnapshot
    {
        public DateTime GeneratedAtUtc { get; set; }
        public string CharacterName { get; set; } = string.Empty;
        public string League { get; set; } = "Conquerors of Wraeclast";
        public int Level { get; set; }
        public string AreaName { get; set; } = string.Empty;
        public bool IsInGame { get; set; }
        public bool IsInTownOrHideout { get; set; }
        public bool IsInSellerHideout { get; set; }
        public int Strength { get; set; }
        public int Dexterity { get; set; }
        public int Intelligence { get; set; }
        public int SpiritTotal { get; set; }
        public int SpiritReserved { get; set; }
        public int SpiritFree { get; set; }
        public int TotalFireRes { get; set; }
        public int TotalColdRes { get; set; }
        public int TotalLightningRes { get; set; }
        public int CombatZoneResPenalty { get; set; }
        public int EffectiveGoldReserveFloor { get; set; } = 2000;
        public string ActiveBuildProfile { get; set; } = string.Empty;
        public string ActiveBuildStage { get; set; } = string.Empty;
        public string PreferredArmourDefense { get; set; } = string.Empty;
        public bool EternalLifeAllocated { get; set; }
        public bool ChaosInoculationAllocated { get; set; }
        public Dictionary<string, Dictionary<string, double>> ActiveSlotMinGates { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> TargetUniques { get; set; } = new();
        public Dictionary<string, double> ActiveStatWeights { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public StashBankrollSnapshot Bankroll { get; set; } = new();
        public AutoCraftingTelemetrySnapshot CraftingTelemetry { get; set; } = new();
        public List<EquippedSlotSnapshot> EquippedSlots { get; set; } = new();
    }

    public sealed class MarketBuyOrder
    {
        public string OrderId { get; set; } = Guid.NewGuid().ToString("N");
        public string ItemId { get; set; } = string.Empty;
        public string ItemName { get; set; } = string.Empty;
        public string SlotName { get; set; } = string.Empty;
        public string HideoutToken { get; set; } = string.Empty;
        public string PoeSessId { get; set; } = string.Empty;
        public double PriceAmount { get; set; }
        public string PriceCurrency { get; set; } = "exalted";
        public double NormalizedPriceEx { get; set; }
        public int GoldFee { get; set; }
        public double ExpectedScore { get; set; }
        public double EquippedScore { get; set; }
        public bool IsFlipOrder { get; set; }
        public bool IsAutoStaged { get; set; }
        public double MaxExaltBudget { get; set; }
        public double MaxDivineBudget { get; set; } = -1;
        public double TargetRelistPriceEx { get; set; }
        public double MinProfitEx { get; set; }
        public string Status { get; set; } = "Pending";
        public string StatusMessage { get; set; } = string.Empty;
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public sealed class FlipTarget
    {
        public string Name { get; set; } = string.Empty;
        public string BaseType { get; set; } = string.Empty;
        public string Category { get; set; } = "Unique";
        public double BaselineMedianEx { get; set; }
        public double VelocityScore { get; set; }
        public bool IsUnique { get; set; } = true;
        public string LiveQueryId { get; set; } = string.Empty;
    }

    public sealed class FlipOrder
    {
        public string DealId { get; set; } = Guid.NewGuid().ToString("N");
        public Trade2ListingItem Listing { get; set; } = new();
        public string ItemName { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public double BuyPriceEx { get; set; }
        public double BaselineMedianEx { get; set; }
        public double SecondFloorEx { get; set; }
        public double ThirdFloorEx { get; set; }
        public double TargetRelistPriceEx { get; set; }
        public double EstimatedNetProfitEx { get; set; }
        public double ProfitMarginPct { get; set; }
        public int GoldFee { get; set; }
        public double GoldPerExaltRoi { get; set; }
        public bool PassesGuardrails { get; set; }
        public string GuardrailSummary { get; set; } = string.Empty;
        public string Source { get; set; } = "Scan";
        public string SearchUrl { get; set; } = string.Empty;
        public DateTime DiscoveredUtc { get; set; } = DateTime.UtcNow;
        public string BuyPriceDisplay => $"{Listing.PriceAmount:0.##} {Listing.PriceCurrency}";
        public bool HasHideoutToken => !string.IsNullOrWhiteSpace(Listing.HideoutToken);
    }

    public sealed class ArbitrageOrder
    {
        public string OrderId { get; set; } = Guid.NewGuid().ToString("N");
        public string HaveCurrency { get; set; } = string.Empty;
        public string WantCurrency { get; set; } = string.Empty;
        public double GiveAmount { get; set; }
        public double ExpectedReceiveAmount { get; set; }
        // Exact BotBridge / MarketBridgeService CurrencyArbitrageOrder schema properties
        public int HaveQuantity
        {
            get => (int)Math.Round(GiveAmount);
            set { if (value > 0) GiveAmount = value; }
        }
        public int WantQuantity
        {
            get => (int)Math.Round(ExpectedReceiveAmount);
            set { if (value > 0) ExpectedReceiveAmount = value; }
        }
        public double BidRate { get; set; }
        public double AskRate { get; set; }
        public double SpreadPct { get; set; }
        public double NetProfitEx { get; set; }
        public double ExpectedProfitEx
        {
            get => NetProfitEx;
            set { if (Math.Abs(value) > 1e-9) NetProfitEx = value; }
        }
        public double ProfitMarginPct { get; set; }
        public int GoldFee { get; set; }
        public double ProfitPer1kGold { get; set; }
        public double HourlyVolumeEx { get; set; }
        public string PairDisplay => $"{HaveCurrency} -> {WantCurrency}";
        public string Status { get; set; } = "Pending";
        public string StatusMessage { get; set; } = "Queued for Faustus Currency Exchange";
        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public sealed class ProfitLedgerEntry
    {
        public string EntryId { get; set; } = Guid.NewGuid().ToString("N");
        public string OrderId { get; set; } = string.Empty;
        public string Kind { get; set; } = "Flip";
        public string ItemOrPair { get; set; } = string.Empty;
        public double CostEx { get; set; }
        public double RevenueEx { get; set; }
        public double ExpectedRevenueEx
        {
            get => RevenueEx;
            set { if (Math.Abs(value) > 1e-9) RevenueEx = value; }
        }
        public double NetProfitEx { get; set; }
        public double RealizedProfitEx
        {
            get => NetProfitEx;
            set { if (Math.Abs(value) > 1e-9) NetProfitEx = value; }
        }
        public int GoldSpent { get; set; }
        public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
        public string Notes { get; set; } = string.Empty;
    }

    public sealed class ProfitLedgerEnvelope
    {
        public double TotalRealizedProfitEx { get; set; }
        public double TotalExpectedProfitEx { get; set; }
        public int TotalGoldSpent { get; set; }
        public int EntryCount { get; set; }
        public List<ProfitLedgerEntry> Entries { get; set; } = new();
    }

    public sealed class Trade2ListingItem
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string TypeLine { get; set; } = string.Empty;
        public string BaseType { get; set; } = string.Empty;
        public string Rarity { get; set; } = string.Empty;
        public int ItemLevel { get; set; }
        public bool Corrupted { get; set; }
        public double PriceAmount { get; set; }
        public string PriceCurrency { get; set; } = string.Empty;
        public int GoldFee { get; set; }
        public string HideoutToken { get; set; } = string.Empty;
        public string SellerAccount { get; set; } = string.Empty;
        public DateTime IndexedUtc { get; set; }
        public int ReqLevel { get; set; }
        public int ReqStr { get; set; }
        public int ReqDex { get; set; }
        public int ReqInt { get; set; }
        public int BaseEnergyShield { get; set; }
        public int BaseArmour { get; set; }
        public int BaseEvasion { get; set; }
        public List<string> AllMods { get; set; } = new();
    }

    public sealed class CandidateUpgradeResult
    {
        public Trade2ListingItem Listing { get; set; } = new();
        public string SlotName { get; set; } = string.Empty;
        public string DisplayName => string.IsNullOrWhiteSpace(Listing.Name) ? Listing.TypeLine : $"{Listing.Name} ({Listing.TypeLine})";
        public string PriceDisplay => $"{Listing.PriceAmount:0.##} {Listing.PriceCurrency}";
        public double NormalizedPriceEx { get; set; }
        public int GoldFee => Listing.GoldFee;
        public double EquippedScore { get; set; }
        public double CandidateScore { get; set; }
        public double ScoreDelta { get; set; }
        public double RoiPerExalt { get; set; }
        public bool PassesConstraints { get; set; }
        public bool IsTargetUnique { get; set; }
        public string ConstraintSummary { get; set; } = string.Empty;
        public bool HasHideoutToken => !string.IsNullOrWhiteSpace(Listing.HideoutToken);
        public string SearchUrl { get; set; } = string.Empty;
        public string PobSummary { get; set; } = string.Empty;
        public string ModsSummary => string.Join(" | ", Listing.AllMods.Take(5));
    }

    public sealed class UpgradeEvaluationOptions
    {
        public string SearchUrl { get; set; } = string.Empty;
        public int? GoldReserveFloorOverride { get; set; }
        public double? MaxExaltBudget { get; set; }
        public double? MaxDivineBudget { get; set; }
        public double MinScoreDelta { get; set; }
        public double MinRoiPerExalt { get; set; }
        public bool RequireHideoutTokenForStaging { get; set; }
    }

    public sealed class StagedUpgradeAlert
    {
        public string AlertId { get; set; } = Guid.NewGuid().ToString("N");
        public string ItemId { get; set; } = string.Empty;
        public string SlotName { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string PriceDisplay { get; set; } = string.Empty;
        public double NormalizedPriceEx { get; set; }
        public int GoldFee { get; set; }
        public double EquippedScore { get; set; }
        public double CandidateScore { get; set; }
        public double ScoreDelta { get; set; }
        public double RoiPerExalt { get; set; }
        public string ConstraintSummary { get; set; } = string.Empty;
        public string SearchUrl { get; set; } = string.Empty;
        public string Status { get; set; } = "Staged";
        public DateTime DiscoveredUtc { get; set; } = DateTime.UtcNow;
        public bool HasHideoutToken => Listing != null && !string.IsNullOrWhiteSpace(Listing.HideoutToken);
        public Trade2ListingItem Listing { get; set; } = new();
    }
}
