using System.Threading;
using System.Threading.Tasks;
using Dpb2Supervisor.Core.Models;

namespace Dpb2Supervisor.Core.Lifecycle;

/// <summary>
/// Abstraction over DPBMcpEval (localhost:5100) for telemetry and bot control.
/// </summary>
public interface IMcpEvalClient
{
    Task<HealthSnapshot?> GetHealthAsync(CancellationToken ct = default);
    Task<bool> StartBotAsync(CancellationToken ct = default);
    Task<bool> StopBotAsync(CancellationToken ct = default);
    Task<bool> RecoverFromMenuAsync(CancellationToken ct = default);
    Task<bool> RecoverFromMenuAsync(string? email, string? password, string? characterName, CancellationToken ct = default) =>
        RecoverFromMenuAsync(ct);
}
