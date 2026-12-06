using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Dpb2Supervisor.Core.Lifecycle;
using Dpb2Supervisor.Core.Models;

namespace Dpb2Supervisor.App.Services;

public sealed class HttpMcpEvalClient : IMcpEvalClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _http;
    private readonly string _baseUrl;

    public HttpMcpEvalClient(HttpClient http, SupervisorConfig config)
    {
        _http = http;
        _baseUrl = config.McpEvalBaseUrl.TrimEnd('/');
    }

    public async Task<HealthSnapshot?> GetHealthAsync(CancellationToken ct = default)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
            using var res = await _http.GetAsync($"{_baseUrl}/health", timeoutCts.Token).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode)
            {
                return null;
            }

            return await res.Content.ReadFromJsonAsync<HealthSnapshot>(JsonOptions, timeoutCts.Token).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    public Task<bool> StartBotAsync(CancellationToken ct = default) =>
        ExecuteCSharpAsync(
            "using DreamPoeBot.Loki.Bot;\n" +
            "public class Script { public static object Execute() { if (!BotManager.IsRunning) BotManager.Start(); return BotManager.IsRunning; } }",
            ct);

    public Task<bool> StopBotAsync(CancellationToken ct = default) =>
        ExecuteCSharpAsync(
            "using DreamPoeBot.Loki.Bot;\n" +
            "using DreamPoeBot.Loki.Game;\n" +
            "public class Script { public static object Execute() { " +
            "if (BotManager.IsRunning) BotManager.Stop(); " +
            "try { LokiPoe.ProcessHookManager.ClearAllKeyStates(); LokiPoe.Input.ReleaseAllKeys(); } catch {} " +
            "return !BotManager.IsRunning; } }",
            ct);

    public Task<bool> RecoverFromMenuAsync(CancellationToken ct = default) =>
        ExecuteCSharpAsync(
            "using System.Linq;\n" +
            "using DreamPoeBot.Loki.Game;\n" +
            "using DreamPoeBot.Loki.Bot;\n" +
            "public class Script { public static object Execute() { " +
            "if (LokiPoe.IsInGame) return true; " +
            "if (LokiPoe.StateManager.IsSelectCharacterStateActive) { " +
            "  if (!LokiPoe.SelectCharacterState.IsCharacterListLoaded) return false; " +
            "  var first = LokiPoe.SelectCharacterState.Characters.FirstOrDefault(); " +
            "  if (first != null) { LokiPoe.SelectCharacterState.SelectCharacter(first.Name); return true; } " +
            "  return false; " +
            "} " +
            "if (!LokiPoe.LoginState.IsConnecting) { LokiPoe.LoginState.Login(false); return true; } " +
            "return false; } }",
            ct);

    private async Task<bool> ExecuteCSharpAsync(string code, CancellationToken ct)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));
            var payload = new
            {
                jsonrpc = "2.0",
                id = 1,
                method = "tools/call",
                @params = new
                {
                    name = "execute",
                    arguments = new { code }
                }
            };

            string json = JsonSerializer.Serialize(payload);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var res = await _http.PostAsync($"{_baseUrl}/mcp", content, timeoutCts.Token).ConfigureAwait(false);
            return res.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }
}
