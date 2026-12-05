# DPB2 Multi-Client Orchestration, Watchdogs & Operational Security Runbook

## 1. Multi-Client CLI Launch Profiles & Watchdog State Machine

When launching multiple `DreamPoeBot.exe` instances against isolated Path of Exile 2 clients (e.g. via `MultiABF` or custom PowerShell orchestrators), always bind by `--pid` and isolate configuration/logs via `--global_override` and `--log_path`:

```powershell
$dpbExe = "C:\Path\To\DreamPoeBot.exe"
$cliArgs = @(
    "--pid:$TargetPoe2Pid",
    "--global_override:Profile_$InstanceId.json",
    "--log_path:Instance_$InstanceId",
    "--bot:AcademyBot",
    "--routine:AcademyRoutine",
    "--mover:AcademyMover",
    "--config:WaystoneFarm",
    "--autostart",
    "--autominimize",
    "--silent",
    "--softwarerendering",
    "--exitoncompileerrors",
    "--exitonloaderrors"
)
$proc = Start-Process -FilePath $dpbExe -ArgumentList $cliArgs -PassThru
```

### Watchdog Exit Code Handling (`ApplicationExitCodes`)
Never blindly loop-restart on every exit code. Inspect `$proc.ExitCode`:
- **Halt Immediately (`1`, `2`, `3`, `7`, `8`, `9`, `999`)**:
  - `1` (`UnsupportedClientVersion`) or `2` (`OffsetsMissing`): PoE2 patched; suspend farming until DPB2 updates.
  - `7` (`CompileErrors`) or `9` (`LoadErrors`): Extension build/load broken; alert developer.
  - `8` (`AuthError`): DreamAuth key expired or session locked.
- **Await Updater / Intentional Restart (`5`, `6`)**:
  - `5` (`Updating`) or `6` (`Restarting`): Wait 15–30 seconds for `DreamUpdate.Apply.exe` or self-relaunch.
- **Clean / Crash Recovery (`0`, `998`)**:
  - `998` (`Unknown`): Purge `%APPDATA%\Path of Exile 2\Logs\` crash dumps, verify target `PathOfExile.exe` is still alive, and relaunch with exponential backoff.

---

## 2. Humanized Mouse Trajectory Math (Cubic Bézier + Fitts' Law + Micro-Jitter)

Avoid linear interpolation or instant coordinate teleportation (`SetCursorPos`). When building custom UI interaction tasks (`CurrencyExchangeUi`, `StashUi`), generate humanized cursor trajectories:

```csharp
using System;
using System.Collections.Generic;
using DreamPoeBot.Common;

public static class HumanizedMousePath
{
    private static readonly Random Rng = new Random();

    /// <summary>
    /// Generates a cubic Bezier trajectory with Fitts' Law ease-in/ease-out timing and Gaussian micro-jitter.
    /// </summary>
    public static IReadOnlyList<Vector2i> GenerateCurve(Vector2i start, Vector2i end, int baseSteps = 18)
    {
        double dx = end.X - start.X;
        double dy = end.Y - start.Y;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        int steps = Math.Max(8, (int)(baseSteps * Math.Log(distance / 40.0 + 1.0)));

        // Perpendicular offset for natural arc curvature
        double arcSpread = Math.Min(120.0, distance * 0.22);
        Vector2i c1 = new Vector2i(
            (int)(start.X + dx * 0.28 + NextGaussian(0, arcSpread * 0.35)),
            (int)(start.Y + dy * 0.28 + NextGaussian(0, arcSpread * 0.35)));
        Vector2i c2 = new Vector2i(
            (int)(start.X + dx * 0.72 + NextGaussian(0, arcSpread * 0.25)),
            (int)(start.Y + dy * 0.72 + NextGaussian(0, arcSpread * 0.25)));

        var points = new List<Vector2i>(steps + 1);
        for (int i = 0; i <= steps; i++)
        {
            // Smoothstep (Hermite ease-in, slow deceleration approaching target per Fitts' Law)
            double linearT = (double)i / steps;
            double t = linearT * linearT * (3.0 - 2.0 * linearT);
            double u = 1.0 - t;

            double x = u * u * u * start.X
                     + 3 * u * u * t * c1.X
                     + 3 * u * t * t * c2.X
                     + t * t * t * end.X;
            double y = u * u * u * start.Y
                     + 3 * u * u * t * c1.Y
                     + 3 * u * t * t * c2.Y
                     + t * t * t * end.Y;

            // Add sub-pixel Gaussian tremor except on final landing point
            if (i < steps)
            {
                x += NextGaussian(0, 0.85);
                y += NextGaussian(0, 0.85);
            }

            points.Add(new Vector2i((int)Math.Round(x), (int)Math.Round(y)));
        }

        return points;
    }

    private static double NextGaussian(double mean, double stdDev)
    {
        double u1 = 1.0 - Rng.NextDouble();
        double u2 = 1.0 - Rng.NextDouble();
        double randStdNormal = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2);
        return mean + stdDev * randStdNormal;
    }
}
```

---

## 3. Faustus Currency Exchange (`CurrencyExchangeUi`) Safety Guardrails

Path of Exile 2 validates all Faustus Currency Exchange orders server-side:
1. **Verify Gold Fee Sufficiency**: Always check the player's available gold before attempting to place an exchange order; submitting orders with insufficient gold triggers server error packets.
2. **Market Ratio Sanity Bounds**: Never submit hard-coded static ratios. Read the live `CurrencyExchangeUi` ratio and enforce a configurable slippage cap (e.g., $\le 5\%$ deviation from reference price).
3. **Humanized Order Cadence**: Introduce randomized pauses (`await Coroutine.Sleep(Rng.Next(350, 900))`) between selecting currency slots, typing quantities, and clicking confirm.

---

## 4. Live AI Agent REPL via `DPBMcpEval` (`http://localhost:5100/mcp`)

When `rushtothesun/DPBMcpEval` is loaded as a DPB2 plugin:
- It exposes an HTTP JSON-RPC 2.0 Model Context Protocol endpoint on `http://localhost:5100/mcp`.
- All dynamically compiled C# snippets executed through `DPBMcpEval` run inside a synchronized tick window with automatic `ProcessHookManager` cleanup (`ClearAllKeyStates()` + `Disable()`).
- Prefer read-only inspection queries (`LokiPoe.Me`, `LokiPoe.InGameState`, `LokiPoe.ObjectManager.Objects`) first before dispatching any state-mutating input actions.
