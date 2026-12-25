using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using DreamPoeBot.Common;
using ForbiddenRitesSuite.Bot;
using Xunit;
using BotImpl = ForbiddenRitesSuite.Bot.ForbiddenRitesBot;

namespace ForbiddenRitesSuite.Tests
{
    public class TownVendorAndGemTabTests
    {
        [Theory]
        [InlineData("Cedrus", true)]
        [InlineData("Elwynian", true)]
        [InlineData("Cedrus, Master Armoursmith", true)]
        [InlineData("Doryani", true)]
        [InlineData("Zolin", true)]
        [InlineData("Zelina", true)]
        [InlineData("Renly", true)]
        [InlineData("Una", true)]
        [InlineData("Finn", true)]
        [InlineData("Shambrin", true)]
        [InlineData("Zarka", true)]
        [InlineData("Servi", true)]
        [InlineData("Oswald", true)]
        [InlineData("Alva", true)]
        [InlineData("Rog", true)]
        [InlineData("Tujen", true)]
        [InlineData("Dannig", true)]
        [InlineData("Ange", true)]
        [InlineData("Innocence", false)]
        [InlineData("Varric", false)]
        [InlineData("The Hooded One", false)]
        [InlineData("Forgemaster's Bench", false)]
        [InlineData("Reforging Bench", false)]
        [InlineData("Salvage Bench", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsTownVendorNpcName_MatchesActs1To6VendorsAndExcludesNonVendors(string name, bool expected)
        {
            Assert.Equal(expected, TownVendorAndStashTask.IsTownVendorNpcName(name));
        }

        [Fact]
        public void PendingVendorDialogHandoff_SuppressesGoodbyeUntilClearedOrExpired()
        {
            TownVendorAndStashTask.ClearPendingVendorDialog();
            try
            {
                // Unknown/unlisted NPC with no pending vendor dialog is NOT suppressed
                Assert.False(TownVendorAndStashTask.ShouldSuppressNpcGoodbyeForVendorHandoff(
                    "Innocence", hasIdentifyTopic: false, needsVendorOverride: false, hasUnidentifiedOverride: false));

                // When TownVendorAndStashTask initiates interaction with Act 5 Cedrus, Goodbye must be suppressed
                TownVendorAndStashTask.SetPendingVendorDialog(28, "Cedrus");
                Assert.Equal(28, TownVendorAndStashTask.PendingVendorDialogNpcId);
                Assert.True(TownVendorAndStashTask.HasActivePendingVendorDialog());
                Assert.True(TownVendorAndStashTask.IsPendingVendorDialogForTitle("Cedrus"));
                Assert.True(TownVendorAndStashTask.ShouldSuppressNpcGoodbyeForVendorHandoff(
                    "Cedrus", hasIdentifyTopic: false, needsVendorOverride: false, hasUnidentifiedOverride: false));

                // Unrelated NPC title is NOT suppressed by Cedrus's pending vendor handoff
                Assert.False(TownVendorAndStashTask.IsPendingVendorDialogForTitle("The Hooded One"));
                Assert.False(TownVendorAndStashTask.ShouldSuppressNpcGoodbyeForVendorHandoff(
                    "The Hooded One", hasIdentifyTopic: false, needsVendorOverride: false, hasUnidentifiedOverride: false));

                // Clearing pending dialog immediately releases suppression
                TownVendorAndStashTask.ClearPendingVendorDialog();
                Assert.Equal(0, TownVendorAndStashTask.PendingVendorDialogNpcId);
                Assert.False(TownVendorAndStashTask.HasActivePendingVendorDialog());
                Assert.False(TownVendorAndStashTask.ShouldSuppressNpcGoodbyeForVendorHandoff(
                    "Cedrus", hasIdentifyTopic: false, needsVendorOverride: false, hasUnidentifiedOverride: false));

                // Act 5/6 recognized vendor with NeedsVendorVisit=true still suppresses Goodbye even without pending ID
                Assert.True(TownVendorAndStashTask.ShouldSuppressNpcGoodbyeForVendorHandoff(
                    "Elwynian", hasIdentifyTopic: false, needsVendorOverride: true, hasUnidentifiedOverride: false));

                // Identify topic + unidentified backpack items suppresses Goodbye on vendor (e.g. Doryani)
                Assert.True(TownVendorAndStashTask.ShouldSuppressNpcGoodbyeForVendorHandoff(
                    "Doryani", hasIdentifyTopic: true, needsVendorOverride: false, hasUnidentifiedOverride: true));
            }
            finally
            {
                TownVendorAndStashTask.ClearPendingVendorDialog();
            }
        }

        [Fact]
        public async Task PendingVendorDialogHandoff_ExpiresCleanlyAndClearsOnBotShutdown()
        {
            TownVendorAndStashTask.ClearPendingVendorDialog();
            try
            {
                TownVendorAndStashTask.SetPendingVendorDialog(16, "Elwynian");
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 15)
                {
                    await Task.Delay(5);
                }

                // Expired pending window auto-clears PendingVendorDialogNpcId and releases Goodbye guard
                Assert.False(TownVendorAndStashTask.ShouldSuppressNpcGoodbyeForVendorHandoff(
                    "Elwynian", hasIdentifyTopic: false, needsVendorOverride: false, hasUnidentifiedOverride: false, pendingTimeoutMs: 1));
                Assert.Equal(0, TownVendorAndStashTask.PendingVendorDialogNpcId);

                // Bot shutdown clears active pending vendor dialog state
                TownVendorAndStashTask.SetPendingVendorDialog(28, "Cedrus");
                Assert.Equal(28, TownVendorAndStashTask.PendingVendorDialogNpcId);

                var bot = new BotImpl();
                bot.ExecuteShutdownSequence(new BotImpl.BotShutdownHooks());
                Assert.Equal(0, TownVendorAndStashTask.PendingVendorDialogNpcId);
            }
            finally
            {
                TownVendorAndStashTask.ClearPendingVendorDialog();
            }
        }

        private static TownVendorAndStashTask.GemTabUiNode MakeGemRow(
            string levelText,
            params (bool Visible, bool Transparent, int X, int Y)[] slots)
        {
            var slotNodes = new List<TownVendorAndStashTask.GemTabUiNode>();
            foreach (var s in slots)
            {
                slotNodes.Add(new TownVendorAndStashTask.GemTabUiNode
                {
                    IsVisible = s.Visible,
                    IsItemTransparent = s.Transparent,
                    ClickLocation = new Vector2i(s.X, s.Y)
                });
            }

            return new TownVendorAndStashTask.GemTabUiNode
            {
                IsVisible = true,
                Children = new[]
                {
                    new TownVendorAndStashTask.GemTabUiNode
                    {
                        IsVisible = true,
                        Children = new[]
                        {
                            new TownVendorAndStashTask.GemTabUiNode { IsVisible = true, Text = levelText }
                        }
                    },
                    new TownVendorAndStashTask.GemTabUiNode
                    {
                        IsVisible = true,
                        Children = slotNodes
                    }
                }
            };
        }

        [Fact]
        public void ResolveGemTabTargetSlot_SupportsLegacy04610LayoutAndExactLevelMatching()
        {
            var grid = new TownVendorAndStashTask.GemTabUiNode
            {
                IsVisible = true,
                Children = new[]
                {
                    MakeGemRow("Level 3", (true, false, 110, 200)),
                    MakeGemRow("Level 13", (true, true, 210, 300), (true, false, 260, 300))
                }
            };

            // Legacy root[1][0][1] path
            var legacyRoot = new TownVendorAndStashTask.GemTabUiNode
            {
                IsVisible = true,
                Children = new[]
                {
                    new TownVendorAndStashTask.GemTabUiNode { IsVisible = true },
                    new TownVendorAndStashTask.GemTabUiNode
                    {
                        IsVisible = true,
                        Children = new[]
                        {
                            new TownVendorAndStashTask.GemTabUiNode
                            {
                                IsVisible = true,
                                Children = new[]
                                {
                                    new TownVendorAndStashTask.GemTabUiNode { IsVisible = true },
                                    grid
                                }
                            }
                        }
                    }
                }
            };

            var slot = TownVendorAndStashTask.ResolveGemTabTargetSlot(
                new[] { legacyRoot }, targetUncutLevel: 13, out Vector2i pos, out bool foundGrid);

            Assert.True(foundGrid);
            Assert.NotNull(slot);
            Assert.Equal(new Vector2i(260, 300), pos);
        }

        [Fact]
        public void ResolveGemTabTargetSlot_Handles04614MultiRootAndShiftedChildIndices()
        {
            // First root resembles StashElement (0.4.6.14 FirstOrDefault trap) with non-grid [1][0][1]
            var decoyStashElementRoot = new TownVendorAndStashTask.GemTabUiNode
            {
                IsVisible = true,
                Children = new[]
                {
                    new TownVendorAndStashTask.GemTabUiNode { IsVisible = true, Text = "StashHeader" },
                    new TownVendorAndStashTask.GemTabUiNode
                    {
                        IsVisible = true,
                        Children = new[]
                        {
                            new TownVendorAndStashTask.GemTabUiNode
                            {
                                IsVisible = true,
                                Children = new[]
                                {
                                    new TownVendorAndStashTask.GemTabUiNode { IsVisible = true },
                                    new TownVendorAndStashTask.GemTabUiNode { IsVisible = true, Text = "NotAGemGrid" }
                                }
                            }
                        }
                    }
                }
            };

            // Second root places the Gem grid at shifted child path [0][2] inside a scroll wrapper,
            // plus an invisible hidden tab branch that must be ignored
            var hiddenTabGrid = new TownVendorAndStashTask.GemTabUiNode
            {
                IsVisible = false,
                Children = new[] { MakeGemRow("Level 13", (true, false, 999, 999)) }
            };

            var activeShiftedGrid = new TownVendorAndStashTask.GemTabUiNode
            {
                IsVisible = true,
                Children = new[]
                {
                    MakeGemRow("Level 1", (true, true, 120, 180)),
                    MakeGemRow("Level 13", (false, false, 150, 220), (true, false, 0, 0), (true, false, 415, 525))
                }
            };

            var shiftedActiveTabRoot = new TownVendorAndStashTask.GemTabUiNode
            {
                IsVisible = true,
                Children = new[]
                {
                    new TownVendorAndStashTask.GemTabUiNode
                    {
                        IsVisible = true,
                        Children = new[]
                        {
                            hiddenTabGrid,
                            new TownVendorAndStashTask.GemTabUiNode { IsVisible = true },
                            new TownVendorAndStashTask.GemTabUiNode
                            {
                                IsVisible = true,
                                Children = new[] { activeShiftedGrid }
                            }
                        }
                    }
                }
            };

            // Uncut gem (Level 13) skips invisible & (0,0) slots and finds (415, 525)
            var slot13 = TownVendorAndStashTask.ResolveGemTabTargetSlot(
                new[] { decoyStashElementRoot, shiftedActiveTabRoot }, targetUncutLevel: 13, out Vector2i pos13, out bool foundGrid13);

            Assert.True(foundGrid13);
            Assert.NotNull(slot13);
            Assert.Equal(new Vector2i(415, 525), pos13);

            // Cut gem (targetUncutLevel == 0) matches any level row with an un-dimmed visible clickable slot
            var slotCut = TownVendorAndStashTask.ResolveGemTabTargetSlot(
                new[] { decoyStashElementRoot, shiftedActiveTabRoot }, targetUncutLevel: 0, out Vector2i posCut, out bool foundGridCut);

            Assert.True(foundGridCut);
            Assert.NotNull(slotCut);
            Assert.Equal(new Vector2i(415, 525), posCut);

            // Requested level with only dimmed slots returns foundAnyGrid=true, slot=null
            var slotMissing = TownVendorAndStashTask.ResolveGemTabTargetSlot(
                new[] { shiftedActiveTabRoot }, targetUncutLevel: 1, out _, out bool foundGridMissing);

            Assert.True(foundGridMissing);
            Assert.Null(slotMissing);
        }

        [Fact]
        public void ResolveGemTabTargetSlot_RecursesPastOversizedWrapperAndSingleChildContainer()
        {
            // Single-child wrapper -> 500x300 panel at (626,392) -> actual 52x52 clickable gem slot at (412,518)
            var realSlot = new TownVendorAndStashTask.GemTabUiNode
            {
                IsVisible = true,
                IsItemTransparent = false,
                Width = 52f,
                Height = 52f,
                ClickLocation = new Vector2i(412, 518)
            };

            var oversizedPanel = new TownVendorAndStashTask.GemTabUiNode
            {
                IsVisible = true,
                IsItemTransparent = false,
                Width = 500f,
                Height = 300f,
                ClickLocation = new Vector2i(626, 392),
                Children = new[] { realSlot }
            };

            var singleChildWrapper = new TownVendorAndStashTask.GemTabUiNode
            {
                IsVisible = true,
                IsItemTransparent = false,
                Width = 520f,
                Height = 320f,
                ClickLocation = new Vector2i(626, 392),
                Children = new[] { oversizedPanel }
            };

            var grid = new TownVendorAndStashTask.GemTabUiNode
            {
                IsVisible = true,
                Children = new[]
                {
                    new TownVendorAndStashTask.GemTabUiNode
                    {
                        IsVisible = true,
                        Children = new[]
                        {
                            new TownVendorAndStashTask.GemTabUiNode { IsVisible = true, Text = "Level 13" },
                            singleChildWrapper
                        }
                    }
                }
            };

            var picked = TownVendorAndStashTask.ResolveGemTabTargetSlot(
                new[] { grid }, targetUncutLevel: 13, out Vector2i pos, out bool foundGrid);

            Assert.True(foundGrid);
            Assert.NotNull(picked);
            Assert.Equal(new Vector2i(412, 518), pos);
        }

        [Fact]
        public void ResolveGemCategoryFilter_AndClipViewportGuard_MatchPoE2GemTabLayout()
        {
            Assert.Equal("uncut", TownVendorAndStashTask.ResolveGemCategoryFilter("Uncut Support Gem (Level 5)", "UncutSupportGemStackable"));
            Assert.Equal("uncut", TownVendorAndStashTask.ResolveGemCategoryFilter("Uncut Skill Gem (Level 14)", "UncutSkillGemStackable"));
            Assert.Equal("support", TownVendorAndStashTask.ResolveGemCategoryFilter("Swift Affliction I", "Support Gem"));
            Assert.Equal("persistent buff", TownVendorAndStashTask.ResolveGemCategoryFilter("Blasphemy", "Spirit Gem"));
            Assert.Equal("skill", TownVendorAndStashTask.ResolveGemCategoryFilter("Essence Drain", "Skill Gem"));

            // Viewport clip guard prevents clicking off-screen Level 2 (Y=885) / Level 1 (Y=941) slots outside Y=[191..749]
            Assert.True(TownVendorAndStashTask.IsPointInsideClipViewport(new Vector2i(54, 242), 191f, 749f));
            Assert.True(TownVendorAndStashTask.IsPointInsideClipViewport(new Vector2i(54, 724), 191f, 749f));
            Assert.False(TownVendorAndStashTask.IsPointInsideClipViewport(new Vector2i(67, 895), 191f, 749f));
            Assert.False(TownVendorAndStashTask.IsPointInsideClipViewport(new Vector2i(54, 150), 191f, 749f));
        }

        [Fact]
        public void ResolveGemTabTargetSlot_PrefersIsHighlightedByRegexEvenWhenNotTransparent()
        {
            var nonMatch = new TownVendorAndStashTask.GemTabUiNode
            {
                IsVisible = true,
                IsItemTransparent = false,
                IsHighlightedByRegex = false,
                Width = 48f,
                Height = 48f,
                ClickLocation = new Vector2i(54, 242)
            };
            var regexMatch = new TownVendorAndStashTask.GemTabUiNode
            {
                IsVisible = true,
                IsItemTransparent = false,
                IsHighlightedByRegex = true,
                Width = 48f,
                Height = 48f,
                ClickLocation = new Vector2i(150, 242)
            };
            var grid = new TownVendorAndStashTask.GemTabUiNode
            {
                IsVisible = true,
                Children = new[]
                {
                    new TownVendorAndStashTask.GemTabUiNode
                    {
                        IsVisible = true,
                        Children = new[]
                        {
                            new TownVendorAndStashTask.GemTabUiNode { IsVisible = true, Text = "Level 1" },
                            new TownVendorAndStashTask.GemTabUiNode { IsVisible = true, Children = new[] { nonMatch, regexMatch } }
                        }
                    }
                }
            };

            var picked = TownVendorAndStashTask.ResolveGemTabTargetSlot(new[] { grid }, targetUncutLevel: 0, out Vector2i pos, out bool found);
            Assert.True(found);
            Assert.Same(regexMatch, picked);
            Assert.Equal(new Vector2i(150, 242), pos);
        }

        [Fact]
        public void IsWitchBuildProfileName_DistinguishesWitchFromDuelistAndOtherClasses()
        {
            Assert.False(Poe2BuildProfileEngine.IsWitchBuildProfileName("Squirechair_Autobomber_1_0", "Duelist"));
            Assert.False(Poe2BuildProfileEngine.IsWitchBuildProfileName("Squirechair_Autobomber_1_0", null));
            Assert.False(Poe2BuildProfileEngine.IsWitchBuildProfileName("Some_Custom_Build", "Ranger"));
            Assert.True(Poe2BuildProfileEngine.IsWitchBuildProfileName("Witch_ED_Contagion_Lich_1_0", "Witch"));
            Assert.True(Poe2BuildProfileEngine.IsWitchBuildProfileName("Witch_ED_Contagion_Lich_1_0", null));
            Assert.True(Poe2BuildProfileEngine.IsWitchBuildProfileName("Custom_Lich_Build", null));
        }

        [Fact]
        public void NonWitchBuildProfile_NeverExposesHardcodedWitchSkillsOrSupports()
        {
            var duelistProfile = new BuildProfileDocument
            {
                ProfileName = "Squirechair_Autobomber_1_0",
                Class = "Duelist",
                Stages = new List<BuildProfileStage>
                {
                    new BuildProfileStage
                    {
                        StageName = "Leveling_1_40",
                        MinLevel = 1,
                        MaxLevel = 40,
                        BuildGemPlan = new List<BuildProfileHostGemPlan>
                        {
                            new BuildProfileHostGemPlan
                            {
                                SkillName = "Charged Slash",
                                Priority = 100,
                                TargetSupports = new List<string> { "Elemental Armament II", "Ancestral Call II" }
                            },
                            new BuildProfileHostGemPlan
                            {
                                SkillName = "Bloodied Blade",
                                Priority = 98,
                                TargetSupports = new List<string> { "Rage III", "Rapid Attacks II" }
                            },
                            new BuildProfileHostGemPlan
                            {
                                SkillName = "Herald of Ice",
                                Priority = 84,
                                IsSpiritSkill = true,
                                SpiritCost = 30,
                                TargetSupports = new List<string> { "Magnified Area II" }
                            }
                        }
                    }
                }
            };

            try
            {
                Poe2BuildProfileEngine.SetActiveProfileForTesting(duelistProfile);

                Assert.False(Poe2BuildProfileEngine.IsWitchBuildProfile());

                var active = EngraveUncutGemTask.GetActivePreferredActiveSkills();
                var spirits = EngraveUncutGemTask.GetActivePreferredSpiritSkills();
                var supports = EngraveUncutGemTask.GetActivePreferredSupportSkills();
                var upgrades = EngraveUncutGemTask.GetActiveSkillUpgradePriority();

                Assert.Contains("Charged Slash", active);
                Assert.Contains("Bloodied Blade", active);
                Assert.DoesNotContain("Contagion", active);
                Assert.DoesNotContain("Essence Drain", active);
                Assert.DoesNotContain("Dark Effigy", active);
                Assert.DoesNotContain("Despair", active);
                Assert.DoesNotContain("Profane Ritual", active);

                Assert.Contains("Herald of Ice", spirits);
                Assert.DoesNotContain("Withering Presence", spirits);
                Assert.DoesNotContain("Blasphemy", spirits);

                Assert.Contains("Rage III", supports);
                Assert.Contains("Elemental Armament II", supports);
                Assert.DoesNotContain("Swift Affliction II", supports);
                Assert.DoesNotContain("Chaos Mastery", supports);

                Assert.Contains("Charged Slash", upgrades);
                Assert.DoesNotContain("Essence Drain", upgrades);
                Assert.DoesNotContain("Contagion", upgrades);
            }
            finally
            {
                Poe2BuildProfileEngine.SetActiveProfileForTesting(null);
            }
        }

        [Fact]
        public void SummonSquire_BlocksAncestralCall_CrashGuard()
        {
            Assert.False(EngraveUncutGemTask.IsSupportCompatibleWithHostName("Ancestral Call II", "Summon Squire"));
            Assert.False(EngraveUncutGemTask.IsSupportCompatibleWithHostName("Ancestral Call I", "Summon Squire"));
            Assert.True(EngraveUncutGemTask.IsSupportCompatibleWithHostName("Ancestral Call II", "Charged Slash"));
        }

        [Fact]
        public void NullLoadedProfile_WithNonWitchAppDomainProfile_NeverFallsBackToWitchGemPlan()
        {
            var prev = AppDomain.CurrentDomain.GetData("ForbiddenRites_ActiveBuildProfileName");
            try
            {
                Poe2BuildProfileEngine.SetActiveProfileForTesting(null);
                AppDomain.CurrentDomain.SetData("ForbiddenRites_ActiveBuildProfileName", "Squirechair_Autobomber_1_0");

                Assert.False(Poe2BuildProfileEngine.IsWitchBuildProfile());
                Assert.Empty(EngraveUncutGemTask.GetActivePreferredActiveSkills());
                Assert.Empty(EngraveUncutGemTask.GetActivePreferredSpiritSkills());
                Assert.Empty(EngraveUncutGemTask.GetActivePreferredSupportSkills());
                Assert.Empty(EngraveUncutGemTask.GetActiveSkillUpgradePriority());
            }
            finally
            {
                AppDomain.CurrentDomain.SetData("ForbiddenRites_ActiveBuildProfileName", prev);
            }
        }
    }
}
