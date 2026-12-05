using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using DreamPoeBot.BotFramework;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Bot.Pathfinding;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;
using DreamPoeBot.Loki.RemoteMemoryObjects;
using log4net;
using CheckBox = System.Windows.Controls.CheckBox;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Label = System.Windows.Controls.Label;
using Message = DreamPoeBot.Loki.Bot.Message;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;
using Keys = System.Windows.Forms.Keys;
using ConverseResult = DreamPoeBot.Loki.Game.LokiPoe.InGameState.ConverseResult;
using Element = DreamPoeBot.Loki.Element;
using ForbiddenRitesSuite.Routine;

namespace ForbiddenRitesSuite.Bot
{
    public static class LocalUiAndEntityInspector
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();

        public static string DumpUiAndEntitySnapshotToJson(string triggerReason = "Manual")
        {
            try
            {
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs", "UiSnapshots");
                Directory.CreateDirectory(dir);
                string fileName = $"ui_snapshot_{DateTime.Now:yyyyMMdd_HHmmss_fff}.json";
                string fullPath = Path.Combine(dir, fileName);

                var openPanels = new List<string>();
                if (LokiPoe.IsInGame)
                {
                    TryAddPanel(openPanels, "InventoryUi", () => LokiPoe.InGameState.InventoryUi.IsOpened);
                    TryAddPanel(openPanels, "StashUi", () => LokiPoe.InGameState.StashUi.IsOpened);
                    TryAddPanel(openPanels, "SkillGemPanelUi", () => LokiPoe.InGameState.SkillGemPanelUi.IsOpened);
                    TryAddPanel(openPanels, "SkillGemcuttingUi", () => LokiPoe.InGameState.Gemcutting.SkillGemcuttingUi.IsOpened);
                    TryAddPanel(openPanels, "SupportGemcuttingUi", () => LokiPoe.InGameState.Gemcutting.SupportGemcuttingUi.IsOpened);
                    TryAddPanel(openPanels, "NpcDialogUi", () => LokiPoe.InGameState.NpcDialogUi.IsOpened);
                    TryAddPanel(openPanels, "RewardUi", () => LokiPoe.InGameState.RewardUi.IsOpened);
                    TryAddPanel(openPanels, "WorldUi", () => LokiPoe.InGameState.WorldUi.IsOpened);
                    TryAddPanel(openPanels, "CheckPointUi", () => LokiPoe.InGameState.CheckPointUi.IsOpened);
                    TryAddPanel(openPanels, "RuneshapeConbinationsUi", () => LokiPoe.InGameState.RuneshapeConbinationsUi.IsOpened);
                    TryAddPanel(openPanels, "RitualFavorsUi", () => LokiPoe.InGameState.RitualFavorsUi.IsOpened);
                    TryAddPanel(openPanels, "ShowRitualRewardUi", () => LokiPoe.InGameState.ShowRitualRewardUi.IsOpened);
                    TryAddPanel(openPanels, "TheGenesisTreeUi", () => LokiPoe.InGameState.TheGenesisTreeUi.IsOpened);
                    TryAddPanel(openPanels, "InstillingUi", () => LokiPoe.InGameState.InstillingUi.IsOpened);
                    TryAddPanel(openPanels, "ReforgingBenchUi", () => LokiPoe.InGameState.ReforgingBenchUi.IsOpened);
                    TryAddPanel(openPanels, "AtlasUi", () => LokiPoe.InGameState.AtlasUi.IsOpened);
                    TryAddPanel(openPanels, "CurrencyExchangeUi", () => LokiPoe.InGameState.CurrencyExchangeUi.IsOpened);
                    TryAddPanel(openPanels, "MerchantUI", () => LokiPoe.InGameState.MerchantUI.IsOpened);
                    TryAddPanel(openPanels, "NPCBuyWindowUi", () => LokiPoe.InGameState.NPCBuyWindowUi.IsOpened);
                }

                var entities = new List<object>();
                if (LokiPoe.IsInGame && LokiPoe.ObjectManager.Objects != null)
                {
                    foreach (var obj in LokiPoe.ObjectManager.Objects
                        .Where(o => o != null && o.IsValid && o.Distance <= 85f)
                        .OrderBy(o => o.Distance)
                        .Take(60))
                    {
                        var stageStates = new List<string>();
                        try
                        {
                            var sm = obj.Components?.StateMachineComponent?.StageStates;
                            if (sm != null)
                            {
                                foreach (var st in sm)
                                {
                                    if (st != null)
                                        stageStates.Add($"{st.Name}={st.Value}");
                                }
                            }
                        }
                        catch { }

                        entities.Add(new
                        {
                            obj.Id,
                            Name = obj.Name ?? string.Empty,
                            Metadata = obj.Metadata ?? string.Empty,
                            Type = obj.GetType().Name,
                            Distance = Math.Round(obj.Distance, 1),
                            Position = $"{obj.Position.X},{obj.Position.Y}",
                            obj.IsTargetable,
                            obj.HasNpcFloatingIcon,
                            StageStates = stageStates
                        });
                    }
                }

                var payload = new
                {
                    TimestampUtc = DateTime.UtcNow.ToString("o"),
                    TriggerReason = triggerReason,
                    IsInGame = LokiPoe.IsInGame,
                    AreaId = LokiPoe.IsInGame ? (LokiPoe.CurrentWorldArea?.Id ?? string.Empty) : string.Empty,
                    AreaName = LokiPoe.IsInGame ? (LokiPoe.CurrentWorldArea?.Name ?? string.Empty) : string.Empty,
                    AreaHash = LokiPoe.IsInGame ? LokiPoe.LocalData.AreaHash : 0u,
                    PlayerPosition = LokiPoe.IsInGame ? $"{LokiPoe.MyPosition.X},{LokiPoe.MyPosition.Y}" : "0,0",
                    OpenPanels = openPanels,
                    NearbyEntities = entities
                };

                string json = Newtonsoft.Json.JsonConvert.SerializeObject(payload, Newtonsoft.Json.Formatting.Indented);
                File.WriteAllText(fullPath, json);
                Log.InfoFormat("[LocalUiAndEntityInspector] Wrote UI & Entity snapshot ({0} open panels, {1} entities) to '{2}'.",
                    openPanels.Count, entities.Count, fullPath);
                return fullPath;
            }
            catch (Exception ex)
            {
                Log.WarnFormat("[LocalUiAndEntityInspector] Snapshot failed: {0}", ex.Message);
                return string.Empty;
            }
        }

        private static void TryAddPanel(List<string> list, string name, Func<bool> check)
        {
            try
            {
                if (check())
                    list.Add(name);
            }
            catch { }
        }
    }
}
