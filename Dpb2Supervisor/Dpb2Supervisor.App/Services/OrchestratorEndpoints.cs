using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Dpb2Supervisor.Core.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Dpb2Supervisor.App.Services;

/// <summary>
/// Maps REST v2 CRUD endpoints (<c>/api/v2/*</c>) and native MCP JSON-RPC (<c>POST /mcp</c>)
/// protected by loopback origin validation and Bearer token auth for mutations.
/// </summary>
public static class OrchestratorEndpoints
{
    private const int MaxMcpSessions = 64;
    private static readonly ConcurrentDictionary<string, DateTimeOffset> McpSessions = new(StringComparer.Ordinal);

    public static void MapOrchestratorV2Endpoints(this WebApplication app)
    {
        app.MapGet("/api/v2/auth/local-token", (HttpRequest req, ApiTokenManager tokens) =>
        {
            var remoteIp = req.HttpContext.Connection.RemoteIpAddress;
            if (remoteIp is not null && !System.Net.IPAddress.IsLoopback(remoteIp))
                return Results.Json(new { error = "Loopback only." }, statusCode: StatusCodes.Status403Forbidden);

            if (req.Headers.TryGetValue("Origin", out var originVals))
            {
                string origin = originVals.FirstOrDefault() ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(origin) &&
                    (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
                     !(uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                       uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                       uri.Host.Equals("::1", StringComparison.OrdinalIgnoreCase) ||
                       uri.Host.Equals("[::1]", StringComparison.OrdinalIgnoreCase))))
                {
                    return Results.Json(new { error = "Forbidden origin." }, statusCode: StatusCodes.Status403Forbidden);
                }
            }

            return Results.Ok(new { token = tokens.GetTokenForLoopbackUi() });
        });

        app.MapGet("/api/v2/slots", (OrchestratorService orch) => Results.Ok(orch.ListSlots()));
        app.MapGet("/api/v2/metrics/host", (HostMetricsService metrics) => Results.Ok(metrics.Capture()));

        app.MapGet("/api/v2/slots/{id}/status", async (string id, OrchestratorService orch, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await orch.GetSlotStatusAsync(id, ct).ConfigureAwait(false));
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        });

        app.MapPost("/api/v2/slots", (HttpRequest req, SlotConfig body, ApiTokenManager tokens, OrchestratorService orch) =>
        {
            var deny = RequireAuthorizedMutation(req, tokens);
            if (deny is not null) return deny;
            try
            {
                var created = orch.CreateSlot(body);
                return Results.Created($"/api/v2/slots/{created.SlotId}/status", created);
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPut("/api/v2/slots/{id}", (HttpRequest req, string id, SlotConfigUpdateRequest body, ApiTokenManager tokens, OrchestratorService orch) =>
        {
            var deny = RequireAuthorizedMutation(req, tokens);
            if (deny is not null) return deny;
            try
            {
                var updated = orch.UpdateSlot(id, body);
                return Results.Ok(updated);
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapGet("/api/v2/slots/{id}/credentials/status", (string id, SlotCredentialStore creds, OrchestratorService orch) =>
        {
            if (orch.GetSlot(id) is null)
                return Results.NotFound(new { error = $"Slot '{id}' not found." });
            return Results.Ok(new { slotId = id, hasSavedPassword = creds.HasPassword(id) });
        });

        app.MapPost("/api/v2/slots/{id}/credentials", (HttpRequest req, string id, SlotCredentialRequest body, ApiTokenManager tokens, SlotCredentialStore creds, OrchestratorService orch) =>
        {
            var deny = RequireAuthorizedMutation(req, tokens);
            if (deny is not null) return deny;
            if (orch.GetSlot(id) is null)
                return Results.NotFound(new { error = $"Slot '{id}' not found." });
            try
            {
                creds.SavePassword(id, body.Password);
                return Results.Ok(new { slotId = id, hasSavedPassword = true, message = "Password encrypted and saved via Windows DPAPI." });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapDelete("/api/v2/slots/{id}/credentials", (HttpRequest req, string id, ApiTokenManager tokens, SlotCredentialStore creds, OrchestratorService orch) =>
        {
            var deny = RequireAuthorizedMutation(req, tokens);
            if (deny is not null) return deny;
            if (orch.GetSlot(id) is null)
                return Results.NotFound(new { error = $"Slot '{id}' not found." });
            creds.DeletePassword(id);
            return Results.Ok(new { slotId = id, hasSavedPassword = false, message = "Saved password cleared." });
        });

        app.MapPost("/api/v2/slots/{id}/clone", (HttpRequest req, string id, CloneSlotRequest body, ApiTokenManager tokens, OrchestratorService orch) =>
        {
            var deny = RequireAuthorizedMutation(req, tokens);
            if (deny is not null) return deny;
            try
            {
                var cloned = orch.CloneSlot(id, body.NewSlotId, body.DisplayName);
                return Results.Created($"/api/v2/slots/{cloned.SlotId}/status", cloned);
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapDelete("/api/v2/slots/{id}", async (HttpRequest req, string id, ApiTokenManager tokens, OrchestratorService orch, CancellationToken ct) =>
        {
            var deny = RequireAuthorizedMutation(req, tokens);
            if (deny is not null) return deny;
            bool deleted = await orch.DeleteSlotAsync(id, ct).ConfigureAwait(false);
            return deleted ? Results.Ok(new { deleted = id }) : Results.NotFound(new { error = $"Slot '{id}' not found." });
        });

        app.MapPost("/api/v2/slots/{id}/poe2/{action}", async (HttpRequest req, string id, string action, ApiTokenManager tokens, OrchestratorService orch, CancellationToken ct) =>
        {
            var deny = RequireAuthorizedMutation(req, tokens);
            if (deny is not null) return deny;
            try
            {
                var ctx = orch.GetOrCreateContext(id);
                if (string.Equals(action, "start", StringComparison.OrdinalIgnoreCase))
                {
                    var handle = await ctx.LaunchPoe2Async(ct).ConfigureAwait(false);
                    return Results.Ok(new { slotId = id, action, pid = handle.ProcessId });
                }
                if (string.Equals(action, "stop", StringComparison.OrdinalIgnoreCase))
                {
                    await ctx.StopPoe2Async(5000, ct).ConfigureAwait(false);
                    return Results.Ok(new { slotId = id, action });
                }
                return Results.BadRequest(new { error = $"Unknown poe2 action '{action}'." });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                return Results.Json(new { error = ex.Message }, statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        app.MapPost("/api/v2/slots/{id}/dpb/{action}", async (HttpRequest req, string id, string action, bool? codeChanged, ApiTokenManager tokens, OrchestratorService orch, CancellationToken ct) =>
        {
            var deny = RequireAuthorizedMutation(req, tokens);
            if (deny is not null) return deny;
            try
            {
                var ctx = orch.GetOrCreateContext(id);
                if (string.Equals(action, "start", StringComparison.OrdinalIgnoreCase))
                {
                    var handle = await ctx.LaunchDpb2Async(ct).ConfigureAwait(false);
                    return Results.Ok(new { slotId = id, action, pid = handle.ProcessId });
                }
                if (string.Equals(action, "stop", StringComparison.OrdinalIgnoreCase))
                {
                    await ctx.StopDpb2Async(5000, ct).ConfigureAwait(false);
                    return Results.Ok(new { slotId = id, action });
                }
                if (string.Equals(action, "hot-reload", StringComparison.OrdinalIgnoreCase))
                {
                    var result = await orch.HotReloadDpb2Async(id, codeChanged ?? true, ct).ConfigureAwait(false);
                    return Results.Ok(result);
                }
                return Results.BadRequest(new { error = $"Unknown dpb action '{action}'." });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                return Results.Json(new { error = ex.Message }, statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        app.MapPost("/api/v2/slots/{id}/bot/{action}", async (HttpRequest req, string id, string action, ApiTokenManager tokens, SlotCredentialStore creds, OrchestratorService orch, CancellationToken ct) =>
        {
            var deny = RequireAuthorizedMutation(req, tokens);
            if (deny is not null) return deny;
            try
            {
                var ctx = orch.GetOrCreateContext(id);
                if (string.Equals(action, "start", StringComparison.OrdinalIgnoreCase))
                    return Results.Ok(new { slotId = id, action, ok = await ctx.McpClient.StartBotAsync(ct).ConfigureAwait(false) });
                if (string.Equals(action, "stop", StringComparison.OrdinalIgnoreCase))
                    return Results.Ok(new { slotId = id, action, ok = await ctx.McpClient.StopBotAsync(ct).ConfigureAwait(false) });
                if (string.Equals(action, "login", StringComparison.OrdinalIgnoreCase))
                {
                    string? password = creds.TryLoadPassword(id);
                    bool ok = await ctx.McpClient.RecoverFromMenuAsync(
                        ctx.Config.AccountLabel,
                        password,
                        ctx.Config.CharacterName,
                        ct).ConfigureAwait(false);
                    return Results.Ok(new
                    {
                        slotId = id,
                        action,
                        ok,
                        usedSavedCredentials = !string.IsNullOrWhiteSpace(ctx.Config.AccountLabel) && !string.IsNullOrEmpty(password),
                        characterName = ctx.Config.CharacterName
                    });
                }
                return Results.BadRequest(new { error = $"Unknown bot action '{action}'." });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        });

        app.MapPost("/api/v2/team/provision", (HttpRequest req, TeamProvisionRequest body, ApiTokenManager tokens, OrchestratorService orch) =>
        {
            var deny = RequireAuthorizedMutation(req, tokens);
            if (deny is not null) return deny;
            var created = orch.ProvisionTeam(body.FollowerCount, body.IncludeTradeMule, body.DefaultPoe2ExePath);
            return Results.Ok(new { createdCount = created.Count, slots = created });
        });

        app.MapPost("/api/v2/team/sync", (HttpRequest req, TeamSyncRequest body, ApiTokenManager tokens, OrchestratorService orch) =>
        {
            var deny = RequireAuthorizedMutation(req, tokens);
            if (deny is not null) return deny;
            var report = orch.SyncArtifacts(body.SourcePluginsDir, body.SourceItemFiltersDir);
            return Results.Ok(report);
        });

        app.MapPost("/mcp", async (HttpRequest req, ApiTokenManager tokens, OrchestratorService orch, HostMetricsService metrics, CancellationToken ct) =>
        {
            var deny = RequireAuthorizedMutation(req, tokens);
            if (deny is not null) return deny;

            TrackBoundedSession(req);

            using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: ct).ConfigureAwait(false);
            var root = doc.RootElement;
            object? id = root.TryGetProperty("id", out var idProp) ? idProp.Clone() : null;
            string method = root.TryGetProperty("method", out var mProp) ? mProp.GetString() ?? string.Empty : string.Empty;

            if (string.Equals(method, "initialize", StringComparison.Ordinal))
            {
                return Results.Ok(new
                {
                    jsonrpc = "2.0",
                    id,
                    result = new
                    {
                        protocolVersion = "2024-11-05",
                        capabilities = new { tools = new { } },
                        serverInfo = new { name = "dpb2-orchestrator", version = "2.0.0" }
                    }
                });
            }

            if (string.Equals(method, "tools/list", StringComparison.Ordinal))
            {
                return Results.Ok(new
                {
                    jsonrpc = "2.0",
                    id,
                    result = new
                    {
                        tools = new object[]
                        {
                            new { name = "slots_list", description = "List all configured orchestrator slots." },
                            new { name = "get_host_metrics", description = "Capture host RAM and Commit metrics." },
                            new { name = "get_team_status", description = "Get runtime status for all configured slots." },
                            new { name = "slot_dpb_hot_reload", description = "Zero-restart DPB2 hot-reload for a slot." },
                            new { name = "team_provision", description = "Provision a 6+1 team with non-overlapping ports." }
                        }
                    }
                });
            }

            if (string.Equals(method, "tools/call", StringComparison.Ordinal) &&
                root.TryGetProperty("params", out var pProp))
            {
                string toolName = pProp.TryGetProperty("name", out var nProp) ? nProp.GetString() ?? string.Empty : string.Empty;
                var args = pProp.TryGetProperty("arguments", out var aProp) ? aProp : default;
                object toolResult = await DispatchMcpToolAsync(toolName, args, orch, metrics, ct).ConfigureAwait(false);
                return Results.Ok(new
                {
                    jsonrpc = "2.0",
                    id,
                    result = new
                    {
                        content = new[] { new { type = "text", text = JsonSerializer.Serialize(toolResult) } }
                    }
                });
            }

            return Results.Ok(new
            {
                jsonrpc = "2.0",
                id,
                error = new { code = -32601, message = $"Method '{method}' not found." }
            });
        });
    }

    private static async Task<object> DispatchMcpToolAsync(string name, JsonElement args, OrchestratorService orch, HostMetricsService metrics, CancellationToken ct)
    {
        return name switch
        {
            "slots_list" => orch.ListSlots(),
            "get_host_metrics" => metrics.Capture(),
            "get_team_status" => await Task.WhenAll(orch.ListSlots().Select(s => orch.GetSlotStatusAsync(s.SlotId, ct))).ConfigureAwait(false),
            "slot_dpb_hot_reload" => await orch.HotReloadDpb2Async(
                args.GetProperty("slotId").GetString() ?? string.Empty,
                !args.TryGetProperty("codeChanged", out var cc) || cc.GetBoolean(),
                ct).ConfigureAwait(false),
            "team_provision" => orch.ProvisionTeam(
                args.TryGetProperty("followerCount", out var fc) ? fc.GetInt32() : 5,
                !args.TryGetProperty("includeTradeMule", out var tm) || tm.GetBoolean()),
            _ => new { error = $"Unknown tool '{name}'." }
        };
    }

    private static void TrackBoundedSession(HttpRequest req)
    {
        if (McpSessions.Count >= MaxMcpSessions)
        {
            var oldest = McpSessions.OrderBy(kv => kv.Value).FirstOrDefault();
            if (!string.IsNullOrEmpty(oldest.Key))
                McpSessions.TryRemove(oldest.Key, out _);
        }

        string sessionId = req.Headers.TryGetValue("Mcp-Session-Id", out var sid) && !string.IsNullOrWhiteSpace(sid)
            ? sid.ToString()
            : Guid.NewGuid().ToString("N");
        McpSessions[sessionId] = DateTimeOffset.UtcNow;
    }

    private static IResult? RequireAuthorizedMutation(HttpRequest req, ApiTokenManager tokens)
    {
        if (req.Headers.TryGetValue("Origin", out var originVals))
        {
            string origin = originVals.FirstOrDefault() ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(origin) &&
                (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
                 !(uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                   uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                   uri.Host.Equals("::1", StringComparison.OrdinalIgnoreCase) ||
                   uri.Host.Equals("[::1]", StringComparison.OrdinalIgnoreCase))))
            {
                return Results.Json(new { error = "Forbidden origin." }, statusCode: StatusCodes.Status403Forbidden);
            }
        }

        string? authHeader = req.Headers.Authorization.FirstOrDefault();
        if (!tokens.ValidateAuthorizationHeader(authHeader))
        {
            return Results.Json(new { error = "Unauthorized. Provide Authorization: Bearer <api.token>." }, statusCode: StatusCodes.Status401Unauthorized);
        }

        return null;
    }
}

public sealed record CloneSlotRequest(string NewSlotId, string? DisplayName = null);
public sealed record SlotCredentialRequest(string Password);
public sealed record SlotConfigUpdateRequest(
    string? DisplayName = null,
    SlotRole? Role = null,
    int? BotOperatingMode = null,
    string? PartyLeaderCharacterName = null,
    string? AccountLabel = null,
    string? CharacterName = null,
    string? IniPreset = null,
    ulong? CpuAffinityMask = null,
    bool? EnableEcoQoS = null,
    long? JobMemoryLimitMiB = null,
    string? Poe2LaunchArguments = null,
    string? Dpb2CliArguments = null,
    string? ProxyUrl = null,
    int? PlayScheduleOffsetMinutes = null,
    int? McpEvalPort = null,
    int? MarketBridgePort = null);
public sealed record TeamProvisionRequest(int FollowerCount = 5, bool IncludeTradeMule = true, string? DefaultPoe2ExePath = null);
public sealed record TeamSyncRequest(string SourcePluginsDir, string? SourceItemFiltersDir = null);
