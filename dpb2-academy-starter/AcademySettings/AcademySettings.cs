using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Data;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Game;
using log4net;
using Message = DreamPoeBot.Loki.Bot.Message;

namespace DeveloperAcademy
{
    public sealed class AcademySettings : IPlugin, ITickEvents
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private readonly Stopwatch _interval = Stopwatch.StartNew();
        private ObserverSettings _settings;
        private UserControl _control;
        private bool _enabled;
        public string Name => "AcademySettings";
        public string Description => "A settings, WPF binding and event-cleanup example. Read-only game observation.";
        public string Author => "Your name";
        public string Version => "1.0.0";
        private ObserverSettings Configuration => _settings ?? (_settings = new ObserverSettings());
        public JsonSettings Settings => Configuration;

        #region SettingsControl
        public UserControl Control
        {
            get
            {
                if (_control != null) return _control;
                var panel = new StackPanel { Margin = new System.Windows.Thickness(12), DataContext = Configuration };
                panel.Children.Add(new TextBlock { Text = "Enable AcademySettings and run AcademyBot. Change the prefix and interval, then Save. Settings are independent of the game.", TextWrapping = System.Windows.TextWrapping.Wrap });
                panel.Children.Add(new TextBlock { Text = "Log prefix (up to 40 characters)" });
                var prefix = new TextBox { MaxLength = 40 };
                prefix.SetBinding(TextBox.TextProperty, new Binding(nameof(ObserverSettings.Prefix)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
                panel.Children.Add(prefix);
                panel.Children.Add(new TextBlock { Text = "Interval in seconds (1–60)" });
                var interval = new Slider { Minimum = 1, Maximum = 60, TickFrequency = 1, IsSnapToTickEnabled = true };
                interval.SetBinding(Slider.ValueProperty, new Binding(nameof(ObserverSettings.IntervalSeconds)) { Mode = BindingMode.TwoWay });
                panel.Children.Add(interval);
                var save = new Button { Content = "Save settings", Margin = new System.Windows.Thickness(0, 8, 0, 0) };
                save.Click += (sender, args) =>
                {
                    try { Configuration.Save(); Log.Info("[AcademySettings] Settings saved."); }
                    catch (IOException error) { Log.Warn("[AcademySettings] Could not write settings.", error); }
                    catch (UnauthorizedAccessException error) { Log.Warn("[AcademySettings] Settings folder is not writable.", error); }
                };
                panel.Children.Add(save);
                _control = new UserControl { Content = panel };
                return _control;
            }
        }
        #endregion
        public void Initialize() { _ = Configuration; }
        public void Deinitialize() { Disable(); }

        #region SubscribeAndCleanUp
        public void Enable()
        {
            if (_enabled) return;
            _enabled = true;
            BotManager.OnBotChanged += OnBotChanged;
        }
        public void Disable()
        {
            if (!_enabled) return;
            _enabled = false;
            BotManager.OnBotChanged -= OnBotChanged;
        }
        private void OnBotChanged(object sender, EventArgs args)
        {
            // Event thread: keep this short. Do not read game objects or touch WPF controls.
            Log.Info("[AcademySettings] Selected bot changed.");
        }
        #endregion
        public void Tick()
        {
            if (!_enabled || _interval.Elapsed.TotalSeconds < Configuration.IntervalSeconds) return;
            _interval.Restart();
            if (!LokiPoe.IsInGame || LokiPoe.Me == null) return;
            Log.Info("[" + Configuration.Prefix + "] Player position: " + LokiPoe.MyPosition);
        }
        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public Task<LogicResult> Logic(Logic logic) => Task.FromResult(LogicResult.Unprovided);
    }

    #region PersistedSettings
    public sealed class ObserverSettings : JsonSettings
    {
        private string _prefix;
        private int _intervalSeconds;
        public ObserverSettings() : base(GetSettingsFilePath("Academy", "Observer.json")) { }

        // JsonSettings applies DefaultValue and loads saved values in its constructor.
        // Keep defaults in the attributes; do not reset loaded values in the constructor body.
        [DefaultValue("Academy")]
        public string Prefix
        {
            get => _prefix;
            set
            {
                var clean = (value ?? "Academy").Replace("\r", " ").Replace("\n", " ");
                _prefix = clean.Length > 40 ? clean.Substring(0, 40) : clean;
                NotifyPropertyChanged(() => Prefix);
            }
        }
        [DefaultValue(5)]
        public int IntervalSeconds
        {
            get => _intervalSeconds;
            set { _intervalSeconds = Math.Max(1, Math.Min(60, value)); NotifyPropertyChanged(() => IntervalSeconds); }
        }
    }
    #endregion
}
