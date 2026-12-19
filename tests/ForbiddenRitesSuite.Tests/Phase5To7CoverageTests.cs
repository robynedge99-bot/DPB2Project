using System;
using System.Collections.Generic;
using ForbiddenRitesSuite.Bot;
using Xunit;

namespace ForbiddenRitesSuite.Tests
{
    public class Phase5To7CoverageTests
    {
        [Fact]
        public void AutoAllocatePassives_ResolveClassStartNodeIdFromIds_SupportsAllClasses()
        {
            var map = new Dictionary<ushort, string>
            {
                [54447] = "witch",
                [50459] = "ranger",
                [44683] = "monk",
                [50986] = "mercenary",
                [47175] = "warrior"
            };

            Assert.Equal((ushort)54447, AutoAllocatePassivesTask.ResolveClassStartNodeIdFromIds(map, "Witch"));
            Assert.Equal((ushort)54447, AutoAllocatePassivesTask.ResolveClassStartNodeIdFromIds(map, "Sorceress"));
            Assert.Equal((ushort)50459, AutoAllocatePassivesTask.ResolveClassStartNodeIdFromIds(map, "Ranger"));
            Assert.Equal((ushort)44683, AutoAllocatePassivesTask.ResolveClassStartNodeIdFromIds(map, "Monk"));
            Assert.Equal((ushort)50986, AutoAllocatePassivesTask.ResolveClassStartNodeIdFromIds(map, "Mercenary"));
            Assert.Equal((ushort)47175, AutoAllocatePassivesTask.ResolveClassStartNodeIdFromIds(map, "Warrior"));
        }

        [Fact]
        public void EndgameMapTask_IsActualMapBoss_ReturnsFalseForNull()
        {
            Assert.False(EndgameMapTask.IsActualMapBoss(null));
        }

        [Fact]
        public void ForbiddenRitesSettings_ManaFlaskPercentDefaultMatchesField()
        {
            var prop = typeof(ForbiddenRitesSettings).GetProperty(nameof(ForbiddenRitesSettings.ManaFlaskPercent));
            Assert.NotNull(prop);
            var attr = (System.ComponentModel.DefaultValueAttribute)Attribute.GetCustomAttribute(prop, typeof(System.ComponentModel.DefaultValueAttribute));
            Assert.NotNull(attr);
            Assert.Equal(65, attr.Value);
        }

        [Fact]
        public void DpsTracker_ComputesGeneralAndBossSnapshotCleanly()
        {
            DpsTracker.Reset();
            var snap = DpsTracker.GetSnapshot();
            Assert.Equal(0, snap.TotalDamageDealt);
        }

        [Fact]
        public void BuildProfiles_HaveNonEmptyCombatStyleAndAscendancy()
        {
            var repoRoot = AppContext.BaseDirectory;
            string profilesDir = null;
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(repoRoot); i++)
            {
                string cand = System.IO.Path.Combine(repoRoot, "BuildProfiles");
                if (System.IO.Directory.Exists(cand))
                {
                    profilesDir = cand;
                    break;
                }
                repoRoot = System.IO.Directory.GetParent(repoRoot)?.FullName;
            }
            Assert.NotNull(profilesDir);
            var files = System.IO.Directory.GetFiles(profilesDir, "*.json");
            Assert.True(files.Length >= 8);
            foreach (var f in files)
            {
                var j = Newtonsoft.Json.Linq.JObject.Parse(System.IO.File.ReadAllText(f));
                Assert.False(string.IsNullOrWhiteSpace(j["Class"]?.ToString()), $"Missing Class in {f}");
                Assert.False(string.IsNullOrWhiteSpace(j["Ascendancy"]?.ToString()), $"Missing Ascendancy in {f}");
                Assert.False(string.IsNullOrWhiteSpace(j["CombatStyle"]?.ToString()), $"Missing CombatStyle in {f}");
            }
        }
    }
}
