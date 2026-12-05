using System;
using System.Diagnostics;
using System.Threading.Tasks;
using DreamPoeBot.BotFramework;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Coroutine;
using Cursor = System.Windows.Forms.Cursor;

namespace ForbiddenRitesBot
{
    /// <summary>
    /// Provides humanized timing, value jittering, curved mouse movement, and hideout micro-break tracking.
    /// </summary>
    public static class Humanizer
    {
        /// <summary>
        /// Sleeps for a Gaussian-distributed duration clamped to [minMs, maxMs] using Coroutine.Sleep.
        /// </summary>
        public static async Task GaussianSleepAsync(double meanMs, double stdDevMs, int minMs, int maxMs)
        {
            if (maxMs <= minMs)
            {
                if (minMs > 0)
                    await Coroutine.Sleep(minMs);
                return;
            }

            double u1 = 1.0 - Random.Shared.NextDouble();
            double u2 = 1.0 - Random.Shared.NextDouble();
            double randStdNormal = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
            int delay = (int)Math.Round(meanMs + stdDevMs * randStdNormal);
            delay = Math.Clamp(delay, minMs, maxMs);
            if (delay > 0)
                await Coroutine.Sleep(delay);
        }

        /// <summary>
        /// Sleeps for a uniform random duration in [minMs, maxMs] using Coroutine.Sleep.
        /// </summary>
        public static async Task SleepRangeAsync(int minMs, int maxMs)
        {
            if (maxMs <= minMs)
            {
                if (minMs > 0)
                    await Coroutine.Sleep(minMs);
                return;
            }

            int delay = Random.Shared.Next(minMs, maxMs + 1);
            if (delay > 0)
                await Coroutine.Sleep(delay);
        }

        /// <summary>
        /// Returns baseVal jittered uniformly by [-plusMinus, +plusMinus].
        /// </summary>
        public static float JitterFloat(float baseVal, float plusMinus)
        {
            if (plusMinus <= 0f) return baseVal;
            double offset = (Random.Shared.NextDouble() * 2.0 - 1.0) * plusMinus;
            return baseVal + (float)offset;
        }

        /// <summary>
        /// Returns baseVal jittered uniformly by [-plusMinus, +plusMinus].
        /// </summary>
        public static int JitterInt(int baseVal, int plusMinus)
        {
            if (plusMinus <= 0) return baseVal;
            return baseVal + Random.Shared.Next(-plusMinus, plusMinus + 1);
        }

        /// <summary>
        /// Glides the mouse along a 4-8 step curved quadratic Bezier path with slight jitter,
        /// clicks LMB at the jittered target, and waits 45-105ms.
        /// </summary>
        public static async Task HumanClickLmbAsync(int x, int y, int jitterPx = 4)
        {
            int jx = jitterPx > 0 ? JitterInt(x, jitterPx) : x;
            int jy = jitterPx > 0 ? JitterInt(y, jitterPx) : y;

            var start = Cursor.Position;
            int sx = start.X;
            int sy = start.Y;

            double dx = jx - sx;
            double dy = jy - sy;
            double dist = Math.Sqrt(dx * dx + dy * dy);

            if (dist > 6.0)
            {
                int steps = Random.Shared.Next(4, 9);
                double perpX = -dy / dist;
                double perpY = dx / dist;
                double arcSign = Random.Shared.Next(2) == 0 ? 1.0 : -1.0;
                double arcMag = Math.Min(45.0, dist * (0.08 + Random.Shared.NextDouble() * 0.14)) * arcSign;
                double ctrlX = (sx + jx) * 0.5 + perpX * arcMag;
                double ctrlY = (sy + jy) * 0.5 + perpY * arcMag;

                for (int i = 1; i < steps; i++)
                {
                    double t = (double)i / steps;
                    double omt = 1.0 - t;
                    double px = omt * omt * sx + 2.0 * omt * t * ctrlX + t * t * jx;
                    double py = omt * omt * sy + 2.0 * omt * t * ctrlY + t * t * jy;
                    int stepX = (int)Math.Round(px) + Random.Shared.Next(-1, 2);
                    int stepY = (int)Math.Round(py) + Random.Shared.Next(-1, 2);
                    MouseManager.SetMousePosition(new Vector2i(stepX, stepY), false);
                    await Coroutine.Sleep(Random.Shared.Next(8, 19));
                }
            }

            MouseManager.SetMousePosition(new Vector2i(jx, jy), false);
            await SleepRangeAsync(12, 28);
            MouseManager.ClickLMB(jx, jy);
            await SleepRangeAsync(45, 105);
        }
    }

    /// <summary>
    /// Tracks elapsed play time and triggers a 5-20s hideout micro-break every 15-30 minutes (randomized).
    /// </summary>
    public sealed class HideoutMicroBreakTracker
    {
        private readonly Stopwatch _playTimer = Stopwatch.StartNew();
        private long _nextBreakAtMs;

        public HideoutMicroBreakTracker()
        {
            ScheduleNextBreak();
        }

        private void ScheduleNextBreak()
        {
            _nextBreakAtMs = Random.Shared.Next(15 * 60 * 1000, 30 * 60 * 1000 + 1);
            _playTimer.Restart();
        }

        public bool IsBreakDue => _playTimer.ElapsedMilliseconds >= _nextBreakAtMs;

        /// <summary>
        /// If a micro-break is due, sleeps for 5-20s, schedules the next break, and returns true.
        /// </summary>
        public async Task<bool> MaybeTakeBreakAsync()
        {
            if (!IsBreakDue)
                return false;

            int breakMs = Random.Shared.Next(5000, 20001);
            await Coroutine.Sleep(breakMs);
            ScheduleNextBreak();
            return true;
        }
    }
}
