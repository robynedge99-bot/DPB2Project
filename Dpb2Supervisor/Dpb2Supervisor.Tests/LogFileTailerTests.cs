using System;
using System.IO;
using Dpb2Supervisor.Core.Logging;
using Xunit;

namespace Dpb2Supervisor.Tests;

public class LogFileTailerTests : IDisposable
{
    private readonly string _tempDir;

    public LogFileTailerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "dpb2_tailer_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void ReadNewLines_FollowsLogRotationToNewerFile()
    {
        var oldLog = Path.Combine(_tempDir, "dpb_01.txt");
        File.WriteAllText(oldLog, "old line 1\r\n");
        File.SetLastWriteTimeUtc(oldLog, DateTime.UtcNow.AddMinutes(-5));

        var tailer = new LogFileTailer(_tempDir, startAtEndOfExisting: true);
        Assert.Empty(tailer.ReadNewLines());

        File.AppendAllText(oldLog, "old line 2\r\n");
        var lines1 = tailer.ReadNewLines();
        Assert.Single(lines1);
        Assert.Equal("old line 2", lines1[0]);

        var newLog = Path.Combine(_tempDir, "dpb_02.txt");
        File.WriteAllText(newLog, "new file line 1\r\n");
        File.SetLastWriteTimeUtc(newLog, DateTime.UtcNow);

        var lines2 = tailer.ReadNewLines();
        Assert.Single(lines2);
        Assert.Equal("new file line 1", lines2[0]);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, true); } catch { }
    }
}
