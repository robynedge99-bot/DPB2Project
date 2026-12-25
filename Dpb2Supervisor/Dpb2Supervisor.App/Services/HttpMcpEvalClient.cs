using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Dpb2Supervisor.Core.Lifecycle;
using Dpb2Supervisor.Core.Models;
using Microsoft.Extensions.Logging;

namespace Dpb2Supervisor.App.Services;

public sealed class HttpMcpEvalClient : IMcpEvalClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly ILogger<HttpMcpEvalClient>? _logger;

    public string? LastError { get; private set; }

    [Microsoft.Extensions.DependencyInjection.ActivatorUtilitiesConstructor]
    public HttpMcpEvalClient(HttpClient http, SupervisorConfig config, ILogger<HttpMcpEvalClient>? logger = null)
        : this(http, config.McpEvalBaseUrl, logger)
    {
    }

    public HttpMcpEvalClient(HttpClient http, string baseUrl, ILogger<HttpMcpEvalClient>? logger = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _baseUrl = (baseUrl ?? string.Empty).TrimEnd('/');
        _logger = logger;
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
        RecoverFromMenuAsync(email: null, password: null, characterName: null, ct);

    public Task<bool> RecoverFromMenuAsync(string? email, string? password, string? characterName, CancellationToken ct = default) =>
        ExecuteCSharpAsync(BuildMenuRecoveryScript(email, password, characterName), ct);

    /// <summary>
    /// Builds the DPBMcpEval C# snippet for login + exact character selection.
    /// Never log the returned script when credentials are supplied.
    /// </summary>
    public static string BuildMenuRecoveryScript(string? email, string? password, string? characterName)
    {
        static string ToCSharpLiteral(string value) =>
            "\"" + value
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n") + "\"";

        string charSelection = !string.IsNullOrWhiteSpace(characterName)
            ? $"  var target = LokiPoe.SelectCharacterState.Characters.FirstOrDefault(c => string.Equals(c.Name, {ToCSharpLiteral(characterName.Trim())}, System.StringComparison.OrdinalIgnoreCase)) ?? LokiPoe.SelectCharacterState.Characters.FirstOrDefault(); "
            : "  var target = LokiPoe.SelectCharacterState.Characters.FirstOrDefault(); ";

        string loginCall = !string.IsNullOrWhiteSpace(email) && !string.IsNullOrEmpty(password)
            ? $"LokiPoe.LoginState.Login({ToCSharpLiteral(email.Trim())}, {ToCSharpLiteral(password)});"
            : "LokiPoe.LoginState.Login(false);";

        return
            "using System;\n" +
            "using System.Linq;\n" +
            "using DreamPoeBot.Loki.Game;\n" +
            "using DreamPoeBot.Loki.Bot;\n" +
            "public class Script { public static object Execute() { " +
            "if (LokiPoe.IsInGame) return true; " +
            "if (LokiPoe.StateManager.IsSelectCharacterStateActive) { " +
            "  if (!LokiPoe.SelectCharacterState.IsCharacterListLoaded) return false; " +
            charSelection +
            "  if (target != null) { LokiPoe.SelectCharacterState.SelectCharacter(target.Name); return true; } " +
            "  return false; " +
            "} " +
            "if (!LokiPoe.LoginState.IsConnecting) { " + loginCall + " return true; } " +
            "return false; } }";
    }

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
            if (!res.IsSuccessStatusCode)
            {
                LastError = $"HTTP {(int)res.StatusCode} ({res.ReasonPhrase})";
                _logger?.LogWarning("DPBMcpEval /mcp returned {Status}", LastError);
                return false;
            }

            string responseBody = await res.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(responseBody))
            {
                LastError = "Empty JSON-RPC response from DPBMcpEval /mcp.";
                _logger?.LogWarning("{Error}", LastError);
                return false;
            }

            using var doc = JsonDocument.Parse(responseBody);
            var root = doc.RootElement;

            if (root.TryGetProperty("error", out var errorProp) &&
                errorProp.ValueKind != JsonValueKind.Null &&
                errorProp.ValueKind != JsonValueKind.Undefined)
            {
                string errorMsg = errorProp.ValueKind == JsonValueKind.Object &&
                                  errorProp.TryGetProperty("message", out var msgProp) &&
                                  msgProp.ValueKind == JsonValueKind.String
                    ? msgProp.GetString() ?? errorProp.GetRawText()
                    : errorProp.GetRawText();

                LastError = $"JSON-RPC error: {errorMsg}";
                _logger?.LogWarning("DPBMcpEval JSON-RPC error: {Error}", LastError);
                return false;
            }

            if (root.TryGetProperty("result", out var resultProp) &&
                resultProp.ValueKind == JsonValueKind.Object)
            {
                var textParts = new List<string>();
                if (resultProp.TryGetProperty("content", out var contentProp) &&
                    contentProp.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in contentProp.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.Object &&
                            item.TryGetProperty("text", out var textProp) &&
                            textProp.ValueKind == JsonValueKind.String)
                        {
                            string? text = textProp.GetString();
                            if (!string.IsNullOrEmpty(text))
                            {
                                textParts.Add(text);
                            }
                        }
                    }
                }

                string combinedText = string.Join("\n", textParts);
                bool isError = resultProp.TryGetProperty("isError", out var isErrorProp) &&
                               isErrorProp.ValueKind == JsonValueKind.True;
                bool hasFailureText = !string.IsNullOrEmpty(combinedText) &&
                                      (combinedText.Contains("Execution failed:", StringComparison.OrdinalIgnoreCase) ||
                                       combinedText.Contains("Compilation failed:", StringComparison.OrdinalIgnoreCase));

                if (isError || hasFailureText)
                {
                    LastError = string.IsNullOrWhiteSpace(combinedText)
                        ? "DPBMcpEval tool call returned isError=true."
                        : combinedText;
                    _logger?.LogWarning("DPBMcpEval execute failed: {Error}", LastError);
                    return false;
                }
            }
            else if (responseBody.Contains("Execution failed:", StringComparison.OrdinalIgnoreCase) ||
                     responseBody.Contains("Compilation failed:", StringComparison.OrdinalIgnoreCase))
            {
                LastError = responseBody;
                _logger?.LogWarning("DPBMcpEval execute failed: {Error}", LastError);
                return false;
            }

            LastError = null;
            return true;
        }
        catch (JsonException ex)
        {
            LastError = $"Invalid JSON-RPC response from DPBMcpEval: {ex.Message}";
            _logger?.LogWarning(ex, "DPBMcpEval /mcp returned invalid JSON.");
            return false;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            _logger?.LogWarning(ex, "DPBMcpEval /mcp request failed.");
            return false;
        }
    }
}
