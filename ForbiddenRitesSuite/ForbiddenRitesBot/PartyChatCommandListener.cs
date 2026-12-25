using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using DreamPoeBot.Loki.Common;
using DreamPoeBot.Loki.Coroutine;
using DreamPoeBot.Loki.Game;
using log4net;

namespace ForbiddenRitesSuite.Bot
{
    public enum PartyChatCommandKind
    {
        None = 0,
        NextWaypoint,
        SkipWaypoint,
        PrevWaypoint,
        GoToWaypoint,
        Cancel,
        Status
    }

    public sealed class PartyChatCommand
    {
        public PartyChatCommandKind Kind { get; set; } = PartyChatCommandKind.None;
        public string Argument { get; set; } = string.Empty;
        public string SenderName { get; set; } = string.Empty;
        public string RawMessage { get; set; } = string.Empty;
        public LokiPoe.InGameState.ChatPanel.MessageType Channel { get; set; } = LokiPoe.InGameState.ChatPanel.MessageType.Party;
        public DateTime ReceivedAtUtc { get; set; } = DateTime.UtcNow;
    }

    /// <summary>
    /// Polls PoE2 Party and Whisper chat independently of TradeSellerMode for
    /// authorized WaypointTaxi commands from the configured PartyLeaderCharacterName.
    /// </summary>
    public static class PartyChatCommandListener
    {
        private static readonly ILog Log = Logger.GetLoggerInstanceForType();
        private static readonly object SyncLock = new object();
        private static readonly HashSet<ulong> SeenMessageHashes = new HashSet<ulong>();
        private static readonly Queue<PartyChatCommand> PendingCommands = new Queue<PartyChatCommand>();
        private static readonly Random Rng = new Random();
        private static int _nextIndexToRead = -1;

        public static int PendingCount
        {
            get
            {
                lock (SyncLock)
                    return PendingCommands.Count;
            }
        }

        public static void Reset()
        {
            lock (SyncLock)
            {
                SeenMessageHashes.Clear();
                PendingCommands.Clear();
                _nextIndexToRead = -1;
                try
                {
                    var messages = LokiPoe.IsInGame ? LokiPoe.InGameState.ChatPanel.Messages : null;
                    if (messages != null)
                    {
                        foreach (var m in messages)
                        {
                            if (m != null)
                                SeenMessageHashes.Add(m.MessageHash);
                        }
                        _nextIndexToRead = messages.Count;
                    }
                }
                catch
                {
                    _nextIndexToRead = -1;
                }
            }
        }

        public static bool TryDequeue(out PartyChatCommand command)
        {
            lock (SyncLock)
            {
                if (PendingCommands.Count > 0)
                {
                    command = PendingCommands.Dequeue();
                    return true;
                }
            }
            command = null;
            return false;
        }

        public static bool IsAcceptedChannel(LokiPoe.InGameState.ChatPanel.MessageType messageType)
        {
            return messageType == LokiPoe.InGameState.ChatPanel.MessageType.Party ||
                   messageType == LokiPoe.InGameState.ChatPanel.MessageType.Whisper;
        }

        public static bool IsAuthorizedLeaderSender(string remoteName, string myName, string configuredLeaderName)
        {
            string leader = configuredLeaderName?.Trim() ?? string.Empty;
            string sender = remoteName?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(leader) || string.IsNullOrEmpty(sender))
                return false;

            if (!string.IsNullOrEmpty(myName) &&
                string.Equals(sender, myName.Trim(), StringComparison.OrdinalIgnoreCase))
                return false;

            return string.Equals(sender, leader, StringComparison.OrdinalIgnoreCase);
        }

        public static bool TryParseCommand(string messageText, out PartyChatCommandKind kind, out string argument)
        {
            kind = PartyChatCommandKind.None;
            argument = string.Empty;

            if (string.IsNullOrWhiteSpace(messageText))
                return false;

            string trimmed = messageText.Trim();
            if (trimmed.StartsWith("@To ", StringComparison.OrdinalIgnoreCase))
                return false;

            // Strip optional incoming whisper/party prefix like "@From LeaderName: wp cemetery"
            if (trimmed.StartsWith("@From ", StringComparison.OrdinalIgnoreCase))
            {
                int colonIdx = trimmed.IndexOf(':');
                if (colonIdx >= 0 && colonIdx + 1 < trimmed.Length)
                    trimmed = trimmed.Substring(colonIdx + 1).Trim();
            }

            // Strip leading % and optional PoE2 party sender prefix like "%ExcelSquire: wp status"
            if (trimmed.StartsWith("%", StringComparison.Ordinal))
            {
                trimmed = trimmed.Substring(1).Trim();
                int colonIdx = trimmed.IndexOf(':');
                int firstSpaceIdx = trimmed.IndexOf(' ');
                if (colonIdx > 0 && colonIdx + 1 < trimmed.Length && (firstSpaceIdx < 0 || colonIdx < firstSpaceIdx))
                    trimmed = trimmed.Substring(colonIdx + 1).Trim();
            }

            if (string.IsNullOrWhiteSpace(trimmed))
                return false;

            string lower = trimmed.ToLowerInvariant();
            if (lower == "next wp" || lower == "wp next")
            {
                kind = PartyChatCommandKind.NextWaypoint;
                return true;
            }
            if (lower == "skip wp" || lower == "wp skip")
            {
                kind = PartyChatCommandKind.SkipWaypoint;
                return true;
            }
            if (lower == "prev wp" || lower == "wp prev" || lower == "previous wp")
            {
                kind = PartyChatCommandKind.PrevWaypoint;
                return true;
            }
            if (lower == "wp cancel" || lower == "wp follow" || lower == "come")
            {
                kind = PartyChatCommandKind.Cancel;
                return true;
            }
            if (lower == "wp status" || lower == "status wp")
            {
                kind = PartyChatCommandKind.Status;
                return true;
            }
            if (lower.StartsWith("wp ", StringComparison.Ordinal))
            {
                string arg = trimmed.Substring(3).Trim();
                if (!string.IsNullOrWhiteSpace(arg))
                {
                    kind = PartyChatCommandKind.GoToWaypoint;
                    argument = arg;
                    return true;
                }
            }

            return false;
        }

        public static bool TryAcceptMessage(
            LokiPoe.InGameState.ChatPanel.MessageType channel,
            string remoteName,
            string messageBody,
            string myName,
            string configuredLeaderName,
            out PartyChatCommand command)
        {
            command = null;
            if (!IsAcceptedChannel(channel))
                return false;

            if (!IsAuthorizedLeaderSender(remoteName, myName, configuredLeaderName))
                return false;

            if (!TryParseCommand(messageBody, out var kind, out var arg))
                return false;

            command = new PartyChatCommand
            {
                Kind = kind,
                Argument = arg,
                SenderName = remoteName.Trim(),
                RawMessage = messageBody.Trim(),
                Channel = channel,
                ReceivedAtUtc = DateTime.UtcNow
            };
            return true;
        }

        public static void PollCommands()
        {
            if (!LokiPoe.IsInGame || LokiPoe.Me == null)
                return;

            var settings = ForbiddenRitesSettings.Instance;
            if (!settings.EnableWaypointTaxi)
                return;

            string leaderName = settings.PartyLeaderCharacterName?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(leaderName))
                return;

            List<LokiPoe.InGameState.ChatPanel.ChatEntry> messages;
            try
            {
                messages = LokiPoe.InGameState.ChatPanel.Messages;
            }
            catch
            {
                return;
            }

            if (messages == null)
                return;

            string myName = string.Empty;
            try { myName = LokiPoe.Me.Name ?? string.Empty; } catch { }

            lock (SyncLock)
            {
                if (_nextIndexToRead < 0)
                {
                    foreach (var existing in messages)
                    {
                        if (existing != null)
                            SeenMessageHashes.Add(existing.MessageHash);
                    }
                    _nextIndexToRead = messages.Count;
                    return;
                }

                int startIndex = _nextIndexToRead;
                if (startIndex > messages.Count)
                {
                    startIndex = 0;
                }
                else if (startIndex == messages.Count && messages.Count > 0)
                {
                    var tail = messages[messages.Count - 1];
                    if (tail != null && !SeenMessageHashes.Contains(tail.MessageHash))
                        startIndex = 0;
                }

                for (int i = startIndex; i < messages.Count; i++)
                {
                    var msg = messages[i];
                    if (msg == null)
                        continue;

                    if (!SeenMessageHashes.Add(msg.MessageHash))
                        continue;

                    string remoteName = msg.RemoteName ?? string.Empty;
                    string body = msg.Message ?? string.Empty;
                    if (!TryAcceptMessage(msg.MessageType, remoteName, body, myName, leaderName, out var cmd))
                        continue;

                    PendingCommands.Enqueue(cmd);
                    Log.InfoFormat("[PartyChatCommandListener] Accepted {0} command '{1}' (arg='{2}') from '{3}' via {4}.",
                        cmd.Kind, cmd.RawMessage, cmd.Argument, cmd.SenderName, cmd.Channel);
                }

                _nextIndexToRead = messages.Count;
            }
        }

        public static async Task<bool> SendPartyReplyAsync(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return false;

            if (!LokiPoe.IsInGame || LokiPoe.Me == null || !LokiPoe.ProcessHookManager.IsEnabled)
                return false;

            string line = message.Trim();
            if (!line.StartsWith("%", StringComparison.Ordinal))
                line = "%" + line;

            await Coroutine.Sleep(Rng.Next(150, 320));
            return await SendChatLineWithRetryAsync(line);
        }

        private static async Task<bool> SendChatLineWithRetryAsync(string line)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (!LokiPoe.IsInGame || LokiPoe.Me == null || !LokiPoe.ProcessHookManager.IsEnabled)
                    return false;

                var res = LokiPoe.InGameState.ChatPanel.Chat(line, true, true);
                if (res == LokiPoe.InGameState.ChatResult.None)
                    return true;

                Log.WarnFormat("[PartyChatCommandListener] ChatPanel.Chat('{0}') returned {1} (attempt {2}).",
                    line, res, attempt + 1);

                if (res == LokiPoe.InGameState.ChatResult.UiNotOpen ||
                    res == LokiPoe.InGameState.ChatResult.BlockingWindowPresent)
                {
                    await UiEscapeGuard.SafeCloseUiAsync(
                        () => LokiPoe.InGameState.NpcDialogUi.IsOpened ||
                              LokiPoe.InGameState.RewardUi.IsOpened ||
                              LokiPoe.InGameState.AtlasUi.IsOpened,
                        200, 1, "PartyChatCommandListener.ChatRetry");

                    if (!LokiPoe.InGameState.ChatPanel.IsOpened)
                    {
                        LokiPoe.InGameState.ChatPanel.ToggleChat(true);
                        await Coroutine.Sleep(Rng.Next(180, 320));
                    }
                }
                else
                {
                    await Coroutine.Sleep(Rng.Next(200, 400));
                }
            }

            return false;
        }
    }
}
