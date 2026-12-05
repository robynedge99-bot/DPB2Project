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
        private NearbyAlertSettings _settings;
        private NearbyAlertSettings Configuration => _settings ?? (_settings = new NearbyAlertSettings());
        public JsonSettings Settings => Configuration;
        public UserControl Control
        {
            get
            {
                if (_control != null) return _control;
                var panel = new StackPanel { Margin = new System.Windows.Thickness(12), DataContext = Configuration };
                panel.Children.Add(new TextBlock { Text = "Enable AcademyNearbyAlert and select AcademyBot. Changes apply to the next check; Save keeps them after restarting.", TextWrapping = System.Windows.TextWrapping.Wrap });
                AddSlider(panel, "Alert at this many enemies (1–20)", nameof(NearbyAlertSettings.Threshold), 1, 20);
                AddSlider(panel, "Distance in game units (5–80)", nameof(NearbyAlertSettings.Radius), 5, 80);
                var save = new Button { Content = "Save settings", Margin = new System.Windows.Thickness(0, 8, 0, 0) };
                save.Click += (sender, args) =>
                {
                    try { Configuration.Save(); Log.Info("[NearbyAlert] Settings saved."); }
                    catch (IOException error) { Log.Warn("[NearbyAlert] Could not write settings.", error); }
                    catch (UnauthorizedAccessException error) { Log.Warn("[NearbyAlert] Settings folder is not writable.", error); }
                };
                panel.Children.Add(save);
                return _control = new UserControl { Content = panel };
            }
        }
        private static void AddSlider(StackPanel panel, string label, string property, int minimum, int maximum)
        {
            panel.Children.Add(new TextBlock { Text = label });
            var value = new TextBlock();
            value.SetBinding(TextBlock.TextProperty, new Binding(property));
            panel.Children.Add(value);
            var slider = new Slider { Minimum = minimum, Maximum = maximum, TickFrequency = 1, IsSnapToTickEnabled = true };
            slider.SetBinding(Slider.ValueProperty, new Binding(property) { Mode = BindingMode.TwoWay });
            panel.Children.Add(slider);
        }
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

            var threshold = Configuration.Threshold;
            var radius = Configuration.Radius;
            var count = LokiPoe.ObjectManager.GetObjectsByType<Monster>()
                .Count(monster => monster.IsAliveHostile && monster.IsTargetable && monster.Distance <= radius);
            if (_alert.ShouldNotify(count, threshold))
                Log.Info("[NearbyAlert] Watch out: " + count + " enemies within " + radius + " units.");
        }
        #endregion

        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public Task<LogicResult> Logic(Logic logic) => Task.FromResult(LogicResult.Unprovided);
    }

    #region NearbySettings
    public sealed class NearbyAlertSettings : JsonSettings
    {
        private int _threshold;
        private int _radius;
        public NearbyAlertSettings() : base(GetSettingsFilePath("Academy", "NearbyAlert.json")) { }
        // Defaults are applied by JsonSettings before loading saved values.
        [DefaultValue(3)]
        public int Threshold
        {
            get => _threshold;
            set { _threshold = Math.Max(1, Math.Min(20, value)); NotifyPropertyChanged(() => Threshold); }
        }
        [DefaultValue(30)]
        public int Radius
        {
            get => _radius;
            set { _radius = Math.Max(5, Math.Min(80, value)); NotifyPropertyChanged(() => Radius); }
        }
    }
    #endregion
}
