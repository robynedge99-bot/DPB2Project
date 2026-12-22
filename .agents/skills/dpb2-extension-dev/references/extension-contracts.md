# DPB2 Extension Contracts & Templates (`DreamPoeBot.Loki.Bot`)

## 1. Core Interfaces in `DreamPoeBot.Loki.Bot`

| Interface | Key Methods / Properties | Notes & Lifecycle |
| :--- | :--- | :--- |
| **`IBot`** | `Start()`, `Tick()`, `Stop()`, `Initialize()`, `Deinitialize()`, `Name`, `Description`, `Author`, `Version`, `Control` (`UserControl`), `Settings` (`JsonSettings`), `Message(Message)`, `Logic(Logic)` | Owns the main `Coroutine` or `TaskManager` loop. Responsible for calling `Start()` / `Tick()` / `Stop()` on enabled `IPlugin`s (`as IStartStopEvents` / `as ITickEvents`), `RoutineManager.Current`, and `PlayerMoverManager.Current`. |
| **`IRoutine`** | `Start()`, `Tick()`, `Stop()`, `Initialize()`, `Deinitialize()`, `Logic(Logic)`, `Message(Message)`, `Control`, `Settings` | Handles combat and skill execution when the active `IBot` calls `await routine.Logic(new Logic("hook_combat", this))`. |
| **`IPlayerMover`** | `MoveTowards(Vector2i position, params dynamic[] user)` (`bool`), `Path` (`ExilePatherPolyPathCommand`), `Start()`, `Tick()`, `Stop()`, `Logic(Logic)` | Generates a navmesh path via `ExilePather.FindPath(ref cmd)` (`RecastManaged.dll`) and issues movement inputs toward the next waypoint. |
| **`IPlugin`** | `Initialize()`, `Deinitialize()`, `Enable()`, `Disable()`, `Name`, `Description`, `Author`, `Version`, `Control`, `Settings` | **Important**: Does NOT include `Start()`, `Tick()`, or `Stop()` unless the class also implements `IStartStopEvents` and `ITickEvents`! |
| **`ITask`** | `Run()` (`Task<bool>`), `Tick()`, `Start()`, `Stop()`, `Message(Message)`, `Logic(Logic)`, `Name`, `Description`, `Author`, `Version` | Registered inside a `TaskManager`. `Run()` returns `true` if the task handled the current tick (restarting from the first task on next tick) or `false` to pass execution to the next task in `TaskManager`. |

---

## 2. Canonical `IBot` Template (Coroutine + Component Dispatcher)

```csharp
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Game;
using log4net;
using Message = DreamPoeBot.Loki.Bot.Message;

namespace MyDpb2Extensions
{
    public sealed class CustomBot : IBot
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private Coroutine _coroutine;
        private UserControl _gui;

        public string Name => "CustomBot";
        public string Description => "Custom PoE2 Bot";
        public string Author => "Developer";
        public string Version => "1.0.0";
        public JsonSettings Settings => null;
        public UserControl Control => _gui ?? (_gui = new UserControl());

        public void Initialize() { }
        public void Deinitialize() => Stop();

        public void Start()
        {
            Stop();
            LokiPoe.ProcessHookManager.Enable();
            foreach (var plugin in PluginManager.EnabledPlugins)
                (plugin as IStartStopEvents)?.Start();
            RoutineManager.Current?.Start();
            PlayerMoverManager.Current?.Start();
            _coroutine = new Coroutine(MainCoroutine);
        }

        public void Tick()
        {
            if (_coroutine == null) return;
            foreach (var plugin in PluginManager.EnabledPlugins)
                (plugin as ITickEvents)?.Tick();
            RoutineManager.Current?.Tick();
            PlayerMoverManager.Current?.Tick();

            if (!_coroutine.IsFinished)
                _coroutine.Resume();
        }

        public void Stop()
        {
            var loop = _coroutine;
            _coroutine = null;
            try { loop?.Dispose(); }
            finally
            {
                LokiPoe.ProcessHookManager.ClearAllKeyStates();
                LokiPoe.ProcessHookManager.Disable();
                foreach (var plugin in PluginManager.EnabledPlugins)
                    (plugin as IStartStopEvents)?.Stop();
                RoutineManager.Current?.Stop();
                PlayerMoverManager.Current?.Stop();
            }
        }

        private async Task MainCoroutine()
        {
            while (true)
            {
                if (LokiPoe.IsInGame && LokiPoe.Me != null && !LokiPoe.Me.IsDead)
                {
                    if (RoutineManager.Current != null)
                        await RoutineManager.Current.Logic(new Logic("hook_combat", this));
                }
                await Coroutine.Yield();
            }
        }

        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public Task<LogicResult> Logic(Logic logic) => Task.FromResult(LogicResult.Unprovided);
    }
}
```

---

## 3. Canonical `IPlugin` Template (With `ITickEvents` & `IStartStopEvents`)

```csharp
using System;
using System.Threading.Tasks;
using System.Windows.Controls;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Game;
using log4net;
using Message = DreamPoeBot.Loki.Bot.Message;

namespace MyDpb2Extensions
{
    public sealed class CustomPlugin : IPlugin, ITickEvents, IStartStopEvents
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private readonly WaitTimer _timer = new WaitTimer(TimeSpan.FromSeconds(1));
        private UserControl _gui;

        public string Name => "CustomPlugin";
        public string Description => "Periodic in-game telemetry plugin";
        public string Author => "Developer";
        public string Version => "1.0.0";
        public JsonSettings Settings => null;
        public UserControl Control => _gui ?? (_gui = new UserControl());

        public void Initialize() { }
        public void Deinitialize() { }
        public void Enable() => Log.Info($"[{Name}] Enabled.");
        public void Disable() => Log.Info($"[{Name}] Disabled.");

        public void Start() => _timer.Reset();
        public void Stop() => _timer.Stop();

        public void Tick()
        {
            if (!_timer.IsFinished) return;
            _timer.Reset();
            if (!LokiPoe.IsInGame || LokiPoe.Me == null) return;

            var area = LokiPoe.CurrentWorldArea;
            Log.Info($"[{Name}] Area={area?.Name} (Hash={LokiPoe.LocalData.AreaHash}), HP={LokiPoe.Me.Health}/{LokiPoe.Me.MaxHealth}");
        }

        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public Task<LogicResult> Logic(Logic logic) => Task.FromResult(LogicResult.Unprovided);
    }
}
```

---

## 4. Canonical `JsonSettings` Persistence Pattern

```csharp
using DreamPoeBot.Loki;
using DreamPoeBot.Loki.Common;

namespace MyDpb2Extensions
{
    public sealed class MyPluginSettings : JsonSettings
    {
        private static MyPluginSettings _instance;
        public static MyPluginSettings Instance => _instance ?? (_instance = new MyPluginSettings());

        public MyPluginSettings()
            : base(GetSettingsFilePath(Configuration.Instance.Name, "MyPlugin.json"))
        {
        }

        public int ScanRadius { get; set; } = 60;
        public bool EnableAlerts { get; set; } = true;
    }
}
```
