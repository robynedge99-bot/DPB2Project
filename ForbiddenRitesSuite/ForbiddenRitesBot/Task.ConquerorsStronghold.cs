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

        // 0.4.6.10 SDK bridge state & safety invariant trackers
        private readonly Stopwatch _pendingSw = new Stopwatch();
        private int _pendingCount;
        private bool _startBattleDispatched;
        private readonly Stopwatch _missionsDispatchSw = new Stopwatch();
        private bool _recruitmentHireDispatched;
        private bool _attackDispatched;
        private uint _itemContainerAreaHash;
        private int _itemContainerFastMoveAttempts;
        private readonly HashSet<int> _itemContainerAttemptedIds = new HashSet<int>();

        public static bool HasActiveConquerorsUi()
        {
            return ConquerorsSdkBridge.IsBattlefieldUiOpened() ||
                   ConquerorsSdkBridge.IsItemContainerUiOpened() ||
                   (ConquerorsSdkBridge.IsMissionsUiOpened() &&
                    (!LokiPoe.InGameState.AtlasUi.IsOpened ||
                     ConquerorsSdkBridge.IsMissionsDialogueOpen() ||
                     ConquerorsSdkBridge.IsRecruitmentPanelOpened() ||
                     ConquerorsSdkBridge.IsAttackPanelOpened()));
        }

        internal static class ConquerorsSdkBridge
        {
            private static bool _init;
            private static Type _battlefieldUiType;
            private static PropertyInfo _bfIsOpenedProp;
            private static MethodInfo _bfTryGetSnapshotMi;
            private static MethodInfo _bfDeployMi;
            private static MethodInfo _bfStartBattleSnapshotMi;
            private static MethodInfo _bfStartBattleMi;

            private static Type _missionsUiType;
            private static PropertyInfo _msIsOpenedProp;
            private static PropertyInfo _msIsDialogueOpenProp;
            private static PropertyInfo _msGoldProp;
            private static PropertyInfo _msSuppliesProp;
            private static PropertyInfo _msArmyPowerProp;
            private static Type _msRecruitPanelType;
            private static PropertyInfo _msRecruitIsOpenedProp;
            private static PropertyInfo _msRecruitAvailQtyProp;
            private static PropertyInfo _msRecruitTotalCostProp;
            private static PropertyInfo _msRecruitCanHireProp;
            private static MethodInfo _msRecruitHireMi;
            private static MethodInfo _msRecruitCloseMi;
            private static Type _msAttackPanelType;
            private static PropertyInfo _msAttackIsOpenedProp;
            private static PropertyInfo _msAttackCanAttackProp;
            private static MethodInfo _msAttackMi;
            private static MethodInfo _msAttackCloseMi;

            private static Type _itemContainerUiType;
            private static PropertyInfo _icIsOpenedProp;
            private static PropertyInfo _icItemsProp;
            private static MethodInfo _icFastMoveMi;

            private static void EnsureInit()
            {
                if (_init) return;
                _init = true;
                try
                {
                    var igsType = typeof(LokiPoe.InGameState);
                    const BindingFlags sf = BindingFlags.Public | BindingFlags.Static;

                    _battlefieldUiType = igsType.GetNestedType("BattlefieldUi", BindingFlags.Public);
                    if (_battlefieldUiType != null)
                    {
                        _bfIsOpenedProp = _battlefieldUiType.GetProperty("IsOpened", sf);
                        _bfTryGetSnapshotMi = _battlefieldUiType.GetMethod("TryGetSnapshot", sf);
                        var armySlotType = _battlefieldUiType.GetNestedType("ArmySlot", BindingFlags.Public);
                        var cellType = _battlefieldUiType.GetNestedType("Cell", BindingFlags.Public);
                        var snapshotType = _battlefieldUiType.GetNestedType("Snapshot", BindingFlags.Public);
                        if (armySlotType != null && cellType != null)
                            _bfDeployMi = _battlefieldUiType.GetMethod("Deploy", sf, null, new[] { armySlotType, cellType }, null);
                        if (snapshotType != null)
                            _bfStartBattleSnapshotMi = _battlefieldUiType.GetMethod("StartBattle", sf, null, new[] { snapshotType }, null);
                        _bfStartBattleMi = _battlefieldUiType.GetMethod("StartBattle", sf, null, Type.EmptyTypes, null);
                    }

                    _missionsUiType = igsType.GetNestedType("MissionsUi", BindingFlags.Public);
                    if (_missionsUiType != null)
                    {
                        _msIsOpenedProp = _missionsUiType.GetProperty("IsOpened", sf);
                        _msIsDialogueOpenProp = _missionsUiType.GetProperty("IsDialogueOpen", sf);
                        _msGoldProp = _missionsUiType.GetProperty("Gold", sf);
                        _msSuppliesProp = _missionsUiType.GetProperty("Supplies", sf);
                        _msArmyPowerProp = _missionsUiType.GetProperty("ArmyPower", sf);

                        _msRecruitPanelType = _missionsUiType.GetNestedType("RecruitmentPanel", BindingFlags.Public);
                        if (_msRecruitPanelType != null)
                        {
                            _msRecruitIsOpenedProp = _msRecruitPanelType.GetProperty("IsOpened", sf);
                            _msRecruitAvailQtyProp = _msRecruitPanelType.GetProperty("AvailableQuantity", sf);
                            _msRecruitTotalCostProp = _msRecruitPanelType.GetProperty("TotalCost", sf);
                            _msRecruitCanHireProp = _msRecruitPanelType.GetProperty("CanHire", sf);
                            _msRecruitHireMi = _msRecruitPanelType.GetMethod("Hire", sf, null, Type.EmptyTypes, null);
                            _msRecruitCloseMi = _msRecruitPanelType.GetMethod("Close", sf, null, Type.EmptyTypes, null);
                        }

                        _msAttackPanelType = _missionsUiType.GetNestedType("AttackPanel", BindingFlags.Public);
                        if (_msAttackPanelType != null)
                        {
                            _msAttackIsOpenedProp = _msAttackPanelType.GetProperty("IsOpened", sf);
                            _msAttackCanAttackProp = _msAttackPanelType.GetProperty("CanAttack", sf);
                            _msAttackMi = _msAttackPanelType.GetMethod("Attack", sf, null, Type.EmptyTypes, null);
                            _msAttackCloseMi = _msAttackPanelType.GetMethod("Close", sf, null, Type.EmptyTypes, null);
                        }
                    }

                    _itemContainerUiType = igsType.GetNestedType("ItemContainerUi", BindingFlags.Public);
                    if (_itemContainerUiType != null)
                    {
                        _icIsOpenedProp = _itemContainerUiType.GetProperty("IsOpened", sf);
                        _icItemsProp = _itemContainerUiType.GetProperty("Items", sf);
                        _icFastMoveMi = _itemContainerUiType.GetMethod("FastMove", sf, null, new[] { typeof(int) }, null);
                    }
                }
                catch { }
            }

            public static bool HasBattlefieldUi { get { EnsureInit(); return _battlefieldUiType != null && _bfIsOpenedProp != null; } }
            public static bool IsBattlefieldUiOpened() { EnsureInit(); try { return _bfIsOpenedProp?.GetValue(null) is bool b && b; } catch { return false; } }
            public static bool IsMissionsUiOpened() { EnsureInit(); try { return _msIsOpenedProp?.GetValue(null) is bool b && b; } catch { return false; } }
            public static bool IsMissionsDialogueOpen() { EnsureInit(); try { return _msIsDialogueOpenProp?.GetValue(null) is bool b && b; } catch { return false; } }
            public static bool IsItemContainerUiOpened() { EnsureInit(); try { return _icIsOpenedProp?.GetValue(null) is bool b && b; } catch { return false; } }

            public static int GetMissionsGold() { EnsureInit(); try { return Convert.ToInt32(_msGoldProp?.GetValue(null) ?? 0); } catch { return 0; } }
            public static bool IsRecruitmentPanelOpened() { EnsureInit(); try { return _msRecruitIsOpenedProp?.GetValue(null) is bool b && b; } catch { return false; } }
            public static bool CanHireRecruit() { EnsureInit(); try { return _msRecruitCanHireProp?.GetValue(null) is bool b && b; } catch { return false; } }
            public static int GetRecruitAvailableQty() { EnsureInit(); try { return Convert.ToInt32(_msRecruitAvailQtyProp?.GetValue(null) ?? 0); } catch { return 0; } }
            public static int GetRecruitTotalCost() { EnsureInit(); try { return Convert.ToInt32(_msRecruitTotalCostProp?.GetValue(null) ?? 0); } catch { return 0; } }
            public static bool HireRecruit() { EnsureInit(); try { return _msRecruitHireMi?.Invoke(null, null) is bool b && b; } catch { return false; } }
            public static bool CloseRecruitmentPanel() { EnsureInit(); try { return _msRecruitCloseMi?.Invoke(null, null) is bool b && b; } catch { return false; } }

            public static bool IsAttackPanelOpened() { EnsureInit(); try { return _msAttackIsOpenedProp?.GetValue(null) is bool b && b; } catch { return false; } }
            public static bool CanAttackMission() { EnsureInit(); try { return _msAttackCanAttackProp?.GetValue(null) is bool b && b; } catch { return false; } }
            public static bool ExecuteAttackMission() { EnsureInit(); try { return _msAttackMi?.Invoke(null, null) is bool b && b; } catch { return false; } }
            public static bool CloseAttackPanel() { EnsureInit(); try { return _msAttackCloseMi?.Invoke(null, null) is bool b && b; } catch { return false; } }

            public static IReadOnlyList<DreamPoeBot.Loki.Game.Objects.Item> GetItemContainerItems()
            {
                EnsureInit();
                try { return _icItemsProp?.GetValue(null) as IReadOnlyList<DreamPoeBot.Loki.Game.Objects.Item>; }
                catch { return null; }
            }

            public static string FastMoveItemContainer(int localId)
            {
                EnsureInit();
                try { return _icFastMoveMi?.Invoke(null, new object[] { localId })?.ToString() ?? "Unavailable"; }
                catch { return "Error"; }
            }

            public static bool TryGetBattlefieldSnapshot(out object snapshot)
            {
                snapshot = null;
                EnsureInit();
                if (_bfTryGetSnapshotMi == null) return false;
                try
                {
                    var args = new object[] { null };
                    bool ok = _bfTryGetSnapshotMi.Invoke(null, args) is bool b && b;
                    snapshot = args[0];
                    return ok && snapshot != null;
                }
                catch { return false; }
            }

            public static string DeployUnit(object slot, object cell)
            {
                EnsureInit();
                if (_bfDeployMi == null || slot == null || cell == null) return "Rejected";
                try { return _bfDeployMi.Invoke(null, new[] { slot, cell })?.ToString() ?? "Rejected"; }
                catch { return "Rejected"; }
            }

            public static string StartBattle(object snapshot)
            {
                EnsureInit();
                try
                {
                    if (_bfStartBattleSnapshotMi != null && snapshot != null)
                        return _bfStartBattleSnapshotMi.Invoke(null, new[] { snapshot })?.ToString() ?? "Rejected";
                    if (_bfStartBattleMi != null)
                        return _bfStartBattleMi.Invoke(null, null)?.ToString() ?? "Rejected";
                }
                catch { }
                return "Rejected";
            }

            public static object GetProp(object obj, string propName)
            {
                if (obj == null) return null;
                try { return obj.GetType().GetProperty(propName, BindingFlags.Public | BindingFlags.Instance)?.GetValue(obj); }
                catch { return null; }
            }

            public static bool GetBool(object obj, string propName) => GetProp(obj, propName) is bool b && b;
            public static int GetInt(object obj, string propName) { try { object v = GetProp(obj, propName); return v != null ? Convert.ToInt32(v) : 0; } catch { return 0; } }
            public static string GetString(object obj, string propName) => GetProp(obj, propName)?.ToString() ?? string.Empty;
        }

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
            _pendingSw.Reset();
            _pendingCount = 0;
            _startBattleDispatched = false;
            _missionsDispatchSw.Reset();
            _recruitmentHireDispatched = false;
            _attackDispatched = false;
            _itemContainerAreaHash = 0;
            _itemContainerFastMoveAttempts = 0;
            _itemContainerAttemptedIds.Clear();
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

        private static string ClassifyBattlefieldTroopRole(object troop)
        {
            if (troop == null)
                return "Frontline";

            string name = ConquerorsSdkBridge.GetString(troop, "Name");
            string desc = ConquerorsSdkBridge.GetString(troop, "Description");
            var tags = new List<string>();
            try
            {
                if (ConquerorsSdkBridge.GetProp(troop, "Tags") is System.Collections.IEnumerable tagEnum)
                {
                    foreach (var t in tagEnum)
                        tags.Add(ConquerorsSdkBridge.GetString(t, "Name") + " " + ConquerorsSdkBridge.GetString(t, "Id"));
                }
            }
            catch { }
            string combined = $"{name} {desc} {string.Join(" ", tags)}";
            int qty = ConquerorsSdkBridge.GetInt(troop, "Quantity");
            return ClassifyUnitRole(combined, qty);
        }

        private async Task<bool> HandleItemContainerUiAsync()
        {
            uint curHash = 0;
            try { curHash = LokiPoe.LocalData.AreaHash; } catch { }
            if (_itemContainerAreaHash != curHash)
            {
                _itemContainerAreaHash = curHash;
                _itemContainerFastMoveAttempts = 0;
                _itemContainerAttemptedIds.Clear();
            }

            var containerItems = ConquerorsSdkBridge.GetItemContainerItems();
            var candidates = containerItems?.Where(i => i != null && i.IsValid && !_itemContainerAttemptedIds.Contains(i.LocalId)).ToList()
                ?? new List<DreamPoeBot.Loki.Game.Objects.Item>();

            if (candidates.Count == 0 || _itemContainerFastMoveAttempts >= 6)
            {
                await UiEscapeGuard.SafeCloseUiAsync(() => ConquerorsSdkBridge.IsItemContainerUiOpened(), 250, 2, "ConquerorsStronghold.ItemContainerDone");
                _itemContainerFastMoveAttempts = 0;
                _itemContainerAttemptedIds.Clear();
                return true;
            }

            var mainInv = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(DreamPoeBot.Loki.Game.GameData.InventorySlot.Main);
            var invItemsBefore = mainInv?.Items?.Where(i => i != null && i.IsValid).ToList();
            int invCountBefore = invItemsBefore?.Sum(i => Math.Max(1, i.StackCount)) ?? 0;

            DreamPoeBot.Loki.Game.Objects.Item target = null;
            foreach (var cand in candidates)
            {
                bool canFit = true;
                try
                {
                    if (mainInv != null)
                    {
                        var sz = cand.Size;
                        if (sz.X <= 0 || sz.Y <= 0) sz = new Vector2i(1, 1);
                        canFit = mainInv.CanFitItem(sz, out _, out _);
                    }
                }
                catch { }

                if (canFit)
                {
                    target = cand;
                    break;
                }
                _itemContainerAttemptedIds.Add(cand.LocalId);
            }

            if (target == null)
            {
                Log.Info("[ConquerorsStrongholdTask] Main inventory full for all remaining ItemContainerUi items; closing container.");
                await UiEscapeGuard.SafeCloseUiAsync(() => ConquerorsSdkBridge.IsItemContainerUiOpened(), 250, 2, "ConquerorsStronghold.ItemContainerInvFull");
                _itemContainerFastMoveAttempts = 0;
                _itemContainerAttemptedIds.Clear();
                return true;
            }

            _itemContainerAttemptedIds.Add(target.LocalId);
            _itemContainerFastMoveAttempts++;
            string moveRes = ConquerorsSdkBridge.FastMoveItemContainer(target.LocalId);
            await Coroutine.Sleep(240);

            int invCountAfter = LokiPoe.InstanceInfo.GetPlayerInventoryBySlot(DreamPoeBot.Loki.Game.GameData.InventorySlot.Main)?
                .Items?.Where(i => i != null && i.IsValid).Sum(i => Math.Max(1, i.StackCount)) ?? invCountBefore;
            bool containerStillOpen = ConquerorsSdkBridge.IsItemContainerUiOpened();
            Log.InfoFormat("[ConquerorsStrongholdTask] ItemContainerUi.FastMove('{0}', Id={1}) -> {2} (invDelta={3}, open={4}, attempt={5}/6).",
                target.Name, target.LocalId, moveRes, invCountAfter - invCountBefore, containerStillOpen, _itemContainerFastMoveAttempts);

            // War Provisions limit selection to 1 item; if still open and inventory did not change, close cleanly instead of retrying blindly.
            if (containerStillOpen && invCountAfter == invCountBefore && _itemContainerFastMoveAttempts >= 2)
            {
                await UiEscapeGuard.SafeCloseUiAsync(() => ConquerorsSdkBridge.IsItemContainerUiOpened(), 250, 2, "ConquerorsStronghold.ItemContainerAllowanceCap");
            }
            return true;
        }

        private async Task<bool> HandleMissionsUiAsync()
        {
            if (LokiPoe.InGameState.AtlasUi.IsOpened &&
                !ConquerorsSdkBridge.IsMissionsDialogueOpen() &&
                !ConquerorsSdkBridge.IsRecruitmentPanelOpened() &&
                !ConquerorsSdkBridge.IsAttackPanelOpened())
            {
                _missionsDispatchSw.Reset();
                return false;
            }

            if (ConquerorsSdkBridge.IsMissionsDialogueOpen())
            {
                await Coroutine.Sleep(150);
                return true;
            }

            if (!ConquerorsSdkBridge.IsRecruitmentPanelOpened())
                _recruitmentHireDispatched = false;
            if (!ConquerorsSdkBridge.IsAttackPanelOpened())
                _attackDispatched = false;

            if (_missionsDispatchSw.IsRunning && _missionsDispatchSw.ElapsedMilliseconds < 2500)
            {
                await Coroutine.Sleep(150);
                return true;
            }

            if (ConquerorsSdkBridge.IsRecruitmentPanelOpened())
            {
                int gold = ConquerorsSdkBridge.GetMissionsGold();
                int cost = ConquerorsSdkBridge.GetRecruitTotalCost();
                int avail = ConquerorsSdkBridge.GetRecruitAvailableQty();
                int minFloor = ForbiddenRitesSettings.Instance?.MinGoldReserveFloor ?? 30000;
                bool canHire = ConquerorsSdkBridge.CanHireRecruit();

                if (canHire && avail > 0 && gold - cost >= minFloor && !_recruitmentHireDispatched)
                {
                    _recruitmentHireDispatched = true;
                    _missionsDispatchSw.Restart();
                    bool sent = ConquerorsSdkBridge.HireRecruit();
                    Log.InfoFormat("[ConquerorsStrongholdTask] MissionsUi.RecruitmentPanel.Hire() -> {0} (Cost={1}, Gold={2}, Floor={3}).",
                        sent, cost, gold, minFloor);
                    await Coroutine.Sleep(300);
                    return true;
                }

                if (!canHire || avail <= 0 || gold - cost < minFloor)
                {
                    ConquerorsSdkBridge.CloseRecruitmentPanel();
                    await Coroutine.Sleep(200);
                }
                return true;
            }

            if (ConquerorsSdkBridge.IsAttackPanelOpened())
            {
                bool canAttack = ConquerorsSdkBridge.CanAttackMission();
                if (canAttack && !_attackDispatched)
                {
                    _attackDispatched = true;
                    _missionsDispatchSw.Restart();
                    bool sent = ConquerorsSdkBridge.ExecuteAttackMission();
                    Log.InfoFormat("[ConquerorsStrongholdTask] MissionsUi.AttackPanel.Attack() -> {0}.", sent);
                    await Coroutine.Sleep(350);
                    return true;
                }

                if (!canAttack)
                {
                    ConquerorsSdkBridge.CloseAttackPanel();
                    await Coroutine.Sleep(200);
                }
                return true;
            }

            if (!_missionsDispatchSw.IsRunning)
                _missionsDispatchSw.Restart();
            if (_missionsDispatchSw.ElapsedMilliseconds >= 10000)
            {
                Log.Warn("[ConquerorsStrongholdTask] MissionsUi open for 10s with no actionable sub-panel; closing cleanly.");
                _missionsDispatchSw.Reset();
                await UiEscapeGuard.SafeCloseUiAsync(() => ConquerorsSdkBridge.IsMissionsUiOpened(), 250, 2, "ConquerorsStronghold.MissionsIdleClose");
                return true;
            }
            await Coroutine.Sleep(150);
            return true;
        }

        private async Task<bool> HandleNativeBattlefieldUiAsync(string areaId)
        {
            if (!ConquerorsSdkBridge.IsBattlefieldUiOpened())
            {
                _pendingCount = 0;
                _pendingSw.Reset();
                _startBattleDispatched = false;
                return false;
            }

            // Deployment Yield Invariant: ALWAYS return true while BattlefieldUi.IsOpened is true
            // so movement/combat never execute on unmeshed deployment terrain.
            uint areaHash = LokiPoe.LocalData.AreaHash;
            if (_inspectedAreaHash != areaHash)
            {
                _inspectedAreaHash = areaHash;
                _placeAttempts = 0;
                _stalledDragStreak = 0;
                _loggedInsufficientPower = false;
                _pendingCount = 0;
                _pendingSw.Reset();
                _startBattleDispatched = false;
            }

            if (_actionCooldownSw.IsRunning && _actionCooldownSw.ElapsedMilliseconds < 250)
            {
                await Coroutine.Sleep(80);
                return true;
            }

            // Never retry Pending blindly — wait for the pending window to settle, then reset _pendingCount and re-capture snapshot
            if (_pendingCount > 0 && _pendingSw.IsRunning)
            {
                if (_pendingSw.ElapsedMilliseconds < 2500)
                {
                    await Coroutine.Sleep(150);
                    return true;
                }
                _pendingCount = 0;
                _pendingSw.Reset();
            }

            if (!ConquerorsSdkBridge.TryGetBattlefieldSnapshot(out object snapshot) || snapshot == null)
            {
                await Coroutine.Sleep(150);
                return true;
            }

            var armySlots = new List<object>();
            if (ConquerorsSdkBridge.GetProp(snapshot, "ArmySlots") is System.Collections.IEnumerable rawSlots)
            {
                foreach (var s in rawSlots)
                {
                    if (s != null && !ConquerorsSdkBridge.GetBool(s, "IsEmpty") && !ConquerorsSdkBridge.GetBool(s, "IsDeployed") &&
                        ConquerorsSdkBridge.GetProp(s, "Troop") != null)
                    {
                        armySlots.Add(s);
                    }
                }
            }

            var emptyAlliedCells = new List<object>();
            if (ConquerorsSdkBridge.GetProp(snapshot, "AlliedCells") is System.Collections.IEnumerable rawCells)
            {
                foreach (var c in rawCells)
                {
                    if (c == null) continue;
                    string side = ConquerorsSdkBridge.GetString(c, "Side");
                    string occ = ConquerorsSdkBridge.GetString(c, "Occupancy");
                    if (string.Equals(side, "Allied", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(occ, "Empty", StringComparison.OrdinalIgnoreCase))
                    {
                        emptyAlliedCells.Add(c);
                    }
                }
            }

            if (armySlots.Count > 0 && emptyAlliedCells.Count > 0 && _placeAttempts < 24 && _pendingCount < 2)
            {
                var orderedSlots = armySlots
                    .OrderBy(s =>
                    {
                        string r = ClassifyBattlefieldTroopRole(ConquerorsSdkBridge.GetProp(s, "Troop"));
                        return r == "Frontline" ? 0 : (r == "Siege" ? 1 : 2);
                    })
                    .ToList();

                var chosenSlot = orderedSlots[0];
                string role = ClassifyBattlefieldTroopRole(ConquerorsSdkBridge.GetProp(chosenSlot, "Troop"));
                string desiredRank = role == "Ranged" ? "Back" : "Front";

                var chosenCell = emptyAlliedCells
                    .OrderByDescending(c => string.Equals(ConquerorsSdkBridge.GetString(c, "Rank"), desiredRank, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                    .ThenByDescending(c => ConquerorsSdkBridge.GetInt(c, "AdvantageLevel"))
                    .FirstOrDefault();

                if (chosenCell != null)
                {
                    _placeAttempts++;
                    string deployRes = ConquerorsSdkBridge.DeployUnit(chosenSlot, chosenCell);
                    Log.InfoFormat("[ConquerorsStrongholdTask] BattlefieldUi.Deploy({0}, rank={1}, col={2}) -> {3} (attempt {4}/24).",
                        role, ConquerorsSdkBridge.GetString(chosenCell, "Rank"), ConquerorsSdkBridge.GetInt(chosenCell, "Column"), deployRes, _placeAttempts);

                    if (string.Equals(deployRes, "Pending", StringComparison.OrdinalIgnoreCase))
                    {
                        _pendingCount++;
                        _pendingSw.Restart();
                    }
                    else
                    {
                        _pendingCount = 0;
                    }

                    await Coroutine.Sleep(180);
                    // Mandatory Snapshot Re-Capture after Deploy
                    ConquerorsSdkBridge.TryGetBattlefieldSnapshot(out _);
                    _actionCooldownSw.Restart();
                    return true;
                }
            }

            // Re-capture snapshot before checking StartBattle
            if (!ConquerorsSdkBridge.TryGetBattlefieldSnapshot(out object freshSnapshot) || freshSnapshot == null)
                freshSnapshot = snapshot;

            bool canStart = ConquerorsSdkBridge.GetBool(freshSnapshot, "CanStartBattle");
            bool isStartEnabled = ConquerorsSdkBridge.GetBool(freshSnapshot, "IsStartBattleEnabled");
            int deployedPower = ConquerorsSdkBridge.GetInt(freshSnapshot, "DeployedPower");
            int enemyPower = ConquerorsSdkBridge.GetInt(freshSnapshot, "EnemyPower");

            if (_startBattleDispatched && _pendingSw.IsRunning && _pendingSw.ElapsedMilliseconds >= 5000)
            {
                Log.Warn("[ConquerorsStrongholdTask] StartBattle pending timed out after 5s; clearing flag to retry.");
                _startBattleDispatched = false;
                _pendingSw.Reset();
            }

            if (canStart && isStartEnabled && !_startBattleDispatched)
            {
                string startRes = ConquerorsSdkBridge.StartBattle(freshSnapshot);
                Log.InfoFormat("[ConquerorsStrongholdTask] BattlefieldUi.StartBattle(Deployed={0}, Enemy={1}) in '{2}' -> {3}.",
                    deployedPower, enemyPower, areaId, startRes);
                if (string.Equals(startRes, "Pending", StringComparison.OrdinalIgnoreCase))
                {
                    _startBattleDispatched = true;
                    _pendingSw.Restart();
                }
                await Coroutine.Sleep(350);
                _actionCooldownSw.Restart();
                return true;
            }

            if (!canStart)
            {
                if (!_loggedInsufficientPower)
                {
                    _loggedInsufficientPower = true;
                    Log.WarnFormat("[ConquerorsStrongholdTask] BattlefieldUi cannot start (CanStart={0}, StartEnabled={1}, DeployedPower={2}, EnemyPower={3}); closing UI after deploy exhaustion.",
                        canStart, isStartEnabled, deployedPower, enemyPower);
                }
                await UiEscapeGuard.SafeCloseUiAsync(() => ConquerorsSdkBridge.IsBattlefieldUiOpened(), 250, 2, "ConquerorsStronghold.InsufficientPowerClose");
                return true;
            }

            await Coroutine.Sleep(350);
            _actionCooldownSw.Restart();
            return true;
        }

        public async Task<bool> Run()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null || LokiPoe.Me.IsDead || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            if (ConquerorsSdkBridge.IsItemContainerUiOpened())
                return await HandleItemContainerUiAsync();

            if (_itemContainerFastMoveAttempts > 0 || _itemContainerAttemptedIds.Count > 0)
            {
                _itemContainerFastMoveAttempts = 0;
                _itemContainerAttemptedIds.Clear();
            }

            if (ConquerorsSdkBridge.IsMissionsUiOpened())
                return await HandleMissionsUiAsync();

            string areaId = LokiPoe.CurrentWorldArea?.Id ?? string.Empty;

            // 0.4.6.10 Native BattlefieldUi reflection path (with strict Snapshot re-capture & yield invariants)
            if (ConquerorsSdkBridge.HasBattlefieldUi)
                return await HandleNativeBattlefieldUiAsync(areaId);

            // 0.4.5.104 Visual IngameUi drag fallback (only when BattlefieldUi reflection is unavailable)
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

                // Tactical X/Y bands in client-relative coordinates (matching CenterClickLocation()): Frontline (38-46% X), Siege (32% X), Ranged (22-30% X)
                double xFrac = role == "Frontline"
                    ? (0.38 + (_placeAttempts % 3) * 0.04)
                    : (role == "Siege" ? 0.32 : (0.22 + (_placeAttempts % 3) * 0.04));
                double yFrac = 0.34 + ((_placeAttempts % 5) * 0.07);
                var toPt = new Vector2i((int)(cw * xFrac), (int)(ch * yFrac));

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
