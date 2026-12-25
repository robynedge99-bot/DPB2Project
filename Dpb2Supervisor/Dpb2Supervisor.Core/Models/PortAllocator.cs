namespace Dpb2Supervisor.Core.Models;

/// <summary>
/// Deterministic non-overlapping port allocator matching the unified orchestrator blueprint.
/// Reserves :5150 (Dpb2Supervisor), :7315 (PoB Redux MCP), and :17890 (MarketApp LocalTradeProxyServer).
/// </summary>
public sealed class PortAllocator
{
    public const int DefaultMcpEvalStartPort = 5100;
    public const int DefaultLeaderMarketBridgePort = 17889;
    public const int DefaultTradeMuleMarketBridgePort = 17892;
    public const int DefaultMarketBridgeStartPort = 17891;

    private readonly HashSet<int> _reserved;

    public PortAllocator(IEnumerable<int>? reservedPorts = null)
    {
        _reserved = reservedPorts is null
            ? new HashSet<int> { 5150, 7315, 17890 }
            : new HashSet<int>(reservedPorts);
    }

    public (int McpEvalPort, int MarketBridgePort) AllocateForSlot(
        SlotRole role,
        IEnumerable<int> currentlyUsedPorts)
    {
        var used = new HashSet<int>(_reserved);
        if (currentlyUsedPorts is not null)
        {
            foreach (int p in currentlyUsedPorts)
            {
                if (p > 0)
                {
                    used.Add(p);
                }
            }
        }

        int mcpPort = FindNextAvailable(DefaultMcpEvalStartPort, used);
        used.Add(mcpPort);

        int marketBridgePort;
        if (role == SlotRole.Leader && !used.Contains(DefaultLeaderMarketBridgePort))
        {
            marketBridgePort = DefaultLeaderMarketBridgePort;
        }
        else if (role == SlotRole.TradeMule && !used.Contains(DefaultTradeMuleMarketBridgePort))
        {
            marketBridgePort = DefaultTradeMuleMarketBridgePort;
        }
        else
        {
            // Keep 17892 reserved for TradeMule so follower allocation matches the blueprint port map.
            var bridgeUsed = new HashSet<int>(used);
            if (role != SlotRole.TradeMule)
            {
                bridgeUsed.Add(DefaultTradeMuleMarketBridgePort);
            }
            marketBridgePort = FindNextAvailable(DefaultMarketBridgeStartPort, bridgeUsed);
        }

        return (mcpPort, marketBridgePort);
    }

    private static int FindNextAvailable(int startPort, HashSet<int> used)
    {
        for (int port = startPort; port <= 65535; port++)
        {
            if (!used.Contains(port))
            {
                return port;
            }
        }

        throw new InvalidOperationException($"No available TCP ports starting at {startPort}.");
    }
}
