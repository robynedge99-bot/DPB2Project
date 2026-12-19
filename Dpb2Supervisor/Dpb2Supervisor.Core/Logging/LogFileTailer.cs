using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Dpb2Supervisor.Core.Logging;

/// <summary>
/// Tails the active DPB2 log file and seamlessly switches when a newer log file is created on restart.
/// </summary>
public sealed class LogFileTailer
{
    private readonly string _logsDirectory;
    private readonly bool _startAtEndOfExisting;
    private readonly string _searchPattern;
    private string? _currentFilePath;
    private long _byteOffset;
    private bool _initialized;

    public string? CurrentFilePath => _currentFilePath;

    public LogFileTailer(string logsDirectory, bool startAtEndOfExisting = true, string searchPattern = "*.txt")
    {
        _logsDirectory = logsDirectory ?? throw new ArgumentNullException(nameof(logsDirectory));
        _startAtEndOfExisting = startAtEndOfExisting;
        _searchPattern = string.IsNullOrWhiteSpace(searchPattern) ? "*.txt" : searchPattern;
    }

    public IReadOnlyList<string> ReadNewLines()
    {
        if (!Directory.Exists(_logsDirectory))
        {
            return Array.Empty<string>();
        }

        var newestFile = Directory.GetFiles(_logsDirectory, _searchPattern)
            .Select(path => new FileInfo(path))
            .OrderByDescending(info => info.LastWriteTimeUtc)
            .FirstOrDefault();

        if (newestFile == null)
        {
            return Array.Empty<string>();
        }

        if (!string.Equals(_currentFilePath, newestFile.FullName, StringComparison.OrdinalIgnoreCase))
        {
            _currentFilePath = newestFile.FullName;
            _byteOffset = (!_initialized && _startAtEndOfExisting) ? newestFile.Length : 0;
        }

        _initialized = true;

        var results = new List<string>();
        try
        {
            using var stream = new FileStream(
                _currentFilePath!,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite);

            if (stream.Length < _byteOffset)
            {
                _byteOffset = 0;
            }

            if (stream.Length == _byteOffset)
            {
                return results;
            }

            long bytesAvailable = stream.Length - _byteOffset;
            stream.Seek(_byteOffset, SeekOrigin.Begin);
            byte[] buffer = new byte[bytesAvailable];
            int totalRead = 0;
            while (totalRead < buffer.Length)
            {
                int read = stream.Read(buffer, totalRead, buffer.Length - totalRead);
                if (read <= 0) break;
                totalRead += read;
            }

            // Only advance offset past complete '\n'-terminated lines so partially flushed lines aren't torn.
            int lastNewline = Array.LastIndexOf(buffer, (byte)'\n', totalRead - 1);
            if (lastNewline < 0)
            {
                return results;
            }

            string chunk = System.Text.Encoding.UTF8.GetString(buffer, 0, lastNewline + 1);
            foreach (var rawLine in chunk.Split('\n'))
            {
                string line = rawLine.TrimEnd('\r');
                if (!string.IsNullOrWhiteSpace(line))
                {
                    results.Add(line);
                }
            }

            _byteOffset += lastNewline + 1;
        }
        catch (IOException)
        {
            // Transient file lock while DPB2 writes; retry on next poll.
        }

        return results;
    }
}
