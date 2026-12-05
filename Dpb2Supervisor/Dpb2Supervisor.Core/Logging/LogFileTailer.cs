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
    private string? _currentFilePath;
    private long _byteOffset;
    private bool _initialized;

    public string? CurrentFilePath => _currentFilePath;

    public LogFileTailer(string logsDirectory, bool startAtEndOfExisting = true)
    {
        _logsDirectory = logsDirectory ?? throw new ArgumentNullException(nameof(logsDirectory));
        _startAtEndOfExisting = startAtEndOfExisting;
    }

    public IReadOnlyList<string> ReadNewLines()
    {
        if (!Directory.Exists(_logsDirectory))
        {
            return Array.Empty<string>();
        }

        var newestFile = Directory.GetFiles(_logsDirectory, "*.txt")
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

            stream.Seek(_byteOffset, SeekOrigin.Begin);
            using var reader = new StreamReader(stream);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    results.Add(line);
                }
            }

            _byteOffset = stream.Position;
        }
        catch (IOException)
        {
            // Transient file lock while DPB2 writes; retry on next poll.
        }

        return results;
    }
}
