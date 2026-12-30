using System;
using System.Collections.Generic;
using System.Linq;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Localization;
using TopUpGuard.Providers.Asus;
using TopUpGuard.Providers.Dell;
using TopUpGuard.Providers.Fallback;
using TopUpGuard.Providers.Hp;
using TopUpGuard.Providers.Lenovo;
using TopUpGuard.Tests.Fakes;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class AsusAndFallbackProviderTests
    {
        private const string NS_WMI = "root\\wmi";
        private const string NS_CIMV2 = "root\\cimv2";
        private const string CLS_ATK = "AsusAtkWmi_WMNB";

        [Fact]
        public void AsusTryProbe_UsesGatewayHasMethodAndManufacturer()
        {
            var wmi = CreateAsusWmi();
            var p = new AsusChargeProvider(wmi, new Localizer("zh-CN"), acOnlineProvider: () => true);

            Assert.Equal("asus", p.VendorKey);
            Assert.Equal(SupportLevel.Experimental, p.SupportLevel);
            Assert.Equal(LimitControlStyle.OptionPills, p.ControlStyle);
            Assert.False(p.IsControlAvailable);

            wmi.Calls.Clear();
            Assert.True(p.TryProbe(out var reason));
            Assert.True(string.IsNullOrEmpty(reason));
            Assert.Empty(wmi.Calls);
            Assert.True(p.IsControlAvailable);

            var options = p.GetLimitOptions();
            Assert.Equal(4, options.Count);
            Assert.Equal(new[] { "opt-0", "opt-1", "opt-2", "opt-3" }, options.Select(o => o.RegionId).ToArray());
            Assert.Equal(new int?[] { 60, 70, 80, 100 }, options.Select(o => o.Target.StopPercent).ToArray());
            Assert.All(options, o =>
            {
                Assert.Equal("stop", o.Target.Kind);
                Assert.True(p.IsSupportedTarget(o.Target));
                Assert.False(string.IsNullOrWhiteSpace(o.Title));
                Assert.False(string.IsNullOrWhiteSpace(o.Subtitle));
            });

            wmi.SetMethods(NS_WMI, CLS_ATK, "DSTS");
            var missingDevs = new AsusChargeProvider(wmi, new Localizer("zh-CN"));
            wmi.Calls.Clear();
            Assert.False(missingDevs.TryProbe(out var reason2));
            Assert.False(string.IsNullOrWhiteSpace(reason2));
            Assert.False(missingDevs.IsControlAvailable);
            Assert.Empty(wmi.Calls);
        }

        [Fact]
        public void AsusTryProbe_RejectsWrongBrandMissingInstanceOrMissingMethods_WithoutInvoking()
        {
            var wrongBrand = CreateAsusWmi();
            wrongBrand.SetManufacturer("Dell Inc.");
            var pWrong = new AsusChargeProvider(wrongBrand);
            Assert.False(pWrong.TryProbe(out _));
            Assert.False(pWrong.IsControlAvailable);
            Assert.Empty(wrongBrand.Calls);

            var noInstance = CreateAsusWmi();
            noInstance.SetRows(NS_WMI, CLS_ATK);
            var pNoInstance = new AsusChargeProvider(noInstance);
            Assert.False(pNoInstance.TryProbe(out _));
            Assert.False(pNoInstance.IsControlAvailable);
            Assert.Empty(noInstance.Calls);

            var noDsts = CreateAsusWmi();
            noDsts.SetMethods(NS_WMI, CLS_ATK, "DEVS");
            Assert.False(new AsusChargeProvider(noDsts).TryProbe(out _));
            Assert.Empty(noDsts.Calls);

            var noMethods = CreateAsusWmi();
            noMethods.SetMethods(NS_WMI, CLS_ATK);
            Assert.False(new AsusChargeProvider(noMethods).TryProbe(out _));
            Assert.Empty(noMethods.Calls);

            var queryThrows = CreateAsusWmi();
            queryThrows.OnQuery = (ns, cls) => throw new WmiGatewayException("denied", true);
            var pThrow = new AsusChargeProvider(queryThrows);
            Assert.False(pThrow.TryProbe(out var reason));
            Assert.False(string.IsNullOrWhiteSpace(reason));
            Assert.False(pThrow.IsControlAvailable);
            Assert.Empty(queryThrows.Calls);
        }

        [Fact]
        public void AsusOptions_AndHints_AreLocalizedInChineseAndEnglish()
        {
            var zh = new Localizer("zh-CN");
            var en = new Localizer("en-US");
            var wmi = CreateAsusWmi();

            var pZh = new AsusChargeProvider(wmi, zh);
            Assert.True(pZh.TryProbe(out _));
            var pEn = new AsusChargeProvider(wmi, en);
            Assert.True(pEn.TryProbe(out _));

            var zhOptions = pZh.GetLimitOptions();
            var enOptions = pEn.GetLimitOptions();
            Assert.Equal(4, zhOptions.Count);
            Assert.Equal(4, enOptions.Count);
            for (int i = 0; i < 4; i++)
            {
                Assert.Equal(zhOptions[i].Target.StopPercent, enOptions[i].Target.StopPercent);
                Assert.Equal(zh.T("StopAtShort"), zhOptions[i].Subtitle);
                Assert.Equal(en.T("StopAtShort"), enOptions[i].Subtitle);
                Assert.NotEqual(zhOptions[i].Title, enOptions[i].Title);
                Assert.Contains(zhOptions[i].Target.StopPercent.Value.ToString(), zhOptions[i].Title);
                Assert.Contains(zhOptions[i].Target.StopPercent.Value.ToString(), enOptions[i].Title);
            }

            Assert.Equal(zh.T("AsusCardHint"), pZh.GetCardHintText());
            Assert.Equal(en.T("AsusCardHint"), pEn.GetCardHintText());
            Assert.Equal(zh.T("AsusUnavailableHint"), pZh.GetUnavailableReasonText());

            var notProbed = new AsusChargeProvider(wmi, en);
            Assert.False(notProbed.IsControlAvailable);
            Assert.False(string.IsNullOrWhiteSpace(notProbed.GetCardHintText()));
            Assert.False(string.IsNullOrWhiteSpace(notProbed.GetUnavailableReasonText()));
            Assert.Equal(80, pZh.GetRecommendedDefaultTarget().StopPercent);
        }

        [Fact]
        public void AsusDstsValidValue_ReturnsStopTargetWithCacheOnlyReadback_AndExactPositionalArgs()
        {
            var wmi = CreateAsusWmi();
            wmi.OnInvoke = call => string.Equals(call.Method, "DSTS", StringComparison.OrdinalIgnoreCase)
                ? new MethodResult { Value = 75u }
                : null;
            var p = new AsusChargeProvider(wmi, new Localizer("en-US"), acOnlineProvider: () => false);
            Assert.True(p.TryProbe(out _));

            var snap = p.ReadSnapshot();
            Assert.Equal(80, snap.Percent);
            Assert.True(snap.IsAcOnline == false);
            Assert.NotNull(snap.CurrentTarget);
            Assert.Equal("stop", snap.CurrentTarget.Kind);
            Assert.Equal(75, snap.CurrentTarget.StopPercent);
            Assert.Equal(ReadbackReliability.CacheOnlyReadback, snap.ReadbackReliability);
            Assert.False(snap.BlockWritesForUnknownState);

            var dsts = Assert.Single(wmi.InvokesByMethod("DSTS"));
            Assert.Equal(NS_WMI, dsts.Ns);
            Assert.Equal(CLS_ATK, dsts.Cls);
            Assert.NotNull(dsts.PositionalArgs);
            Assert.Single(dsts.PositionalArgs);
            Assert.Equal(0x00120057L, Convert.ToInt64(dsts.PositionalArgs[0]));

            wmi.OnInvoke = call => string.Equals(call.Method, "DSTS", StringComparison.OrdinalIgnoreCase)
                ? new MethodResult
                {
                    Value = null,
                    Outputs = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { ["ReturnValue"] = 65L }
                }
                : null;
            var snapOut = p.ReadSnapshot();
            Assert.Equal(65, snapOut.CurrentTarget.StopPercent);
            Assert.Equal(ReadbackReliability.CacheOnlyReadback, snapOut.ReadbackReliability);
            Assert.Equal(new ProtectionTarget { Kind = "stop", StopPercent = 65 }, snapOut.CurrentTarget);
            Assert.Equal(
                new ProtectionTarget { Kind = "stop", StopPercent = 60 },
                new AsusChargeProvider(CreateAsusWmi(), new Localizer("en-US")).GetLimitOptions()[0].Target);
        }

        [Theory]
        [InlineData(0L)]
        [InlineData(-5L)]
        [InlineData(0x80014u)]
        [InlineData("not-a-number")]
        [InlineData(null)]
        public void AsusDstsUnparseableValues_KeepBatteryInfoAndAllowManualWriteButBlockAutoAlignInput(object rawDsts)
        {
            var wmi = CreateAsusWmi();
            wmi.OnInvoke = call =>
            {
                if (string.Equals(call.Method, "DSTS", StringComparison.OrdinalIgnoreCase))
                {
                    return new MethodResult { Value = rawDsts };
                }
                return new MethodResult { Value = 1u };
            };

            var p = new AsusChargeProvider(wmi, new Localizer("zh-CN"), acOnlineProvider: () => true);
            Assert.True(p.TryProbe(out _));

            var before = p.ReadSnapshot();
            Assert.Equal(80, before.Percent);
            Assert.True(before.IsAcOnline == true);
            Assert.Null(before.CurrentTarget);
            Assert.Equal(ReadbackReliability.None, before.ReadbackReliability);
            Assert.False(before.BlockWritesForUnknownState);

            var write = p.ApplyTarget(new ProtectionTarget { Kind = "stop", StopPercent = 80 }, TimeSpan.FromSeconds(5));
            Assert.Equal(ApplyStatus.Applied, write.Status);
            Assert.True(write.IsReadbackCacheOnly);

            var after = p.ReadSnapshot();
            Assert.Equal(80, after.Percent);
            Assert.NotNull(after.CurrentTarget);
            Assert.Equal("stop", after.CurrentTarget.Kind);
            Assert.Equal(80, after.CurrentTarget.StopPercent);
            Assert.Equal(new ProtectionTarget { Kind = "stop", StopPercent = 80 }, after.CurrentTarget);
            Assert.Equal(ReadbackReliability.CacheOnlyReadback, after.ReadbackReliability);
            Assert.False(after.BlockWritesForUnknownState);
        }

        [Fact]
        public void AsusDstsErrorsAndBatteryQueryFailures_NeverLoseBatteryOrThrowUnexpectedly()
        {
            var wmi = CreateAsusWmi();
            bool failDsts = true;
            wmi.OnInvoke = call =>
            {
                if (string.Equals(call.Method, "DSTS", StringComparison.OrdinalIgnoreCase) && failDsts)
                {
                    throw new WmiGatewayException("atk offline", false);
                }
                return new MethodResult { Value = 1u };
            };
            var p = new AsusChargeProvider(wmi, new Localizer("zh-CN"), acOnlineProvider: () => throw new InvalidOperationException("ac fail"));
            Assert.True(p.TryProbe(out _));

            var before = p.ReadSnapshot();
            Assert.Equal(80, before.Percent);
            Assert.Null(before.IsAcOnline);
            Assert.Null(before.CurrentTarget);
            Assert.Equal(ReadbackReliability.None, before.ReadbackReliability);
            Assert.False(before.BlockWritesForUnknownState);

            Assert.Equal(ApplyStatus.Applied, p.ApplyTarget(new ProtectionTarget { Kind = "stop", StopPercent = 70 }, TimeSpan.FromSeconds(5)).Status);
            var cached = p.ReadSnapshot();
            Assert.Equal(70, cached.CurrentTarget.StopPercent);
            Assert.Equal(ReadbackReliability.CacheOnlyReadback, cached.ReadbackReliability);

            failDsts = false;
            wmi.OnInvoke = call => string.Equals(call.Method, "DSTS", StringComparison.OrdinalIgnoreCase)
                ? new MethodResult { Value = 60 }
                : null;
            wmi.OnQuery = (ns, cls) =>
            {
                if (string.Equals(cls, "Win32_Battery", StringComparison.OrdinalIgnoreCase))
                {
                    throw new WmiGatewayException("battery query failed", false);
                }
                return null;
            };
            var batFail = p.ReadSnapshot();
            Assert.Null(batFail.Percent);
            Assert.Equal(60, batFail.CurrentTarget.StopPercent);

            wmi.OnInvoke = call => throw new WmiGatewayException("0x80041003 denied", true);
            Assert.Throws<RequiresElevationException>(() => p.ReadSnapshot());
        }

        [Fact]
        public void AsusApply_PositionalArgsExactDeviceIdAndRangeGuard_AndPendingNone()
        {
            var wmi = CreateAsusWmi();
            wmi.OnInvoke = call => string.Equals(call.Method, "DEVS", StringComparison.OrdinalIgnoreCase)
                ? new MethodResult { Value = 1u, Outputs = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { ["ReturnValue"] = 1u } }
                : new MethodResult { Value = 0u };

            var p = new AsusChargeProvider(wmi, new Localizer("zh-CN"));
            var result = p.ApplyTarget(new ProtectionTarget { Kind = "stop", StopPercent = 80 }, TimeSpan.FromSeconds(5));
            Assert.Equal(ApplyStatus.Applied, result.Status);
            Assert.True(result.IsReadbackCacheOnly);

            var devs = Assert.Single(wmi.InvokesByMethod("DEVS"));
            Assert.Equal(NS_WMI, devs.Ns);
            Assert.Equal(CLS_ATK, devs.Cls);
            Assert.Null(devs.NamedArgs);
            Assert.NotNull(devs.PositionalArgs);
            Assert.Equal(2, devs.PositionalArgs.Length);
            Assert.Equal(0x00120057L, Convert.ToInt64(devs.PositionalArgs[0]));
            Assert.Equal(80L, Convert.ToInt64(devs.PositionalArgs[1]));

            var invalidTargets = new[]
            {
                new ProtectionTarget { Kind = "stop", StopPercent = 10 },
                new ProtectionTarget { Kind = "stop", StopPercent = 0 },
                new ProtectionTarget { Kind = "stop", StopPercent = 105 },
                new ProtectionTarget { Kind = "stop", StopPercent = 19 },
                new ProtectionTarget { Kind = "stop", StopPercent = 101 },
                new ProtectionTarget { Kind = "stop", StopPercent = null },
                new ProtectionTarget { Kind = "mode", OptionId = "stop:80", StopPercent = 80 },
                new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 80 },
                null
            };
            foreach (var invalid in invalidTargets)
            {
                Assert.False(p.IsSupportedTarget(invalid));
                var ex = Assert.Throws<BatteryControlException>(() => p.ApplyTarget(invalid, TimeSpan.FromSeconds(5)));
                Assert.False(ex is RequiresElevationException);
            }

            Assert.Single(wmi.InvokesByMethod("DEVS"));
            Assert.True(p.IsSupportedTarget(new ProtectionTarget { Kind = "stop", StopPercent = 20 }));
            Assert.True(p.IsSupportedTarget(new ProtectionTarget { Kind = "stop", StopPercent = 100 }));

            var full = p.GetFullChargeTarget();
            Assert.NotNull(full);
            Assert.Equal(100, full.StopPercent);
            Assert.True(p.IsSupportedTarget(full));

            var defaultWmi = CreateAsusWmi();
            var defaultResult = new AsusChargeProvider(defaultWmi).ApplyTarget(
                new ProtectionTarget { Kind = "stop", StopPercent = 60 }, TimeSpan.FromSeconds(1));
            Assert.Equal(ApplyStatus.Applied, defaultResult.Status);
            Assert.True(defaultResult.IsReadbackCacheOnly);
        }

        [Theory]
        [InlineData(-1L)]
        [InlineData(0xFFFFFFFFL)]
        [InlineData(0x80000000L)]
        [InlineData(0x80070005L)]
        public void AsusApply_ErrorReturnCodesThrowPlainBatteryControlException_WithoutUpdatingCache(long errorCode)
        {
            var wmi = CreateAsusWmi();
            object devsReturn = 0u;
            wmi.OnInvoke = call => string.Equals(call.Method, "DEVS", StringComparison.OrdinalIgnoreCase)
                ? new MethodResult { Value = devsReturn }
                : new MethodResult { Value = 0L };

            var p = new AsusChargeProvider(wmi, new Localizer("zh-CN"));
            Assert.Equal(ApplyStatus.Applied, p.ApplyTarget(new ProtectionTarget { Kind = "stop", StopPercent = 80 }, TimeSpan.FromSeconds(5)).Status);

            devsReturn = errorCode;
            var ex = Assert.Throws<BatteryControlException>(() =>
                p.ApplyTarget(new ProtectionTarget { Kind = "stop", StopPercent = 90 }, TimeSpan.FromSeconds(5)));
            Assert.Equal(typeof(BatteryControlException), ex.GetType());
            Assert.False(string.IsNullOrWhiteSpace(ex.Message));

            var snap = p.ReadSnapshot();
            Assert.Equal(80, snap.CurrentTarget.StopPercent);
            Assert.Equal(ReadbackReliability.CacheOnlyReadback, snap.ReadbackReliability);
        }

        [Fact]
        public void AsusApply_OutputReturnValueFallback_WorksForSuccessAndError()
        {
            var wmi = CreateAsusWmi();
            object outValue = 1u;
            wmi.OnInvoke = call => string.Equals(call.Method, "DEVS", StringComparison.OrdinalIgnoreCase)
                ? new MethodResult
                {
                    Value = null,
                    Outputs = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { ["ReturnValue"] = outValue }
                }
                : null;

            var p = new AsusChargeProvider(wmi);
            Assert.Equal(ApplyStatus.Applied, p.ApplyTarget(new ProtectionTarget { Kind = "stop", StopPercent = 80 }, TimeSpan.FromSeconds(5)).Status);

            outValue = unchecked((uint)-2);
            Assert.Throws<BatteryControlException>(() =>
                p.ApplyTarget(new ProtectionTarget { Kind = "stop", StopPercent = 90 }, TimeSpan.FromSeconds(5)));
        }

        [Fact]
        public void AsusAccessDenied_ThrowsRequiresElevation()
        {
            var wmi = CreateAsusWmi();
            wmi.OnInvoke = call => throw new WmiGatewayException("denied", true);
            var p = new AsusChargeProvider(wmi, new Localizer("en-US"));

            Assert.Throws<RequiresElevationException>(() =>
                p.ApplyTarget(new ProtectionTarget { Kind = "stop", StopPercent = 80 }, TimeSpan.FromSeconds(5)));
            Assert.Single(wmi.InvokesByMethod("DEVS"));

            wmi.OnInvoke = call => throw new WmiGatewayException("other failure", false);
            var plain = Assert.Throws<BatteryControlException>(() =>
                p.ApplyTarget(new ProtectionTarget { Kind = "stop", StopPercent = 80 }, TimeSpan.FromSeconds(5)));
            Assert.False(plain is RequiresElevationException);
        }

        [Fact]
        public void FallbackProvider_NeverWritesAndAlwaysReadOnly()
        {
            var wmi = new FakeWmiGateway();
            var p = new FallbackChargeProvider(wmi, acOnlineProvider: () => true);

            Assert.True(p.TryProbe(out var reason));
            Assert.Null(reason);
            Assert.False(p.IsControlAvailable);
            Assert.Equal("fallback", p.VendorKey);
            Assert.Equal(SupportLevel.ReadOnly, p.SupportLevel);
            Assert.Equal(LimitControlStyle.OptionPills, p.ControlStyle);
            Assert.Empty(p.GetLimitOptions());
            Assert.Null(p.GetFullChargeTarget());

            var recommended = p.GetRecommendedDefaultTarget();
            Assert.NotNull(recommended);
            Assert.Equal("stop", recommended.Kind);
            Assert.Equal(80, recommended.StopPercent);
            Assert.False(p.IsSupportedTarget(recommended));
            Assert.False(p.IsSupportedTarget(null));

            var autoL = new Localizer("auto");
            Assert.Equal(autoL.T("FallbackCardHint"), p.GetCardHintText());
            Assert.Equal(autoL.T("FallbackUnavailableHint"), p.GetUnavailableReasonText());

            var snap = p.ReadSnapshot();
            Assert.Null(snap.Percent);
            Assert.Null(snap.CurrentTarget);
            Assert.Equal(ReadbackReliability.None, snap.ReadbackReliability);
            Assert.False(snap.BlockWritesForUnknownState);

            var ex1 = Assert.Throws<BatteryControlException>(() =>
                p.ApplyTarget(new ProtectionTarget { Kind = "stop", StopPercent = 80 }, TimeSpan.FromSeconds(5)));
            Assert.Equal(typeof(BatteryControlException), ex1.GetType());
            Assert.False(string.IsNullOrWhiteSpace(ex1.Message));

            var ex2 = Assert.Throws<BatteryControlException>(() =>
                p.ApplyTarget(new ProtectionTarget { Kind = "mode", OptionId = "Normal" }, TimeSpan.FromSeconds(5)));
            Assert.Equal(typeof(BatteryControlException), ex2.GetType());
            Assert.Empty(wmi.Calls);
        }

        [Fact]
        public void FallbackReadSnapshot_ReadsBatteryPercentDesignCapacityAndAc_NeverThrowsOnQueryFailure()
        {
            var wmi = new FakeWmiGateway();
            wmi.SetRows(NS_CIMV2, "Win32_Battery", new Dictionary<string, object>
            {
                ["EstimatedChargeRemaining"] = 73u,
                ["DesignCapacity"] = 48000u,
                ["SerialNumber"] = "BATTERY_SN"
            });
            var p = new FallbackChargeProvider(wmi, acOnlineProvider: () => false);

            var snap = p.ReadSnapshot();
            Assert.Equal(73, snap.Percent);
            Assert.Equal(48000, snap.DesignCapacityMWh);
            Assert.True(snap.IsAcOnline == false);
            Assert.Null(snap.CurrentTarget);
            Assert.Equal(ReadbackReliability.None, snap.ReadbackReliability);
            Assert.False(snap.BlockWritesForUnknownState);
            Assert.Empty(wmi.Calls);

            wmi.OnQuery = (ns, cls) => throw new WmiGatewayException("battery denied", true);
            var throwingAc = new FallbackChargeProvider(wmi, acOnlineProvider: () => throw new InvalidOperationException("ac denied"));
            var empty = throwingAc.ReadSnapshot();
            Assert.Null(empty.Percent);
            Assert.Null(empty.IsAcOnline);
            Assert.Null(empty.CurrentTarget);
            Assert.Equal(ReadbackReliability.None, empty.ReadbackReliability);
            Assert.False(empty.BlockWritesForUnknownState);
            Assert.Empty(wmi.Calls);
        }

        public static FallbackChargeProvider CreateWithSharedLocalizer(IWmiGateway wmi, ILocalizer localizer)
        {
            return new FallbackChargeProvider(wmi, acOnlineProvider: () => true, localizer: localizer);
        }

        [Fact]
        public void FallbackProvider_WithSharedLocalizer_SwitchesCardHintAndReasonBetweenZhAndEn()
        {
            var wmi = new FakeWmiGateway();
            wmi.SetRows(NS_CIMV2, "Win32_Battery", new Dictionary<string, object>
            {
                ["EstimatedChargeRemaining"] = 73u,
                ["DesignCapacity"] = 48000u
            });
            var shared = new Localizer("zh-CN");
            var p = CreateWithSharedLocalizer(wmi, shared);

            Assert.False(p.IsControlAvailable);
            Assert.Equal(SupportLevel.ReadOnly, p.SupportLevel);
            var zhHint = p.GetCardHintText();
            var zhReason = p.GetUnavailableReasonText();
            Assert.Equal(shared.T("FallbackCardHint"), zhHint);
            Assert.Equal(shared.T("FallbackUnavailableHint"), zhReason);

            shared.ApplyPreference("en-US");
            var enHint = p.GetCardHintText();
            var enReason = p.GetUnavailableReasonText();
            Assert.Equal(shared.T("FallbackCardHint"), enHint);
            Assert.Equal(shared.T("FallbackUnavailableHint"), enReason);
            Assert.NotEqual(zhHint, enHint);
            Assert.NotEqual(zhReason, enReason);
            Assert.DoesNotMatch("[\\u4e00-\\u9fff]", enHint);
            Assert.DoesNotMatch("[\\u4e00-\\u9fff]", enReason);

            shared.ApplyPreference("zh-CN");
            Assert.Equal(zhHint, p.GetCardHintText());
            Assert.Equal(zhReason, p.GetUnavailableReasonText());
        }

        [Fact]
        public void ProviderRegistry_SelectFallback_PassesSharedLocalizerToFallbackProvider()
        {
            var wmi = new FakeWmiGateway();
            wmi.SetRows(NS_CIMV2, "Win32_ComputerSystem", new Dictionary<string, object>
            {
                ["Manufacturer"] = "Unbranded OEM",
                ["Model"] = "Generic Model"
            });
            wmi.SetRows(NS_CIMV2, "Win32_Battery", new Dictionary<string, object>
            {
                ["EstimatedChargeRemaining"] = 61u
            });
            var shared = new Localizer("zh-CN");

            var selected = ProviderRegistry.Select(wmi, shared);
            Assert.IsType<FallbackChargeProvider>(selected);
            Assert.Equal(shared.T("FallbackUnavailableHint"), selected.GetUnavailableReasonText());
            Assert.Equal(shared.T("FallbackCardHint"), selected.GetCardHintText());

            shared.ApplyPreference("en-US");
            Assert.Equal(shared.T("FallbackUnavailableHint"), selected.GetUnavailableReasonText());
            Assert.Equal(shared.T("FallbackCardHint"), selected.GetCardHintText());
            Assert.DoesNotMatch("[\\u4e00-\\u9fff]", selected.GetUnavailableReasonText());
            Assert.DoesNotMatch("[\\u4e00-\\u9fff]", selected.GetCardHintText());
        }

        [Fact]
        public void ProviderRegistry_DefaultFactory_BuildsAllFourRealProviders()
        {
            var wmi = new FakeWmiGateway();
            var localizer = new Localizer("zh-CN");

            var defaults = ProviderRegistry.CreateDefaultCandidates(wmi, localizer);
            Assert.Equal(4, defaults.Count);
            Assert.Equal(new[] { "lenovo", "dell", "hp", "asus" }, defaults.Select(d => d.VendorKey).ToArray());
            Assert.IsType<LenovoChargeProvider>(defaults[0]);
            Assert.IsType<DellChargeProvider>(defaults[1]);
            Assert.IsType<HpChargeProvider>(defaults[2]);
            Assert.IsType<AsusChargeProvider>(defaults[3]);

            var defaultsDefaultArgs = ProviderRegistry.CreateDefaultCandidates(wmi);
            Assert.Equal(4, defaultsDefaultArgs.Count);

            wmi.SetManufacturer("Dell Inc.");
            var selectedDell = ProviderRegistry.Select(wmi, localizer);
            var dell = Assert.IsType<DellChargeProvider>(selectedDell);
            Assert.Equal("dell", dell.VendorKey);
            Assert.False(dell.IsControlAvailable);
            Assert.Empty(dell.GetLimitOptions());

            var asusWmi = CreateAsusWmi();
            asusWmi.Calls.Clear();
            var selectedAsus = ProviderRegistry.Select(asusWmi, localizer);
            Assert.IsType<AsusChargeProvider>(selectedAsus);
            Assert.True(selectedAsus.IsControlAvailable);
            Assert.Empty(asusWmi.Calls);
        }

        private static FakeWmiGateway CreateAsusWmi()
        {
            var wmi = new FakeWmiGateway();
            wmi.SetManufacturer("ASUSTeK COMPUTER INC.");
            wmi.SetRows(NS_WMI, CLS_ATK, new Dictionary<string, object>
            {
                ["Name"] = "AsusAtkWmi_WMNB"
            });
            wmi.SetMethods(NS_WMI, CLS_ATK, "DEVS", "DSTS");
            wmi.SetRows(NS_CIMV2, "Win32_Battery", new Dictionary<string, object>
            {
                ["EstimatedChargeRemaining"] = 80
            });
            return wmi;
        }
    }
}
