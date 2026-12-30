using System;
using System.Collections.Generic;
using System.Linq;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Localization;
using TopUpGuard.Providers.Hp;
using TopUpGuard.Tests.Fakes;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class HpChargeProviderTests
    {
        private const string NS_HP = "root\\HP\\InstrumentedBIOS";

        [Fact]
        public void TryProbe_EnumerationBhmWithPossibleValuesAsStringArray_BuildsHealthAndFullOptions()
        {
            var wmi = CreateHpBhmWmi();
            EnableFakeSetBiosSettingAutoUpdate(wmi);
            var l = new Localizer("zh-CN");
            var p = new HpChargeProvider(wmi, l, acOnlineProvider: () => true);

            Assert.True(p.TryProbe(out var reason));
            Assert.True(string.IsNullOrEmpty(reason));
            Assert.Equal("hp", p.VendorKey);
            Assert.Equal(SupportLevel.Experimental, p.SupportLevel);
            Assert.Equal(LimitControlStyle.OptionPills, p.ControlStyle);
            Assert.True(p.IsControlAvailable);

            var options = p.GetLimitOptions();
            Assert.Equal(2, options.Count);
            Assert.Equal(new[] { "opt-0", "opt-1" }, options.Select(o => o.RegionId));
            Assert.Equal("hp-health", options[0].Id);
            Assert.Equal("hp-standard", options[1].Id);
            Assert.Equal(l.T("HpHealthTitle"), options[0].Title);
            Assert.Equal(l.T("HpFullTitle"), options[1].Title);

            var full = p.GetFullChargeTarget();
            Assert.NotNull(full);
            Assert.Equal("mode", full.Kind);
            Assert.Equal("Let HP manage my battery charging", full.OptionId);
            Assert.True(p.IsSupportedTarget(full));
            Assert.Equal("Maximize my battery health", p.GetRecommendedDefaultTarget().OptionId);

            var apply = p.ApplyTarget(options[0].Target, TimeSpan.FromSeconds(5));
            Assert.Equal(ApplyStatus.Applied, apply.Status);

            var call = Assert.Single(wmi.InvokesByMethod("SetBIOSSetting"));
            Assert.Equal(NS_HP, call.Ns);
            Assert.Equal("HP_BIOSSettingInterface", call.Cls);
            Assert.Equal("Battery Health Manager", call.NamedArgs["Name"]);
            Assert.Equal("Maximize my battery health", call.NamedArgs["Value"]);
            Assert.IsType<string>(call.NamedArgs["Value"]);

            var snap1 = p.ReadSnapshot();
            var snap2 = p.ReadSnapshot();
            Assert.NotSame(snap1, snap2);
            Assert.Equal("Maximize my battery health", snap1.CurrentTarget.OptionId);
            Assert.False(snap1.IsPendingReboot);
            Assert.True(snap1.IsAcOnline == true);

            Assert.True(p.ApplyTarget(full, TimeSpan.FromSeconds(5)).Status == ApplyStatus.Applied);
            Assert.Equal("Let HP manage my battery charging", p.ReadSnapshot().CurrentTarget.OptionId);
        }

        [Fact]
        public void HpIntegerThreshold_FiltersStepsAndHandlesFullTargetBound()
        {
            var wmi = CreateHpIntegerWmi("Charge Threshold", 60u, 80u);
            EnableFakeSetBiosSettingAutoUpdate(wmi);
            var p = new HpChargeProvider(wmi, new Localizer("zh-CN"));
            Assert.True(p.TryProbe(out _));
            Assert.True(p.IsControlAvailable);
            Assert.Equal(LimitControlStyle.OptionPills, p.ControlStyle);

            var options = p.GetLimitOptions();
            Assert.Equal(3, options.Count);
            Assert.Equal(new[] { "opt-0", "opt-1", "opt-2" }, options.Select(o => o.RegionId));
            Assert.Equal(new int?[] { 60, 70, 80 }, options.Select(o => o.Target.StopPercent).ToArray());
            Assert.All(options, o => Assert.Equal("stop", o.Target.Kind));

            Assert.Null(p.GetFullChargeTarget());
            Assert.True(p.IsControlAvailable);
            Assert.False(p.IsSupportedTarget(new ProtectionTarget { Kind = "stop", StopPercent = 90 }));
            Assert.False(p.IsSupportedTarget(new ProtectionTarget { Kind = "stop", StopPercent = 50 }));
            Assert.False(p.IsSupportedTarget(new ProtectionTarget { Kind = "stop", StopPercent = null }));

            var ex = Assert.Throws<BatteryControlException>(() =>
                p.ApplyTarget(new ProtectionTarget { Kind = "stop", StopPercent = 90 }, TimeSpan.FromSeconds(5)));
            Assert.False(ex is RequiresElevationException);
            Assert.Empty(wmi.InvokesByMethod("SetBIOSSetting"));

            var apply80 = p.ApplyTarget(new ProtectionTarget { Kind = "stop", StopPercent = 80 }, TimeSpan.FromSeconds(5));
            Assert.Equal(ApplyStatus.Applied, apply80.Status);
            var call80 = Assert.Single(wmi.InvokesByMethod("SetBIOSSetting"));
            Assert.Equal("Charge Threshold", call80.NamedArgs["Name"]);
            Assert.Equal("80", call80.NamedArgs["Value"]);
            Assert.Equal(80, p.ReadSnapshot().CurrentTarget.StopPercent);

            var wmiFull = CreateHpIntegerWmi("Charge Threshold", 60u, 100u);
            EnableFakeSetBiosSettingAutoUpdate(wmiFull);
            var pFull = new HpChargeProvider(wmiFull, new Localizer("zh-CN"));
            Assert.True(pFull.TryProbe(out _));
            var full = pFull.GetFullChargeTarget();
            Assert.NotNull(full);
            Assert.Equal(100, full.StopPercent);
            Assert.True(pFull.IsSupportedTarget(full));
            Assert.Equal(new int?[] { 60, 70, 80, 90 }, pFull.GetLimitOptions().Select(o => o.Target.StopPercent).ToArray());

            Assert.Equal(ApplyStatus.Applied, pFull.ApplyTarget(full, TimeSpan.FromSeconds(5)).Status);
            var fullCall = Assert.Single(wmiFull.InvokesByMethod("SetBIOSSetting"));
            Assert.Equal("100", fullCall.NamedArgs["Value"]);

            var wmi99 = CreateHpIntegerWmi("Charge Threshold", 60u, 99u);
            var p99 = new HpChargeProvider(wmi99, new Localizer("zh-CN"));
            Assert.True(p99.TryProbe(out _));
            Assert.Equal(99, p99.GetFullChargeTarget().StopPercent);
            Assert.True(p99.IsSupportedTarget(p99.GetFullChargeTarget()));
        }

        [Fact]
        public void HpGuards_ReadOnlyPhysicalPresenceNonZeroReturnAndNoMatchReadOnly()
        {
            var zh = new Localizer("zh-CN");

            var roWmi = CreateHpBhmWmi();
            roWmi.SetRows(NS_HP, "HP_BIOSSetting", new Dictionary<string, object>
            {
                { "Name", "Battery Health Manager" },
                { "IsReadOnly", 1u },
                { "RequiresPhysicalPresence", 0u }
            });
            var pRo = new HpChargeProvider(roWmi, zh);
            Assert.True(pRo.TryProbe(out _));
            Assert.True(pRo.IsControlAvailable);
            var roEx = Assert.Throws<BatteryControlException>(() =>
                pRo.ApplyTarget(pRo.GetRecommendedDefaultTarget(), TimeSpan.FromSeconds(5)));
            Assert.False(roEx is RequiresElevationException);
            Assert.Equal(zh.T("ErrorBiosReadOnly"), roEx.Message);
            Assert.Empty(roWmi.InvokesByMethod("SetBIOSSetting"));

            var ppWmi = CreateHpBhmWmi();
            ppWmi.SetRows(NS_HP, "HP_BIOSSetting", new Dictionary<string, object>
            {
                { "Name", "Battery Health Manager" },
                { "IsReadOnly", 0u },
                { "RequiresPhysicalPresence", 1u }
            });
            var pPp = new HpChargeProvider(ppWmi, zh);
            Assert.True(pPp.TryProbe(out _));
            var ppEx = Assert.Throws<BatteryControlException>(() =>
                pPp.ApplyTarget(pPp.GetRecommendedDefaultTarget(), TimeSpan.FromSeconds(5)));
            Assert.False(ppEx is RequiresElevationException);
            Assert.Equal(zh.T("ErrorPhysicalPresenceRequired"), ppEx.Message);
            Assert.Empty(ppWmi.InvokesByMethod("SetBIOSSetting"));

            var nonZeroWmi = CreateHpBhmWmi();
            nonZeroWmi.OnInvoke = call => new MethodResult { Value = 2u, Outputs = new Dictionary<string, object> { { "ReturnValue", 2u } } };
            var pNz = new HpChargeProvider(nonZeroWmi, zh);
            Assert.True(pNz.TryProbe(out _));
            var nzEx = Assert.Throws<BatteryControlException>(() =>
                pNz.ApplyTarget(pNz.GetRecommendedDefaultTarget(), TimeSpan.FromSeconds(5)));
            Assert.False(nzEx is RequiresElevationException);
            Assert.Contains("2", nzEx.Message);
            Assert.Single(nonZeroWmi.InvokesByMethod("SetBIOSSetting"));

            var outFallbackWmi = CreateHpBhmWmi();
            outFallbackWmi.OnInvoke = call => new MethodResult { Value = null, Outputs = new Dictionary<string, object> { { "ReturnValue", 4u } } };
            var pOut = new HpChargeProvider(outFallbackWmi, zh);
            Assert.True(pOut.TryProbe(out _));
            var outEx = Assert.Throws<BatteryControlException>(() =>
                pOut.ApplyTarget(pOut.GetRecommendedDefaultTarget(), TimeSpan.FromSeconds(5)));
            Assert.False(outEx is RequiresElevationException);

            ulong tick = 5000UL;
            var pendWmi = CreateHpBhmWmi();
            pendWmi.OnInvoke = call => new MethodResult { Value = 0u, Outputs = new Dictionary<string, object> { { "ReturnValue", 0u } } };
            var pPend = new HpChargeProvider(pendWmi, zh, tickCount64: () => tick);
            Assert.True(pPend.TryProbe(out _));
            var target = pPend.GetRecommendedDefaultTarget();
            var pendRes = pPend.ApplyTarget(target, TimeSpan.FromSeconds(5));
            Assert.Equal(ApplyStatus.PendingReboot, pendRes.Status);
            var s1 = pPend.ReadSnapshot();
            var s2 = pPend.ReadSnapshot();
            Assert.NotSame(s1, s2);
            Assert.Equal(target, s1.CurrentTarget);
            Assert.True(s1.IsPendingReboot);
            Assert.True(s2.IsPendingReboot);
            Assert.Single(pendWmi.InvokesByMethod("SetBIOSSetting"));

            tick = 10UL;
            var afterReboot = pPend.ReadSnapshot();
            Assert.False(afterReboot.IsPendingReboot);
            Assert.Equal("Let HP manage my battery charging", afterReboot.CurrentTarget.OptionId);

            var noneWmi = new FakeWmiGateway();
            noneWmi.SetManufacturer("HP Inc.");
            noneWmi.SetRows(NS_HP, "HP_BIOSEnumeration", new Dictionary<string, object>
            {
                { "Name", "Unrelated Setting" },
                { "Value", "Yes" },
                { "PossibleValues", new string[] { "Yes", "No" } }
            });
            noneWmi.SetRows(NS_HP, "HP_BIOSInteger", new Dictionary<string, object>
            {
                { "Name", "Other Integer" },
                { "Value", 50u },
                { "LowerBound", 20u },
                { "UpperBound", 100u }
            });
            var pNone = new HpChargeProvider(noneWmi, zh);
            Assert.True(pNone.TryProbe(out _));
            Assert.False(pNone.IsControlAvailable);
            Assert.False(string.IsNullOrWhiteSpace(pNone.GetUnavailableReasonText()));
            Assert.Null(pNone.GetFullChargeTarget());
            Assert.Empty(pNone.GetLimitOptions());
            var noneEx = Assert.Throws<BatteryControlException>(() =>
                pNone.ApplyTarget(new ProtectionTarget { Kind = "stop", StopPercent = 80 }, TimeSpan.FromSeconds(5)));
            Assert.False(noneEx is RequiresElevationException);
            Assert.Empty(noneWmi.InvokesByMethod("SetBIOSSetting"));
        }

        [Fact]
        public void HpGuards_FallbackToRowFlagsWhenBiosSettingQueryThrows_AndSettingQueryWinsWhenPresent()
        {
            var wmi = CreateHpBhmWmi();
            wmi.Tables[NS_HP + "|HP_BIOSEnumeration"][0]["IsReadOnly"] = 1u;
            wmi.OnQuery = (ns, cls) =>
            {
                if (string.Equals(cls, "HP_BIOSSetting", StringComparison.OrdinalIgnoreCase))
                {
                    throw new WmiGatewayException("HP_BIOSSetting denied", false);
                }
                return null;
            };
            var p = new HpChargeProvider(wmi, new Localizer("zh-CN"));
            Assert.True(p.TryProbe(out _));
            Assert.Throws<BatteryControlException>(() =>
                p.ApplyTarget(p.GetRecommendedDefaultTarget(), TimeSpan.FromSeconds(5)));
            Assert.Empty(wmi.InvokesByMethod("SetBIOSSetting"));

            wmi.Tables[NS_HP + "|HP_BIOSEnumeration"][0]["IsReadOnly"] = 0u;
            wmi.Tables[NS_HP + "|HP_BIOSEnumeration"][0]["RequiresPhysicalPresence"] = 1u;
            Assert.True(p.TryProbe(out _));
            var ppEx = Assert.Throws<BatteryControlException>(() =>
                p.ApplyTarget(p.GetRecommendedDefaultTarget(), TimeSpan.FromSeconds(5)));
            Assert.False(ppEx is RequiresElevationException);
            Assert.Empty(wmi.InvokesByMethod("SetBIOSSetting"));

            wmi.OnQuery = null;
            wmi.Tables[NS_HP + "|HP_BIOSEnumeration"][0]["IsReadOnly"] = 1u;
            wmi.Tables[NS_HP + "|HP_BIOSEnumeration"][0]["RequiresPhysicalPresence"] = 0u;
            EnableFakeSetBiosSettingAutoUpdate(wmi);
            Assert.True(p.TryProbe(out _));
            Assert.Equal(ApplyStatus.Applied, p.ApplyTarget(p.GetRecommendedDefaultTarget(), TimeSpan.FromSeconds(5)).Status);
            Assert.Single(wmi.InvokesByMethod("SetBIOSSetting"));
        }

        [Fact]
        public void HpWmiAccessDenied_ThrowsRequiresElevation()
        {
            var wmi = CreateHpBhmWmi();
            wmi.OnInvoke = call => throw new WmiGatewayException("access denied", true);
            var p = new HpChargeProvider(wmi, new Localizer("zh-CN"));
            Assert.True(p.TryProbe(out _));

            Assert.Throws<RequiresElevationException>(() =>
                p.ApplyTarget(p.GetRecommendedDefaultTarget(), TimeSpan.FromSeconds(5)));

            wmi.OnInvoke = call => throw new WmiGatewayException("some other wmi error", false);
            var otherEx = Assert.Throws<BatteryControlException>(() =>
                p.ApplyTarget(p.GetRecommendedDefaultTarget(), TimeSpan.FromSeconds(5)));
            Assert.False(otherEx is RequiresElevationException);
        }

        [Fact]
        public void HpBhmCandidatePriority_StrictWhitelistAndMissingStandardAndEnumPriorityOverInteger()
        {
            var wmi = new FakeWmiGateway();
            wmi.SetManufacturer("HP Inc.");
            wmi.SetRows(NS_HP, "HP_BIOSEnumeration", new Dictionary<string, object>
            {
                {
                    "Name", "Battery Health Charging"
                },
                {
                    "Value", "HP default"
                },
                {
                    "PossibleValues", new string[]
                    {
                        "Unrecognized HP value",
                        "HP default",
                        "Better battery health",
                        "Maximize battery health",
                        "Maximize my battery health"
                    }
                }
            });
            wmi.AddRow(NS_HP, "HP_BIOSEnumeration", new Dictionary<string, object>
            {
                { "Name", "Battery Health Manager" },
                { "Value", "Normal" },
                { "PossibleValues", new string[] { "Normal", "Maximize my battery health" } }
            });
            wmi.SetRows(NS_HP, "HP_BIOSInteger", new Dictionary<string, object>
            {
                { "Name", "Charge Threshold" },
                { "Value", "80" },
                { "LowerBound", 60u },
                { "UpperBound", 100u }
            });
            EnableFakeSetBiosSettingAutoUpdate(wmi);

            var p = new HpChargeProvider(wmi, new Localizer("zh-CN"));
            Assert.True(p.TryProbe(out _));
            var options = p.GetLimitOptions();
            Assert.Equal(2, options.Count);
            Assert.Equal("hp-health", options[0].Id);
            Assert.Equal("Maximize my battery health", options[0].Target.OptionId);
            Assert.Equal("hp-standard", options[1].Id);
            Assert.Equal("HP default", options[1].Target.OptionId);

            Assert.False(p.IsSupportedTarget(new ProtectionTarget { Kind = "mode", OptionId = "Unrecognized HP value" }));
            Assert.False(p.IsSupportedTarget(new ProtectionTarget { Kind = "stop", StopPercent = 80 }));

            Assert.Equal(ApplyStatus.Applied, p.ApplyTarget(options[0].Target, TimeSpan.FromSeconds(5)).Status);
            var call = Assert.Single(wmi.InvokesByMethod("SetBIOSSetting"));
            Assert.Equal("Battery Health Charging", call.NamedArgs["Name"]);
            Assert.Equal("Maximize my battery health", call.NamedArgs["Value"]);

            var noStdWmi = CreateHpBhmWmi(possibleValues: new string[] { "Maximize my battery health", "Something custom" });
            var pNoStd = new HpChargeProvider(noStdWmi, new Localizer("en-US"));
            Assert.True(pNoStd.TryProbe(out _));
            Assert.True(pNoStd.IsControlAvailable);
            var single = Assert.Single(pNoStd.GetLimitOptions());
            Assert.Equal("opt-0", single.RegionId);
            Assert.Equal("hp-health", single.Id);
            Assert.Null(pNoStd.GetFullChargeTarget());
            Assert.Equal("Maximize my battery health", pNoStd.GetRecommendedDefaultTarget().OptionId);

            var wrongBrand = CreateHpBhmWmi();
            wrongBrand.SetManufacturer("Dell Inc.");
            Assert.False(new HpChargeProvider(wrongBrand).TryProbe(out _));

            var hpEnumDenied = CreateHpBhmWmi();
            hpEnumDenied.OnQuery = (ns, cls) => throw new WmiGatewayException("denied", true);
            Assert.False(new HpChargeProvider(hpEnumDenied).TryProbe(out var deniedReason));
            Assert.False(string.IsNullOrEmpty(deniedReason));
        }

        [Fact]
        public void HpIntegerWhitelistPriority_SkipsRowsWithInvalidOrMissingBounds()
        {
            var wmi = new FakeWmiGateway();
            wmi.SetManufacturer("Hewlett-Packard Company");
            wmi.SetRows(NS_HP, "HP_BIOSEnumeration");
            wmi.SetRows(NS_HP, "HP_BIOSInteger",
                new Dictionary<string, object>
                {
                    { "Name", "Charge Limit" },
                    { "Value", "70" },
                    { "LowerBound", 50u },
                    { "UpperBound", 90u }
                },
                new Dictionary<string, object>
                {
                    { "Name", "Charge Threshold" },
                    { "Value", "70" },
                    { "UpperBound", 100u }
                },
                new Dictionary<string, object>
                {
                    { "Name", "Maximum Battery Charge" },
                    { "Value", "50" },
                    { "LowerBound", 40u },
                    { "UpperBound", 95u }
                });

            var p = new HpChargeProvider(wmi, new Localizer("zh-CN"));
            Assert.True(p.TryProbe(out _));
            Assert.True(p.IsControlAvailable);

            var options = p.GetLimitOptions();
            Assert.Equal(new int?[] { 60, 70, 80, 90 }, options.Select(o => o.Target.StopPercent).ToArray());
            Assert.True(p.IsSupportedTarget(new ProtectionTarget { Kind = "stop", StopPercent = 40 }));
            Assert.True(p.IsSupportedTarget(new ProtectionTarget { Kind = "stop", StopPercent = 95 }));
            Assert.False(p.IsSupportedTarget(new ProtectionTarget { Kind = "stop", StopPercent = 39 }));
            Assert.Equal(options[0].Target, p.GetRecommendedDefaultTarget());
            Assert.Equal(60, p.GetRecommendedDefaultTarget().StopPercent);
            Assert.Null(p.GetFullChargeTarget());

            var invalidBounds = CreateHpIntegerWmi("Charge Limit", 80u, 60u);
            var pInv = new HpChargeProvider(invalidBounds, new Localizer("zh-CN"));
            Assert.True(pInv.TryProbe(out _));
            Assert.False(pInv.IsControlAvailable);
        }

        [Fact]
        public void HpPending_ClearsWhenRealReadbackCatchesUp()
        {
            var wmi = CreateHpBhmWmi();
            bool blockUpdate = true;
            wmi.OnInvoke = call =>
            {
                if (string.Equals(call.Method, "SetBIOSSetting", StringComparison.OrdinalIgnoreCase) && !blockUpdate)
                {
                    UpdateHpEnumValue(wmi, WmiValues.AsString(call.NamedArgs["Name"]), WmiValues.AsString(call.NamedArgs["Value"]));
                }
                return new MethodResult { Value = 0u, Outputs = new Dictionary<string, object> { { "ReturnValue", 0u } } };
            };
            var p = new HpChargeProvider(wmi, new Localizer("zh-CN"));
            Assert.True(p.TryProbe(out _));
            var target = p.GetRecommendedDefaultTarget();

            Assert.Equal(ApplyStatus.PendingReboot, p.ApplyTarget(target, TimeSpan.FromSeconds(5)).Status);
            Assert.True(p.ReadSnapshot().IsPendingReboot);

            blockUpdate = false;
            UpdateHpEnumValue(wmi, "Battery Health Manager", "Maximize my battery health");
            var snap = p.ReadSnapshot();
            Assert.False(snap.IsPendingReboot);
            Assert.Equal(target, snap.CurrentTarget);
        }

        [Theory]
        [InlineData(92u, 100u)]
        [InlineData(21u, 59u)]
        [InlineData(71u, 79u)]
        public void HpNumericRangeWithoutPresetSteps_IsControlAvailableFalseAndOptionsEmpty(uint lower, uint upper)
        {
            var wmi = CreateHpIntegerWmi("Charge Threshold", lower, upper);
            var p = new HpChargeProvider(wmi, new Localizer("zh-CN"));

            Assert.True(p.TryProbe(out _));
            Assert.False(p.IsControlAvailable);
            Assert.Empty(p.GetLimitOptions());
            Assert.Null(p.GetFullChargeTarget());
            Assert.False(p.IsSupportedTarget(new ProtectionTarget { Kind = "stop", StopPercent = 80 }));

            var ex = Assert.Throws<BatteryControlException>(() =>
                p.ApplyTarget(new ProtectionTarget { Kind = "stop", StopPercent = 95 }, TimeSpan.FromSeconds(5)));
            Assert.False(ex is RequiresElevationException);
            Assert.Empty(wmi.InvokesByMethod("SetBIOSSetting"));
        }

        [Fact]
        public void ReadSnapshot_PrimaryEnumerationQueryThrows_WrapsInBatteryControlException()
        {
            var wmi = CreateHpBhmWmi();
            var p = new HpChargeProvider(wmi, new Localizer("zh-CN"));
            Assert.True(p.TryProbe(out _));

            wmi.OnQuery = (ns, cls) =>
            {
                if (string.Equals(cls, "HP_BIOSEnumeration", StringComparison.OrdinalIgnoreCase))
                {
                    throw new WmiGatewayException("enum primary read failed", false);
                }
                return null;
            };

            var ex = Assert.Throws<BatteryControlException>(() => p.ReadSnapshot());
            Assert.Equal(typeof(BatteryControlException), ex.GetType());
            Assert.Contains("enum primary read failed", ex.Message);
        }

        [Fact]
        public void ReadSnapshot_PrimaryIntegerQueryThrows_WrapsInBatteryControlException()
        {
            var wmi = CreateHpIntegerWmi("Charge Threshold", 60u, 100u);
            var p = new HpChargeProvider(wmi, new Localizer("zh-CN"));
            Assert.True(p.TryProbe(out _));

            wmi.OnQuery = (ns, cls) =>
            {
                if (string.Equals(cls, "HP_BIOSInteger", StringComparison.OrdinalIgnoreCase))
                {
                    throw new WmiGatewayException("int primary read failed", false);
                }
                return null;
            };

            var ex = Assert.Throws<BatteryControlException>(() => p.ReadSnapshot());
            Assert.Equal(typeof(BatteryControlException), ex.GetType());
            Assert.Contains("int primary read failed", ex.Message);
        }

        private static FakeWmiGateway CreateHpBhmWmi(string currentValue = "Let HP manage my battery charging", string[] possibleValues = null)
        {
            var wmi = new FakeWmiGateway();
            wmi.SetManufacturer("HP Inc.");
            wmi.SetRows(NS_HP, "HP_BIOSEnumeration", new Dictionary<string, object>
            {
                { "Name", "Battery Health Manager" },
                { "Value", currentValue },
                { "PossibleValues", possibleValues ?? new string[] { "Let HP manage my battery charging", "Maximize my battery health" } }
            });
            wmi.SetRows(NS_HP, "HP_BIOSSetting", new Dictionary<string, object>
            {
                { "Name", "Battery Health Manager" },
                { "IsReadOnly", 0u },
                { "RequiresPhysicalPresence", 0u }
            });
            wmi.SetRows(NS_HP, "HP_BIOSSettingInterface", new Dictionary<string, object> { { "Name", "HP_BIOSSettingInterface" } });
            wmi.SetRows(NS_HP, "HP_BIOSInteger");
            return wmi;
        }

        private static FakeWmiGateway CreateHpIntegerWmi(string name, uint lower, uint upper)
        {
            var wmi = new FakeWmiGateway();
            wmi.SetManufacturer("HP Inc.");
            wmi.SetRows(NS_HP, "HP_BIOSEnumeration");
            wmi.SetRows(NS_HP, "HP_BIOSInteger", new Dictionary<string, object>
            {
                { "Name", name },
                { "Value", WmiValues.AsString(lower) },
                { "LowerBound", lower },
                { "UpperBound", upper }
            });
            wmi.SetRows(NS_HP, "HP_BIOSSetting", new Dictionary<string, object>
            {
                { "Name", name },
                { "IsReadOnly", 0u },
                { "RequiresPhysicalPresence", 0u }
            });
            wmi.SetRows(NS_HP, "HP_BIOSSettingInterface", new Dictionary<string, object> { { "Name", "HP_BIOSSettingInterface" } });
            return wmi;
        }

        private static void EnableFakeSetBiosSettingAutoUpdate(FakeWmiGateway wmi)
        {
            wmi.OnInvoke = call =>
            {
                if (string.Equals(call.Method, "SetBIOSSetting", StringComparison.OrdinalIgnoreCase))
                {
                    var name = WmiValues.AsString(call.NamedArgs["Name"]);
                    var value = WmiValues.AsString(call.NamedArgs["Value"]);
                    UpdateHpEnumValue(wmi, name, value);

                    if (wmi.Tables.TryGetValue(NS_HP + "|HP_BIOSInteger", out var intRows))
                    {
                        foreach (var row in intRows)
                        {
                            if (string.Equals(WmiValues.AsString(row["Name"]), name, StringComparison.OrdinalIgnoreCase))
                            {
                                row["Value"] = value;
                            }
                        }
                    }
                }
                return new MethodResult
                {
                    Value = 0u,
                    Outputs = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { { "ReturnValue", 0u } }
                };
            };
        }

        private static void UpdateHpEnumValue(FakeWmiGateway wmi, string name, string value)
        {
            if (!wmi.Tables.TryGetValue(NS_HP + "|HP_BIOSEnumeration", out var rows))
            {
                return;
            }

            foreach (var row in rows)
            {
                if (string.Equals(WmiValues.AsString(row["Name"]), name, StringComparison.OrdinalIgnoreCase))
                {
                    row["Value"] = value;
                }
            }
        }
    }
}
