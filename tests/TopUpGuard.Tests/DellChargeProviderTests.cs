using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Localization;
using TopUpGuard.Providers.Dell;
using TopUpGuard.Providers.Lenovo;
using TopUpGuard.Tests.Fakes;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class DellChargeProviderTests
    {
        private const string NS_BIOS = "root\\dcim\\sysman\\biosattributes";
        private const string NS_SEC = "root\\dcim\\sysman\\wmisecurity";

        [Fact]
        public void TryProbe_MixedCimTypes_PossibleValueAsStringArrayAndUintFlags()
        {
            var wmi = CreateDellWmi(new string[] { "Standard", "Express", "Auto", "Custom" });
            EnableFakeSetAttributeAutoUpdate(wmi);
            var l = new Localizer("zh-CN");
            var p = new DellChargeProvider(wmi, l);

            Assert.True(p.TryProbe(out var reason));
            Assert.True(string.IsNullOrEmpty(reason));
            Assert.Equal("dell", p.VendorKey);
            Assert.Equal(SupportLevel.Experimental, p.SupportLevel);
            Assert.Equal(LimitControlStyle.ChargeRange, p.ControlStyle);
            Assert.True(p.IsControlAvailable);

            var applyMode = p.ApplyTarget(new ProtectionTarget { Kind = "mode", OptionId = "Express" }, TimeSpan.FromSeconds(5));
            Assert.Equal(ApplyStatus.Applied, applyMode.Status);

            var modeCall = Assert.Single(wmi.InvokesByMethod("SetAttribute"));
            Assert.Equal(NS_BIOS, modeCall.Ns);
            Assert.Equal("BIOSAttributeInterface", modeCall.Cls);
            Assert.NotNull(modeCall.NamedArgs);
            Assert.Equal(5, modeCall.NamedArgs.Count);
            Assert.True(modeCall.NamedArgs.ContainsKey("AttributeName"));
            Assert.True(modeCall.NamedArgs.ContainsKey("AttributeValue"));
            Assert.True(modeCall.NamedArgs.ContainsKey("SecType"));
            Assert.True(modeCall.NamedArgs.ContainsKey("SecHandle"));
            Assert.True(modeCall.NamedArgs.ContainsKey("SecHndCount"));
            Assert.Equal((uint)0, modeCall.NamedArgs["SecType"]);
            Assert.Equal((uint)0, modeCall.NamedArgs["SecHndCount"]);
            Assert.Equal(new byte[0], Assert.IsType<byte[]>(modeCall.NamedArgs["SecHandle"]));
            Assert.Equal("PrimaryBattChargeCfg", modeCall.NamedArgs["AttributeName"]);
            Assert.Equal("Express", modeCall.NamedArgs["AttributeValue"]);

            Assert.Equal("Express", p.ReadSnapshot().CurrentTarget.OptionId);

            var options = p.GetLimitOptions();
            Assert.Equal(
                new[] { "range-standard", "stop-60", "stop-70", "stop-80", "stop-90", "start-40", "start-50", "start-60" },
                options.Select(o => o.RegionId));
            Assert.All(options, o => Assert.Equal(o.RegionId, o.Id));

            var stopSlot = options.First(o => o.RegionId == "stop-80");
            Assert.Equal("range", stopSlot.Target.Kind);
            Assert.Null(stopSlot.Target.StartPercent);
            Assert.Equal(80, stopSlot.Target.StopPercent);
            Assert.False(p.IsSupportedTarget(stopSlot.Target));

            var startSlot = options.First(o => o.RegionId == "start-50");
            Assert.Equal("range", startSlot.Target.Kind);
            Assert.Equal(50, startSlot.Target.StartPercent);
            Assert.Null(startSlot.Target.StopPercent);

            Assert.Equal("mode", options[0].Target.Kind);
            Assert.Equal("Standard", options[0].Target.OptionId);
            Assert.True(p.IsSupportedTarget(options[0].Target));

            wmi.Calls.Clear();
            var rangeResult = p.ApplyTarget(new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 80 }, TimeSpan.FromSeconds(5));
            Assert.Equal(ApplyStatus.Applied, rangeResult.Status);
            var firstRangeCalls = wmi.InvokesByMethod("SetAttribute").ToList();
            Assert.Equal("PrimaryBattChargeCfg", firstRangeCalls[0].NamedArgs["AttributeName"]);
            Assert.Equal("Custom", firstRangeCalls[0].NamedArgs["AttributeValue"]);

            SetIntegerCurrent(wmi, "CustomChargeStart", "40");
            SetIntegerCurrent(wmi, "CustomChargeStop", "90");
            wmi.Calls.Clear();
            var range2 = p.ApplyTarget(new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 80 }, TimeSpan.FromSeconds(5));
            Assert.Equal(ApplyStatus.Applied, range2.Status);
            var writtenAttrs = wmi.InvokesByMethod("SetAttribute").Select(c => WmiValues.AsString(c.NamedArgs["AttributeName"])).ToList();
            Assert.DoesNotContain("PrimaryBattChargeCfg", writtenAttrs);
            Assert.Contains("CustomChargeStart", writtenAttrs);
            Assert.Contains("CustomChargeStop", writtenAttrs);
            Assert.Equal(new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 80 }, p.ReadSnapshot().CurrentTarget);
        }

        [Fact]
        public void PasswordSet_IsOne_BlocksBeforeSetAttribute_ThrowsPlainExceptionNotElevation()
        {
            var wmi = CreateDellWmi(new string[] { "Standard", "Express", "Custom" });
            wmi.SetRows(NS_SEC, "PasswordObject", new Dictionary<string, object>
            {
                { "NameId", "Admin" },
                { "IsPasswordSet", 1u }
            });
            var p = new DellChargeProvider(wmi, new Localizer("zh-CN"));
            Assert.True(p.TryProbe(out _));

            var ex = Assert.Throws<BatteryControlException>(() =>
                p.ApplyTarget(new ProtectionTarget { Kind = "mode", OptionId = "Standard" }, TimeSpan.FromSeconds(5)));
            Assert.False(ex is RequiresElevationException);
            Assert.Equal(new Localizer("zh-CN").T("ErrorBiosPasswordProtected"), ex.Message);
            Assert.Empty(wmi.InvokesByMethod("SetAttribute"));

            var exRange = Assert.Throws<BatteryControlException>(() =>
                p.ApplyTarget(new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 80 }, TimeSpan.FromSeconds(5)));
            Assert.False(exRange is RequiresElevationException);
            Assert.Empty(wmi.InvokesByMethod("SetAttribute"));
        }

        [Fact]
        public void PasswordQueryFails_Status3_ThrowsElevation_ButStatus2ThrowsPlain()
        {
            foreach (var queryThrows in new[] { true, false })
            {
                uint status = 3u;
                var wmi = CreateDellWmi(new string[] { "Standard", "Express", "Custom" });
                wmi.OnInvoke = call => string.Equals(call.Method, "SetAttribute", StringComparison.OrdinalIgnoreCase)
                    ? new MethodResult
                    {
                        Outputs = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["Status"] = status
                        }
                    }
                    : null;

                if (queryThrows)
                {
                    wmi.OnQuery = (ns, cls) =>
                    {
                        if (string.Equals(cls, "PasswordObject", StringComparison.OrdinalIgnoreCase))
                        {
                            throw new WmiGatewayException("denied", true);
                        }
                        return null;
                    };
                }
                else
                {
                    wmi.SetRows(NS_SEC, "PasswordObject");
                }

                var p = new DellChargeProvider(wmi, new Localizer("en-US"));
                Assert.True(p.TryProbe(out _));

                var elev = Assert.Throws<RequiresElevationException>(() =>
                    p.ApplyTarget(new ProtectionTarget { Kind = "mode", OptionId = "Express" }, TimeSpan.FromSeconds(5)));
                Assert.NotNull(elev.Message);
                Assert.Single(wmi.InvokesByMethod("SetAttribute"));

                status = 2u;
                var plain = Assert.Throws<BatteryControlException>(() =>
                    p.ApplyTarget(new ProtectionTarget { Kind = "mode", OptionId = "Express" }, TimeSpan.FromSeconds(5)));
                Assert.False(plain is RequiresElevationException);
                Assert.Contains("2", plain.Message);
                Assert.Equal(2, wmi.InvokesByMethod("SetAttribute").Count());
            }

            var noAdminRow = CreateDellWmi(new string[] { "Standard", "Custom" });
            noAdminRow.SetRows(NS_SEC, "PasswordObject", new Dictionary<string, object>
            {
                { "NameId", "Power" },
                { "IsPasswordSet", 1u }
            });
            noAdminRow.OnInvoke = call => StatusResult(3u);
            var pUnknown = new DellChargeProvider(noAdminRow, new Localizer("zh-CN"));
            Assert.True(pUnknown.TryProbe(out _));
            Assert.Throws<RequiresElevationException>(() =>
                pUnknown.ApplyTarget(new ProtectionTarget { Kind = "mode", OptionId = "Standard" }, TimeSpan.FromSeconds(5)));
        }

        [Fact]
        public void PasswordIsZero_Status3ThrowsElevation_AccessDeniedWrapped()
        {
            var wmi = CreateDellWmi(new string[] { "Standard", "Express" });
            wmi.OnInvoke = call => StatusResult(3u);
            var p = new DellChargeProvider(wmi, new Localizer("zh-CN"));
            Assert.True(p.TryProbe(out _));
            Assert.Throws<RequiresElevationException>(() =>
                p.ApplyTarget(new ProtectionTarget { Kind = "mode", OptionId = "Express" }, TimeSpan.FromSeconds(5)));

            wmi.OnInvoke = call => throw new WmiGatewayException("0x80041003", true);
            Assert.Throws<RequiresElevationException>(() =>
                p.ApplyTarget(new ProtectionTarget { Kind = "mode", OptionId = "Express" }, TimeSpan.FromSeconds(5)));
        }

        [Fact]
        public void NoCustomEnumValues_SwitchesToOptionPillsAndSupportsModeTargets()
        {
            var wmi = CreateDellWmi(new string[] { "Standard", "Express", "Auto" });
            EnableFakeSetAttributeAutoUpdate(wmi);
            var l = new Localizer("en-US");
            var p = new DellChargeProvider(wmi, l);

            Assert.True(p.TryProbe(out _));
            Assert.Equal(LimitControlStyle.OptionPills, p.ControlStyle);
            Assert.True(p.IsControlAvailable);

            var options = p.GetLimitOptions();
            Assert.Equal(3, options.Count);
            Assert.Equal(new[] { "opt-0", "opt-1", "opt-2" }, options.Select(o => o.RegionId));
            Assert.Equal(new[] { "Standard", "Express", "Auto" }, options.Select(o => o.Target.OptionId));
            Assert.Equal(l.T("OptTitleStandard"), options[0].Title);
            Assert.Equal(l.T("OptTitleExpress"), options[1].Title);
            Assert.Equal(l.T("OptTitleAuto"), options[2].Title);

            Assert.True(p.IsSupportedTarget(new ProtectionTarget { Kind = "mode", OptionId = "Express" }));
            Assert.False(p.IsSupportedTarget(new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 80 }));

            var result = p.ApplyTarget(new ProtectionTarget { Kind = "mode", OptionId = "Express" }, TimeSpan.FromSeconds(5));
            Assert.Equal(ApplyStatus.Applied, result.Status);
            var call = Assert.Single(wmi.InvokesByMethod("SetAttribute"));
            Assert.Equal("Express", call.NamedArgs["AttributeValue"]);
            Assert.Equal("PrimaryBattChargeCfg", call.NamedArgs["AttributeName"]);
            Assert.Equal("Express", p.ReadSnapshot().CurrentTarget.OptionId);

            Assert.NotNull(p.GetFullChargeTarget());
            Assert.Equal("Standard", p.GetFullChargeTarget().OptionId);
            Assert.NotNull(p.GetRecommendedDefaultTarget());
            Assert.False(string.IsNullOrEmpty(p.GetCardHintText()));
        }

        [Fact]
        public void RangeBoundsAndOrder_ValidationRejectsInvalidWritesAndOrdersDynamicSequence()
        {
            var wmi = CreateDellWmi(new string[] { "Standard", "Custom" }, currentCfg: "Custom", start: "60", stop: "90");
            wmi.SetRows(NS_BIOS, "IntegerAttribute",
                new Dictionary<string, object>
                {
                    { "AttributeName", "CustomChargeStart" },
                    { "CurrentValue", "60" },
                    { "LowerBound", 50u }
                },
                new Dictionary<string, object>
                {
                    { "AttributeName", "CustomChargeStop" },
                    { "CurrentValue", "90" }
                });
            EnableFakeSetAttributeAutoUpdate(wmi);
            var p = new DellChargeProvider(wmi, new Localizer("zh-CN"));
            Assert.True(p.TryProbe(out _));

            Assert.False(p.IsSupportedTarget(new ProtectionTarget { Kind = "range", StartPercent = 40, StopPercent = 80 }));
            Assert.True(p.IsSupportedTarget(new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 80 }));
            Assert.False(p.IsSupportedTarget(new ProtectionTarget { Kind = "range", StartPercent = 80, StopPercent = 80 }));
            Assert.False(p.IsSupportedTarget(new ProtectionTarget { Kind = "range", StartPercent = 90, StopPercent = 50 }));
            Assert.False(p.IsSupportedTarget(new ProtectionTarget { Kind = "range", StartPercent = null, StopPercent = 80 }));

            var badEx = Assert.Throws<BatteryControlException>(() =>
                p.ApplyTarget(new ProtectionTarget { Kind = "range", StartPercent = 40, StopPercent = 80 }, TimeSpan.FromSeconds(5)));
            Assert.False(badEx is RequiresElevationException);
            Assert.Empty(wmi.InvokesByMethod("SetAttribute"));

            SetIntegerCurrent(wmi, "CustomChargeStart", "60");
            SetIntegerCurrent(wmi, "CustomChargeStop", "90");
            wmi.Calls.Clear();
            var up = p.ApplyTarget(new ProtectionTarget { Kind = "range", StartPercent = 70, StopPercent = 80 }, TimeSpan.FromSeconds(5));
            Assert.Equal(ApplyStatus.Applied, up.Status);
            var upNames = wmi.InvokesByMethod("SetAttribute").Select(c => WmiValues.AsString(c.NamedArgs["AttributeName"])).ToList();
            Assert.Equal(new[] { "CustomChargeStop", "CustomChargeStart" }, upNames);

            SetIntegerCurrent(wmi, "CustomChargeStart", "70");
            SetIntegerCurrent(wmi, "CustomChargeStop", "90");
            wmi.Calls.Clear();
            var down = p.ApplyTarget(new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 60 }, TimeSpan.FromSeconds(5));
            Assert.Equal(ApplyStatus.Applied, down.Status);
            var downNames = wmi.InvokesByMethod("SetAttribute").Select(c => WmiValues.AsString(c.NamedArgs["AttributeName"])).ToList();
            Assert.Equal(new[] { "CustomChargeStart", "CustomChargeStop" }, downNames);

            wmi.SetRows(NS_BIOS, "EnumerationAttribute", new Dictionary<string, object>
            {
                { "AttributeName", "PrimaryBattChargeCfg" },
                { "CurrentValue", "Standard" },
                { "PossibleValue", new string[] { "Standard", "Custom" } }
            });
            SetIntegerCurrent(wmi, "CustomChargeStart", "70");
            SetIntegerCurrent(wmi, "CustomChargeStop", "90");
            wmi.Calls.Clear();
            var toCustom = p.ApplyTarget(new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 80 }, TimeSpan.FromSeconds(5));
            Assert.Equal(ApplyStatus.Applied, toCustom.Status);
            var cfgCalls = wmi.InvokesByMethod("SetAttribute").ToList();
            Assert.Equal(3, cfgCalls.Count);
            Assert.Equal("PrimaryBattChargeCfg", cfgCalls[0].NamedArgs["AttributeName"]);
            Assert.Equal("Custom", cfgCalls[0].NamedArgs["AttributeValue"]);
        }

        [Fact]
        public void ApplyTarget_ReadbackMatchReturnsApplied_PendingReturnsPendingAndSuppressesRewritesAcrossTicks()
        {
            ulong tick = 10000UL;
            var wmi = CreateDellWmi(new string[] { "Standard", "Custom" }, currentCfg: "Custom", start: "60", stop: "90");
            var p = new DellChargeProvider(wmi, new Localizer("zh-CN"), tickCount64: () => tick, acOnlineProvider: () => true);
            Assert.True(p.TryProbe(out _));

            EnableFakeSetAttributeAutoUpdate(wmi);
            var target = new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 80 };
            var applied = p.ApplyTarget(target, TimeSpan.FromSeconds(5));
            Assert.Equal(ApplyStatus.Applied, applied.Status);
            Assert.False(p.ReadSnapshot().IsPendingReboot);
            Assert.Equal(target, p.ReadSnapshot().CurrentTarget);

            SetIntegerCurrent(wmi, "CustomChargeStart", "60");
            SetIntegerCurrent(wmi, "CustomChargeStop", "90");
            var writesBeforePending = wmi.InvokesByMethod("SetAttribute").Count();
            wmi.OnInvoke = call =>
            {
                if (string.Equals(call.Method, "SetAttribute", StringComparison.OrdinalIgnoreCase))
                {
                    var cfgRow = wmi.Tables[NS_BIOS + "|EnumerationAttribute"][0];
                    cfgRow["IsChangePending"] = true;
                    return StatusResult(0u);
                }
                return null;
            };

            var pending = p.ApplyTarget(target, TimeSpan.FromSeconds(5));
            Assert.Equal(ApplyStatus.PendingReboot, pending.Status);
            int writesAfterPendingApply = wmi.InvokesByMethod("SetAttribute").Count();
            Assert.True(writesAfterPendingApply > writesBeforePending);

            var snap1 = p.ReadSnapshot();
            var snap2 = p.ReadSnapshot();
            Assert.NotSame(snap1, snap2);
            Assert.Equal(target, snap1.CurrentTarget);
            Assert.Equal(target, snap2.CurrentTarget);
            Assert.True(snap1.IsPendingReboot);
            Assert.True(snap2.IsPendingReboot);
            Assert.True(snap1.IsAcOnline == true);
            Assert.Equal(writesAfterPendingApply, wmi.InvokesByMethod("SetAttribute").Count());

            tick = 500UL;
            var afterReboot = p.ReadSnapshot();
            Assert.False(afterReboot.IsPendingReboot);
            Assert.NotEqual(target, afterReboot.CurrentTarget);
            Assert.Equal(60, afterReboot.CurrentTarget.StartPercent);
            Assert.Equal(90, afterReboot.CurrentTarget.StopPercent);

            wmi.OnInvoke = call =>
            {
                if (string.Equals(call.Method, "SetAttribute", StringComparison.OrdinalIgnoreCase))
                {
                    var cfgRow = wmi.Tables[NS_BIOS + "|EnumerationAttribute"][0];
                    cfgRow["IsChangePending"] = false;
                    return StatusResult(0u);
                }
                return null;
            };
            tick = 2000UL;
            Assert.Equal(ApplyStatus.PendingReboot, p.ApplyTarget(target, TimeSpan.FromSeconds(5)).Status);
            Assert.True(p.ReadSnapshot().IsPendingReboot);

            EnableFakeSetAttributeAutoUpdate(wmi);
            ApplySetAttributeToFakeTables(wmi, "CustomChargeStart", "50");
            ApplySetAttributeToFakeTables(wmi, "CustomChargeStop", "80");
            ApplySetAttributeToFakeTables(wmi, "PrimaryBattChargeCfg", "Custom");
            var caughtUp = p.ReadSnapshot();
            Assert.False(caughtUp.IsPendingReboot);
            Assert.Equal(target, caughtUp.CurrentTarget);
        }

        [Fact]
        public void ReadbackQueryThrowsAfterStatusZero_TreatedAsPendingNotException()
        {
            var wmi = CreateDellWmi(new string[] { "Standard", "Custom" }, currentCfg: "Custom", start: "60", stop: "90");
            bool failReadback = false;
            wmi.OnQuery = (ns, cls) =>
            {
                if (failReadback && string.Equals(cls, "EnumerationAttribute", StringComparison.OrdinalIgnoreCase))
                {
                    throw new WmiGatewayException("readback glitch", false);
                }
                return null;
            };
            wmi.OnInvoke = call => StatusResult(0u);
            var p = new DellChargeProvider(wmi, new Localizer("zh-CN"));
            Assert.True(p.TryProbe(out _));

            failReadback = true;
            var result = p.ApplyTarget(new ProtectionTarget { Kind = "mode", OptionId = "Standard" }, TimeSpan.FromSeconds(5));
            Assert.Equal(ApplyStatus.PendingReboot, result.Status);
        }

        [Fact]
        public void IsControlAvailable_FalseWhenNoValidTarget_AndWhenCustomBoundsLeaveNothing()
        {
            foreach (var possible in new[]
            {
                new string[0],
                new string[] { "SomeOtherBiosValue" },
                new string[] { "Custom" }
            })
            {
                var wmi = CreateDellWmi(possible, currentCfg: "Custom", start: "95", stop: "40");
                wmi.SetRows(NS_BIOS, "IntegerAttribute",
                    new Dictionary<string, object>
                    {
                        { "AttributeName", "CustomChargeStart" },
                        { "CurrentValue", "95" },
                        { "LowerBound", 90u },
                        { "UpperBound", 95u }
                    },
                    new Dictionary<string, object>
                    {
                        { "AttributeName", "CustomChargeStop" },
                        { "CurrentValue", "40" },
                        { "LowerBound", 20u },
                        { "UpperBound", 60u }
                    });
                var p = new DellChargeProvider(wmi, new Localizer("zh-CN"));

                Assert.True(p.TryProbe(out _));
                Assert.False(p.IsControlAvailable);
                Assert.Empty(p.GetLimitOptions());
                Assert.False(p.IsSupportedTarget(new ProtectionTarget { Kind = "mode", OptionId = "Custom" }));
                Assert.False(p.IsSupportedTarget(new ProtectionTarget { Kind = "range", StartPercent = 90, StopPercent = 95 }));
                Assert.Null(p.GetFullChargeTarget());
                Assert.False(string.IsNullOrWhiteSpace(p.GetUnavailableReasonText()));

                var ex = Assert.Throws<BatteryControlException>(() =>
                    p.ApplyTarget(new ProtectionTarget { Kind = "range", StartPercent = 90, StopPercent = 95 }, TimeSpan.FromSeconds(5)));
                Assert.False(ex is RequiresElevationException);
                var exMode = Assert.Throws<BatteryControlException>(() =>
                    p.ApplyTarget(new ProtectionTarget { Kind = "mode", OptionId = "Custom" }, TimeSpan.FromSeconds(5)));
                Assert.False(exMode is RequiresElevationException);
                Assert.Empty(wmi.InvokesByMethod("SetAttribute"));
            }
        }

        [Fact]
        public void CustomBoundsLeaveNoValidPair_FallsBackToOptionPillsWhenPresetModeWritable()
        {
            var wmi = CreateDellWmi(new string[] { "Express", "Custom" }, currentCfg: "Express", start: "95", stop: "40");
            wmi.SetRows(NS_BIOS, "IntegerAttribute",
                new Dictionary<string, object>
                {
                    { "AttributeName", "CustomChargeStart" },
                    { "CurrentValue", "95" },
                    { "LowerBound", 90u },
                    { "UpperBound", 100u }
                },
                new Dictionary<string, object>
                {
                    { "AttributeName", "CustomChargeStop" },
                    { "CurrentValue", "40" },
                    { "LowerBound", 20u },
                    { "UpperBound", 60u }
                });
            var p = new DellChargeProvider(wmi, new Localizer("zh-CN"));
            Assert.True(p.TryProbe(out _));
            Assert.True(p.IsControlAvailable);
            Assert.Equal(LimitControlStyle.OptionPills, p.ControlStyle);
            var opt = Assert.Single(p.GetLimitOptions());
            Assert.Equal("opt-0", opt.RegionId);
            Assert.Equal("Express", opt.Target.OptionId);
            Assert.Null(p.GetFullChargeTarget());
            Assert.Equal("Express", p.GetRecommendedDefaultTarget().OptionId);
        }

        [Fact]
        public void TryProbe_WrongBrandOrEnumerationQueryThrows_ReturnsFalse()
        {
            var wrongBrand = CreateDellWmi(new string[] { "Standard" });
            wrongBrand.SetManufacturer("HP Inc.");
            var pWrong = new DellChargeProvider(wrongBrand, new Localizer("zh-CN"));
            Assert.False(pWrong.TryProbe(out var reason1));
            Assert.False(string.IsNullOrEmpty(reason1));
            Assert.False(pWrong.IsControlAvailable);

            var throwing = CreateDellWmi(new string[] { "Standard" });
            throwing.OnQuery = (ns, cls) =>
            {
                if (string.Equals(cls, "EnumerationAttribute", StringComparison.OrdinalIgnoreCase))
                {
                    throw new WmiGatewayException("no namespace", false);
                }
                return null;
            };
            var pThrow = new DellChargeProvider(throwing, new Localizer("zh-CN"));
            Assert.False(pThrow.TryProbe(out var reason2));
            Assert.False(string.IsNullOrEmpty(reason2));
            Assert.False(pThrow.IsControlAvailable);
        }

        [Fact]
        public void ChargeRangeSlots_FilterByBoundsAndKeepRegionIdsAligned()
        {
            var wmi = CreateDellWmi(new string[] { "Standard", "Custom" });
            wmi.SetRows(NS_BIOS, "IntegerAttribute",
                new Dictionary<string, object>
                {
                    { "AttributeName", "CustomChargeStart" },
                    { "CurrentValue", "50" },
                    { "LowerBound", 45u },
                    { "UpperBound", 55u }
                },
                new Dictionary<string, object>
                {
                    { "AttributeName", "CustomChargeStop" },
                    { "CurrentValue", "70" },
                    { "LowerBound", 40u },
                    { "UpperBound", 75u }
                });
            var p = new DellChargeProvider(wmi, new Localizer("zh-CN"));
            Assert.True(p.TryProbe(out _));
            Assert.Equal(LimitControlStyle.ChargeRange, p.ControlStyle);

            var options = p.GetLimitOptions();
            Assert.Equal(new[] { "range-standard", "stop-60", "stop-70", "start-50" }, options.Select(o => o.RegionId));

            var wmiNoCandidateSlots = CreateDellWmi(new string[] { "Standard", "Custom" });
            wmiNoCandidateSlots.SetRows(NS_BIOS, "IntegerAttribute",
                new Dictionary<string, object>
                {
                    { "AttributeName", "CustomChargeStart" },
                    { "CurrentValue", "43" },
                    { "LowerBound", 43u },
                    { "UpperBound", 48u }
                },
                new Dictionary<string, object>
                {
                    { "AttributeName", "CustomChargeStop" },
                    { "CurrentValue", "46" },
                    { "LowerBound", 45u },
                    { "UpperBound", 49u }
                });
            var p2 = new DellChargeProvider(wmiNoCandidateSlots, new Localizer("zh-CN"));
            Assert.True(p2.TryProbe(out _));
            Assert.True(p2.IsControlAvailable);
            Assert.Equal(LimitControlStyle.ChargeRange, p2.ControlStyle);
            var opt2 = Assert.Single(p2.GetLimitOptions());
            Assert.Equal("range-standard", opt2.RegionId);
            Assert.True(p2.IsSupportedTarget(new ProtectionTarget { Kind = "range", StartPercent = 43, StopPercent = 45 }));
        }

        [Fact]
        public void GetFullChargeAndRecommendedDefault_NonNullRulesAndBoundsFallbacks()
        {
            var noStandard = CreateDellWmi(new string[] { "Custom", "Express" });
            var p1 = new DellChargeProvider(noStandard, new Localizer("zh-CN"));
            Assert.True(p1.TryProbe(out _));
            var full1 = p1.GetFullChargeTarget();
            Assert.NotNull(full1);
            Assert.Equal("range", full1.Kind);
            Assert.Equal(50, full1.StartPercent);
            Assert.Equal(100, full1.StopPercent);
            Assert.True(p1.IsSupportedTarget(full1));
            Assert.Equal(new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 80 }, p1.GetRecommendedDefaultTarget());

            var cappedStop = CreateDellWmi(new string[] { "Custom", "Express" });
            cappedStop.SetRows(NS_BIOS, "IntegerAttribute",
                new Dictionary<string, object> { { "AttributeName", "CustomChargeStart" }, { "CurrentValue", "50" }, { "LowerBound", 20u }, { "UpperBound", 90u } },
                new Dictionary<string, object> { { "AttributeName", "CustomChargeStop" }, { "CurrentValue", "80" }, { "LowerBound", 20u }, { "UpperBound", 90u } });
            var p2 = new DellChargeProvider(cappedStop, new Localizer("zh-CN"));
            Assert.True(p2.TryProbe(out _));
            Assert.Null(p2.GetFullChargeTarget());
            Assert.Equal(new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 80 }, p2.GetRecommendedDefaultTarget());

            var narrowStart = CreateDellWmi(new string[] { "Custom" });
            narrowStart.SetRows(NS_BIOS, "IntegerAttribute",
                new Dictionary<string, object> { { "AttributeName", "CustomChargeStart" }, { "CurrentValue", "65" }, { "LowerBound", 65u }, { "UpperBound", 75u } },
                new Dictionary<string, object> { { "AttributeName", "CustomChargeStop" }, { "CurrentValue", "80" }, { "LowerBound", 20u }, { "UpperBound", 100u } });
            var p3 = new DellChargeProvider(narrowStart, new Localizer("zh-CN"));
            Assert.True(p3.TryProbe(out _));
            var rec3 = p3.GetRecommendedDefaultTarget();
            Assert.NotNull(rec3);
            Assert.True(p3.IsSupportedTarget(rec3));
            var full3 = p3.GetFullChargeTarget();
            Assert.NotNull(full3);
            Assert.True(full3.StartPercent < 100 && full3.StopPercent == 100);
            Assert.True(p3.IsSupportedTarget(full3));
        }

        [Fact]
        public void NormalizeBounds_ClampsToValidRange()
        {
            var wmi = CreateDellWmi(new string[] { "Custom" });
            wmi.SetRows(NS_BIOS, "IntegerAttribute",
                new Dictionary<string, object> { { "AttributeName", "CustomChargeStart" }, { "CurrentValue", "50" }, { "LowerBound", 0u }, { "UpperBound", 110u } },
                new Dictionary<string, object> { { "AttributeName", "CustomChargeStop" }, { "CurrentValue", "80" }, { "LowerBound", 5u }, { "UpperBound", 150u } });
            var p = new DellChargeProvider(wmi, new Localizer("zh-CN"));
            Assert.True(p.TryProbe(out _));
            Assert.True(p.IsControlAvailable);

            Assert.False(p.IsSupportedTarget(new ProtectionTarget { Kind = "range", StartPercent = 15, StopPercent = 80 }));
            Assert.False(p.IsSupportedTarget(new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 105 }));
            Assert.True(p.IsSupportedTarget(new ProtectionTarget { Kind = "range", StartPercent = 20, StopPercent = 100 }));

            var rec = p.GetRecommendedDefaultTarget();
            Assert.NotNull(rec);
            Assert.InRange(rec.StartPercent.Value, 20, 100);
            Assert.InRange(rec.StopPercent.Value, 20, 100);
            Assert.True(rec.StartPercent.Value < rec.StopPercent.Value);

            var full = p.GetFullChargeTarget();
            Assert.NotNull(full);
            Assert.NotNull(full.StopPercent);
            Assert.NotNull(full.StartPercent);
            Assert.True(full.StartPercent.Value >= 20 && full.StartPercent.Value < full.StopPercent.Value);
            Assert.True(full.StopPercent.Value <= 100);
        }

        [Fact]
        public void LocalizationEnglishStrings_ProduceEnglishTitles()
        {
            var wmi = CreateDellWmi(new string[] { "Standard", "Custom" });
            var en = new Localizer("en-US");
            var p = new DellChargeProvider(wmi, en);
            Assert.True(p.TryProbe(out _));
            var options = p.GetLimitOptions();
            Assert.Equal("Standard", options[0].Title);
            Assert.Equal(en.T("StopAtShort"), options.First(o => o.RegionId == "stop-60").Subtitle);
        }

        [Fact]
        public void SetAttribute_StatusMissingFromOutputs_FallsBackToValueProperty()
        {
            uint statusValue = 3u;
            var wmi = CreateDellWmi(new string[] { "Standard", "Express" }, currentCfg: "Standard");
            wmi.OnInvoke = call => string.Equals(call.Method, "SetAttribute", StringComparison.OrdinalIgnoreCase)
                ? new MethodResult
                {
                    Value = statusValue,
                    Outputs = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                }
                : null;

            var p = new DellChargeProvider(wmi, new Localizer("zh-CN"));
            Assert.True(p.TryProbe(out _));

            Assert.Throws<RequiresElevationException>(() =>
                p.ApplyTarget(new ProtectionTarget { Kind = "mode", OptionId = "Standard" }, TimeSpan.FromSeconds(5)));
            Assert.Single(wmi.InvokesByMethod("SetAttribute"));

            statusValue = 2u;
            var plain = Assert.Throws<BatteryControlException>(() =>
                p.ApplyTarget(new ProtectionTarget { Kind = "mode", OptionId = "Standard" }, TimeSpan.FromSeconds(5)));
            Assert.False(plain is RequiresElevationException);
            Assert.Contains("2", plain.Message);

            statusValue = 0u;
            var ok = p.ApplyTarget(new ProtectionTarget { Kind = "mode", OptionId = "Standard" }, TimeSpan.FromSeconds(5));
            Assert.Equal(ApplyStatus.Applied, ok.Status);
            Assert.Equal(3, wmi.InvokesByMethod("SetAttribute").Count());
        }

        private static MethodResult StatusResult(uint status)
        {
            return new MethodResult
            {
                Value = null,
                Outputs = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Status"] = status
                }
            };
        }

        private static FakeWmiGateway CreateDellWmi(string[] possibleValues, string currentCfg = "Custom", string start = "60", string stop = "90")
        {
            var wmi = new FakeWmiGateway();
            wmi.SetManufacturer("Dell Inc.");
            wmi.SetRows(NS_BIOS, "EnumerationAttribute",
                new Dictionary<string, object>
                {
                    { "AttributeName", "PrimaryBattChargeCfg" },
                    { "CurrentValue", currentCfg },
                    { "PossibleValue", possibleValues }
                },
                new Dictionary<string, object>
                {
                    { "AttributeName", "OtherSetting" },
                    { "CurrentValue", "A" },
                    { "PossibleValue", new string[] { "A", "Custom" } }
                });

            if (start != null)
            {
                wmi.AddRow(NS_BIOS, "IntegerAttribute", new Dictionary<string, object>
                {
                    { "AttributeName", "CustomChargeStart" },
                    { "CurrentValue", start }
                });
            }

            if (stop != null)
            {
                wmi.AddRow(NS_BIOS, "IntegerAttribute", new Dictionary<string, object>
                {
                    { "AttributeName", "CustomChargeStop" },
                    { "CurrentValue", stop }
                });
            }

            wmi.SetRows(NS_BIOS, "BIOSAttributeInterface", new Dictionary<string, object> { { "Name", "iface" } });
            wmi.SetRows(NS_SEC, "PasswordObject", new Dictionary<string, object>
            {
                { "NameId", "Admin" },
                { "IsPasswordSet", 0u }
            });
            return wmi;
        }

        private static void EnableFakeSetAttributeAutoUpdate(FakeWmiGateway wmi)
        {
            wmi.OnInvoke = call =>
            {
                if (string.Equals(call.Method, "SetAttribute", StringComparison.OrdinalIgnoreCase))
                {
                    ApplySetAttributeToFakeTables(
                        wmi,
                        WmiValues.AsString(call.NamedArgs["AttributeName"]),
                        WmiValues.AsString(call.NamedArgs["AttributeValue"]));
                    return StatusResult(0u);
                }
                return null;
            };
        }

        private static void ApplySetAttributeToFakeTables(FakeWmiGateway wmi, string attributeName, string value)
        {
            if (string.Equals(attributeName, "PrimaryBattChargeCfg", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var row in wmi.Tables[NS_BIOS + "|EnumerationAttribute"])
                {
                    if (string.Equals(WmiValues.AsString(row["AttributeName"]), "PrimaryBattChargeCfg", StringComparison.OrdinalIgnoreCase))
                    {
                        row["CurrentValue"] = value;
                        row["IsChangePending"] = false;
                    }
                }
                return;
            }

            if (wmi.Tables.TryGetValue(NS_BIOS + "|IntegerAttribute", out var intRows))
            {
                foreach (var row in intRows)
                {
                    if (string.Equals(WmiValues.AsString(row["AttributeName"]), attributeName, StringComparison.OrdinalIgnoreCase))
                    {
                        row["CurrentValue"] = value;
                    }
                }
            }
        }

        private static void SetIntegerCurrent(FakeWmiGateway wmi, string attributeName, string value)
        {
            foreach (var row in wmi.Tables[NS_BIOS + "|IntegerAttribute"])
            {
                if (string.Equals(WmiValues.AsString(row["AttributeName"]), attributeName, StringComparison.OrdinalIgnoreCase))
                {
                    row["CurrentValue"] = value;
                }
            }
        }
    }

    public sealed class T4CarriedCoverageTests
    {
        [Fact]
        public void SystemManagementWmiGateway_GetOwnerOwnProcessAndMissingPid_ReadOnlyPipelineWorks()
        {
            var gateway = new SystemManagementWmiGateway();
            uint ownPid = (uint)Process.GetCurrentProcess().Id;

            var result = gateway.InvokeByName(
                "root\\cimv2", "Win32_Process", "ProcessId", ownPid, "GetOwner", new Dictionary<string, object>());

            Assert.NotNull(result);
            Assert.NotNull(result.Outputs);
            Assert.True(result.Outputs.ContainsKey("User") || result.Outputs.ContainsKey("Domain"));

            var ex = Assert.Throws<WmiGatewayException>(() => gateway.InvokeByName(
                "root\\cimv2", "Win32_Process", "ProcessId", 0x7FFFFFFFu, "GetOwner", new Dictionary<string, object>()));
            Assert.False(ex.IsAccessDenied);
        }

        [Fact]
        public void LenovoProvider_TryProbePositive_TempAddinDllPresentWithoutLoading()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "topupguard-t4-addin-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tempDir);
                File.WriteAllBytes(Path.Combine(tempDir, "IdeaBatteryAgent.dll"), new byte[0]);

                var p = new LenovoChargeProvider(
                    inner: null,
                    localizer: new Localizer("zh-CN"),
                    addinDirResolver: () => tempDir);

                Assert.True(p.TryProbe(out var reason));
                Assert.True(string.IsNullOrEmpty(reason));
                Assert.True(p.IsControlAvailable);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, true);
                }
            }
        }

        [Fact]
        public void FakeWmiGateway_StoresOrdinalIgnoreCaseRowCopiesWithoutSharingReferences()
        {
            var wmi = new FakeWmiGateway();
            var source = new Dictionary<string, object>(StringComparer.Ordinal) { { "AttributeName", "Custom" } };
            wmi.SetRows("ns", "Cls", source);
            wmi.AddRow("ns", "Cls", new Dictionary<string, object> { { "AttributeName", "Second" } });

            source["AttributeName"] = "MutatedOutside";
            source["Extra"] = 1;

            var rows = wmi.Query("NS", "cls");
            Assert.Equal(2, rows.Count);
            Assert.Equal("Custom", WmiValues.GetStringProp(rows[0], "attributename"));
            Assert.Null(WmiValues.GetProp(rows[0], "Extra"));

            wmi.Tables["ns|Cls"][0]["AttributeName"] = "ChangedInside";
            Assert.Equal("MutatedOutside", source["AttributeName"]);
        }
    }
}
