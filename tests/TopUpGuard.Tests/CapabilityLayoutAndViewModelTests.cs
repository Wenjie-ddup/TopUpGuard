using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using TopUpGuard.Control;
using TopUpGuard.Localization;
using TopUpGuard.Policy;
using TopUpGuard.UI;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class CapabilityLayoutAndViewModelTests
    {
        private static readonly Dictionary<string, RectangleF> FixedNonModeRects = new Dictionary<string, RectangleF>
        {
            ["theme"] = new RectangleF(344f, 15f, 28f, 28f),
            ["minimize"] = new RectangleF(378f, 15f, 28f, 28f),
            ["close"] = new RectangleF(412f, 15f, 28f, 28f),
            ["duration-60"] = new RectangleF(232f, 452f, 58f, 28f),
            ["duration-120"] = new RectangleF(296f, 452f, 58f, 28f),
            ["duration-180"] = new RectangleF(360f, 452f, 58f, 28f),
            ["toggle-full"] = new RectangleF(32f, 488f, 388f, 28f),
            ["toggle-unplug"] = new RectangleF(32f, 520f, 388f, 28f),
            ["topup-action"] = new RectangleF(32f, 582f, 388f, 40f),
            ["startup"] = new RectangleF(24f, 674f, 118f, 32f),
            ["report"] = new RectangleF(228f, 674f, 66f, 32f),
            ["logs"] = new RectangleF(298f, 674f, 66f, 32f),
            ["refresh"] = new RectangleF(368f, 674f, 66f, 32f)
        };

        private static readonly Dictionary<string, RectangleF> ExpectedRangeSlots = new Dictionary<string, RectangleF>
        {
            ["stop-60"] = new RectangleF(102f, 290f, 70f, 28f),
            ["stop-70"] = new RectangleF(178f, 290f, 70f, 28f),
            ["stop-80"] = new RectangleF(254f, 290f, 70f, 28f),
            ["stop-90"] = new RectangleF(330f, 290f, 70f, 28f),
            ["start-40"] = new RectangleF(102f, 322f, 92f, 28f),
            ["start-50"] = new RectangleF(202f, 322f, 92f, 28f),
            ["start-60"] = new RectangleF(302f, 322f, 92f, 28f),
            ["range-standard"] = new RectangleF(338f, 264f, 74f, 22f)
        };

        [Fact]
        public void GetRegions_VendorModesLenovoIds_MatchLegacyCoordinatesExactly()
        {
            AssertFixedNonModePresent(DashboardLayout.GetRegions(new DashboardControlProfile
            {
                IsControlAvailable = true,
                ControlStyle = LimitControlStyle.VendorModes,
                RegionIds = new List<string> { "mode-conservation", "mode-normal", "mode-rapid" }
            }));

            var three = DashboardLayout.GetRegions(new DashboardControlProfile
            {
                IsControlAvailable = true,
                ControlStyle = LimitControlStyle.VendorModes,
                RegionIds = new List<string> { "mode-conservation", "mode-normal", "mode-rapid" }
            });
            var threeMode = ModeCardRegions(three);
            Assert.Equal(new[] { "mode-conservation", "mode-normal", "mode-rapid" }, threeMode.Select(r => r.Id).ToArray());
            var w3 = (DashboardLayout.SegmentTrack.Width - 8f) / 3;
            for (var i = 0; i < 3; i++)
            {
                var expected = new RectangleF(36f + i * w3, 294f, w3, 56f);
                Assert.Equal(expected, threeMode[i].Bounds);
            }

            var two = DashboardLayout.GetRegions(new DashboardControlProfile
            {
                IsControlAvailable = true,
                ControlStyle = LimitControlStyle.VendorModes,
                RegionIds = new List<string> { "mode-conservation", "mode-normal" }
            });
            var twoMode = ModeCardRegions(two);
            Assert.Equal(2, twoMode.Count);
            Assert.Equal(15, two.Count);
            Assert.Equal(16, three.Count);
            var w2 = (DashboardLayout.SegmentTrack.Width - 8f) / 2;
            Assert.Equal(new RectangleF(36f, 294f, w2, 56f), twoMode[0].Bounds);
            Assert.Equal(new RectangleF(36f + w2, 294f, w2, 56f), twoMode[1].Bounds);
        }

        [Fact]
        public void GetRegions_OptionCountZeroOrNegative_GeneratesNoInvalidRects()
        {
            var emptyProfiles = new[]
            {
                new DashboardControlProfile { IsControlAvailable = true, ControlStyle = LimitControlStyle.OptionPills, RegionIds = new List<string>() },
                new DashboardControlProfile { IsControlAvailable = true, ControlStyle = LimitControlStyle.VendorModes, RegionIds = new List<string>() },
                new DashboardControlProfile { IsControlAvailable = true, ControlStyle = LimitControlStyle.OptionPills, RegionIds = null }
            };

            foreach (var p in emptyProfiles)
            {
                var regions = DashboardLayout.GetRegions(p);
                Assert.Empty(ModeCardRegions(regions));
                AssertAllRectsValidAndUnique(regions);
            }

            var dup = DashboardLayout.GetRegions(new DashboardControlProfile
            {
                IsControlAvailable = true,
                ControlStyle = LimitControlStyle.OptionPills,
                RegionIds = new List<string> { "opt-0", "opt-0", "", null }
            });
            AssertAllRectsValidAndUnique(dup);
            Assert.Single(ModeCardRegions(dup));
            Assert.Equal("opt-0", ModeCardRegions(dup)[0].Id);

            foreach (var style in new[] { LimitControlStyle.OptionPills, LimitControlStyle.VendorModes, LimitControlStyle.ChargeRange })
            {
                var readOnly = DashboardLayout.GetRegions(new DashboardControlProfile
                {
                    IsControlAvailable = false,
                    ControlStyle = style,
                    RegionIds = new List<string> { "mode-conservation", "mode-normal", "opt-0", "stop-60" }
                });
                AssertAllRectsValidAndUnique(readOnly);
                AssertFixedNonModePresent(readOnly);
                var modeOnly = ModeCardRegions(readOnly);
                var single = Assert.Single(modeOnly);
                Assert.Equal("diag-export", single.Id);
                Assert.Equal(new RectangleF(128f, 304f, 196f, 36f), single.Bounds);
            }

            var nullProfile = DashboardLayout.GetRegions(null);
            var nullSingle = Assert.Single(ModeCardRegions(nullProfile));
            Assert.Equal("diag-export", nullSingle.Id);
        }

        [Fact]
        public void GetRegions_ChargeRangeFixedSlots_MatchExactConstantsAndNeverOverlap()
        {
            var allIds = ExpectedRangeSlots.Keys.ToList();
            Assert.Equal(8, allIds.Count);
            Assert.Equal(8, DashboardLayout.ChargeRangeSlotRegionIds.Count);
            foreach (var id in allIds)
            {
                Assert.True(DashboardLayout.IsChargeRangeSlotRegionId(id));
            }
            Assert.False(DashboardLayout.IsChargeRangeSlotRegionId("stop-65"));
            Assert.False(DashboardLayout.IsChargeRangeSlotRegionId(null));
            Assert.False(DashboardLayout.IsChargeRangeSlotRegionId(""));

            var profile = new DashboardControlProfile
            {
                IsControlAvailable = true,
                ControlStyle = LimitControlStyle.ChargeRange,
                RegionIds = allIds.Concat(new[] { "stop-65", "bogus", "stop-60" }).ToList()
            };
            var regions = DashboardLayout.GetRegions(profile);
            AssertAllRectsValidAndUnique(regions);

            var modeRegions = ModeCardRegions(regions);
            Assert.Equal(8, modeRegions.Count);
            foreach (var kv in ExpectedRangeSlots)
            {
                var match = Assert.Single(modeRegions, r => r.Id == kv.Key);
                Assert.Equal(kv.Value, match.Bounds);
                Assert.True(match.Bounds.Left >= DashboardLayout.ModeCard.Left);
                Assert.True(match.Bounds.Top >= DashboardLayout.ModeCard.Top);
                Assert.True(match.Bounds.Right <= DashboardLayout.ModeCard.Right);
                Assert.True(match.Bounds.Bottom <= DashboardLayout.ModeCard.Bottom);
            }

            for (var i = 0; i < regions.Count; i++)
            {
                for (var j = i + 1; j < regions.Count; j++)
                {
                    var a = regions[i].Bounds;
                    var b = regions[j].Bounds;
                    var overlapW = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left);
                    var overlapH = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
                    Assert.False(overlapW > 0.01f && overlapH > 0.01f, regions[i].Id + " overlaps " + regions[j].Id);
                }
            }

            var subsetIds = new[] { "stop-60", "stop-80", "start-50", "range-standard" };
            var subset = ModeCardRegions(DashboardLayout.GetRegions(new DashboardControlProfile
            {
                IsControlAvailable = true,
                ControlStyle = LimitControlStyle.ChargeRange,
                RegionIds = new List<string>(subsetIds)
            }));
            Assert.Equal(4, subset.Count);
            Assert.True(new HashSet<string>(subset.Select(r => r.Id)).SetEquals(subsetIds));
            foreach (var r in subset)
            {
                Assert.Equal(ExpectedRangeSlots[r.Id], r.Bounds);
            }
        }

        [Fact]
        public void GetRegions_HasSingleOverloadTakingDashboardControlProfile()
        {
            var methods = typeof(DashboardLayout)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == "GetRegions")
                .ToList();
            var method = Assert.Single(methods);
            var parameters = method.GetParameters();
            Assert.Single(parameters);
            Assert.Equal(typeof(DashboardControlProfile), parameters[0].ParameterType);
        }

        [Fact]
        public void ViewModel_BuildControlProfileAndOptions_AlwaysShareSameRegionIds_AcrossStyles()
        {
            var vendorOptions = new List<LimitOption>
            {
                Opt("mode-conservation", "Daily Care", "Firmware band", "mode", "Storage", null),
                Opt("mode-normal", "Full Charge", "100%", "mode", "Normal", null),
                Opt("mode-rapid", "Quick Charge", "Fast", "mode", "Quick", null)
            };
            AssertProfileMatchesOptions(LimitControlStyle.VendorModes, vendorOptions, expectCount: 3);

            var pillOptions = new List<LimitOption>
            {
                Opt("opt-0", "Standard", "Default", "mode", "Standard", null),
                Opt("opt-1", "Express", "Fast", "mode", "Express", null),
                Opt("opt-2", "Adaptive", "Auto", "mode", "Adaptive", null),
                Opt("opt-3", "Full", "100%", "stop", null, 100)
            };
            AssertProfileMatchesOptions(LimitControlStyle.OptionPills, pillOptions, expectCount: 4);

            var rangeOptions = new List<LimitOption>
            {
                Opt("range-standard", "Standard", "100%", "mode", "Standard", null),
                Opt("stop-60", "60%", "Limit", "range", null, 60),
                Opt("stop-80", "80%", "Limit", "range", null, 80),
                Opt("start-40", "40%", "Start", "range", null, null, start: 40),
                Opt("start-50", "50%", "Start", "range", null, null, start: 50),
                Opt("opt-99", "Ignored", "Unknown slot", "stop", null, 50)
            };
            AssertProfileMatchesOptions(LimitControlStyle.ChargeRange, rangeOptions, expectCount: 5);

            foreach (var style in new[] { LimitControlStyle.VendorModes, LimitControlStyle.OptionPills, LimitControlStyle.ChargeRange })
            {
                var input = BaseInputs(LimitControlStyle.OptionPills);
                input.ControlStyle = style;
                input.IsControlAvailable = false;
                input.Options = pillOptions;
                var vm = DashboardViewModelBuilder.Build(input);
                Assert.Empty(vm.Options);
                Assert.False(vm.IsControlAvailable);
                var profile = vm.BuildControlProfile();
                Assert.False(profile.IsControlAvailable);
                Assert.Equal(style, profile.ControlStyle);
                Assert.Empty(profile.RegionIds);
                var modeRegions = ModeCardRegions(DashboardLayout.GetRegions(profile));
                var single = Assert.Single(modeRegions);
                Assert.Equal("diag-export", single.Id);
                Assert.Equal(new RectangleF(128f, 304f, 196f, 36f), single.Bounds);
            }
        }

        [Fact]
        public void ViewModel_SelectionAndCtaRules_SessionClearsPersistentHighlight_CtaEnabledRespectsFullTarget()
        {
            var options = new List<LimitOption>
            {
                Opt("opt-0", "80% cap", "", "stop", null, 80),
                Opt("opt-1", "60% cap", "", "stop", null, 60),
                Opt("opt-2", "Full", "", "mode", "Normal", null)
            };
            var input = BaseInputs(LimitControlStyle.OptionPills);
            input.Options = options;
            input.FullChargeTargetAvailable = false;
            input.Snapshot.CurrentTarget = new ProtectionTarget { Kind = "stop", StopPercent = 80 };

            var idle = DashboardViewModelBuilder.Build(input);
            Assert.True(idle.Options[0].IsSelected);
            Assert.False(idle.Options[1].IsSelected);
            Assert.False(idle.Options[2].IsSelected);
            Assert.False(idle.CanStartTopUp);
            Assert.False(idle.CtaEnabled);
            Assert.True(idle.TopUpSettingsEnabled);
            Assert.True(idle.ModeSelectionEnabled);

            input.FullChargeTargetAvailable = true;
            var canTopUp = DashboardViewModelBuilder.Build(input);
            Assert.True(canTopUp.CanStartTopUp);
            Assert.True(canTopUp.CtaEnabled);

            input.State.TemporarySession = new TemporaryTopUpSession
            {
                StartedUtc = input.NowUtc,
                DeadlineUtc = input.NowUtc.AddHours(1),
                RestoreOnFull = true,
                RestoreOnUnplug = true
            };
            input.Snapshot.CurrentTarget = new ProtectionTarget { Kind = "mode", OptionId = "Normal" };
            var session = DashboardViewModelBuilder.Build(input);
            Assert.All(session.Options, o => Assert.False(o.IsSelected));
            Assert.False(session.ModeSelectionEnabled);
            Assert.True(session.CtaIsCancelStyle);
            Assert.True(session.CtaEnabled);
            Assert.False(session.TopUpSettingsEnabled);
            Assert.Equal(SegmentOption.None, session.SelectedSegment);

            input.IsManualBusy = true;
            var busySession = DashboardViewModelBuilder.Build(input);
            Assert.False(busySession.CtaEnabled);

            var readOnlyInput = BaseInputs(LimitControlStyle.OptionPills);
            readOnlyInput.Options = options;
            readOnlyInput.IsControlAvailable = false;
            readOnlyInput.FullChargeTargetAvailable = true;
            var readOnly = DashboardViewModelBuilder.Build(readOnlyInput);
            Assert.False(readOnly.CanStartTopUp);
            Assert.False(readOnly.CtaEnabled);
            Assert.False(readOnly.TopUpSettingsEnabled);
            Assert.False(readOnly.ModeSelectionEnabled);
            Assert.Empty(readOnly.Options);

            var rangeInput = BaseInputs(LimitControlStyle.ChargeRange);
            rangeInput.Options = new List<LimitOption>
            {
                Opt("range-standard", "Standard", "100%", "mode", "Standard", null),
                Opt("stop-60", "60%", "", "range", null, 60),
                Opt("stop-80", "80%", "", "range", null, 80),
                Opt("start-40", "40%", "", "range", null, null, start: 40)
            };
            rangeInput.Snapshot.CurrentTarget = new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 80 };
            var rangeVm = DashboardViewModelBuilder.Build(rangeInput);
            Assert.False(rangeVm.Options.Single(o => o.RegionId == "range-standard").IsSelected);
            Assert.False(rangeVm.Options.Single(o => o.RegionId == "stop-60").IsSelected);
            Assert.True(rangeVm.Options.Single(o => o.RegionId == "stop-80").IsSelected);
            Assert.False(rangeVm.Options.Single(o => o.RegionId == "start-40").IsSelected);

            rangeInput.Snapshot.CurrentTarget = new ProtectionTarget { Kind = "mode", OptionId = "Standard" };
            var standardVm = DashboardViewModelBuilder.Build(rangeInput);
            Assert.True(standardVm.Options.Single(o => o.RegionId == "range-standard").IsSelected);
            Assert.False(standardVm.Options.Single(o => o.RegionId == "stop-80").IsSelected);
        }

        [Fact]
        public void ViewModel_EnglishAndChinese_ProduceShortStrings()
        {
            foreach (var style in new[] { LimitControlStyle.OptionPills, LimitControlStyle.ChargeRange, LimitControlStyle.VendorModes })
            {
                var input = BaseInputs(style);
                input.FullChargeTargetAvailable = true;
                input.SupportLevel = SupportLevel.Verified;
                if (style == LimitControlStyle.ChargeRange)
                {
                    input.Options = new List<LimitOption>
                    {
                        Opt("range-standard", "Standard", "", "mode", "Standard", null),
                        Opt("stop-80", "80%", "", "range", null, 80)
                    };
                }
                else
                {
                    input.Options = new List<LimitOption>
                    {
                        Opt("opt-0", "Standard", "Default", "mode", "Standard", null),
                        Opt("opt-1", "Express", "Fast", "mode", "Express", null),
                        Opt("opt-2", "", "Short", "mode", "Storage", null)
                    };
                    if (style == LimitControlStyle.VendorModes)
                    {
                        input.Options = new List<LimitOption>
                        {
                            Opt("mode-conservation", "Daily Care", "Band", "mode", "Storage", null),
                            Opt("mode-normal", "Full Charge", "100%", "mode", "Normal", null)
                        };
                    }
                }

                input.Localizer = new Localizer("en-US");
                var en = DashboardViewModelBuilder.Build(input);
                input.Localizer = new Localizer("zh-CN");
                var zh = DashboardViewModelBuilder.Build(input);

                Assert.NotEmpty(en.Options);
                Assert.Equal(en.Options.Count, zh.Options.Count);
                for (var i = 0; i < en.Options.Count; i++)
                {
                    Assert.False(string.IsNullOrWhiteSpace(en.Options[i].Title));
                    Assert.True(en.Options[i].Title.Length <= 16, "Option title too long: " + en.Options[i].Title);
                    Assert.False(string.IsNullOrWhiteSpace(zh.Options[i].Title));
                }

                Assert.False(string.IsNullOrWhiteSpace(en.BadgeText));
                Assert.False(string.IsNullOrWhiteSpace(zh.BadgeText));
                Assert.False(string.IsNullOrWhiteSpace(en.CtaText));
                Assert.False(string.IsNullOrWhiteSpace(zh.CtaText));
                Assert.True(en.CtaText.Length <= 30, "CTA too long: " + en.CtaText);
                Assert.NotEqual(en.CtaText, zh.CtaText);
                Assert.Equal("Charge Limit", en.ModeCardTitleText);
                Assert.Equal("充电保护", zh.ModeCardTitleText);
            }
        }

        [Fact]
        public void BuildHealth_WhenCapacityFieldsNull_ReturnsPlaceholderNotException()
        {
            var input = BaseInputs(LimitControlStyle.OptionPills);
            input.Snapshot = new ChargeSnapshot
            {
                Percent = 75,
                IsAcOnline = true,
                FullChargeCapacityMWh = null,
                DesignCapacityMWh = null,
                CycleCount = null
            };
            var vm = DashboardViewModelBuilder.Build(input);
            Assert.Equal("75", vm.PercentText);
            Assert.Equal("--", vm.HealthValue);
            Assert.Contains("--", vm.CyclesValue);

            input.Snapshot.DesignCapacityMWh = 0;
            input.Snapshot.FullChargeCapacityMWh = 0;
            var zeroDesign = DashboardViewModelBuilder.Build(input);
            Assert.Equal("--", zeroDesign.HealthValue);
        }

        [Fact]
        public void ViewModel_ModeCardTopRightAndTitleTexts_FollowSupportAndStyleRules()
        {
            var zh = new Localizer("zh-CN");
            var en = new Localizer("en-US");

            var verified = BaseInputs(LimitControlStyle.OptionPills);
            verified.SupportLevel = SupportLevel.Verified;
            verified.Localizer = zh;
            Assert.Equal(zh.T("ModeCardRightVerified"), DashboardViewModelBuilder.Build(verified).ModeCardTopRightText);

            verified.SupportLevel = SupportLevel.Experimental;
            Assert.Equal(zh.T("BadgeExperimental"), DashboardViewModelBuilder.Build(verified).ModeCardTopRightText);

            verified.SupportLevel = SupportLevel.ReadOnly;
            verified.IsControlAvailable = false;
            Assert.Equal(zh.T("BadgeReadOnly"), DashboardViewModelBuilder.Build(verified).ModeCardTopRightText);

            verified.SupportLevel = SupportLevel.Experimental;
            Assert.Equal(zh.T("BadgeExperimental"), DashboardViewModelBuilder.Build(verified).ModeCardTopRightText);

            var rangeTitle = BaseInputs(LimitControlStyle.ChargeRange);
            rangeTitle.Localizer = en;
            rangeTitle.Snapshot.CurrentTarget = new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 80 };
            Assert.Equal("50–80%", DashboardViewModelBuilder.Build(rangeTitle).ModeTitleText);

            rangeTitle.Snapshot.CurrentTarget = new ProtectionTarget { Kind = "stop", StopPercent = 80 };
            Assert.Equal("80%", DashboardViewModelBuilder.Build(rangeTitle).ModeTitleText);

            rangeTitle.Snapshot.CurrentTarget = new ProtectionTarget { Kind = "mode", OptionId = "Storage" };
            Assert.Equal("Daily Care", DashboardViewModelBuilder.Build(rangeTitle).ModeTitleText);
        }

        [Fact]
        public void ViewModel_EqualityAndHashCode_CoverOptionsAndNewFields()
        {
            var vm1 = DashboardViewModelBuilder.Build(BaseInputs(LimitControlStyle.OptionPills));
            var vm2 = DashboardViewModelBuilder.Build(BaseInputs(LimitControlStyle.OptionPills));
            Assert.Equal(vm1, vm2);
            Assert.Equal(vm1.GetHashCode(), vm2.GetHashCode());

            var changedTitle = BaseInputs(LimitControlStyle.OptionPills);
            changedTitle.Options = new List<LimitOption>
            {
                changedTitle.Options[0],
                Opt("opt-1", "Different", "Fast", "stop", null, 80)
            };
            var changedTitleVm = DashboardViewModelBuilder.Build(changedTitle);
            Assert.False(vm1.Equals(changedTitleVm));

            var changedSel = BaseInputs(LimitControlStyle.OptionPills);
            changedSel.Snapshot.CurrentTarget = new ProtectionTarget { Kind = "stop", StopPercent = 80 };
            var changedSelVm = DashboardViewModelBuilder.Build(changedSel);
            Assert.False(changedSelVm.Options[0].IsSelected);
            Assert.True(changedSelVm.Options[1].IsSelected);
            Assert.False(vm1.Equals(changedSelVm));

            var changedTopRight = vm2.BuildControlProfile();
            Assert.True(changedTopRight.IsControlAvailable);
            var topRightVm = DashboardViewModelBuilder.Build(BaseInputs(LimitControlStyle.OptionPills));
            topRightVm.ModeCardTopRightText = "Changed right";
            Assert.False(vm1.Equals(topRightVm));

            var styleVm = DashboardViewModelBuilder.Build(BaseInputs(LimitControlStyle.OptionPills));
            styleVm.ControlStyle = LimitControlStyle.ChargeRange;
            Assert.False(vm1.Equals(styleVm));

            var reasonVm = DashboardViewModelBuilder.Build(BaseInputs(LimitControlStyle.OptionPills));
            reasonVm.UnavailableReason = "Reason changed";
            Assert.False(vm1.Equals(reasonVm));

            var labelVm = DashboardViewModelBuilder.Build(BaseInputs(LimitControlStyle.OptionPills));
            labelVm.HealthLabel = "Changed health label";
            Assert.False(vm1.Equals(labelVm));
        }

        private static LimitOption Opt(string regionId, string title, string subtitle, string kind, string optionId, int? stop, int? start = null)
        {
            return new LimitOption
            {
                RegionId = regionId,
                Id = optionId ?? (kind + (stop.HasValue ? ":" + stop.Value.ToString() : "")),
                Title = title,
                Subtitle = subtitle,
                IconKey = "leaf",
                Target = new ProtectionTarget { Kind = kind, OptionId = optionId, StartPercent = start, StopPercent = stop }
            };
        }

        private static void AssertProfileMatchesOptions(LimitControlStyle style, List<LimitOption> options, int expectCount)
        {
            var input = BaseInputs(style);
            input.Options = options;
            input.IsControlAvailable = true;
            var vm = DashboardViewModelBuilder.Build(input);

            Assert.Equal(expectCount, vm.Options.Count);
            Assert.Equal(vm.ControlStyle, style);
            Assert.True(vm.IsControlAvailable);

            var profile = vm.BuildControlProfile();
            Assert.True(profile.IsControlAvailable);
            Assert.Equal(style, profile.ControlStyle);
            Assert.Equal(vm.Options.Select(o => o.RegionId).ToList(), profile.RegionIds);

            var regions = DashboardLayout.GetRegions(profile);
            Assert.Equal(regions.Count, regions.Select(r => r.Id).Distinct().Count());
            var modeRegions = ModeCardRegions(regions);
            Assert.Equal(expectCount, modeRegions.Count);
            Assert.True(new HashSet<string>(modeRegions.Select(r => r.Id)).SetEquals(vm.Options.Select(o => o.RegionId)));
            Assert.Equal(profile.RegionIds, modeRegions.Select(r => r.Id).ToList());
        }

        private static DashboardInputs BaseInputs(LimitControlStyle style)
        {
            return new DashboardInputs
            {
                Snapshot = new ChargeSnapshot
                {
                    Percent = 60,
                    IsAcOnline = true,
                    IsChargingNow = false,
                    CurrentTarget = new ProtectionTarget { Kind = "stop", StopPercent = 60 }
                },
                State = new PolicyState(),
                Localizer = new Localizer("zh-CN"),
                ControlStyle = style,
                SupportLevel = SupportLevel.Verified,
                IsControlAvailable = true,
                FullChargeTargetAvailable = true,
                Options = new List<LimitOption>
                {
                    Opt("opt-0", "60% cap", "", "stop", null, 60),
                    Opt("opt-1", "80% cap", "", "stop", null, 80)
                },
                NowUtc = new DateTimeOffset(2026, 12, 30, 1, 0, 0, TimeSpan.Zero)
            };
        }

        private static List<DashboardRegion> ModeCardRegions(List<DashboardRegion> regions)
        {
            return regions.Where(r => !FixedNonModeRects.ContainsKey(r.Id)).ToList();
        }

        private static void AssertFixedNonModePresent(List<DashboardRegion> regions)
        {
            foreach (var kv in FixedNonModeRects)
            {
                var match = Assert.Single(regions, r => r.Id == kv.Key);
                Assert.Equal(kv.Value, match.Bounds);
            }
        }

        private static void AssertAllRectsValidAndUnique(List<DashboardRegion> regions)
        {
            Assert.Equal(regions.Count, regions.Select(r => r.Id).Distinct().Count());
            foreach (var r in regions)
            {
                Assert.False(float.IsNaN(r.Bounds.X) || float.IsInfinity(r.Bounds.X));
                Assert.False(float.IsNaN(r.Bounds.Y) || float.IsInfinity(r.Bounds.Y));
                Assert.False(float.IsNaN(r.Bounds.Width) || float.IsInfinity(r.Bounds.Width));
                Assert.False(float.IsNaN(r.Bounds.Height) || float.IsInfinity(r.Bounds.Height));
                Assert.True(r.Bounds.Width > 0f, r.Id + " width <= 0");
                Assert.True(r.Bounds.Height > 0f, r.Id + " height <= 0");
            }
        }
    }
}
