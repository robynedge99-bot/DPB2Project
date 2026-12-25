using System.Runtime.Versioning;
using Dpb2Supervisor.App.Services;

namespace Dpb2Supervisor.Tests;

public sealed class SlotCredentialStoreTests
{
    [Fact]
    [SupportedOSPlatform("windows")]
    public void SaveLoadDelete_EncryptsWithDpapiAndNeverStoresPlaintext()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"dpb2-cred-test-{Guid.NewGuid():N}");
        try
        {
            var store = new SlotCredentialStore(tempDir);
            Assert.False(store.HasPassword("slot-1"));
            Assert.Null(store.TryLoadPassword("slot-1"));

            const string secret = "SuperSecret-TestPass!123";
            store.SavePassword("slot-1", secret);

            Assert.True(store.HasPassword("slot-1"));
            byte[] rawBytes = File.ReadAllBytes(Path.Combine(tempDir, "slot-1.bin"));
            string rawText = System.Text.Encoding.UTF8.GetString(rawBytes);
            Assert.DoesNotContain(secret, rawText, StringComparison.Ordinal);
            Assert.Equal(secret, store.TryLoadPassword("slot-1"));

            Assert.True(store.DeletePassword("slot-1"));
            Assert.False(store.HasPassword("slot-1"));
            Assert.Null(store.TryLoadPassword("slot-1"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void BuildMenuRecoveryScript_EscapesCredentialsAndTargetsExactCharacter()
    {
        string script = HttpMcpEvalClient.BuildMenuRecoveryScript("user@example.com", "p\"a\\ss", "ExcelSquire");

        Assert.Contains("LokiPoe.LoginState.Login(\"user@example.com\", \"p\\\"a\\\\ss\");", script);
        Assert.Contains("string.Equals(c.Name, \"ExcelSquire\", System.StringComparison.OrdinalIgnoreCase)", script);
    }

    [Fact]
    public void BuildMenuRecoveryScript_FallsBackToCachedLoginWhenPasswordMissing()
    {
        string script = HttpMcpEvalClient.BuildMenuRecoveryScript("user@example.com", null, null);

        Assert.Contains("LokiPoe.LoginState.Login(false);", script);
        Assert.Contains("Characters.FirstOrDefault();", script);
    }
}
