using System;

namespace Dpb2Supervisor.Core.Logging;

public enum LogSeverityKind
{
    None,
    ErrorLog,
    UnhandledException,
    InjectionFailed,
    StackOverflow,
    LoopBreaker
}

/// <summary>
/// Classifies DPB2 log lines into actionable error categories while filtering benign coroutine stops.
/// </summary>
public static class LogClassifier
{
    public static LogSeverityKind Classify(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return LogSeverityKind.None;
        }

        if (IsBenignLine(line))
        {
            return LogSeverityKind.None;
        }

        if (line.Contains("[LOOP_BREAKER]", StringComparison.OrdinalIgnoreCase))
        {
            return LogSeverityKind.LoopBreaker;
        }

        if (line.Contains("InjectionFailed", StringComparison.OrdinalIgnoreCase))
        {
            return LogSeverityKind.InjectionFailed;
        }

        if (line.Contains("0xc00000fd", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("STATUS_STACK_OVERFLOW", StringComparison.OrdinalIgnoreCase))
        {
            return LogSeverityKind.StackOverflow;
        }

        if (line.Contains("Exception", StringComparison.OrdinalIgnoreCase))
        {
            return LogSeverityKind.UnhandledException;
        }

        if (line.Contains("[Error]", StringComparison.OrdinalIgnoreCase))
        {
            return LogSeverityKind.ErrorLog;
        }

        return LogSeverityKind.None;
    }

    private static bool IsBenignLine(string line)
    {
        if (line.Contains("CoroutineStoppedException", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("(recovering)", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("BotManager - [Stop]", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("Pathfinder creation returned null", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("maintenance.lock", StringComparison.OrdinalIgnoreCase) ||
            (line.Contains("Suppressing", StringComparison.OrdinalIgnoreCase) &&
             line.Contains("exception", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return line.Contains("CoroutineUnhandledException", StringComparison.OrdinalIgnoreCase) &&
               line.Contains("NormalTermination", StringComparison.OrdinalIgnoreCase);
    }
}
