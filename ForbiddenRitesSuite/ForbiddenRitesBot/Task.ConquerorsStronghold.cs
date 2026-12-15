using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using DreamPoeBot.BotFramework;
using DreamPoeBot.Common;
using DreamPoeBot.Loki;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Game;
using log4net;

namespace ForbiddenRitesSuite.Bot
{
    /// <summary>
    /// Handles Conquerors of Wraeclast Stronghold Battlefield preparation UI:
    /// inspects reserve unit cards via live hover overlay, places ALL available units in tactical priority
    /// (frontline melee forward, ranged/casters back, siege aimed at gate), and clicks 'start battle'.
    /// </summary>
    public class ConquerorsStrongholdTask : ITask
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private static bool _reflectionInit;
        private static FieldInfo _gcInstanceField;
        private static PropertyInfo _gcGameProp;
        private static PropertyInfo _gameIngameStateProp;
        private static PropertyInfo _igsIngameUiProp;

        private uint _inspectedAreaHash;
        private int _placeAttempts;
        private int _stalledDragStreak;
        private bool _loggedInsufficientPower;
        private readonly Dictionary<int, string> _cardRoles = new Dictionary<int, string>();
        private readonly Stopwatch _actionCooldownSw = new Stopwatch();

        public string Name => "ConquerorsStrongholdTask";
        public string Description => "Inspects Conquerors Stronghold Battlefield UI, places all reserve troops in tactical priority, and starts the battle.";
        public string Author => "ForbiddenRitesSuite";
        public string Version => "1.1.0";

        public void Start()
        {
            _inspectedAreaHash = 0;
            _placeAttempts = 0;
            _stalledDragStreak = 0;
            _loggedInsufficientPower = false;
            _cardRoles.Clear();
            _actionCooldownSw.Reset();
        }

        public void Stop() { }
        public void Tick() { }
        public MessageResult Message(Message message) => MessageResult.Unprocessed;
        public async Task<LogicResult> Logic(Logic logic) => LogicResult.Unprovided;

        private static Element GetLiveIngameUiElement()
        {
            if (!_reflectionInit)
            {
                _reflectionInit = true;
                try
                {
                    var mi = typeof(LokiPoe.InGameState.DeliriumUi).GetMethod("get_IsDeliriumActive", BindingFlags.Public | BindingFlags.Static);
                    byte[] il = mi?.GetMethodBody()?.GetILAsByteArray();
                    if (mi != null && il != null)
                    {
                        for (int i = 0; i < il.Length - 4; i++)
                        {
                            if (il[i] == 0x7E)
                            {
                                var fld = mi.Module.ResolveField(BitConverter.ToInt32(il, i + 1));
                                if (fld != null && fld.Name == "Instance")
                                {
                                    _gcInstanceField = fld;
                                    break;
                                }
                            }
                        }
                    }

                    if (_gcInstanceField != null)
                    {
                        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                        _gcGameProp = _gcInstanceField.FieldType.GetProperty("Game", flags);
                        _gameIngameStateProp = _gcGameProp?.PropertyType.GetProperty("IngameState", flags);
                        _igsIngameUiProp = _gameIngameStateProp?.PropertyType.GetProperty("IngameUi", flags);
                    }
                }
                catch
                {
                    _igsIngameUiProp = null;
                }
            }

            if (_gcInstanceField == null || _igsIngameUiProp == null)
                return null;

            try
            {
                object gc = _gcInstanceField.GetValue(null);
                object game = gc != null ? _gcGameProp?.GetValue(gc) : null;
                object igs = game != null ? _gameIngameStateProp?.GetValue(game) : null;
                return (igs != null ? _igsIngameUiProp.GetValue(igs) : null) as Element;
            }
            catch
            {
                return null;
            }
        }

        private static Element FindVisibleDescendantByExactText(Element root, string exactText, int maxDepth = 7)
        {
            if (root == null || !root.IsVisible)
                return null;

            var q = new Queue<(Element El, int Depth)>();
            q.Enqueue((root, 0));
            while (q.Count > 0)
            {
                var (cur, depth) = q.Dequeue();
                if (cur == null || !cur.IsVisible)
                    continue;

                if (!string.IsNullOrWhiteSpace(cur.Text) &&
                    string.Equals(cur.Text.Trim(), exactText, StringComparison.OrdinalIgnoreCase))
                {
                    return cur;
                }

                if (depth < maxDepth && cur.Children != null)
                {
                    foreach (var ch in cur.Children)
                        q.Enqueue((ch, depth + 1));
                }
            }
            return null;
        }

        private static Element FindBattlefieldPanel(Element igUi)
        {
            if (igUi?.Children == null)
                return null;

            for (int i = 0; i < igUi.Children.Count; i++)
            {
                var c = igUi.Children[i];
                if (c == null || !c.IsVisible || c.Width < 400 || c.Height < 300)
                    continue;

                if (FindVisibleDescendantByExactText(c, "Battlefield", 5) != null &&
                    FindVisibleDescendantByExactText(c, "start battle", 5) != null)
                {
                    return c;
                }
            }
            return null;
        }

        private static List<Element> FindReserveCards(Element battlefieldPanel)
        {
            var cards = new List<Element>();
            if (battlefieldPanel?.Children == null)
                return cards;

            var q = new Queue<(Element El, int Depth)>();
            q.Enqueue((battlefieldPanel, 0));
            while (q.Count > 0)
            {
                var (cur, depth) = q.Dequeue();
                if (cur == null || !cur.IsVisible || depth > 5)
                    continue;

                if (cur.Children != null && cur.Children.Count >= 4 && cur.Children.Count <= 16)
                {
                    bool looksLikeCardRow = cur.Children.All(ch => ch != null && ch.IsVisible && ch.Width >= 100 && ch.Width <= 180 && ch.Height >= 90 && ch.Height <= 160);
                    if (looksLikeCardRow)
                    {
                        cards.AddRange(cur.Children);
                        return cards;
                    }
                }

                if (cur.Children != null)
                {
                    foreach (var ch in cur.Children)
                        q.Enqueue((ch, depth + 1));
                }
            }
            return cards;
        }

        private static string ExtractFirstText(Element el)
        {
            if (el == null)
                return string.Empty;

            var q = new Queue<Element>();
            q.Enqueue(el);
            while (q.Count > 0)
            {
                var cur = q.Dequeue();
                if (cur == null || !cur.IsVisible)
                    continue;
                if (!string.IsNullOrWhiteSpace(cur.Text))
                    return cur.Text.Trim();
                if (cur.Children != null)
                    foreach (var ch in cur.Children)
                        q.Enqueue(ch);
            }
            return string.Empty;
        }

        private static string ReadVisibleHoverCardText(Element igUi, Element battlefield)
        {
            var texts = new List<string>();
            void CollectFrom(Element root)
            {
                if (root?.Children == null) return;
                var q = new Queue<(Element El, int D)>();
                q.Enqueue((root, 0));
                while (q.Count > 0 && texts.Count < 16)
                {
                    var (cur, d) = q.Dequeue();
                    if (cur == null || !cur.IsVisible) continue;
                    if (!string.IsNullOrWhiteSpace(cur.Text))
                    {
                        string t = cur.Text.Trim();
                        if (t.Contains("Power", StringComparison.OrdinalIgnoreCase) ||
                            t.Contains("Cost", StringComparison.OrdinalIgnoreCase) ||
                            t.Contains("range", StringComparison.OrdinalIgnoreCase) ||
                            t.Contains("melee", StringComparison.OrdinalIgnoreCase) ||
                            t.Contains("siege", StringComparison.OrdinalIgnoreCase) ||
                            t.Contains("soldier", StringComparison.OrdinalIgnoreCase))
                        {
                            texts.Add(t.Replace("\r", " ").Replace("\n", " "));
                        }
                    }
                    if (d < 6 && cur.Children != null)
                        foreach (var ch in cur.Children) q.Enqueue((ch, d + 1));
                }
            }

            CollectFrom(battlefield);
            if (texts.Count == 0 && igUi != null)
                CollectFrom(igUi);
            return string.Join(" | ", texts.Distinct());
        }

        private static string ClassifyUnitRole(string hoverInfo, int count)
        {
            if (!string.IsNullOrWhiteSpace(hoverInfo))
            {
                if (hoverInfo.Contains("siege", StringComparison.OrdinalIgnoreCase) ||
                    hoverInfo.Contains("catapult", StringComparison.OrdinalIgnoreCase) ||
                    hoverInfo.Contains("fortification", StringComparison.OrdinalIgnoreCase))
                    return "Siege";
                if (hoverInfo.Contains("ranged", StringComparison.OrdinalIgnoreCase) ||
                    hoverInfo.Contains("archer", StringComparison.OrdinalIgnoreCase) ||
                    hoverInfo.Contains("sharpshooter", StringComparison.OrdinalIgnoreCase) ||
                    hoverInfo.Contains("arrows", StringComparison.OrdinalIgnoreCase) ||
                    hoverInfo.Contains("mage", StringComparison.OrdinalIgnoreCase) ||
                    hoverInfo.Contains("healer", StringComparison.OrdinalIgnoreCase) ||
                    hoverInfo.Contains("pyromancer", StringComparison.OrdinalIgnoreCase))
                    return "Ranged";
            }
            return count == 1 ? "Siege" : "Frontline";
        }

        public async Task<bool> Run()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            string areaId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;
            if (!areaId.StartsWith("Conquerors_", StringComparison.OrdinalIgnoreCase))
                return false;

            var igUi = GetLiveIngameUiElement();
            var battlefield = FindBattlefieldPanel(igUi);
            if (battlefield == null)
                return false;

            if (_actionCooldownSw.IsRunning && _actionCooldownSw.ElapsedMilliseconds < 350)
                return true;

            uint areaHash = LokiPoe.LocalData.AreaHash;
            var startLabel = FindVisibleDescendantByExactText(battlefield, "start battle", 5);
            var startButton = startLabel?.Parent ?? startLabel;
            if (startButton == null)
                return false;

            // 1. Inspect reserve unit cards once per Stronghold prep screen via hover overlay
            var cards = FindReserveCards(battlefield);
            if (_inspectedAreaHash != areaHash && cards.Count > 0)
            {
                _inspectedAreaHash = areaHash;
                _placeAttempts = 0;
                _stalledDragStreak = 0;
                _cardRoles.Clear();
                Log.InfoFormat("[ConquerorsStrongholdTask] Inspecting {0} reserve unit card(s) in '{1}'...", cards.Count, areaId);
                for (int i = 0; i < cards.Count; i++)
                {
                    var card = cards[i];
                    string countTxt = ExtractFirstText(card);
                    int.TryParse(countTxt, out int cnt);
                    var center = card.CenterClickLocation();
                    MouseManager.SetMousePosition(center, false);
                    await Coroutine.Sleep(130);
                    string tip = string.Empty;
                    try { tip = card.Tooltip?.Text?.Trim().Replace("\r", " ").Replace("\n", " ") ?? string.Empty; } catch { }
                    if (string.IsNullOrEmpty(tip))
                        tip = ReadVisibleHoverCardText(igUi, battlefield);
                    string role = ClassifyUnitRole(tip, cnt);
                    _cardRoles[i] = role;
                    Log.InfoFormat("[ConquerorsStrongholdTask]   Card[{0}] Count='{1}' Role={2} @ {3} | Info='{4}'", i, countTxt, role, center, tip);
                }
            }

            string startTip = string.Empty;
            try { startTip = startButton.Tooltip?.Text ?? string.Empty; } catch { }
            bool needsMorePower = startTip.Contains("not enough Power", StringComparison.OrdinalIgnoreCase) ||
                                  startTip.Contains("conquerors_army_power", StringComparison.OrdinalIgnoreCase);

            // 2. Place ALL available reserve squads in tactical priority (Frontline forward, Ranged back, Siege center-flank)
            // until either all reserve cards are empty, placement grid is full (stalled streak >= 3), or attempt cap reached.
            var remainingIndices = new List<int>();
            for (int i = 0; i < cards.Count; i++)
            {
                if (int.TryParse(ExtractFirstText(cards[i]), out int n) && n > 0)
                    remainingIndices.Add(i);
            }

            // Priority order: Frontline first, then Siege, then Ranged
            var orderedIndices = remainingIndices
                .OrderBy(i =>
                {
                    string role = _cardRoles.TryGetValue(i, out var r) ? r : "Frontline";
                    return role == "Frontline" ? 0 : (role == "Siege" ? 1 : 2);
                })
                .ToList();

            if (orderedIndices.Count > 0 && _stalledDragStreak < 3 && _placeAttempts < 16)
            {
                int idx = orderedIndices[_placeAttempts % orderedIndices.Count];
                Element chosenCard = cards[idx];
                int beforeCount = int.TryParse(ExtractFirstText(chosenCard), out int bc) ? bc : 0;
                string role = _cardRoles.TryGetValue(idx, out var r) ? r : "Frontline";

                var fromPt = chosenCard.CenterClickLocation();
                var client = LokiPoe.ClientWindowInfo.Client;
                int rawW = client.Right - client.Left;
                int rawH = client.Bottom - client.Top;
                int cw = rawW > 200 ? rawW : 1920;
                int ch = rawH > 200 ? rawH : 1080;

                // Tactical X/Y bands in client space: Frontline (38-46% X), Siege (32% X), Ranged (22-30% X)
                double xFrac = role == "Frontline"
                    ? (0.38 + (_placeAttempts % 3) * 0.04)
                    : (role == "Siege" ? 0.32 : (0.22 + (_placeAttempts % 3) * 0.04));
                double yFrac = 0.34 + ((_placeAttempts % 5) * 0.07);
                var toPt = new Vector2i(client.Left + (int)(cw * xFrac), client.Top + (int)(ch * yFrac));

                Log.InfoFormat("[ConquerorsStrongholdTask] Placing {0} Card[{1}] (count={2}, attempt {3}/16): drag {4} -> {5}...",
                    role, idx, beforeCount, _placeAttempts + 1, fromPt, toPt);
                MouseManager.SetMousePosition(fromPt, false);
                await Coroutine.Sleep(75);
                MouseManager.PressLMB(fromPt.X, fromPt.Y);
                await Coroutine.Sleep(90);
                MouseManager.SetMousePosition(new Vector2i((fromPt.X + toPt.X) / 2, (fromPt.Y + toPt.Y) / 2), false);
                await Coroutine.Sleep(70);
                MouseManager.SetMousePosition(toPt, false);
                await Coroutine.Sleep(110);
                MouseManager.ReleaseLMB(toPt.X, toPt.Y);
                await Coroutine.Sleep(240);

                int afterCount = int.TryParse(ExtractFirstText(chosenCard), out int ac) ? ac : 0;
                if (afterCount >= beforeCount)
                    _stalledDragStreak++;
                else
                    _stalledDragStreak = 0;

                _placeAttempts++;
                _actionCooldownSw.Restart();
                return true;
            }

            if (needsMorePower)
            {
                if (!_loggedInsufficientPower)
                {
                    _loggedInsufficientPower = true;
                    Log.WarnFormat("[ConquerorsStrongholdTask] Army Power still insufficient ('{0}') after {1} placement attempt(s); waiting for manual placement.",
                        startTip.Replace("\r", " ").Replace("\n", " "), _placeAttempts);
                }
                await Coroutine.Sleep(500);
                _actionCooldownSw.Restart();
                return true;
            }

            // 3. All available squads/slots placed and Power met — click 'start battle'!
            var btnLoc = startButton.CenterClickLocation();
            Log.InfoFormat("[ConquerorsStrongholdTask] Clicking 'start battle' at {0} in '{1}'...", btnLoc, areaId);
            MouseManager.SetMousePosition(btnLoc, false);
            await Coroutine.Sleep(80);
            MouseManager.ClickLMB(btnLoc.X, btnLoc.Y);
            await Coroutine.Sleep(450);
            _actionCooldownSw.Restart();
            return true;
        }
    }
}
