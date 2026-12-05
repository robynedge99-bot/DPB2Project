using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Data;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.Objects;
using log4net;
using Message = DreamPoeBot.Loki.Bot.Message;

namespace DeveloperAcademy
{
    // This is the finished lesson. The download opens at step 1; all five
    // complete checkpoints are in Lessons/NearbyAlert. No game input is sent.
    public sealed class AcademyNearbyAlert : IPlugin, ITickEvents, IStartStopEvents
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private readonly WaitTimer _interval = new WaitTimer(TimeSpan.FromSeconds(2));
        private readonly NearbyAlertRule _alert = new NearbyAlertRule();
        private UserControl _control;
        private bool _enabled;
        public string Name => "AcademyNearbyAlert";
        public string Description => "Learn to observe, count, decide and remember. No movement or combat.";
        public string Author => "Your name";
        public string Version => "1.0.0";

        #region NearbyConfiguration
        public JsonSettings Settings => null;
        public UserControl Control => _control ?? (_control = new UserControl
        {
            Content = new TextBlock
            {
                Text = "Enable AcademyNearbyAlert, select AcademyBot, then Start. Watch the Info log.",
                TextWrapping = System.Windows.TextWrapping.Wrap,
                Margin = new System.Windows.Thickness(12)
            }
        });
        #endregion

        public void Initialize() { _ = Settings; }
        public void Deinitialize() { Disable(); }
        public void Enable() { _enabled = true; _alert.Reset(); Log.Info("[NearbyAlert] Enabled. Select AcademyBot, then Start."); }
        public void Disable() { _enabled = false; _alert.Reset(); }
        public void Start() { _alert.Reset(); _interval.Stop(); }
        public void Stop() { _alert.Reset(); }

        #region NearbyTick
        public void Tick()
        {
            if (!_enabled) return;
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead)
            {
                _alert.Reset();
                return;
            }
            if (!_interval.IsFinished) return;
            _interval.Reset();
            var area = LokiPoe.CurrentWorldArea;
            var hash = LokiPoe.LocalData.AreaHash;
            if (area == null || hash == 0) return;
            _alert.EnterArea(hash, area.Id);

            var threshold = 3;
            var radius = 30;
            var count = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                .Count(monster => monster.IsAliveHostile && monster.IsTargetable && monster.Distance <= radius);
            if (_alert.ShouldNotify(count, threshold))
                Log.Info("[NearbyAlert] Watch out: " + count + " enemies within " + radius + " units.");
        }
        #endregion

        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public Task<LogicResult> Logic(Logic logic) => Task.FromResult(LogicResult.Unprovided);
    }


}
