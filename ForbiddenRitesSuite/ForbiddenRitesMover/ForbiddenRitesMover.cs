using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using DreamPoeBot.BotFramework;
using DreamPoeBot.Common;
using DreamPoeBot.Loki;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Bot.Pathfinding;
using DreamPoeBot.Loki.Bot.Pathfinding.RDWrapper.Types;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.Objects;
using log4net;
using CheckBox = System.Windows.Controls.CheckBox;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Label = System.Windows.Controls.Label;
using Message = DreamPoeBot.Loki.Bot.Message;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;

namespace ForbiddenRitesSuite.Mover
{
    public readonly struct ViewportBounds
    {
        public int WindowWidth { get; }
        public int WindowHeight { get; }
        public int ViewportLeft { get; }
        public int ViewportTop { get; }
        public int ViewportWidth { get; }
        public int ViewportHeight { get; }
        public bool IsUltrawideLetterboxed { get; }

        public int HorizontalMarginPx => ViewportLeft;
        public int ViewportRight => ViewportWidth > 0 ? ViewportLeft + ViewportWidth - 1 : ViewportLeft;
        public int ViewportBottom => ViewportHeight > 0 ? ViewportTop + ViewportHeight - 1 : ViewportTop;

        public ViewportBounds(
            int windowWidth,
            int windowHeight,
            int viewportLeft,
            int viewportTop,
            int viewportWidth,
            int viewportHeight,
            bool isUltrawideLetterboxed)
        {
            WindowWidth = windowWidth;
            WindowHeight = windowHeight;
            ViewportLeft = viewportLeft;
            ViewportTop = viewportTop;
            ViewportWidth = viewportWidth;
            ViewportHeight = viewportHeight;
            IsUltrawideLetterboxed = isUltrawideLetterboxed;
        }
    }

    public static class ViewportClickNormalizer
    {
        public const double StandardAspectRatio = 16.0 / 9.0;

        public static ViewportBounds ComputeCenteredViewport(int windowWidth, int windowHeight)
        {
            if (windowWidth <= 0 || windowHeight <= 0)
                return new ViewportBounds(windowWidth, windowHeight, 0, 0, Math.Max(0, windowWidth), Math.Max(0, windowHeight), false);

            double aspect = (double)windowWidth / windowHeight;
            if (aspect <= StandardAspectRatio + 0.01)
                return new ViewportBounds(windowWidth, windowHeight, 0, 0, windowWidth, windowHeight, false);

            int viewportWidth = Math.Clamp((int)Math.Round(windowHeight * StandardAspectRatio), 1, windowWidth);
            int leftMargin = Math.Max(0, (windowWidth - viewportWidth) / 2);
            return new ViewportBounds(windowWidth, windowHeight, leftMargin, 0, viewportWidth, windowHeight, leftMargin > 0);
        }

        public static (int X, int Y) NormalizeViewportCoordinate(
            int rawX,
            int rawY,
            int windowWidth,
            int windowHeight,
            bool coordinateIsViewportRelative = false)
        {
            var bounds = ComputeCenteredViewport(windowWidth, windowHeight);
            if (!bounds.IsUltrawideLetterboxed)
                return (rawX, rawY);

            int translatedX = coordinateIsViewportRelative ? rawX + bounds.ViewportLeft : rawX;
            int clampedX = Math.Clamp(translatedX, bounds.ViewportLeft, bounds.ViewportRight);
            int clampedY = Math.Clamp(rawY, bounds.ViewportTop, bounds.ViewportBottom);
            return (clampedX, clampedY);
        }

        public static (int X, int Y) ClampToActiveViewport(int x, int y, int windowWidth, int windowHeight)
            => NormalizeViewportCoordinate(x, y, windowWidth, windowHeight, coordinateIsViewportRelative: false);

        public static (int X, int Y) TranslateViewportToWindow(int viewportX, int viewportY, int windowWidth, int windowHeight)
            => NormalizeViewportCoordinate(viewportX, viewportY, windowWidth, windowHeight, coordinateIsViewportRelative: true);

        public static (int ScreenX, int ScreenY) NormalizeClientScreenCoordinate(
            int screenX,
            int screenY,
            int clientOriginScreenX,
            int clientOriginScreenY,
            int clientWidth,
            int clientHeight,
            bool coordinateIsViewportRelative = false)
        {
            if (clientWidth <= 0 || clientHeight <= 0)
                return (screenX, screenY);

            int localX = screenX - clientOriginScreenX;
            int localY = screenY - clientOriginScreenY;
            var (nx, ny) = NormalizeViewportCoordinate(localX, localY, clientWidth, clientHeight, coordinateIsViewportRelative);
            return (clientOriginScreenX + nx, clientOriginScreenY + ny);
        }
    }

    public sealed class ForbiddenRitesMoverSettings : JsonSettings
    {
        private static ForbiddenRitesMoverSettings _instance;
        public static ForbiddenRitesMoverSettings Instance => _instance ??= new ForbiddenRitesMoverSettings();

        private ForbiddenRitesMoverSettings()
            : base(GetSettingsFilePath(Configuration.Instance?.Name ?? "Default", "ForbiddenRitesMover.json"))
        {
        }

        private int _moveRange = 22;
        private int _singleUseDistance = 16;
        private int _pathRefreshRateMs = 250;
        private bool _openDoorsAutomatically = true;
        private bool _dodgeRollOnStuck = true;

        [DefaultValue(22)]
        public int MoveRange
        {
            get => _moveRange;
            set { if (_moveRange != value) { _moveRange = Math.Clamp(value, 8, 60); NotifyPropertyChanged(() => MoveRange); } }
        }

        [DefaultValue(16)]
        public int SingleUseDistance
        {
            get => _singleUseDistance;
            set { if (_singleUseDistance != value) { _singleUseDistance = Math.Clamp(value, 6, 45); NotifyPropertyChanged(() => SingleUseDistance); } }
        }

        [DefaultValue(250)]
        public int PathRefreshRateMs
        {
            get => _pathRefreshRateMs;
            set { if (_pathRefreshRateMs != value) { _pathRefreshRateMs = Math.Clamp(value, 50, 2000); NotifyPropertyChanged(() => PathRefreshRateMs); } }
        }

        [DefaultValue(true)]
        public bool OpenDoorsAutomatically
        {
            get => _openDoorsAutomatically;
            set { if (_openDoorsAutomatically != value) { _openDoorsAutomatically = value; NotifyPropertyChanged(() => OpenDoorsAutomatically); } }
        }

        [DefaultValue(true)]
        public bool DodgeRollOnStuck
        {
            get => _dodgeRollOnStuck;
            set { if (_dodgeRollOnStuck != value) { _dodgeRollOnStuck = value; NotifyPropertyChanged(() => DodgeRollOnStuck); } }
        }
    }

    public class ForbiddenRitesMover : IPlayerMover
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();

        private UserControl _gui;
        private PathResult _currentCmd;
        private uint _lastAreaHash;
        private readonly Stopwatch _orientPauseSw = new Stopwatch();
        private int _orientPauseDurationMs;
        private bool _patherLoaded;
        private static bool _isMoving;
        public static volatile bool IsDeliriumFogSprintActive;
        private static bool _isSprinting;
        private readonly Stopwatch _pathRefreshSw = new Stopwatch();
        private readonly Stopwatch _stuckSw = Stopwatch.StartNew();
        private readonly Stopwatch _lastMoveCallSw = Stopwatch.StartNew();
        private Vector2i _lastStuckCheckPos = Vector2i.Zero;
        private int _stuckCounter;
        private readonly Stopwatch _doorClickSw = new Stopwatch();
        private long _lastDoorClickMs;
        private int _lastDoorId;
        private int _doorAttempts;
        private int _doorClosedTicks;
        private Vector2i _lastRecoveryPos = Vector2i.Zero;
        private int _repeatRecoveryCount;
        private readonly Stopwatch _repeatRecoverySw = Stopwatch.StartNew();
        private readonly Stopwatch _telemetrySw = new Stopwatch();
        private Vector2i _lastTelemetryDest = Vector2i.Zero;
        private readonly HashSet<Vector2i> _blacklistedPoints = new HashSet<Vector2i>();
        private readonly Dictionary<int, long> _blacklistedDoorUntilMs = new Dictionary<int, long>();
        private readonly HashSet<int> _blockedDoorIds = new HashSet<int>();
        private readonly Stopwatch _doorBlacklistSw = Stopwatch.StartNew();
        private readonly Stopwatch _postDodgeGuardSw = new Stopwatch();
        private readonly Stopwatch _obstacleClock = Stopwatch.StartNew();
        private readonly List<(uint Id, long ExpireMs)> _tempObstacles = new List<(uint Id, long ExpireMs)>();
        private Vector2i _tangentAnchorPos = Vector2i.Zero;
        private readonly Stopwatch _tangentProgressSw = new Stopwatch();
        private Vector2i _lastRequestedDest = Vector2i.Zero;
        private Vector2i _prevMoveDest = Vector2i.Zero;
        private Vector2i _globalMoveProgressAnchor = Vector2i.Zero;
        private readonly Stopwatch _globalMoveProgressSw = new Stopwatch();
        private Vector2i _doorStartPos = Vector2i.Zero;
        private readonly Stopwatch _findPathFailSw = new Stopwatch();
        private readonly Stopwatch _lastFailReloadSw = new Stopwatch();
        private uint _findPathFailAreaHash;
        private int _consecutiveFindPathFails;
        private static readonly Stopwatch _sharpTurnPauseSw = new Stopwatch();
        private static readonly Stopwatch _sharpTurnLogSw = new Stopwatch();
        private static readonly Stopwatch _sprintActiveSw = new Stopwatch();
        private bool _hasLastSteerDir;
        private float _lastSteerDirX;
        private float _lastSteerDirY;
        private int _consecutiveSharpTurnTicks;

        public sealed class DestinationStallState
        {
            public uint AreaHash { get; set; }
            public Vector2i Destination { get; set; }
            public Vector2i LastStallPos { get; set; }
            public int StallCount { get; set; }
            public long LastStallMs { get; set; }
        }

        private const float DestinationStallClusterRadius = 35f;
        private const long DestinationStallWindowMs = 25000L;
        private const int DestinationStallPerturbThreshold = 2;
        private const int DestinationStallBlacklistThreshold = 3;
        private const int MaxDestinationStallEntries = 32;
        private static readonly List<DestinationStallState> _destinationStalls = new List<DestinationStallState>();
        private static readonly Stopwatch _destinationStallClock = Stopwatch.StartNew();
        private readonly Stopwatch _stallBlacklistLogSw = new Stopwatch();

        public static void ClearDestinationStallsForTests()
        {
            _destinationStalls.Clear();
            try
            {
                AppDomain.CurrentDomain.SetData("ForbiddenRites_LastGlobalStall", null);
                AppDomain.CurrentDomain.SetData("ForbiddenRites_DestinationStallFeedback", null);
            }
            catch { }
        }

        public static int RecordDestinationStall(
            uint areaHash,
            Vector2i myPosition,
            Vector2i destination,
            long? nowMsOverride = null)
        {
            if (destination == Vector2i.Zero)
                return 0;

            long nowMs = nowMsOverride ?? _destinationStallClock.ElapsedMilliseconds;
            _destinationStalls.RemoveAll(s =>
                (nowMs - s.LastStallMs) >= DestinationStallWindowMs ||
                (nowMs - s.LastStallMs) < 0L);

            for (int i = 0; i < _destinationStalls.Count; i++)
            {
                var existing = _destinationStalls[i];
                if (existing.AreaHash == areaHash && existing.Destination.Distance(destination) <= DestinationStallClusterRadius)
                {
                    existing.StallCount++;
                    existing.LastStallPos = myPosition;
                    existing.LastStallMs = nowMs;
                    return existing.StallCount;
                }
            }

            if (_destinationStalls.Count >= MaxDestinationStallEntries)
                _destinationStalls.RemoveAt(0);

            _destinationStalls.Add(new DestinationStallState
            {
                AreaHash = areaHash,
                Destination = destination,
                LastStallPos = myPosition,
                StallCount = 1,
                LastStallMs = nowMs
            });
            return 1;
        }

        public static int GetDestinationStallCount(
            uint areaHash,
            Vector2i destination,
            long? nowMsOverride = null)
        {
            if (destination == Vector2i.Zero)
                return 0;

            long nowMs = nowMsOverride ?? _destinationStallClock.ElapsedMilliseconds;
            _destinationStalls.RemoveAll(s =>
                (nowMs - s.LastStallMs) >= DestinationStallWindowMs ||
                (nowMs - s.LastStallMs) < 0L);

            for (int i = 0; i < _destinationStalls.Count; i++)
            {
                var s = _destinationStalls[i];
                if (s.AreaHash == areaHash && s.Destination.Distance(destination) <= DestinationStallClusterRadius)
                    return s.StallCount;
            }
            return 0;
        }

        public static bool IsDestinationStallBlacklisted(
            uint areaHash,
            Vector2i destination,
            long? nowMsOverride = null)
        {
            return GetDestinationStallCount(areaHash, destination, nowMsOverride) >= DestinationStallBlacklistThreshold;
        }

        public static bool TryComputePerturbedDestination(
            Vector2i myPosition,
            Vector2i destination,
            int stallCount,
            Func<Vector2i, bool> isValidCandidate,
            out Vector2i perturbed)
        {
            perturbed = Vector2i.Zero;
            if (stallCount < DestinationStallPerturbThreshold || destination == Vector2i.Zero)
                return false;

            float dx = destination.X - myPosition.X;
            float dy = destination.Y - myPosition.Y;
            float dist = (float)Math.Sqrt((double)dx * dx + (double)dy * dy);
            if (dist <= 24f)
                return false;

            double baseAngle = Math.Atan2(dy, dx);
            int sign = (stallCount % 2 == 0) ? 1 : -1;
            double[] angleOffsetsDeg = { 45.0 * sign, -45.0 * sign, 75.0 * sign, -75.0 * sign, 105.0 * sign, -105.0 * sign };
            float primaryRadius = Math.Clamp(dist * 0.55f, 36f, 90f);
            float[] radii = { primaryRadius, 45f };

            foreach (float radius in radii)
            {
                foreach (double deg in angleOffsetsDeg)
                {
                    double ang = baseAngle + deg * (Math.PI / 180.0);
                    var cand = new Vector2i(
                        myPosition.X + (int)Math.Round(Math.Cos(ang) * radius),
                        myPosition.Y + (int)Math.Round(Math.Sin(ang) * radius));
                    if (cand == Vector2i.Zero || cand.Distance(destination) <= 8f)
                        continue;
                    if (isValidCandidate == null || isValidCandidate(cand))
                    {
                        perturbed = cand;
                        return true;
                    }
                }
            }

            return false;
        }

        public string Name => "ForbiddenRitesMover";
        public string Description => "Path of Exile 2 ExilePather campaign & endgame mover with automatic AreaHash reload, door handling, and stuck recovery.";
        public string Author => "Antigravity";
        public string Version => "1.0.0";

        public JsonSettings Settings => ForbiddenRitesMoverSettings.Instance;
        public UserControl Control => _gui ??= BuildGui();
        public PathResult? CurrentCommand => _currentCmd;

        public void Initialize()
        {
            Log.Info("[ForbiddenRitesMover] Initialized.");
        }

        public void Deinitialize()
        {
            _gui = null;
        }

        public void Start()
        {
            _blacklistedPoints.Clear();
            _blacklistedDoorUntilMs.Clear();
            _blockedDoorIds.Clear();
            _currentCmd = default;
            _lastRequestedDest = Vector2i.Zero;
            _prevMoveDest = Vector2i.Zero;
            _globalMoveProgressAnchor = Vector2i.Zero;
            _globalMoveProgressSw.Reset();
            _stuckCounter = 0;
            _doorClickSw.Reset();
            _lastDoorClickMs = 0;
            _lastDoorId = 0;
            _doorAttempts = 0;
            _doorClosedTicks = 0;
            _doorStartPos = Vector2i.Zero;
            _lastRecoveryPos = Vector2i.Zero;
            _repeatRecoveryCount = 0;
            _repeatRecoverySw.Restart();
            _stuckSw.Restart();
            _lastMoveCallSw.Restart();
            _postDodgeGuardSw.Reset();
            _tangentAnchorPos = Vector2i.Zero;
            _tangentProgressSw.Reset();
            ClearExpiredTempObstacles(forceAll: true);
            _findPathFailSw.Reset();
            _lastFailReloadSw.Reset();
            _findPathFailAreaHash = 0;
            _consecutiveFindPathFails = 0;
            _sharpTurnPauseSw.Reset();
            _hasLastSteerDir = false;
            _consecutiveSharpTurnTicks = 0;
            _isMoving = false;
            IsDeliriumFogSprintActive = false;
            _sprintToggleSw.Reset();
            _sprintActiveSw.Reset();
            _lastSprintStopWasSharpTurn = false;
            _cachedPerturbedForDest = Vector2i.Zero;
            _cachedPerturbedTarget = Vector2i.Zero;
            ClearDestinationStallsForTests();
            SetSprintState(false);
            EnsurePatherReady();

            if (LokiPoe.IsInGame && LokiPoe.Me != null)
            {
                var moveSkill = GetMoveSkill(out int slot);
                if (moveSkill != null)
                {
                    string keyName = (moveSkill.BoundKeys != null && moveSkill.BoundKeys.Any())
                        ? string.Join(",", moveSkill.BoundKeys)
                        : "Unbound";
                    Log.InfoFormat("[ForbiddenRitesMover] Detected Move skill '{0}' on Slot {1} (Key={2}).", moveSkill.Name, slot, keyName);
                }
            }
        }

        public void Tick()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                return;

            EnsurePatherReady();

            // Release Keys.Space automatically whenever movement stops (e.g. preempted by combat, loot, UI, or dialog)
            // Use 550ms so normal 40-250ms bot loop ticks + FindPath/task scans never flicker Sprint off mid-run!
            if ((_isSprinting || _isMoving) && _lastMoveCallSw.IsRunning && _lastMoveCallSw.ElapsedMilliseconds > 550)
            {
                if (LokiPoe.ProcessHookManager.IsEnabled)
                {
                    SetSprintState(false);
                    _isMoving = false;
                }
                else
                {
                    _isSprinting = false;
                    _isMoving = false;
                }
                _hasLastSteerDir = false;
                _consecutiveSharpTurnTicks = 0;
            }

            if (_blacklistedPoints.Count > 120)
                _blacklistedPoints.Clear();

            ClearExpiredTempObstacles(forceAll: false);
        }

        public void Stop()
        {
            _pathRefreshSw.Reset();
            _doorClickSw.Reset();
            _lastDoorClickMs = 0;
            _lastDoorId = 0;
            _doorAttempts = 0;
            _doorClosedTicks = 0;
            _doorStartPos = Vector2i.Zero;
            _blockedDoorIds.Clear();
            _currentCmd = default;
            _lastRequestedDest = Vector2i.Zero;
            _prevMoveDest = Vector2i.Zero;
            _globalMoveProgressAnchor = Vector2i.Zero;
            _globalMoveProgressSw.Reset();
            _findPathFailSw.Reset();
            _consecutiveFindPathFails = 0;
            _postDodgeGuardSw.Reset();
            IsDeliriumFogSprintActive = false;
            _sprintToggleSw.Reset();
            _sprintActiveSw.Reset();
            _lastSprintStopWasSharpTurn = false;
            _cachedPerturbedForDest = Vector2i.Zero;
            _cachedPerturbedTarget = Vector2i.Zero;
            ClearDestinationStallsForTests();
            try
            {
                if (LokiPoe.ProcessHookManager.IsEnabled)
                    ReleaseAllKeysOnShutdown();
                else
                {
                    _isMoving = false;
                    _isSprinting = false;
                }
            }
            catch
            {
                _isMoving = false;
                _isSprinting = false;
            }
        }

        private static string GetMoverCallerName()
        {
            try
            {
                var st = new StackTrace(2, false);
                for (int i = 0; i < Math.Min(st.FrameCount, 10); i++)
                {
                    var m = st.GetFrame(i)?.GetMethod();
                    var dt = m?.DeclaringType;
                    if (dt == null) continue;
                    string full = dt.FullName ?? dt.Name;
                    if (full.Contains("ForbiddenRitesMover") || full.StartsWith("System."))
                        continue;
                    // Unwrap async compiler-generated state machine type (e.g. ZoneExplorerTask+<RunInternalAsync>d__42)
                    if (dt.DeclaringType != null && dt.Name.StartsWith("<"))
                        return $"{dt.DeclaringType.Name}.{dt.Name.Split('>')[0].TrimStart('<')}";
                    return $"{dt.Name}.{m.Name}";
                }
            }
            catch { }
            return "Unknown";
        }

        private static readonly Stopwatch _sprintToggleSw = new Stopwatch();
        private static bool _lastSprintStopWasSharpTurn;
        private Vector2i _cachedPerturbedForDest = Vector2i.Zero;
        private Vector2i _cachedPerturbedTarget = Vector2i.Zero;
        private int _cachedPerturbedForStallCount;

        private static void SetSprintState(bool sprint, bool sharpTurnPivot = false, bool skipHostileScan = false)
        {
            if (sprint && !skipHostileScan)
            {
                try
                {
                    if (LokiPoe.IsInGame && LokiPoe.CurrentWorldArea?.IsCombatArea == true &&
                        LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                            .Any(m => m != null && m.IsValid && m.IsAliveHostile && m.IsTargetable && !m.CannotDie &&
                                      !IsMoverIgnoredDaemonOrImmune(m) &&
                                      m.Distance <= (IsDeliriumFogSprintActive ? (m.Rarity == DreamPoeBot.Loki.Game.GameData.Rarity.Unique ? 26f : 12f) : 85f)))
                    {
                        sprint = false;
                    }
                }
                catch { }
            }

            if (sprint == _isSprinting)
                return;
            long reengageCooldownMs = _lastSprintStopWasSharpTurn ? 600 : 1800;
            if (sprint && _sprintToggleSw.IsRunning && _sprintToggleSw.ElapsedMilliseconds < reengageCooldownMs)
                return;

            if (sprint)
            {
                LokiPoe.ProcessHookManager.SetKeyState(Keys.Space, -32768);
                LokiPoe.Input.SimulateKeyEvent(Keys.Space, true, false, false);
                _isSprinting = true;
                _lastSprintStopWasSharpTurn = false;
                _sprintActiveSw.Restart();
                Log.Info("[ForbiddenRitesMover] Started Spacebar Sprint.");
            }
            else
            {
                LokiPoe.ProcessHookManager.SetKeyState(Keys.Space, 0);
                LokiPoe.Input.SimulateKeyEvent(Keys.Space, false, false, true);
                _isSprinting = false;
                _lastSprintStopWasSharpTurn = sharpTurnPivot;
                _sprintActiveSw.Reset();
                _sprintToggleSw.Restart();
                Log.Debug("[ForbiddenRitesMover] Stopped Spacebar Sprint.");
            }
        }

        private static void ResetMoveAndSprintState()
        {
            SetSprintState(false);
            LokiPoe.ProcessHookManager.ClearAllKeyStates();
            _isMoving = false;
        }

        private static void ReleaseAllKeysOnShutdown()
        {
            ResetMoveAndSprintState();
            try
            {
                LokiPoe.Input.ResetKeysState();
                typeof(LokiPoe.Input)
                    .GetMethod("ReleaseAllKeys", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                    ?.Invoke(null, null);
            }
            catch { }
        }

        private void EnsurePatherReady()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                return;

            if (!BotManager.IsRunning || !LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.StateManager.IsAreaLoadingStateActive)
                return;

            uint currentHash = LokiPoe.LocalData.AreaHash;
            if (currentHash == 0)
                return;

            if (!_patherLoaded || currentHash != _lastAreaHash)
            {
                try
                {
                    bool alreadyLoadedByBot = currentHash != 0 &&
                        AppDomain.CurrentDomain.GetData("ForbiddenRites_ExilePatherAreaHash") is uint loadedHash &&
                        loadedHash == currentHash;
                    bool patherReady = false;
                    if (alreadyLoadedByBot)
                    {
                        try { ExilePather.IsWalkable(LokiPoe.Me.Position); patherReady = true; } catch { patherReady = false; }
                    }
                    if (!patherReady)
                    {
                        ExilePather.Reload(true);
                        try { ExilePather.IsWalkable(LokiPoe.Me.Position); patherReady = true; } catch { patherReady = false; }
                        if (!patherReady)
                        {
                            _patherLoaded = false;
                            _lastAreaHash = 0;
                            AppDomain.CurrentDomain.SetData("ForbiddenRites_ExilePatherAreaHash", null);
                            return;
                        }
                        if (currentHash != 0)
                            AppDomain.CurrentDomain.SetData("ForbiddenRites_ExilePatherAreaHash", currentHash);
                    }
                    AppDomain.CurrentDomain.SetData("ForbiddenRites_LastGlobalStall", null);
                    AppDomain.CurrentDomain.SetData("ForbiddenRites_DestinationStallFeedback", null);
                    _destinationStalls.RemoveAll(s => s.AreaHash != currentHash);
                    bool isZoneTransition = _lastAreaHash != 0 && currentHash != _lastAreaHash;
                    _lastAreaHash = currentHash;
                    _patherLoaded = true;
                    if (isZoneTransition)
                    {
                        _orientPauseDurationMs = LokiPoe.Random.Next(80, 181);
                        _orientPauseSw.Restart();
                    }
                    _blacklistedPoints.Clear();
                    _blacklistedDoorUntilMs.Clear();
                    _blockedDoorIds.Clear();
                    _tempObstacles.Clear();
                    _tangentAnchorPos = Vector2i.Zero;
                    _tangentProgressSw.Reset();
                    _currentCmd = default;
                    _lastRequestedDest = Vector2i.Zero;
                    _prevMoveDest = Vector2i.Zero;
                    _globalMoveProgressAnchor = Vector2i.Zero;
                    _globalMoveProgressSw.Reset();
                    _lastDoorId = 0;
                    _doorAttempts = 0;
                    _doorClosedTicks = 0;
                    _doorStartPos = Vector2i.Zero;
                    _findPathFailSw.Reset();
                    _consecutiveFindPathFails = 0;
                    _findPathFailAreaHash = currentHash;
                    Log.InfoFormat("[ForbiddenRitesMover] Reloaded ExilePather for AreaHash=0x{0:X}.", currentHash);
                }
                catch (Exception ex)
                {
                    Log.WarnFormat("[ForbiddenRitesMover] ExilePather.Reload failed: {0}", ex.Message);
                }
            }
        }

        public bool MoveTowards(Vector2i destination, params dynamic[] user)
        {
            if (_orientPauseSw.IsRunning)
            {
                if (_orientPauseSw.ElapsedMilliseconds < _orientPauseDurationMs)
                    return true;
                _orientPauseSw.Reset();
            }
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            if (LokiPoe.StateManager.IsEscapeStateActive)
            {
                ResetMoveAndSprintState();
                _stuckCounter = 0;
                _lastStuckCheckPos = LokiPoe.MyPosition;
                _stuckSw.Restart();
                _lastMoveCallSw.Restart();
                _currentCmd = default;
                _lastRequestedDest = Vector2i.Zero;
                _prevMoveDest = Vector2i.Zero;
                _globalMoveProgressAnchor = Vector2i.Zero;
                _globalMoveProgressSw.Reset();
                _findPathFailSw.Reset();
                _consecutiveFindPathFails = 0;
                return false;
            }

            EnsurePatherReady();

            // Allow unstuck dodge-roll animation (~350ms) to complete before issuing new move/sprint inputs
            if (_postDodgeGuardSw.IsRunning && _postDodgeGuardSw.ElapsedMilliseconds < 350)
                return true;

            var settings = ForbiddenRitesMoverSettings.Instance;
            Vector2i myPosition = LokiPoe.MyPosition;

            uint currentAreaHash = 0;
            try { currentAreaHash = LokiPoe.LocalData.AreaHash; } catch { }
            int destStallCount = GetDestinationStallCount(currentAreaHash, destination);
            if (destStallCount >= DestinationStallBlacklistThreshold && myPosition.Distance(destination) > 16f)
            {
                if (!_stallBlacklistLogSw.IsRunning || _stallBlacklistLogSw.ElapsedMilliseconds >= 2000)
                {
                    _stallBlacklistLogSw.Restart();
                    Log.WarnFormat("[ForbiddenRitesMover] Destination {0} blacklisted after {1} stalls (pos={2}, caller={3}); returning false.",
                        destination, destStallCount, myPosition, GetMoverCallerName());
                }
                ResetMoveAndSprintState();
                return false;
            }

            Vector2i pathDestination = destination;
            if (destStallCount >= DestinationStallPerturbThreshold && myPosition.Distance(destination) > 30f)
            {
                if (_cachedPerturbedForDest == destination && _cachedPerturbedForStallCount == destStallCount && _cachedPerturbedTarget != Vector2i.Zero)
                {
                    pathDestination = _cachedPerturbedTarget;
                }
                else if (TryComputePerturbedDestination(
                    myPosition,
                    destination,
                    destStallCount,
                    cand =>
                    {
                        try
                        {
                            var w = ExilePather.IsWalkable(cand) ? cand : ExilePather.FastWalkablePositionFor(cand, 18, true);
                            return w != Vector2i.Zero && ExilePather.PathExistsBetween(myPosition, w);
                        }
                        catch { return false; }
                    },
                    out Vector2i perturbedDest))
                {
                    try
                    {
                        var w = ExilePather.IsWalkable(perturbedDest) ? perturbedDest : ExilePather.FastWalkablePositionFor(perturbedDest, 18, true);
                        if (w != Vector2i.Zero)
                        {
                            pathDestination = w;
                            _cachedPerturbedForDest = destination;
                            _cachedPerturbedForStallCount = destStallCount;
                            _cachedPerturbedTarget = w;
                        }
                    }
                    catch { }
                }
            }
            else if (_cachedPerturbedForDest != Vector2i.Zero)
            {
                _cachedPerturbedForDest = Vector2i.Zero;
                _cachedPerturbedTarget = Vector2i.Zero;
                _cachedPerturbedForStallCount = 0;
            }

            if (!_telemetrySw.IsRunning || (_telemetrySw.ElapsedMilliseconds >= 4000 && myPosition.Distance(destination) > 15f && destination.Distance(_lastTelemetryDest) >= 25f))
            {
                _telemetrySw.Restart();
                _lastTelemetryDest = destination;
                Log.DebugFormat("[MoverTelemetry] caller={0} | pos={1} -> dest={2} (dist={3:F1}) | sprint={4}",
                    GetMoverCallerName(), myPosition, destination, myPosition.Distance(destination), _isSprinting);
            }

            // Reset stuck timer when resuming movement after combat/UI pauses (>500ms without MoveTowards)
            if (_lastMoveCallSw.IsRunning && _lastMoveCallSw.ElapsedMilliseconds > 500)
            {
                _stuckCounter = 0;
                _lastStuckCheckPos = myPosition;
                _stuckSw.Restart();
                _tangentAnchorPos = myPosition;
                _tangentProgressSw.Restart();
                _currentCmd = default;
                _lastRequestedDest = Vector2i.Zero;
                _prevMoveDest = destination;
                _hasLastSteerDir = false;
                _consecutiveSharpTurnTicks = 0;
                _globalMoveProgressAnchor = myPosition;
                _globalMoveProgressSw.Restart();
            }
            else if (_prevMoveDest == Vector2i.Zero || destination.Distance(_prevMoveDest) > 12f)
            {
                // Meaningful destination switch (e.g. ZoneExplorer -> LootAndInteract):
                // reset local path-tangent and sharp-turn anchors so reversing direction never triggers false wall-stalls or Sprint drops.
                _prevMoveDest = destination;
                _tangentAnchorPos = myPosition;
                _tangentProgressSw.Restart();
                _hasLastSteerDir = false;
                _consecutiveSharpTurnTicks = 0;
                _stuckCounter = 0;
                _lastStuckCheckPos = myPosition;
                _stuckSw.Restart();
            }
            _lastMoveCallSw.Restart();

            if (_globalMoveProgressAnchor == Vector2i.Zero || myPosition.Distance(_globalMoveProgressAnchor) > 8f)
            {
                _globalMoveProgressAnchor = myPosition;
                _globalMoveProgressSw.Restart();
            }
            else if (_globalMoveProgressSw.ElapsedMilliseconds >= 1800 && myPosition.Distance(destination) > 12f)
            {
                _stuckCounter = Math.Max(_stuckCounter, 2);
                Log.WarnFormat("[ForbiddenRitesMover] Global multi-dest stationary stall detected at {0} -> dest={1} (moved <=8f over {2}ms, caller={3}). Running recovery.",
                    myPosition, destination, _globalMoveProgressSw.ElapsedMilliseconds, GetMoverCallerName());
                AppDomain.CurrentDomain.SetData("ForbiddenRites_LastGlobalStall",
                    $"{LokiPoe.LocalData.AreaHash}|{myPosition.X},{myPosition.Y}|{destination.X},{destination.Y}");
                PerformStuckRecovery(myPosition, destination, settings);
                _lastStuckCheckPos = myPosition;
                _stuckSw.Restart();
                _tangentAnchorPos = myPosition;
                _tangentProgressSw.Restart();
                _globalMoveProgressAnchor = myPosition;
                _globalMoveProgressSw.Restart();
                return true;
            }

            if (_lastStuckCheckPos == Vector2i.Zero)
                _lastStuckCheckPos = myPosition;
            if (_tangentAnchorPos == Vector2i.Zero || !_tangentProgressSw.IsRunning)
            {
                _tangentAnchorPos = myPosition;
                _tangentProgressSw.Restart();
            }

            // Dual stuck detector:
            // 1) Raw displacement <= 5 over 900ms (fast stall refresh, 1800ms recovery)
            // 2) Projected progress along local path tangent < 2.0f over 2500ms (catches wall-sliding/oscillation)
            if (_stuckSw.ElapsedMilliseconds >= 900)
            {
                if (myPosition.Distance(_lastStuckCheckPos) <= 5)
                {
                    _stuckCounter++;
                    if (_stuckCounter == 1)
                    {
                        _currentCmd = default;
                        _lastRequestedDest = Vector2i.Zero;
                        _pathRefreshSw.Reset();
                    }
                    else if (_stuckCounter >= 2)
                    {
                        Log.WarnFormat("[ForbiddenRitesMover] Stuck detected at {0} -> dest={1} (dist={2:F1}, sprint={3}, count={4}, caller={5}). Running recovery.",
                            myPosition, destination, myPosition.Distance(destination), _isSprinting, _stuckCounter, GetMoverCallerName());
                        PerformStuckRecovery(myPosition, destination, settings);
                        _lastStuckCheckPos = myPosition;
                        _stuckSw.Restart();
                        _tangentAnchorPos = myPosition;
                        _tangentProgressSw.Restart();
                        return true;
                    }
                }
                else
                {
                    _stuckCounter = 0;
                }

                _lastStuckCheckPos = myPosition;
                _stuckSw.Restart();
            }

            if (_tangentProgressSw.ElapsedMilliseconds >= 2500)
            {
                Vector2i tangentTarget = (_currentCmd.Path != null && _currentCmd.Path.Count > 0) ? _currentCmd.Path[0] : destination;
                float tx = tangentTarget.X - _tangentAnchorPos.X;
                float ty = tangentTarget.Y - _tangentAnchorPos.Y;
                float tLen = (float)Math.Sqrt(tx * tx + ty * ty);
                if (tLen > 1.0f)
                {
                    float projected = ((myPosition.X - _tangentAnchorPos.X) * (tx / tLen)) + ((myPosition.Y - _tangentAnchorPos.Y) * (ty / tLen));
                    if (projected < 2.0f && myPosition.Distance(destination) > 8f)
                    {
                        _stuckCounter = Math.Max(_stuckCounter + 1, 2);
                        Log.WarnFormat("[ForbiddenRitesMover] Path-tangent stall detected at {0} -> dest={1} (projected={2:F2} < 2.0 over 2500ms, caller={3}). Running recovery.",
                            myPosition, destination, projected, GetMoverCallerName());
                        PerformStuckRecovery(myPosition, destination, settings);
                        _lastStuckCheckPos = myPosition;
                        _stuckSw.Restart();
                        _tangentAnchorPos = myPosition;
                        _tangentProgressSw.Restart();
                        return true;
                    }
                    else if (projected >= 8.0f)
                    {
                        _repeatRecoveryCount = 0;
                    }
                }
                _tangentAnchorPos = myPosition;
                _tangentProgressSw.Restart();
            }

            // Check if a closed door / TriggerableBlockage is right in front of us
            if (settings.OpenDoorsAutomatically && TryOpenNearbyDoor(myPosition, out bool clickedDoorThisTick))
            {
                if (clickedDoorThisTick)
                {
                    // Reset movement stuck timer on actual door click so the 3-attempt door open sequence isn't aborted by a ~120ms dodge roll
                    _stuckCounter = 0;
                    _lastStuckCheckPos = myPosition;
                    _stuckSw.Restart();
                    if (_doorStartPos == Vector2i.Zero)
                        _doorStartPos = myPosition;
                    if (myPosition.Distance(_doorStartPos) <= 5)
                        _doorClosedTicks++;
                    else
                    {
                        _doorClosedTicks = 0;
                        _doorStartPos = myPosition;
                    }
                }

                return true;
            }
            else
            {
                _doorClosedTicks = 0;
            }

            Vector2i continuationDest = (user != null && user.Length > 0 && user[0] is Vector2i contVec)
                ? contVec
                : Vector2i.Zero;
            float extraRemainingDist = continuationDest != Vector2i.Zero ? destination.Distance(continuationDest) : 0f;

            bool needNewPath =
                _currentCmd.Path == null ||
                (_lastRequestedDest != destination && _lastRequestedDest != pathDestination) ||
                !_pathRefreshSw.IsRunning ||
                _pathRefreshSw.ElapsedMilliseconds > settings.PathRefreshRateMs ||
                _currentCmd.Path.Count == 0 ||
                _currentCmd.Path.All(p => myPosition.Distance(p) > 25);

            if (needNewPath)
            {
                Vector2i startPos = ExilePather.IsWalkable(myPosition) ? myPosition : ExilePather.FastWalkablePositionFor(myPosition, 20, true);
                if (startPos == Vector2i.Zero)
                    startPos = myPosition;

                _currentCmd = ExilePather.FindPath(startPos, pathDestination, true, 18);
                if ((!_currentCmd.Success || _currentCmd.Path == null || _currentCmd.Path.Count == 0) && pathDestination != destination)
                {
                    _currentCmd = ExilePather.FindPath(startPos, destination, true, 18);
                }
                if (!_currentCmd.Success || _currentCmd.Path == null || _currentCmd.Path.Count == 0)
                {
                    // Fallback: try FastWalkablePositionFor destination
                    Vector2i walkableDest = ExilePather.FastWalkablePositionFor(pathDestination, 25, true);
                    if (walkableDest != Vector2i.Zero && walkableDest != pathDestination)
                    {
                        _currentCmd = ExilePather.FindPath(startPos, walkableDest, true, 18);
                    }
                }

                if (!_currentCmd.Success || _currentCmd.Path == null || _currentCmd.Path.Count == 0)
                {
                    _pathRefreshSw.Restart();
                    bool forceDirect = user != null && user.Any(u => u is string s && string.Equals(s, "force_direct", StringComparison.OrdinalIgnoreCase));
                    if (forceDirect && myPosition.Distance(destination) <= 260)
                    {
                        _findPathFailSw.Reset();
                        _consecutiveFindPathFails = 0;
                        float dx = destination.X - myPosition.X;
                        float dy = destination.Y - myPosition.Y;
                        float len = (float)Math.Sqrt(dx * dx + dy * dy);
                        Vector2i directStep = len > 25f
                            ? new Vector2i(myPosition.X + (int)Math.Round(dx / len * 25f), myPosition.Y + (int)Math.Round(dy / len * 25f))
                            : destination;
                        return IssueMoveInput(myPosition, directStep, settings, continuationDest != Vector2i.Zero, extraRemainingDist);
                    }
                    // Direct short-range fallback only if within 28 units AND unobstructed straight raycast
                    if (myPosition.Distance(destination) <= 28 &&
                        ExilePather.Raycast(myPosition, destination, out _))
                    {
                        _findPathFailSw.Reset();
                        _consecutiveFindPathFails = 0;
                        return IssueMoveInput(myPosition, destination, settings, continuationDest != Vector2i.Zero, extraRemainingDist);
                    }

                    uint curHash = LokiPoe.LocalData.AreaHash;
                    if (curHash != _findPathFailAreaHash || !_findPathFailSw.IsRunning)
                    {
                        _findPathFailAreaHash = curHash;
                        _findPathFailSw.Restart();
                        _consecutiveFindPathFails = 1;
                    }
                    else
                    {
                        _consecutiveFindPathFails++;
                    }

                    // Debounced ExilePather.Reload(true) on persistent FindPath failures (>=2s & >=6 fails on same AreaHash, 8s reload cooldown)
                    if (_findPathFailSw.ElapsedMilliseconds >= 2000 &&
                        _consecutiveFindPathFails >= 6 &&
                        (!_lastFailReloadSw.IsRunning || _lastFailReloadSw.ElapsedMilliseconds >= 8000) &&
                        BotManager.IsRunning && LokiPoe.IsInGame && LokiPoe.Me != null && !LokiPoe.Me.IsDead &&
                        !LokiPoe.StateManager.IsAreaLoadingStateActive && LokiPoe.LocalData.AreaHash != 0)
                    {
                        try
                        {
                            Log.WarnFormat("[ForbiddenRitesMover] Persistent FindPath failures ({0} fails over {1}ms) for dest={2}; reloading ExilePather...",
                                _consecutiveFindPathFails, _findPathFailSw.ElapsedMilliseconds, destination);
                            ExilePather.Reload(true);
                            ReapplyBlockedDoorsToPather();
                        }
                        catch (Exception ex)
                        {
                            Log.DebugFormat("[ForbiddenRitesMover] Persistent FindPath ExilePather.Reload warning: {0}", ex.Message);
                        }
                        _lastFailReloadSw.Restart();
                        _findPathFailSw.Reset();
                        _consecutiveFindPathFails = 0;
                        _currentCmd = default;
                        _lastRequestedDest = Vector2i.Zero;

                        _currentCmd = ExilePather.FindPath(startPos, destination, true, 18);
                        if ((!_currentCmd.Success || _currentCmd.Path == null || _currentCmd.Path.Count == 0))
                        {
                            Vector2i walkableRetry = ExilePather.FastWalkablePositionFor(destination, 25, true);
                            if (walkableRetry != Vector2i.Zero && walkableRetry != destination)
                                _currentCmd = ExilePather.FindPath(startPos, walkableRetry, true, 18);
                        }
                    }

                    if (!_currentCmd.Success || _currentCmd.Path == null || _currentCmd.Path.Count == 0)
                    {
                        _lastRequestedDest = Vector2i.Zero;
                        _stuckCounter = 0;
                        _stuckSw.Restart();
                        return false;
                    }
                }

                _findPathFailSw.Reset();
                _consecutiveFindPathFails = 0;
                _lastRequestedDest = destination;
                _pathRefreshSw.Restart();
                Utility.BroadcastMessage(null, "FindPath_Result", _currentCmd);
            }

            var closedDoorBounds = CollectClosedDoorBounds(myPosition, 65f);

            // Advance past nodes we are already standing on or blacklisted
            while (_currentCmd.Path.Count > 1)
            {
                Vector2i candidate = _currentCmd.Path[0];
                if (_blacklistedPoints.Contains(candidate))
                {
                    if (ExilePather.Raycast(myPosition, _currentCmd.Path[1], out _) &&
                        !IsSegmentBlockedByClosedDoor(myPosition, _currentCmd.Path[1], closedDoorBounds))
                    {
                        _currentCmd.Path.RemoveAt(0);
                        continue;
                    }
                    break;
                }

                if (myPosition.Distance(candidate) <= 8f)
                {
                    _currentCmd.Path.RemoveAt(0);
                    continue;
                }

                break;
            }

            // Multi-node raycast string-pulling (up to 4 nodes ahead, <= 55f) while respecting closed doors/blockages
            if (_currentCmd.Path.Count > 1)
            {
                int maxLookaheadIdx = Math.Min(_currentCmd.Path.Count - 1, 4);
                int pullIdx = 0;
                for (int k = maxLookaheadIdx; k >= 1; k--)
                {
                    Vector2i ahead = _currentCmd.Path[k];
                    if (_blacklistedPoints.Contains(ahead))
                        continue;
                    if (myPosition.Distance(ahead) > 55f)
                        continue;
                    if (!ExilePather.Raycast(myPosition, ahead, out _))
                        continue;
                    if (IsSegmentBlockedByClosedDoor(myPosition, ahead, closedDoorBounds))
                        continue;

                    pullIdx = k;
                    break;
                }

                if (pullIdx > 0)
                {
                    _currentCmd.Path.RemoveRange(0, pullIdx);
                }
            }

            Vector2i nextPoint = _currentCmd.Path[0];
            if (_blacklistedPoints.Contains(nextPoint) &&
                (_currentCmd.Path.Count == 1 || myPosition.Distance(nextPoint) <= 18f))
            {
                _currentCmd = default;
                _lastRequestedDest = Vector2i.Zero;
                _pathRefreshSw.Reset();
                return false;
            }

            bool hasMoreWaypoints = _currentCmd.Path.Count > 1 || continuationDest != Vector2i.Zero;

            // Continuous lookahead steering: project past close intermediate nodes so SingleUseDistance (16f)
            // never kills Spacebar Sprint mid-corridor or around gentle bends.
            float nextDist = myPosition.Distance(nextPoint);
            float minContinuousSteerDist = Math.Max(settings.SingleUseDistance + 8, 24);
            if (hasMoreWaypoints && nextDist < minContinuousSteerDist)
            {
                Vector2i anchorAfter = _currentCmd.Path.Count > 1 ? _currentCmd.Path[1] : continuationDest;
                if (anchorAfter != Vector2i.Zero && anchorAfter != nextPoint)
                {
                    Vector2i seg = anchorAfter - nextPoint;
                    double segLen = Math.Sqrt((double)seg.X * seg.X + (double)seg.Y * seg.Y);
                    if (segLen > 1.0)
                    {
                        double pushDist = Math.Min(segLen, 36.0 - nextDist);
                        if (pushDist > 2.0)
                        {
                            Vector2i blended = new Vector2i(
                                nextPoint.X + (int)Math.Round((seg.X / segLen) * pushDist),
                                nextPoint.Y + (int)Math.Round((seg.Y / segLen) * pushDist));
                            if (ExilePather.Raycast(myPosition, blended, out _) &&
                                !IsSegmentBlockedByClosedDoor(myPosition, blended, closedDoorBounds))
                            {
                                nextPoint = blended;
                            }
                            else if (pushDist > 6.0)
                            {
                                double halfPush = pushDist * 0.5;
                                Vector2i halfBlended = new Vector2i(
                                    nextPoint.X + (int)Math.Round((seg.X / segLen) * halfPush),
                                    nextPoint.Y + (int)Math.Round((seg.Y / segLen) * halfPush));
                                if (ExilePather.Raycast(myPosition, halfBlended, out _) &&
                                    !IsSegmentBlockedByClosedDoor(myPosition, halfBlended, closedDoorBounds))
                                {
                                    nextPoint = halfBlended;
                                }
                            }
                        }
                    }
                }
            }

            Vector2i unjitteredPoint = nextPoint;
            Vector2i jitteredPoint = nextPoint + new Vector2i(LokiPoe.Random.Next(-2, 3), LokiPoe.Random.Next(-2, 3));
            if (ExilePather.Raycast(myPosition, jitteredPoint, out _) &&
                !IsSegmentBlockedByClosedDoor(myPosition, jitteredPoint, closedDoorBounds))
            {
                nextPoint = jitteredPoint;
            }

            return IssueMoveInput(myPosition, nextPoint, settings, hasMoreWaypoints, extraRemainingDist, unjitteredPoint, closedDoorBounds);
        }

        private void ReapplyBlockedDoorsToPather()
        {
            if (_blockedDoorIds.Count == 0 || !LokiPoe.IsInGame || LokiPoe.Me == null)
                return;

            var stillBlocked = new List<NetworkObject>();
            var reopenedDoors = new List<int>();
            try
            {
                foreach (var d in LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>())
                {
                    try
                    {
                        if (d == null || !d.IsValid)
                            continue;
                        int id = d.Id;
                        if (!_blockedDoorIds.Contains(id))
                            continue;
                        if (d.IsOpened)
                            reopenedDoors.Add(id);
                        else
                            stillBlocked.Add(d);
                    }
                    catch (InvalidDataException)
                    {
                        continue;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[ForbiddenRitesMover] ReapplyBlockedDoorsToPather scan warning: {0}", ex.Message);
            }

            if (reopenedDoors.Count > 0)
            {
                foreach (int rdId in reopenedDoors)
                {
                    _blockedDoorIds.Remove(rdId);
                    _blacklistedDoorUntilMs.Remove(rdId);
                    try { Utility.BroadcastMessage(this, "fr_door_unblocked", rdId); } catch { }
                }
            }

            if (stillBlocked.Count > 0)
            {
                try
                {
                    ExilePather.EditTriggerableBlockages(_ => true, stillBlocked);
                }
                catch (Exception ex)
                {
                    Log.DebugFormat("[ForbiddenRitesMover] ReapplyBlockedDoorsToPather EditTriggerableBlockages warning: {0}", ex.Message);
                }
            }
        }

        private bool TryOpenNearbyDoor(Vector2i myPosition, out bool clickedThisTick)
        {
            clickedThisTick = false;
            long nowMs = _doorBlacklistSw.ElapsedMilliseconds;

            // Unblock any previously blocked locked door if it has since been opened (e.g. via KeyPedestal/lever)
            if (_blockedDoorIds.Count > 0)
            {
                try
                {
                    var reopenedDoors = new List<NetworkObject>();
                    var reopenedIds = new List<int>();
                    foreach (var d in LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>())
                    {
                        try
                        {
                            if (d == null || !d.IsValid)
                                continue;
                            int id = d.Id;
                            if (_blockedDoorIds.Contains(id) && d.IsOpened)
                            {
                                reopenedDoors.Add(d);
                                reopenedIds.Add(id);
                            }
                        }
                        catch (InvalidDataException)
                        {
                            continue;
                        }
                    }

                    if (reopenedDoors.Count > 0)
                    {
                        ExilePather.EditTriggerableBlockages(_ => false, reopenedDoors);
                        foreach (int rdId in reopenedIds)
                        {
                            _blockedDoorIds.Remove(rdId);
                            _blacklistedDoorUntilMs.Remove(rdId);
                            try { Utility.BroadcastMessage(this, "fr_door_unblocked", rdId); } catch { }
                        }
                        _currentCmd = default;
                        _lastRequestedDest = Vector2i.Zero;
                    }
                }
                catch { }
            }

            TriggerableBlockage door = null;
            int doorId = 0;
            string doorName = string.Empty;
            float doorDist = float.MaxValue;
            Vector2i doorPos = Vector2i.Zero;

            var doors = LokiPoe.ObjectManager.Doors;
            if (doors != null)
            {
                foreach (var d in doors)
                {
                    try
                    {
                        if (d == null || !d.IsValid || d.IsOpened || !d.IsTargetable ||
                            (d.Metadata ?? string.Empty).Contains("DoorAuto", StringComparison.OrdinalIgnoreCase))
                            continue;
                        float dist = d.Distance;
                        if (dist > 18f)
                            continue;
                        int id = d.Id;
                        if (_blacklistedDoorUntilMs.TryGetValue(id, out long untilMs) && nowMs < untilMs)
                            continue;
                        if (dist < doorDist)
                        {
                            door = d;
                            doorId = id;
                            doorDist = dist;
                            doorName = d.Name ?? string.Empty;
                            doorPos = d.Position;
                        }
                    }
                    catch (InvalidDataException)
                    {
                        continue;
                    }
                }
            }

            if (door == null)
            {
                List<NetworkObject> newlyLockedBlockages = null;
                foreach (var d in LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>())
                {
                    try
                    {
                        if (d == null || !d.IsValid || d.IsOpened ||
                            (d.Metadata ?? string.Empty).Contains("DoorAuto", StringComparison.OrdinalIgnoreCase))
                            continue;
                        int id = d.Id;
                        if (!d.IsTargetable)
                        {
                            if (_blockedDoorIds.Add(id))
                            {
                                newlyLockedBlockages ??= new List<NetworkObject>();
                                newlyLockedBlockages.Add(d);
                            }
                            continue;
                        }
                        float dist = d.Distance;
                        if (dist > 18f)
                            continue;
                        if (_blacklistedDoorUntilMs.TryGetValue(id, out long untilMs) && nowMs < untilMs)
                            continue;
                        if (dist < doorDist)
                        {
                            door = d;
                            doorId = id;
                            doorDist = dist;
                            doorName = d.Name ?? string.Empty;
                            doorPos = d.Position;
                        }
                    }
                    catch (InvalidDataException)
                    {
                        continue;
                    }
                }
                if (newlyLockedBlockages != null && newlyLockedBlockages.Count > 0)
                {
                    try
                    {
                        ExilePather.EditTriggerableBlockages(_ => true, newlyLockedBlockages);
                    }
                    catch (Exception ex)
                    {
                        Log.DebugFormat("[ForbiddenRitesMover] EditTriggerableBlockages (locked) warning: {0}", ex.Message);
                    }
                }
            }

            if (door == null)
            {
                _doorAttempts = 0;
                _doorClosedTicks = 0;
                _lastDoorId = 0;
                _doorStartPos = Vector2i.Zero;
                return false;
            }

            if (doorId != _lastDoorId)
            {
                _lastDoorId = doorId;
                _doorAttempts = 0;
                _doorClosedTicks = 0;
                _doorStartPos = myPosition;
            }

            // Wait for the 3rd attempt's opening animation (~450ms) before concluding the door is locked
            if (_doorAttempts >= 3)
            {
                if (_doorClickSw.IsRunning && _doorClickSw.ElapsedMilliseconds < 450)
                    return true;

                _blacklistedDoorUntilMs[doorId] = nowMs + 30000;
                _blockedDoorIds.Add(doorId);
                try
                {
                    ExilePather.EditTriggerableBlockages(_ => true, new List<NetworkObject> { door });
                }
                catch (Exception ex)
                {
                    Log.DebugFormat("[ForbiddenRitesMover] EditTriggerableBlockages warning: {0}", ex.Message);
                }
                try { Utility.BroadcastMessage(this, "fr_door_blocked", doorId); } catch { }
                Log.WarnFormat("[ForbiddenRitesMover] Door '{0}' (Id={1}) did not open after {2} attempts; blocking in ExilePather and suppressing for 30s.",
                    doorName, doorId, _doorAttempts);
                _doorAttempts = 0;
                _doorClosedTicks = 0;
                _lastDoorId = 0;
                _doorStartPos = Vector2i.Zero;
                _currentCmd = default;
                _lastRequestedDest = Vector2i.Zero;
                return false;
            }

            // Feature 12: 500ms Stopwatch debounce so approaching a door does not send 30Hz LMB click spam
            if (_doorClickSw.IsRunning && _doorClickSw.ElapsedMilliseconds < 500)
            {
                return true;
            }

            Log.InfoFormat("[ForbiddenRitesMover] Opening blocking door '{0}' (Id={1}) at distance {2:F1} (attempt {3}).",
                doorName, doorId, doorDist, _doorAttempts + 1);

            ResetMoveAndSprintState();
            try
            {
                if (_doorAttempts >= 1)
                {
                    var rc = door.Components?.RenderComponent;
                    float targetX = rc != null && rc.InteractCenterWorld != Vector3.Zero
                        ? rc.InteractCenterWorld.X
                        : doorPos.X * 10.869565f;
                    float targetY = rc != null && rc.InteractCenterWorld != Vector3.Zero
                        ? rc.InteractCenterWorld.Y
                        : doorPos.Y * 10.869565f;
                    float targetZ = rc != null && rc.InteractCenterWorld != Vector3.Zero
                        ? rc.InteractCenterWorld.Z
                        : LokiPoe.ClientFunctions.GetHeightAt(doorPos.X, doorPos.Y) + 35f;

                    LokiPoe.ClientFunctions.WorldToScreen(targetX, targetY, targetZ, out int sx, out int sy);
                    if (sx > 0 && sy > 0)
                    {
                        if (TryGetClientSize(out int clientWidth, out int clientHeight))
                        {
                            (sx, sy) = ViewportClickNormalizer.ClampToActiveViewport(sx, sy, clientWidth, clientHeight);
                        }
                        MouseManager.SetMousePosition(new Vector2i(sx, sy), false);
                        MouseManager.ClickLMB(sx, sy);
                    }
                    else
                    {
                        MouseManager.SetMousePos("ForbiddenRitesMover.OpenDoor", doorPos, false);
                        MouseManager.ClickLMB(0, 0);
                    }
                }
                else
                {
                    MouseManager.SetMousePos("ForbiddenRitesMover.OpenDoor", doorPos, false);
                    MouseManager.ClickLMB(0, 0);
                }
                _doorClickSw.Restart();
                _lastDoorClickMs = Stopwatch.GetTimestamp();
                _doorAttempts++;
                clickedThisTick = true;
                _orientPauseDurationMs = LokiPoe.Random.Next(80, 181);
                _orientPauseSw.Restart();
                return true;
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[ForbiddenRitesMover] Door interaction warning: {0}", ex.Message);
                return false;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WinRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out WinRect lpRect);

        private static bool TryGetClientSize(out int width, out int height)
        {
            width = 0;
            height = 0;
            try
            {
                IntPtr hwnd = LokiPoe.ClientWindowHandle;
                if (hwnd != IntPtr.Zero && GetClientRect(hwnd, out WinRect rect))
                {
                    width = rect.Right - rect.Left;
                    height = rect.Bottom - rect.Top;
                    return width > 0 && height > 0;
                }
            }
            catch { }
            return false;
        }

        private static bool IsMoveOnlySkill(DreamPoeBot.Loki.RemoteMemoryObjects.Skill sk)
        {
            if (sk == null) return false;
            try
            {
                string name = sk.Name ?? string.Empty;
                string internalName = sk.InternalName ?? string.Empty;
                string internalId = sk.InternalId ?? string.Empty;
                return name.Equals("Move", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("Move Only", StringComparison.OrdinalIgnoreCase) ||
                       internalName.Equals("Move", StringComparison.OrdinalIgnoreCase) ||
                       internalId.Equals("Move", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static List<(int MinX, int MinY, int MaxX, int MaxY)> CollectClosedDoorBounds(Vector2i myPos, float maxRadius)
        {
            var result = new List<(int MinX, int MinY, int MaxX, int MaxY)>();
            try
            {
                foreach (var d in LokiPoe.ObjectManager.GetObjectsByType<TriggerableBlockage>())
                {
                    try
                    {
                        if (d == null || !d.IsValid || d.IsOpened || d.Distance > maxRadius)
                            continue;
                        Vector2i bMin = d.BoundsMin;
                        Vector2i bMax = d.BoundsMax;
                        if (bMin != Vector2i.Zero && bMax != Vector2i.Zero && bMax.X >= bMin.X && bMax.Y >= bMin.Y)
                            result.Add((bMin.X - 4, bMin.Y - 4, bMax.X + 4, bMax.Y + 4));
                        else
                        {
                            Vector2i p = d.Position;
                            result.Add((p.X - 10, p.Y - 10, p.X + 10, p.Y + 10));
                        }
                    }
                    catch (InvalidDataException) { continue; }
                }
            }
            catch { }
            return result;
        }

        private static bool ClipMoverSlab(double p, double q, ref double t0, ref double t1)
        {
            if (Math.Abs(p) < 1e-9) return q >= 0.0;
            double r = q / p;
            if (p < 0.0)
            {
                if (r > t1) return false;
                if (r > t0) t0 = r;
            }
            else
            {
                if (r < t0) return false;
                if (r < t1) t1 = r;
            }
            return true;
        }

        private static bool IsSegmentBlockedByClosedDoor(Vector2i a, Vector2i b, List<(int MinX, int MinY, int MaxX, int MaxY)> doors)
        {
            if (doors == null || doors.Count == 0)
                return false;
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            for (int i = 0; i < doors.Count; i++)
            {
                var d = doors[i];
                if (a.X >= d.MinX && a.X <= d.MaxX && a.Y >= d.MinY && a.Y <= d.MaxY)
                    continue;
                double t0 = 0.0, t1 = 1.0;
                if (ClipMoverSlab(-dx, a.X - d.MinX, ref t0, ref t1) &&
                    ClipMoverSlab(dx, d.MaxX - a.X, ref t0, ref t1) &&
                    ClipMoverSlab(-dy, a.Y - d.MinY, ref t0, ref t1) &&
                    ClipMoverSlab(dy, d.MaxY - a.Y, ref t0, ref t1) &&
                    t0 <= t1)
                {
                    return true;
                }
            }
            return false;
        }

        private static DreamPoeBot.Loki.RemoteMemoryObjects.Skill GetMoveSkill(out int moveSlot)
        {
            moveSlot = -1;
            try
            {
                if (!LokiPoe.IsInGame || LokiPoe.CurrentWorldArea == null || LokiPoe.InGameState.SkillBarHud.Skills == null)
                    return null;

                try
                {
                    var moveSkill = LokiPoe.InGameState.SkillBarHud.LastBoundMoveSkill;
                    if (moveSkill != null && moveSkill.Slots != null && moveSkill.Slots.Any())
                    {
                        moveSlot = moveSkill.Slots.Last();
                        return moveSkill;
                    }
                }
                catch (InvalidDataException) { }

                // Fallback 1: scan slots 1..13 strictly for the Move / Move Only skill (never match arbitrary Keys.Q combat spells)
                for (int s = 1; s <= 13; s++)
                {
                    try
                    {
                        var sk = LokiPoe.InGameState.SkillBarHud.Slot(s);
                        if (IsMoveOnlySkill(sk))
                        {
                            moveSlot = s;
                            return sk;
                        }
                    }
                    catch (InvalidDataException) { continue; }
                }

                // Fallback 2: scan SkillBarHud.Skills if Slot(s) returned null
                var skills = LokiPoe.InGameState.SkillBarHud.Skills;
                if (skills != null)
                {
                    foreach (var sk in skills)
                    {
                        try
                        {
                            if (IsMoveOnlySkill(sk))
                            {
                                if (sk.Slot > 0 && sk.Slot <= 13)
                                {
                                    moveSlot = sk.Slot;
                                    return sk;
                                }
                                if (sk.Slots != null && sk.Slots.Any())
                                {
                                    int assigned = sk.Slots.FirstOrDefault(sl => sl > 0 && sl <= 13);
                                    if (assigned > 0)
                                    {
                                        moveSlot = assigned;
                                        return sk;
                                    }
                                }
                            }
                        }
                        catch (InvalidDataException) { continue; }
                    }
                }
            }
            catch (InvalidDataException) { }

            return null;
        }

        private void ClearExpiredTempObstacles(bool forceAll)
        {
            if (_tempObstacles.Count == 0)
                return;

            long nowMs = _obstacleClock.ElapsedMilliseconds;
            bool removedAny = false;
            for (int i = _tempObstacles.Count - 1; i >= 0; i--)
            {
                if (forceAll || _tempObstacles[i].ExpireMs <= nowMs)
                {
                    try { ExilePather.RemoveObstacle(_tempObstacles[i].Id); } catch { }
                    _tempObstacles.RemoveAt(i);
                    removedAny = true;
                }
            }
            if (removedAny)
            {
                try { ExilePather.UpdateObstacles(); } catch { }
            }
        }

        private void AddTemporaryRepathBlock(Vector2i myPosition, Vector2i targetPos)
        {
            try
            {
                float dx = targetPos.X - myPosition.X;
                float dy = targetPos.Y - myPosition.Y;
                float len = (float)Math.Sqrt(dx * dx + dy * dy);
                if (len < 0.5f)
                    return;

                var blockCenter = new Vector2i(
                    myPosition.X + (int)Math.Round((dx / len) * 3.0f),
                    myPosition.Y + (int)Math.Round((dy / len) * 3.0f));
                uint obsId = ExilePather.AddCircleObstacle(blockCenter, 2.5f, "RepathBlock");
                if (obsId != uint.MaxValue)
                {
                    ExilePather.UpdateObstacles();
                    _tempObstacles.Add((obsId, _obstacleClock.ElapsedMilliseconds + 20000L));
                    if (_tempObstacles.Count > 12)
                    {
                        try { ExilePather.RemoveObstacle(_tempObstacles[0].Id); ExilePather.UpdateObstacles(); } catch { }
                        _tempObstacles.RemoveAt(0);
                    }
                }
            }
            catch { }
        }

        public static bool TryChooseUnwalkableOriginEscapeTarget(
            Vector2i myPosition,
            Vector2i nearestWalkable,
            int rollDistance,
            out Vector2i escapeTarget)
        {
            escapeTarget = Vector2i.Zero;
            if (nearestWalkable == Vector2i.Zero || nearestWalkable == myPosition)
                return false;

            int dx = nearestWalkable.X - myPosition.X;
            int dy = nearestWalkable.Y - myPosition.Y;
            double len = Math.Sqrt((double)dx * dx + (double)dy * dy);
            if (len < 0.1)
                return false;

            int dist = Math.Max(rollDistance, (int)Math.Ceiling(len));
            escapeTarget = new Vector2i(
                myPosition.X + (int)Math.Round((dx / len) * dist),
                myPosition.Y + (int)Math.Round((dy / len) * dist));
            return escapeTarget != myPosition;
        }

        private static bool TryFindEscapeProbe(Vector2i myPosition, Vector2i destination, out Vector2i bestProbe)
        {
            bestProbe = Vector2i.Zero;
            float baseGoalDist = myPosition.Distance(destination);
            float bestScore = float.MinValue;
            int[] radii = { 12, 22, 32 };
            List<(int MinX, int MinY, int MaxX, int MaxY)> closedDoors = null;
            try { closedDoors = CollectClosedDoorBounds(myPosition, 45f); } catch { }

            for (int rIdx = 0; rIdx < radii.Length; rIdx++)
            {
                int r = radii[rIdx];
                for (int dirIdx = 0; dirIdx < 8; dirIdx++)
                {
                    double angle = dirIdx * (Math.PI / 4.0);
                    var cand = new Vector2i(
                        myPosition.X + (int)Math.Round(Math.Cos(angle) * r),
                        myPosition.Y + (int)Math.Round(Math.Sin(angle) * r));
                    if (!ExilePather.IsWalkable(cand))
                        continue;
                    if (!ExilePather.Raycast(myPosition, cand, out _))
                        continue;
                    if (closedDoors != null && IsSegmentBlockedByClosedDoor(myPosition, cand, closedDoors))
                        continue;

                    float wallClearanceBonus = 0f;
                    try
                    {
                        float wallDist = ExilePather.DistanceToWall(cand, 12).Item1;
                        wallClearanceBonus = 0.35f * Math.Min(12f, Math.Max(0f, wallDist));
                    }
                    catch { }

                    float score = (baseGoalDist - cand.Distance(destination)) - (0.05f * r) + wallClearanceBonus;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestProbe = cand;
                    }
                }
            }

            return bestProbe != Vector2i.Zero;
        }

        private int _lastBreakableRecoveryId;
        private Vector2i _lastBreakableRecoveryDest;
        private int _breakableRecoveryAttempts;

        private void PerformStuckRecovery(Vector2i myPosition, Vector2i destination, ForbiddenRitesMoverSettings settings)
        {
            ResetMoveAndSprintState();

            // Smash blocking destructible urns/barrels/crates within 22f before hopping away
            // Bug #3 fix: track (breakable.Id, destination) attempts and verify UseAt result so a failed breakable cannot loop forever.
            try
            {
                var breakable = LokiPoe.ObjectManager.GetObjectsByType<Chest>()
                    .Where(c => c != null && c.IsValid && !c.IsOpened && c.Distance <= 22f &&
                                (c.OpensOnDamage ||
                                 (c.Name ?? string.Empty).Contains("Urn", StringComparison.OrdinalIgnoreCase) ||
                                 (c.Metadata ?? string.Empty).Contains("Urn", StringComparison.OrdinalIgnoreCase) ||
                                 (c.Metadata ?? string.Empty).Contains("Barrel", StringComparison.OrdinalIgnoreCase) ||
                                 (c.Metadata ?? string.Empty).Contains("Crate", StringComparison.OrdinalIgnoreCase) ||
                                 (c.Metadata ?? string.Empty).Contains("Jar", StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(c => c.Distance)
                    .FirstOrDefault();
                if (breakable != null && LokiPoe.ProcessHookManager.IsEnabled)
                {
                    bool sameBreakableForDest = breakable.Id == _lastBreakableRecoveryId &&
                                                destination.Distance(_lastBreakableRecoveryDest) <= 6f;
                    if (!sameBreakableForDest || _breakableRecoveryAttempts < 2)
                    {
                        var smashSlot = Enumerable.Range(1, 13)
                            .Select(s => new { Slot = s, Skill = LokiPoe.InGameState.SkillBarHud.Slot(s) })
                            .Where(x => x.Skill != null && x.Skill.CanUse(false, true, true) && !string.IsNullOrEmpty(x.Skill.Name) &&
                                        !x.Skill.Name.Equals("Move", StringComparison.OrdinalIgnoreCase) &&
                                        !x.Skill.Name.Contains("Convalescence", StringComparison.OrdinalIgnoreCase) &&
                                        !x.Skill.Name.Contains("Offering", StringComparison.OrdinalIgnoreCase) &&
                                        !x.Skill.Name.Contains("Sigil", StringComparison.OrdinalIgnoreCase))
                            .OrderBy(x => (x.Skill.Name.Contains("Contagion", StringComparison.OrdinalIgnoreCase) ||
                                           x.Skill.Name.Contains("Essence Drain", StringComparison.OrdinalIgnoreCase) ||
                                           x.Skill.Name.Contains("Chaos Bolt", StringComparison.OrdinalIgnoreCase) ||
                                           x.Skill.Name.Contains("Unearth", StringComparison.OrdinalIgnoreCase)) ? 0
                                          : (x.Skill.Name.Contains("Attack", StringComparison.OrdinalIgnoreCase) ? 2 : 1))
                            .ThenBy(x => x.Slot)
                            .FirstOrDefault();
                        if (smashSlot != null)
                        {
                            Log.InfoFormat("[ForbiddenRitesMover] Smashing blocking '{0}' at {1} (dist={2:F1}) with '{3}' (slot={4}).",
                                breakable.Name, breakable.Position, breakable.Distance, smashSlot.Skill.Name, smashSlot.Slot);
                            var smashRes = LokiPoe.InGameState.SkillBarHud.UseAt(smashSlot.Slot, false, breakable.Position);
                            if (sameBreakableForDest)
                            {
                                _breakableRecoveryAttempts++;
                            }
                            else
                            {
                                _lastBreakableRecoveryId = breakable.Id;
                                _lastBreakableRecoveryDest = destination;
                                _breakableRecoveryAttempts = 1;
                            }
                            if (smashRes == LokiPoe.InGameState.UseResult.None)
                            {
                                _stuckCounter = 0;
                                return;
                            }
                        }
                    }
                }
            }
            catch { }

            Vector2i repathTarget = destination;
            if (_currentCmd.Path != null && _currentCmd.Path.Count > 0)
            {
                _blacklistedPoints.Add(_currentCmd.Path[0]);
                repathTarget = _currentCmd.Path[0];
            }
            AddTemporaryRepathBlock(myPosition, repathTarget);
            if (destination != Vector2i.Zero && destination != repathTarget)
                AddTemporaryRepathBlock(myPosition, destination);

            uint stallAreaHash = 0;
            try { stallAreaHash = LokiPoe.LocalData.AreaHash; } catch { }
            int destStallCount = RecordDestinationStall(stallAreaHash, myPosition, destination);
            try
            {
                AppDomain.CurrentDomain.SetData("ForbiddenRites_LastGlobalStall",
                    $"{stallAreaHash}|{myPosition.X},{myPosition.Y}|{destination.X},{destination.Y}");
                AppDomain.CurrentDomain.SetData("ForbiddenRites_DestinationStallFeedback",
                    $"{stallAreaHash}|{myPosition.X},{myPosition.Y}|{destination.X},{destination.Y}|{destStallCount}");
            }
            catch { }
            if (destStallCount >= DestinationStallPerturbThreshold)
            {
                _currentCmd = default;
                _lastRequestedDest = Vector2i.Zero;
                Log.WarnFormat("[ForbiddenRitesMover] Destination stall #{0} for dest={1} near {2} (area=0x{3:X}); {4}.",
                    destStallCount, destination, myPosition, stallAreaHash,
                    destStallCount >= DestinationStallBlacklistThreshold ? "blacklisting destination" : "perturbing approach");
            }

            if (_lastRecoveryPos != Vector2i.Zero && myPosition.Distance(_lastRecoveryPos) <= 28f && _repeatRecoverySw.ElapsedMilliseconds <= 20000)
                _repeatRecoveryCount++;
            else
                _repeatRecoveryCount = 0;
            _lastRecoveryPos = myPosition;
            _repeatRecoverySw.Restart();

            int effectiveStage = _stuckCounter + _repeatRecoveryCount;

            // ExiledBot2 v0.11.0b 3-Stage Escalating Unstuck & Body-Block Detection (Hostile Monsters / Terrain)
            bool isBodyBlocked = false;
            try
            {
                isBodyBlocked = LokiPoe.ObjectManager.GetObjectsByType<Actor>()
                    .Any(a => a != null && a.IsValid && a.Id != LokiPoe.Me.Id && a.IsHostile && !a.IsDead && a.Distance <= 10f);
            }
            catch { }

            Vector2i delta = destination - myPosition;
            double deltaLen = Math.Sqrt(delta.X * delta.X + delta.Y * delta.Y);
            Vector2i hop = myPosition;
            int hopRadius = 18 + Math.Min(3, _repeatRecoveryCount) * 8;
            int sign = (effectiveStage % 2 == 0) ? 1 : -1;

            bool originWalkable = true;
            try { originWalkable = ExilePather.IsWalkable(myPosition); } catch { }
            bool usedUnwalkableEscape = false;

            if (!originWalkable)
            {
                // When standing in an unwalkable/desynced cell (e.g. a wall corner pocket), Raycast fails in all 8 directions.
                // Escape directly toward/past the nearest walkable tile instead of rolling blindly into walls.
                try
                {
                    Vector2i nearestWalkable = ExilePather.FastWalkablePositionFor(myPosition, 24, true);
                    if (TryChooseUnwalkableOriginEscapeTarget(myPosition, nearestWalkable, hopRadius, out hop))
                        usedUnwalkableEscape = true;
                }
                catch { }
            }

            if (usedUnwalkableEscape)
            {
                // hop is already aimed directly toward/past the nearest walkable tile.
            }
            else if (effectiveStage >= 3)
            {
                // Stage 2+: Prefer 8-direction LoS EscapeProbe (POEFixer/FollowBot), falling back to reverse-diagonal retreat hop
                if (!TryFindEscapeProbe(myPosition, destination, out hop))
                {
                    double revAngle = (deltaLen > 0.1 ? Math.Atan2(-delta.Y, -delta.X) : 0.0) + (sign * Math.PI / 4.0);
                    hop = new Vector2i(
                        myPosition.X + (int)Math.Round(Math.Cos(revAngle) * (hopRadius + 4)),
                        myPosition.Y + (int)Math.Round(Math.Sin(revAngle) * (hopRadius + 4)));
                }
            }
            else
            {
                // Stage 1: Perpendicular Lateral Hop (18-42 units)
                Vector2i perp = new Vector2i(-delta.Y, delta.X);
                double len = Math.Sqrt(perp.X * perp.X + perp.Y * perp.Y);
                if (len > 0.1)
                {
                    hop = new Vector2i(
                        myPosition.X + (int)Math.Round((perp.X / len) * hopRadius * sign),
                        myPosition.Y + (int)Math.Round((perp.Y / len) * hopRadius * sign));
                }
                else
                {
                    hop = new Vector2i(myPosition.X + LokiPoe.Random.Next(-hopRadius, hopRadius + 1), myPosition.Y + LokiPoe.Random.Next(-hopRadius, hopRadius + 1));
                }
            }

            if (!usedUnwalkableEscape)
            {
                Vector2i walkableHop = ExilePather.FastWalkablePositionFor(hop, 16, true);
                if (walkableHop != Vector2i.Zero)
                    hop = walkableHop;
            }

            try
            {
                if ((settings.DodgeRollOnStuck || isBodyBlocked) &&
                    !LokiPoe.StateManager.IsEscapeStateActive &&
                    !(LokiPoe.CurrentWorldArea?.IsTown ?? false))
                {
                    Log.InfoFormat("[ForbiddenRitesMover] Executing unstuck dodge roll to {0} (stage={1}, bodyBlocked={2}).",
                        hop, effectiveStage, isBodyBlocked);
                    MouseManager.SetMousePos("ForbiddenRitesMover.StuckDodge", hop, false);
                    LokiPoe.Input.SimulateKeyEvent(Keys.Space, true, false, true);
                    _postDodgeGuardSw.Restart();
                    _isSprinting = false;
                }
                else
                {
                    IssueMoveInput(myPosition, hop, settings);
                }
            }
            catch (Exception ex)
            {
                Log.DebugFormat("[ForbiddenRitesMover] Stuck recovery mouse warning: {0}", ex.Message);
            }

            _stuckCounter = 0;
            if (effectiveStage >= 4)
            {
                // Stage 3: Full navmesh & pathfinder reload, then reset repeat counter so we don't reload on every subsequent stall
                if (BotManager.IsRunning && LokiPoe.IsInGame && LokiPoe.Me != null &&
                    !LokiPoe.StateManager.IsAreaLoadingStateActive && LokiPoe.LocalData.AreaHash != 0)
                {
                    try
                    {
                        ExilePather.Reload(true);
                        ReapplyBlockedDoorsToPather();
                    }
                    catch (Exception ex)
                    {
                        Log.DebugFormat("[ForbiddenRitesMover] Stage 4 ExilePather.Reload warning: {0}", ex.Message);
                    }
                }
                _currentCmd = default;
                _lastRequestedDest = Vector2i.Zero;
                _repeatRecoveryCount = 0;
                _lastRecoveryPos = Vector2i.Zero;
            }
        }

        private static bool IsMoverIgnoredDaemonOrImmune(Monster m)
        {
            if (m == null) return true;
            try
            {
                if (m.CannotDie || m.IsHidden || m.IsImprisoned)
                    return true;
                string name = m.Name ?? string.Empty;
                if (name.Equals("Daemon", StringComparison.OrdinalIgnoreCase))
                    return true;
                string meta = m.Metadata ?? string.Empty;
                if (!string.IsNullOrEmpty(meta) &&
                    (meta.Contains("Daemon", StringComparison.OrdinalIgnoreCase) ||
                     meta.Contains("InvisibleFire", StringComparison.OrdinalIgnoreCase) ||
                     meta.Contains("OfferingSpike", StringComparison.OrdinalIgnoreCase) ||
                     meta.Contains("MonsterMod", StringComparison.OrdinalIgnoreCase) ||
                     meta.Contains("EssenceModDaemon", StringComparison.OrdinalIgnoreCase) ||
                     meta.Contains("TormentedSpirit", StringComparison.OrdinalIgnoreCase) ||
                     meta.Contains("/daemon/", StringComparison.OrdinalIgnoreCase) ||
                     meta.Contains("/clone/", StringComparison.OrdinalIgnoreCase) ||
                     meta.Contains("PlayerSummoned", StringComparison.OrdinalIgnoreCase) ||
                     meta.Contains("BossRoomMinimapIcon", StringComparison.OrdinalIgnoreCase) ||
                     meta.Contains("/runemarked", StringComparison.OrdinalIgnoreCase) ||
                     meta.Contains("DoodadDaemons", StringComparison.OrdinalIgnoreCase) ||
                     meta.Contains("PossesedDaemon", StringComparison.OrdinalIgnoreCase) ||
                     meta.Contains("PossessedDaemon", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
                if (m.GetStat(DreamPoeBot.Loki.Game.GameData.StatTypeGGG.CannotBeDamaged) > 0 ||
                    m.GetStat(DreamPoeBot.Loki.Game.GameData.StatTypeGGG.BaseCannotBeDamaged) > 0 ||
                    m.GetStat((DreamPoeBot.Loki.Game.GameData.StatTypeGGG)136) > 0 ||
                    m.GetStat((DreamPoeBot.Loki.Game.GameData.StatTypeGGG)871) > 0 ||
                    m.GetStat((DreamPoeBot.Loki.Game.GameData.StatTypeGGG)18186) > 0 ||
                    m.GetStat((DreamPoeBot.Loki.Game.GameData.StatTypeGGG)18189) > 0)
                {
                    return true;
                }
            }
            catch (InvalidDataException) { return true; }
            catch { }
            return false;
        }

        private static bool HasSprintBlockingHostileInCone(Vector2i myPos, float fwdX, float fwdY, bool hasFwdDir)
        {
            try
            {
                foreach (var m in LokiPoe.ObjectManager.GetObjectsByType<Monster>())
                {
                    try
                    {
                        if (m == null || !m.IsValid || !m.IsHostile || m.IsDead || !m.IsTargetable || IsMoverIgnoredDaemonOrImmune(m))
                            continue;
                        float d = m.Distance;
                        if (d > 55f)
                            continue;
                        if (d <= 30f)
                            return true;
                        if (!hasFwdDir)
                            return true;

                        Vector2i delta = m.Position - myPos;
                        float len = (float)Math.Sqrt((double)delta.X * delta.X + (double)delta.Y * delta.Y);
                        if (len <= 0.01f)
                            return true;
                        float dot = (delta.X / len) * fwdX + (delta.Y / len) * fwdY;
                        // cos(60 deg) = 0.5 -> only drop Sprint for hostiles >30f if within +-60 deg forward cone (<= 55f)
                        if (dot >= 0.5f)
                            return true;
                    }
                    catch (InvalidDataException) { continue; }
                }
            }
            catch { }
            return false;
        }

        public readonly struct SprintHysteresisDecision
        {
            public bool SafeToSprint { get; }
            public bool TriggerSharpTurnPivot { get; }
            public int NextConsecutiveSharpTurnTicks { get; }
            public float NextSmoothedDirX { get; }
            public float NextSmoothedDirY { get; }
            public bool NextHasSmoothedDir { get; }
            public float TurnCos { get; }

            public SprintHysteresisDecision(
                bool safeToSprint,
                bool triggerSharpTurnPivot,
                int nextConsecutiveSharpTurnTicks,
                float nextSmoothedDirX,
                float nextSmoothedDirY,
                bool nextHasSmoothedDir,
                float turnCos)
            {
                SafeToSprint = safeToSprint;
                TriggerSharpTurnPivot = triggerSharpTurnPivot;
                NextConsecutiveSharpTurnTicks = nextConsecutiveSharpTurnTicks;
                NextSmoothedDirX = nextSmoothedDirX;
                NextSmoothedDirY = nextSmoothedDirY;
                NextHasSmoothedDir = nextHasSmoothedDir;
                TurnCos = turnCos;
            }
        }

        public static bool TryComputeLookaheadTangent(
            Vector2i myPosition,
            IReadOnlyList<Vector2i> path,
            Vector2i fallbackPoint,
            float minLookaheadDist,
            out float dirX,
            out float dirY)
        {
            dirX = 0f;
            dirY = 0f;
            Vector2i target = fallbackPoint;
            if (path != null && path.Count > 0)
            {
                Vector2i chosen = Vector2i.Zero;
                Vector2i furthest = Vector2i.Zero;
                float furthestDist = 0f;
                for (int i = 0; i < path.Count; i++)
                {
                    Vector2i p = path[i];
                    float d = myPosition.Distance(p);
                    if (d > furthestDist)
                    {
                        furthestDist = d;
                        furthest = p;
                    }
                    if (d >= minLookaheadDist)
                    {
                        chosen = p;
                        break;
                    }
                }
                if (chosen != Vector2i.Zero)
                    target = chosen;
                else if (furthest != Vector2i.Zero && furthestDist > 4f)
                    target = furthest;
            }

            if (target == Vector2i.Zero)
                return false;

            float dx = target.X - myPosition.X;
            float dy = target.Y - myPosition.Y;
            float len = (float)Math.Sqrt((double)dx * dx + (double)dy * dy);
            if (len <= 0.5f)
                return false;

            dirX = dx / len;
            dirY = dy / len;
            return true;
        }

        public static SprintHysteresisDecision EvaluateSprintTurnAndHysteresis(
            bool isSprinting,
            long sprintHeldMs,
            bool inSharpTurnPivotWindow,
            bool hasFwdDir,
            float fwdX,
            float fwdY,
            bool hasPrevAnchorDir,
            float prevAnchorX,
            float prevAnchorY,
            int prevConsecutiveSharpTicks,
            float destDist,
            float steerDist,
            bool nearFinalNode,
            bool stopForFinalSingleClick,
            bool hasBlockingHostile,
            bool inTownOrHideout)
        {
            const float sharpTurnCosThreshold = 0.2588f; // 75 degrees
            const float severeHairpinCosThreshold = -0.4226f; // 115 degrees
            const long minSprintHoldMs = 700L;

            bool triggerSharpTurn = false;
            int nextSharpTicks = prevConsecutiveSharpTicks;
            float nextAnchorX = prevAnchorX;
            float nextAnchorY = prevAnchorY;
            bool nextHasAnchor = hasPrevAnchorDir;
            float turnCos = 1f;

            if (hasFwdDir)
            {
                if (!hasPrevAnchorDir)
                {
                    nextAnchorX = fwdX;
                    nextAnchorY = fwdY;
                    nextHasAnchor = true;
                    nextSharpTicks = 0;
                }
                else
                {
                    turnCos = fwdX * prevAnchorX + fwdY * prevAnchorY;
                    if (!inSharpTurnPivotWindow && isSprinting)
                    {
                        if (turnCos < sharpTurnCosThreshold)
                        {
                            nextSharpTicks = prevConsecutiveSharpTicks + 1;
                            bool severeUturn = turnCos < severeHairpinCosThreshold && sprintHeldMs >= 300L;
                            bool confirmedSharpTurn = nextSharpTicks >= 2 && sprintHeldMs >= 450L;
                            if (severeUturn || confirmedSharpTurn)
                            {
                                triggerSharpTurn = true;
                                nextSharpTicks = 0;
                                nextAnchorX = fwdX;
                                nextAnchorY = fwdY;
                            }
                        }
                        else
                        {
                            nextSharpTicks = 0;
                            float bx = prevAnchorX * 0.80f + fwdX * 0.20f;
                            float by = prevAnchorY * 0.80f + fwdY * 0.20f;
                            float bl = (float)Math.Sqrt((double)bx * bx + (double)by * by);
                            if (bl > 1e-4f)
                            {
                                nextAnchorX = bx / bl;
                                nextAnchorY = by / bl;
                            }
                        }
                    }
                    else
                    {
                        nextSharpTicks = 0;
                        float bx = prevAnchorX * 0.50f + fwdX * 0.50f;
                        float by = prevAnchorY * 0.50f + fwdY * 0.50f;
                        float bl = (float)Math.Sqrt((double)bx * bx + (double)by * by);
                        if (bl > 1e-4f)
                        {
                            nextAnchorX = bx / bl;
                            nextAnchorY = by / bl;
                        }
                    }
                }
            }

            bool hardStop = inTownOrHideout || stopForFinalSingleClick || hasBlockingHostile || (nearFinalNode && steerDist <= 20f);
            bool pivotStop = inSharpTurnPivotWindow || triggerSharpTurn;
            float sprintMinDist = isSprinting ? 22f : 125f;
            float steerMinDist = isSprinting ? 22f : 48f;

            bool softEligible = destDist > sprintMinDist && (!nearFinalNode || steerDist > steerMinDist);
            bool minHoldProtecting = isSprinting && sprintHeldMs < minSprintHoldMs && !hardStop && !pivotStop;
            bool safeToSprint = !hardStop && !pivotStop && (softEligible || minHoldProtecting);

            return new SprintHysteresisDecision(
                safeToSprint,
                triggerSharpTurn,
                nextSharpTicks,
                nextAnchorX,
                nextAnchorY,
                nextHasAnchor,
                turnCos);
        }

        private bool IssueMoveInput(Vector2i myPosition, Vector2i point, ForbiddenRitesMoverSettings settings, bool hasMoreWaypoints = false, float extraRemainingDist = 0f, Vector2i unjitteredPoint = default, List<(int MinX, int MinY, int MaxX, int MaxY)> closedDoorBounds = null)
        {
            Utility.BroadcastMessage(null, "Next_Selected_Walk_Position", point);

            var moveSkill = GetMoveSkill(out int moveSlot);
            if (moveSkill == null || moveSlot == -1)
            {
                // Fallback to left mouse click navigation when Move Only is not explicitly bound on SkillBarHud
                ResetMoveAndSprintState();
                try
                {
                    Vector2i safePoint = point;
                    // Avoid accidentally clicking directly on a nearby Checkpoint and opening CheckPointUi
                    foreach (var obj in LokiPoe.ObjectManager.Objects)
                    {
                        if (obj == null || !obj.IsValid || !obj.IsTargetable || obj.Distance > 60f)
                            continue;
                        string meta = obj.Metadata ?? string.Empty;
                        if (meta.Contains("Checkpoint", StringComparison.OrdinalIgnoreCase) && obj.Position.Distance(safePoint) <= 22f)
                        {
                            Vector2i away = safePoint - obj.Position;
                            if (away == Vector2i.Zero) away = new Vector2i(1, 0);
                            double len = Math.Sqrt(away.X * away.X + away.Y * away.Y);
                            safePoint = new Vector2i(
                                obj.Position.X + (int)Math.Round(away.X / len * 28.0),
                                obj.Position.Y + (int)Math.Round(away.Y / len * 28.0));
                            break;
                        }
                    }
                    MouseManager.SetMousePos("ForbiddenRitesMover.FallbackMove", safePoint, false);
                    MouseManager.ClickLMB(0, 0);
                    return true;
                }
                catch (Exception ex)
                {
                    Log.DebugFormat("[ForbiddenRitesMover] SetMousePos fallback navigation warning: {0}", ex.Message);
                    return false;
                }
            }

            bool hasBoundKey = false;
            Keys boundMoveKey = Keys.None;
            try
            {
                if (moveSkill.BoundKeys != null && moveSkill.BoundKeys.Any())
                {
                    boundMoveKey = moveSkill.BoundKeys.Last();
                    hasBoundKey = true;
                }
            }
            catch (InvalidDataException) { }

            bool keyHeld = hasBoundKey && (LokiPoe.ProcessHookManager.GetKeyState(boundMoveKey) & 0x8000) != 0;
            // Sync _isSprinting if external callers (e.g. CastSkillAt) cleared Keys.Space via ClearAllKeyStates().
            if (_isSprinting && (LokiPoe.ProcessHookManager.GetKeyState(Keys.Space) & 0x8000) == 0)
            {
                _isSprinting = false;
                _sprintActiveSw.Reset();
            }
            // Only treat as actively moving if the move key (or Spacebar Sprint) is ACTUALLY held down AND the player has an active move action;
            // otherwise _isMoving=true after ClearAllKeyStates() leaves the character standing still for 1.8s until unstuck dodge-roll fires!
            bool isActivelyMoving = (keyHeld || _isSprinting) &&
                ((LokiPoe.Me.HasCurrentMoveAction || (LokiPoe.Me.HasCurrentAction && LokiPoe.Me.CurrentAction?.Skill != null) || _isMoving) || _isSprinting);

            Vector2i tangentFallback = unjitteredPoint != Vector2i.Zero ? unjitteredPoint : point;
            float variableLookahead = 20f + (float)(LokiPoe.Random.NextDouble() * 8.0);
            bool hasFwdDir = TryComputeLookaheadTangent(
                myPosition,
                _currentCmd.Path,
                tangentFallback,
                minLookaheadDist: variableLookahead,
                out float fwdX,
                out float fwdY);

            bool inSharpTurnPivotWindow = _sharpTurnPauseSw.IsRunning && _sharpTurnPauseSw.ElapsedMilliseconds < 240;
            bool inTownOrHideout = LokiPoe.CurrentWorldArea?.IsTown == true || LokiPoe.CurrentWorldArea?.IsHideoutArea == true;
            float baseDestDist = _currentCmd.End != Vector2i.Zero
                ? myPosition.Distance(_currentCmd.End)
                : myPosition.Distance(tangentFallback);
            float destDist = baseDestDist + extraRemainingDist;
            float steerDist = myPosition.Distance(tangentFallback);
            bool nearFinalNode = !hasMoreWaypoints && (_currentCmd.Path == null || _currentCmd.Path.Count <= 2);
            bool stopForFinalSingleClick = !hasMoreWaypoints && steerDist <= settings.SingleUseDistance;
            bool hasBlockingHostile = HasSprintBlockingHostileInCone(myPosition, fwdX, fwdY, hasFwdDir);
            long sprintHeldMs = _sprintActiveSw.IsRunning ? _sprintActiveSw.ElapsedMilliseconds : 0L;

            var sprintEval = EvaluateSprintTurnAndHysteresis(
                _isSprinting,
                sprintHeldMs,
                inSharpTurnPivotWindow,
                hasFwdDir,
                fwdX,
                fwdY,
                _hasLastSteerDir,
                _lastSteerDirX,
                _lastSteerDirY,
                _consecutiveSharpTurnTicks,
                destDist,
                steerDist,
                nearFinalNode,
                stopForFinalSingleClick,
                hasBlockingHostile,
                inTownOrHideout);

            _consecutiveSharpTurnTicks = sprintEval.NextConsecutiveSharpTurnTicks;
            _lastSteerDirX = sprintEval.NextSmoothedDirX;
            _lastSteerDirY = sprintEval.NextSmoothedDirY;
            _hasLastSteerDir = sprintEval.NextHasSmoothedDir;

            bool inSharpTurnPivot = inSharpTurnPivotWindow || sprintEval.TriggerSharpTurnPivot;
            if (sprintEval.TriggerSharpTurnPivot)
            {
                _sharpTurnPauseSw.Restart();
                if (!_sharpTurnLogSw.IsRunning || _sharpTurnLogSw.ElapsedMilliseconds >= 4000)
                {
                    _sharpTurnLogSw.Restart();
                    Log.DebugFormat("[ForbiddenRitesMover] Sustained sharp turn (>75 deg, cos={0:F2}) detected; releasing Sprint for 240ms to pivot cleanly.",
                        sprintEval.TurnCos);
                }
            }
            bool safeToSprint = sprintEval.SafeToSprint;

            if (hasFwdDir && !nearFinalNode && steerDist >= 25f && !inSharpTurnPivot && LokiPoe.Random.Next(0, 3) == 0)
            {
                int driftSign = LokiPoe.Random.Next(0, 2) == 0 ? 1 : -1;
                int driftMag = LokiPoe.Random.Next(1, 3);
                Vector2i drifted = new Vector2i(
                    point.X + (int)Math.Round(-fwdY * driftSign * driftMag),
                    point.Y + (int)Math.Round(fwdX * driftSign * driftMag));
                // Bug #2 fix: verify raycast + closed-door intersection on the late drifted endpoint as well as walkability.
                if (ExilePather.IsWalkable(drifted) &&
                    ExilePather.Raycast(myPosition, drifted, out _) &&
                    (closedDoorBounds == null || !IsSegmentBlockedByClosedDoor(myPosition, drifted, closedDoorBounds)))
                {
                    point = drifted;
                }
            }

            if (isActivelyMoving)
            {
                if (stopForFinalSingleClick)
                {
                    ResetMoveAndSprintState();
                    var useRes = LokiPoe.InGameState.SkillBarHud.UseAt(moveSlot, false, point);
                    return useRes == LokiPoe.InGameState.UseResult.None;
                }
                else
                {
                    bool wasSprinting = _isSprinting;
                    MouseManager.SetMousePos("ForbiddenRitesMover.MoveTowards", point, false);
                    // Reuse HasSprintBlockingHostileInCone result instead of scanning all Monsters a second time.
                    SetSprintState(safeToSprint && !hasBlockingHostile, inSharpTurnPivot, skipHostileScan: true);
                    if (wasSprinting && !safeToSprint && !keyHeld)
                    {
                        var beginRes = LokiPoe.InGameState.SkillBarHud.BeginUseAt(moveSlot, false, point);
                        if (beginRes != LokiPoe.InGameState.UseResult.None)
                        {
                            _isMoving = false;
                            return false;
                        }
                    }
                }
            }
            else
            {
                SetSprintState(false);
                if (_isMoving || keyHeld || _isSprinting)
                {
                    ResetMoveAndSprintState();
                }

                if (stopForFinalSingleClick)
                {
                    _isMoving = false;
                    var useRes = LokiPoe.InGameState.SkillBarHud.UseAt(moveSlot, false, point);
                    return useRes == LokiPoe.InGameState.UseResult.None;
                }
                else
                {
                    // Bug #1 fix: update _isMoving and sprint state only after BeginUseAt succeeds; propagate rejection.
                    var beginRes = LokiPoe.InGameState.SkillBarHud.BeginUseAt(moveSlot, false, point);
                    if (beginRes != LokiPoe.InGameState.UseResult.None)
                    {
                        _isMoving = false;
                        return false;
                    }
                    _isMoving = true;
                    SetSprintState(safeToSprint, inSharpTurnPivot);
                }
            }

            return true;
        }

        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public async Task<LogicResult> Logic(Logic logic) => LogicResult.Unprovided;
        public override string ToString() => $"{Name}: {Description}";

        private static UserControl BuildGui()
        {
            var settings = ForbiddenRitesMoverSettings.Instance;
            var root = new StackPanel { Margin = new Thickness(12) };

            root.Children.Add(new TextBlock
            {
                Text = "ForbiddenRitesMover — PoE2 ExilePather & Stuck Recovery",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 8)
            });

            var doorCheck = new CheckBox
            {
                Content = "Automatically open blocking doors (TriggerableBlockage)",
                IsChecked = settings.OpenDoorsAutomatically,
                Margin = new Thickness(0, 4, 0, 4)
            };
            doorCheck.Checked += (_, _) => settings.OpenDoorsAutomatically = true;
            doorCheck.Unchecked += (_, _) => settings.OpenDoorsAutomatically = false;
            root.Children.Add(doorCheck);

            var dodgeCheck = new CheckBox
            {
                Content = "Use Dodge Roll (Space) when stuck recovery triggers",
                IsChecked = settings.DodgeRollOnStuck,
                Margin = new Thickness(0, 4, 0, 8)
            };
            dodgeCheck.Checked += (_, _) => settings.DodgeRollOnStuck = true;
            dodgeCheck.Unchecked += (_, _) => settings.DodgeRollOnStuck = false;
            root.Children.Add(dodgeCheck);

            var row1 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
            row1.Children.Add(new Label { Content = "Waypoint Advance Range (8-60):", Width = 220 });
            var rangeBox = new TextBox { Text = settings.MoveRange.ToString(), Width = 70 };
            rangeBox.TextChanged += (_, _) =>
            {
                if (int.TryParse(rangeBox.Text, out int v))
                    settings.MoveRange = v;
            };
            row1.Children.Add(rangeBox);
            root.Children.Add(row1);

            var row2 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
            row2.Children.Add(new Label { Content = "Single-Click Distance (6-45):", Width = 220 });
            var singleBox = new TextBox { Text = settings.SingleUseDistance.ToString(), Width = 70 };
            singleBox.TextChanged += (_, _) =>
            {
                if (int.TryParse(singleBox.Text, out int v))
                    settings.SingleUseDistance = v;
            };
            row2.Children.Add(singleBox);
            root.Children.Add(row2);

            return new UserControl { Content = root, HorizontalAlignment = HorizontalAlignment.Stretch };
        }
    }
}
