export type PageId =
  | "overview"
  | "orchestrator"
  | "radar"
  | "schedule"
  | "performance"
  | "incidents"
  | "logs"
  | "market"
  | "learning"
  | "copilot"
  | "regex"
  | "config";

export interface LootDropInfo {
  name: string;
  rarity: string;
  itemClass: string;
  valueEx: number;
  stackCount: number;
  timestampUtc: string;
}

export interface SessionMetricsSnapshot {
  sessionStartUtc: string;
  elapsedSeconds: number;
  level: number;
  experiencePercent: number;
  experienceLeftThisLevel: number;
  xpGained: number;
  xpPerHour: number;
  estimatedSecondsToNextLevel?: number | null;
  currentGold: number;
  goldGained: number;
  goldPerHour: number;
  farmingProfitEx: number;
  farmingProfitPerHour: number;
  marketProfitEx: number;
  marketProfitPerHour: number;
  combinedProfitEx: number;
  combinedProfitPerHour: number;
  zonesVisited: number;
  zonesPerHour: number;
  averageZoneSeconds?: number | null;
  sessionDeaths: number;
  lootedCount: number;
  currencyLootedCount: number;
  uniqueLootedCount: number;
  marketTradeCount: number;
  recentDrops: LootDropInfo[];
  totalDamageDealt: number;
  generalCombatSeconds: number;
  generalAverageDps: number;
  bossDamageDealt: number;
  bossCombatSeconds: number;
  bossAverageDps: number;
}

export interface HealthSnapshot {
  timestampUtc: string;
  inGame: boolean;
  isInLoginScreen?: boolean;
  isCreateCharacterStateActive?: boolean;
  isSelectCharacterStateActive: boolean;
  isAreaLoadingStateActive: boolean;
  isLoadingStateActive: boolean;
  isReturnToTownButtonShowing?: boolean;
  lastDeathSummary?: string | null;
  processHookEnabled: boolean;
  botRunning: boolean;
  activeBot: string;
  areaName: string;
  areaHash: number;
  isTown: boolean;
  isMyHideoutArea: boolean;
  isMap: boolean;
  pausedGame: boolean;
  nearbyHostiles: number;
  recentNoTasksRan: boolean;
  position: string;
  isDead: boolean;
  cursorItem: string;
  openUIs: string[];
  level: number;
  experience: number;
  experienceGainedThisLevel: number;
  experienceLeftThisLevel: number;
  experiencePercent: number;
  health: number;
  maxHealth: number;
  energyShield: number;
  energyShieldMax: number;
  mana: number;
  maxMana: number;
  gold: number;
  atlasPhase: string;
  targetTierRange: string;
  currentAtlasGoal: string;
  activeEndgameQuests: string[];
  monstersRemaining?: number;
  deliriumActive?: boolean;
  deliriumBossRushActive?: boolean;
  mapPoiSummary?: string;
  coreAtlasPointsAllocated?: number;
  curFps?: number;
  curFrameTime?: number;
  curLatency?: number;
  energyShieldRegen?: number;
}

export interface SupervisorStatus {
  poeRunning: boolean;
  dpbRunning: boolean;
  pobReduxRunning?: boolean;
  marketAppRunning?: boolean;
  recentCrashCount: number;
  recentDeathCount: number;
  activeLogFile?: string | null;
  loopBreakerTripped: boolean;
  loopBreakerReason?: string | null;
  autoHealingPaused: boolean;
  snapshot?: HealthSnapshot | null;
  session?: SessionMetricsSnapshot | null;
}

export interface ScheduleWindow {
  kind: "Playing" | "Break" | string;
  startUk: string;
  endUk: string;
}

export interface ScheduleStatus {
  state: "Playing" | "Break" | "Sleeping" | string;
  mode: "Auto" | "ForcePlay" | "ForceSleep" | string;
  ukNow: string;
  ukTimeZoneId: string;
  nextTransitionUk?: string | null;
  nextState?: string | null;
  isExtendedDay: boolean;
  todayWindows: ScheduleWindow[];
}

export interface SupervisorIncident {
  id: string;
  category: "MajorIssue" | "Improvement" | "AutoHandled" | string;
  kind: string;
  timestampUtc: string;
  summary: string;
  actionTaken: string;
  whatFound?: string;
  whatSupervisorDid?: string;
  whatNeedsToBeDone?: string;
  recentLogLines?: string[];
}

export interface LearnerStats {
  available?: boolean;
  thresholds?: {
    minWaystoneSamples: number;
    minAtlasSamples: number;
    minMarketSamples: number;
  };
  waystone?: {
    atlasBaselineSamples?: number;
    sixModSampleCount?: number;
    sixModDeathEwma?: number;
    blacklistedStatsCount?: number;
    blacklistedMapStats?: string[];
    atlasMultipliers?: {
      boss?: number;
      irradiated?: number;
      corrupted?: number;
      league?: number;
    };
  };
  market?: {
    listedItemsTracked?: number;
    undercutCategories?: number;
    rareCalibrationBuckets?: number;
    faustusPairs?: number;
  };
}

export interface MarketBridgeStatus {
  available: boolean;
  appRunning?: boolean;
  ratiosCount?: number;
  arbitrageCount?: number;
  realizedProfitEx?: number;
  expectedProfitEx?: number;
  tradeCount?: number;
  ratios?: Array<{
    pair: string;
    bid: number;
    ask: number;
    spreadPct?: number;
  }>;
  orders?: Array<{
    pair: string;
    side: string;
    amount: number;
    price: number;
    expectedProfitEx: number;
  }>;
}

export interface RadarPoint {
  x: number;
  y: number;
}

export interface RadarLandmark {
  name?: string;
  label?: string;
  kind?: string;
  category?: string;
  tilePath?: string;
  tile?: string;
  pos?: RadarPoint;
  x?: number;
  y?: number;
  rawX?: number;
  rawY?: number;
  tileCount?: number;
}

export interface RadarStaticSnapshot {
  available?: boolean;
  inGame?: boolean;
  areaHash?: number;
  areaId?: string;
  areaName?: string;
  areaLevel?: number;
  cols?: number;
  rows?: number;
  bytesPerRow?: number;
  layer0Encoding?: string;
  walkabilityEncoding?: string;
  encoding?: string;
  layer0?: string;
  walkability?: string;
  grid?: string;
  landmarks?: RadarLandmark[];
}

export interface RadarMonster {
  id?: number;
  name?: string;
  rarity?: string;
  hpPct?: number;
  isAlive?: boolean;
  pos?: RadarPoint;
  x?: number;
  y?: number;
}

export interface RadarWorldItem {
  id?: number;
  name?: string;
  itemClass?: string;
  metadata?: string;
  rarity?: string;
  isQuest?: boolean;
  isQuestItem?: boolean;
  isCurrency?: boolean;
  isUnique?: boolean;
  pos?: RadarPoint;
  x?: number;
  y?: number;
}

export interface RadarPoi {
  id?: number;
  name?: string;
  label?: string;
  metadata?: string;
  destinationArea?: string;
  tilePath?: string;
  kind?: string;
  category?: string;
  isOpened?: boolean;
  isStrongbox?: boolean;
  pos?: RadarPoint;
  lastSeenPosition?: RadarPoint;
  x?: number;
  y?: number;
}

export interface RadarPlayer {
  name?: string;
  x: number;
  y: number;
  hpPct?: number;
  level?: number;
}

export interface RadarQuestObjective {
  title?: string;
  content?: string;
}

export interface RadarLiveSnapshot {
  available?: boolean;
  inGame?: boolean;
  utcMs?: number;
  areaHash?: number;
  areaName?: string;
  player?: RadarPlayer;
  playerName?: string;
  playerPos?: RadarPoint;
  activePath?: RadarPoint[];
  explorer?: {
    visited?: RadarPoint[];
    frontier?: RadarPoint[];
    activeWaypoint?: RadarPoint | null;
  };
  visitedWaypoints?: RadarPoint[];
  frontierWaypoints?: RadarPoint[];
  areaTransitions?: RadarPoi[];
  exits?: RadarPoi[];
  sleepingPois?: RadarPoi[];
  pois?: RadarPoi[];
  monsters?: RadarMonster[];
  worldItems?: RadarWorldItem[];
  chests?: RadarPoi[];
  minimapIcons?: RadarPoi[];
  questObjectives?: Array<RadarQuestObjective | string>;
}
