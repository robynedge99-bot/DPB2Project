using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using DreamPoeBot.BotFramework;
using DreamPoeBot.Common;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Game;
using Cursor = System.Windows.Forms.Cursor;

namespace ForbiddenRitesBot
{
    public readonly struct ViewportBounds
    {
        public int WindowWidth { get; }
        public int WindowHeight { get; }
        public int ViewportLeft { get; }
        public int ViewportTop { get; }
        public int ViewportWidth { get; }
        public int ViewportHeight { get; }
        public bool IsUltrawideLetterboxed { get; }

        public int HorizontalMarginPx => ViewportLeft;
        public int ViewportRight => ViewportWidth > 0 ? ViewportLeft + ViewportWidth - 1 : ViewportLeft;
        public int ViewportBottom => ViewportHeight > 0 ? ViewportTop + ViewportHeight - 1 : ViewportTop;

        public ViewportBounds(
            int windowWidth,
            int windowHeight,
            int viewportLeft,
            int viewportTop,
            int viewportWidth,
            int viewportHeight,
            bool isUltrawideLetterboxed)
        {
            WindowWidth = windowWidth;
            WindowHeight = windowHeight;
            ViewportLeft = viewportLeft;
            ViewportTop = viewportTop;
            ViewportWidth = viewportWidth;
            ViewportHeight = viewportHeight;
            IsUltrawideLetterboxed = isUltrawideLetterboxed;
        }
    }

    public static class ViewportClickNormalizer
    {
        public const double StandardAspectRatio = 16.0 / 9.0;

        public static ViewportBounds ComputeCenteredViewport(int windowWidth, int windowHeight)
        {
            if (windowWidth <= 0 || windowHeight <= 0)
                return new ViewportBounds(windowWidth, windowHeight, 0, 0, Math.Max(0, windowWidth), Math.Max(0, windowHeight), false);

            double aspect = (double)windowWidth / windowHeight;
            if (aspect <= StandardAspectRatio + 0.01)
                return new ViewportBounds(windowWidth, windowHeight, 0, 0, windowWidth, windowHeight, false);

            int viewportWidth = Math.Clamp((int)Math.Round(windowHeight * StandardAspectRatio), 1, windowWidth);
            int leftMargin = Math.Max(0, (windowWidth - viewportWidth) / 2);
            return new ViewportBounds(windowWidth, windowHeight, leftMargin, 0, viewportWidth, windowHeight, leftMargin > 0);
        }

        public static (int X, int Y) NormalizeViewportCoordinate(
            int rawX,
            int rawY,
            int windowWidth,
            int windowHeight,
            bool coordinateIsViewportRelative = false)
        {
            var bounds = ComputeCenteredViewport(windowWidth, windowHeight);
            if (!bounds.IsUltrawideLetterboxed)
                return (rawX, rawY);

            int translatedX = coordinateIsViewportRelative ? rawX + bounds.ViewportLeft : rawX;
            int clampedX = Math.Clamp(translatedX, bounds.ViewportLeft, bounds.ViewportRight);
            int clampedY = Math.Clamp(rawY, bounds.ViewportTop, bounds.ViewportBottom);
            return (clampedX, clampedY);
        }

        public static (int X, int Y) ClampToActiveViewport(int x, int y, int windowWidth, int windowHeight)
            => NormalizeViewportCoordinate(x, y, windowWidth, windowHeight, coordinateIsViewportRelative: false);

        public static (int X, int Y) TranslateViewportToWindow(int viewportX, int viewportY, int windowWidth, int windowHeight)
            => NormalizeViewportCoordinate(viewportX, viewportY, windowWidth, windowHeight, coordinateIsViewportRelative: true);

        public static (int X, int Y) NormalizeWorldToScreenCoordinate(
            int rawX,
            int rawY,
            int windowWidth,
            int windowHeight,
            bool coordinateIsViewportRelative = false)
            => NormalizeViewportCoordinate(rawX, rawY, windowWidth, windowHeight, coordinateIsViewportRelative);

        public static (int ScreenX, int ScreenY) NormalizeClientScreenCoordinate(
            int screenX,
            int screenY,
            int clientOriginScreenX,
            int clientOriginScreenY,
            int clientWidth,
            int clientHeight,
            bool coordinateIsViewportRelative = false)
        {
            if (clientWidth <= 0 || clientHeight <= 0)
                return (screenX, screenY);

            int localX = screenX - clientOriginScreenX;
            int localY = screenY - clientOriginScreenY;
            var (nx, ny) = NormalizeViewportCoordinate(localX, localY, clientWidth, clientHeight, coordinateIsViewportRelative);
            return (clientOriginScreenX + nx, clientOriginScreenY + ny);
        }
    }

    /// <summary>
    /// Provides humanized timing, value jittering, curved mouse movement, and hideout micro-break tracking.
    /// </summary>
    public static class Humanizer
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct WinRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WinPoint
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out WinRect lpRect);

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr hWnd, ref WinPoint lpPoint);

        internal static bool TryGetPoeClientBounds(out int originX, out int originY, out int width, out int height)
        {
            originX = 0;
            originY = 0;
            width = 0;
            height = 0;
            try
            {
                if (!LokiPoe.IsInGame)
                    return false;
                IntPtr hwnd = LokiPoe.ClientWindowHandle;
                if (hwnd == IntPtr.Zero || !GetClientRect(hwnd, out WinRect rect))
                    return false;
                var pt = new WinPoint { X = 0, Y = 0 };
                if (!ClientToScreen(hwnd, ref pt))
                    return false;
                originX = pt.X;
                originY = pt.Y;
                width = rect.Right - rect.Left;
                height = rect.Bottom - rect.Top;
                return width > 0 && height > 0;
            }
            catch
            {
                return false;
            }
        }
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

        public static (int X, int Y) NormalizeWorldToScreenForClient(
            int rawX,
            int rawY,
            bool coordinateIsViewportRelative = false)
        {
            if (TryGetPoeClientBounds(out _, out _, out int cw, out int ch))
                return ViewportClickNormalizer.NormalizeWorldToScreenCoordinate(rawX, rawY, cw, ch, coordinateIsViewportRelative);
            return (rawX, rawY);
        }

        public static ((int TargetX, int TargetY) TargetClient, (int StartX, int StartY) StartClient)
            NormalizeClientClickWithCursorOrigin(
                int targetClientX,
                int targetClientY,
                int cursorScreenX,
                int cursorScreenY,
                int clientOriginScreenX,
                int clientOriginScreenY,
                int clientWidth,
                int clientHeight)
        {
            // Convert desktop screen cursor coordinates to PoE2 client window coordinates,
            // and clamp target clicks only to full client bounds [0..clientWidth-1] x [0..clientHeight-1]
            // so left/right-docked 2D UI panels on ultrawide monitors (e.g. StashUi at X < 440) are never shifted inward.
            // (3D WorldToScreen projections normalize separately via NormalizeWorldToScreenForClient.)
            int startClientX = cursorScreenX - clientOriginScreenX;
            int startClientY = cursorScreenY - clientOriginScreenY;
            if (clientWidth <= 0 || clientHeight <= 0)
                return ((targetClientX, targetClientY), (startClientX, startClientY));

            int clampedX = Math.Clamp(targetClientX, 0, clientWidth - 1);
            int clampedY = Math.Clamp(targetClientY, 0, clientHeight - 1);
            return ((clampedX, clampedY), (startClientX, startClientY));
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

            if (TryGetPoeClientBounds(out int originX, out int originY, out int cw, out int ch))
            {
                var normalized = NormalizeClientClickWithCursorOrigin(jx, jy, start.X, start.Y, originX, originY, cw, ch);
                jx = normalized.TargetClient.TargetX;
                jy = normalized.TargetClient.TargetY;
                sx = normalized.StartClient.StartX;
                sy = normalized.StartClient.StartY;
            }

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
