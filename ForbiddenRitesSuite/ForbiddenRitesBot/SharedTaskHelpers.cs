using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Game;
using log4net;

namespace ForbiddenRitesSuite.Bot
{
    /// <summary>
    /// Shared cross-task helper methods extracted to avoid duplicated PoE2 UI/selection logic.
    /// </summary>
    public static class SharedTaskHelpers
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();

        public static async Task<bool> HandleAscendancyUiAsync(Stopwatch throttleSw, string logTag)
        {
            var classes = LokiPoe.InGameState.AscendancyUi.AvailableClasses;
            if (classes == null || classes.Count == 0)
                return false;

            string desiredAsc = Poe2BuildProfileEngine.GetActiveBuildProfile()?.Ascendancy;
            if (string.IsNullOrWhiteSpace(desiredAsc))
                desiredAsc = "Lich";

            var preferred = classes.FirstOrDefault(c =>
                c.ToString().Contains(desiredAsc, StringComparison.OrdinalIgnoreCase));
            if (preferred == default)
                preferred = classes.FirstOrDefault(c => c.ToString().Contains("Lich", StringComparison.OrdinalIgnoreCase));
            if (preferred == default && classes.Count > 0)
                preferred = classes[0];

            if (!throttleSw.IsRunning || throttleSw.ElapsedMilliseconds >= 800)
            {
                throttleSw.Restart();
                Log.InfoFormat("[{0}] Ascending to class: {1}", logTag, preferred);
                await LokiPoe.InGameState.AscendancyUi.Ascend(preferred);
                await Coroutine.Sleep(500);
            }
            return true;
        }
    }
}
