using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Bot.Pathfinding;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.Objects;
using log4net;
using Message = DreamPoeBot.Loki.Bot.Message;

namespace DeveloperAcademy
{
    // Optional advanced exercise. This bot CAN send input, one button press at a time.
    public sealed class AcademyWorkshop : IBot
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private Coroutine _loop;
        private UserControl _control;
        private volatile bool _allowInput;
        private volatile bool _running;
        private int _request;
        private bool _ownsInput;
        private IRoutine _routine;
        private IPlayerMover _mover;
        public string Name => "AcademyWorkshop";
        public string Description => "Opt-in lab: send one movement or skill command. Not an autonomous farming bot.";
        public string Author => "Your name";
        public string Version => "1.0.0";
        public JsonSettings Settings => null;
        public UserControl Control
        {
            get
            {
                if (_control != null) return _control;
                var panel = new StackPanel { Margin = new System.Windows.Thickness(12) };
                panel.Children.Add(new TextBlock { Text = "This lab CAN move or attack. Select AcademyMover / AcademyRoutine before Start. Bind Move-only for movement; choose the skill slot in AcademyRoutine for a skill test. Each button queues one attempt, with no automatic retries.", TextWrapping = System.Windows.TextWrapping.Wrap });
                var consent = new CheckBox { Content = "Allow one-shot game input", Margin = new System.Windows.Thickness(0, 12, 0, 8) };
                consent.Checked += (sender, args) => _allowInput = true;
                consent.Unchecked += (sender, args) => { _allowInput = false; Interlocked.Exchange(ref _request, 0); };
                panel.Children.Add(consent);
                AddButton(panel, "Move one step toward the nearest transition", 1);
                AddButton(panel, "Use the chosen skill once on the nearest hostile", 2);
                _control = new UserControl { Content = panel };
                return _control;
            }
        }
        private void AddButton(Panel panel, string label, int request)
        {
            var button = new Button { Content = label, Margin = new System.Windows.Thickness(0, 4, 0, 0) };
            button.Click += (sender, args) =>
            {
                if (_allowInput && _running) Interlocked.CompareExchange(ref _request, request, 0);
            };
            panel.Children.Add(button);
        }
        public void Initialize() { }
        public void Deinitialize() { Stop(); }
        public void Start()
        {
            Stop();
            var routine = RoutineManager.Current;
            var mover = PlayerMoverManager.Current;
            _routine = routine?.Name == "AcademyRoutine" ? routine : null;
            _mover = mover?.Name == "AcademyMover" ? mover : null;
            try
            {
                _routine?.Start();
                _mover?.Start();
                _loop = new Coroutine(Run);
                _running = true;
            }
            catch { Stop(); throw; }
            Log.Info("[AcademyWorkshop] Waiting for explicit input permission and a button request.");
        }
        public void Tick()
        {
            if (!_running) return;
            try
            {
                // UI changes only record intent. Release owned input on the bot thread.
                if (!_allowInput) ReleaseInput();
                _routine?.Tick();
                _mover?.Tick();
                if (_loop != null && !_loop.IsFinished) _loop.Resume();
            }
            catch { Stop(); throw; } // No active session or queued action survives a fault.
        }
        public void Stop()
        {
            _running = false;
            Interlocked.Exchange(ref _request, 0);
            var loop = _loop;
            _loop = null;
            try { loop?.Dispose(); }
            finally
            {
                var routine = _routine;
                var mover = _mover;
                _routine = null;
                _mover = null;
                try { ReleaseInput(); }
                finally
                {
                    try { routine?.Stop(); }
                    finally { mover?.Stop(); }
                }
            }
        }

        #region OneShotAction
        private async Task Run()
        {
            while (true)
            {
                var request = Interlocked.Exchange(ref _request, 0);
                if (request != 0 && _allowInput)
                {
                    if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead)
                    {
                        Log.Info("[AcademyWorkshop] Request discarded: a loaded living player is required. Click again only after it is ready.");
                        await Coroutine.Yield();
                        continue;
                    }
                    // Only this bot owns this short input session. Never switch off somebody else's session.
                    if (LokiPoe.ProcessHookManager.IsEnabled)
                        Log.Warn("[AcademyWorkshop] Another input session is active. No action sent.");
                    else
                    {
                        try
                        {
                            _ownsInput = true;
                            LokiPoe.ProcessHookManager.Enable();
                            if (LokiPoe.ProcessHookManager.IsEnabled)
                            {
                                if (request == 1) await MoveOnce();
                                else if (_routine != null)
                                {
                                    var result = await _routine.Logic(new Logic("academy.attack-once", this));
                                    Log.Info("[AcademyWorkshop] Routine handled request: " + result);
                                }
                                else Log.Info("[AcademyWorkshop] Select AcademyRoutine before Start.");
                            }
                            else Log.Warn("[AcademyWorkshop] Input session not ready. No retry.");
                        }
                        finally { ReleaseInput(); }
                    }
                }
                await Coroutine.Yield();
            }
        }

        private async Task MoveOnce()
        {
            if (_mover == null) { Log.Info("[AcademyWorkshop] Select AcademyMover before Start."); return; }
            var target = LokiPoe.ObjectManager.GetObjectsByType<AreaTransition>()
                .Where(item => item.IsTargetable).OrderBy(item => item.Distance).FirstOrDefault();
            if (target == null) { Log.Info("[AcademyWorkshop] No visible transition. No action."); return; }
            var destination = target.Position; // Keep values, not a stale object across an await.
            var before = LokiPoe.MyPosition;
            var area = LokiPoe.LocalData.AreaHash; // Names are not instance identities.
            var areaId = LokiPoe.CurrentWorldArea?.Id;
            ExilePather.Reload();
            if (!CanObserve(area, areaId)) return; // Loading or permission may change during planning.
            if (!_mover.MoveTowards(destination)) { Log.Info("[AcademyWorkshop] No movement command accepted."); return; }
            var observation = Stopwatch.StartNew();
            while (observation.ElapsedMilliseconds < 750 && CanObserve(area, areaId))
                await Coroutine.Yield(); // No extra movement; give control back on every tick.
            if (CanObserve(area, areaId))
                Log.Info("[AcademyWorkshop] Observed displacement: " + before.Distance(LokiPoe.MyPosition).ToString("F1") + ". Remaining distance: " + destination.Distance(LokiPoe.MyPosition).ToString("F1"));
        }
        private bool CanObserve(uint area, string areaId) => _running && _allowInput && area != 0 && areaId != null &&
            LokiPoe.IsInGame && LokiPoe.Me != null && !LokiPoe.Me.IsDead &&
            LokiPoe.LocalData.AreaHash == area && LokiPoe.CurrentWorldArea?.Id == areaId;
        private void ReleaseInput()
        {
            if (!_ownsInput) return;
            _ownsInput = false;
            try { LokiPoe.ProcessHookManager.ClearAllKeyStates(); }
            finally { LokiPoe.ProcessHookManager.Disable(); }
        }
        #endregion
        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public Task<LogicResult> Logic(Logic logic) => Task.FromResult(LogicResult.Unprovided);
    }
}
