using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Localization;
using TopUpGuard.Providers.Dell;
using TopUpGuard.Providers.Fallback;
using TopUpGuard.Providers.Lenovo;
using TopUpGuard.Tests.Fakes;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class LenovoAndRegistryProviderTests
    {
        [Fact]
        public void LenovoProvider_WithInjectedFakeController_MapsModesAndOptionsWithout7580Hardcode()
        {
            foreach (var culture in new[] { "zh-CN", "en-US" })
            {
                var inner = new StubLenovoInner
                {
                    Mode = ChargeMode.Conservation,
                    SupportedModes = new List<ChargeMode> { ChargeMode.Normal, ChargeMode.Conservation, ChargeMode.RapidCharge }
                };
                var p = new LenovoChargeProvider(
                    inner: inner,
                    localizer: new Localizer(culture),
                    addinDirResolver: () => throw new DirectoryNotFoundException("must not resolve when inner injected"));

                Assert.True(p.TryProbe(out var reason));
                Assert.Null(reason);
                p.EnsureInitialized();
                Assert.True(p.IsControlAvailable);
                Assert.Equal(LimitControlStyle.VendorModes, p.ControlStyle);
                Assert.Equal(SupportLevel.Verified, p.SupportLevel);

                var options = p.GetLimitOptions();
                Assert.Equal(3, options.Count);
                Assert.Equal(new[] { "mode-conservation", "mode-normal", "mode-rapid" }, options.Select(o => o.RegionId));
                foreach (var o in options)
                {
                    Assert.DoesNotContain("75–80", o.Title);
                    Assert.DoesNotContain("75-80", o.Title);
                    Assert.DoesNotContain("75%", o.Title);
                    Assert.DoesNotContain("75–80", o.Subtitle);
                    Assert.DoesNotContain("75-80", o.Subtitle);
                    Assert.DoesNotContain("75%", o.Subtitle);
                }

                var hint = p.GetCardHintText();
                Assert.DoesNotContain("75–80", hint);
                Assert.DoesNotContain("75-80", hint);
                Assert.DoesNotContain("75%", hint);

                Assert.Equal("Storage", p.GetRecommendedDefaultTarget().OptionId);
                Assert.Equal("Normal", p.GetFullChargeTarget().OptionId);

                Assert.True(p.IsSupportedTarget(new ProtectionTarget { Kind = "mode", OptionId = "Storage" }));
                Assert.True(p.IsSupportedTarget(new ProtectionTarget { Kind = "mode", OptionId = "storage" }));
                Assert.False(p.IsSupportedTarget(new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 80 }));
                Assert.False(p.IsSupportedTarget(null));

                var apply = p.ApplyTarget(new ProtectionTarget { Kind = "mode", OptionId = "Normal" }, TimeSpan.FromSeconds(4));
                Assert.Equal(ApplyStatus.Applied, apply.Status);
                Assert.Equal(new[] { ChargeMode.Normal }, inner.WrittenModes);
                Assert.Equal(TimeSpan.FromSeconds(4), inner.Timeouts[0]);

                var currentSnap = p.ReadSnapshot();
                Assert.Equal("Normal", currentSnap.CurrentTarget.OptionId);
                Assert.Equal("Normal", currentSnap.ActiveOptionId);
                Assert.False(currentSnap.BlockWritesForUnknownState);

                inner.Mode = ChargeMode.Unknown;
                var snap = p.ReadSnapshot();
                Assert.True(snap.BlockWritesForUnknownState);
                Assert.Null(snap.CurrentTarget);
                Assert.Null(snap.ActiveOptionId);
                Assert.Equal(64, snap.Percent);
                Assert.True(snap.IsAcOnline == true);
                Assert.True(snap.IsChargingNow == true);
                Assert.Equal(12, snap.CycleCount);
                Assert.Equal(31, snap.TemperatureC);
                Assert.Equal(16000, snap.VoltageMv);
                Assert.Equal(50000, snap.DesignCapacityMWh);
                Assert.Equal(45000, snap.FullChargeCapacityMWh);
                Assert.Equal(25.5, snap.PowerWatts);
                Assert.Equal(ReadbackReliability.VerifiedReadback, snap.ReadbackReliability);
                Assert.False(snap.IsPendingReboot);
            }
        }

        [Fact]
        public void LenovoProvider_WithoutAddinDirectory_TryProbeReturnsFalseCleanly()
        {
            var throwing = new LenovoChargeProvider(
                inner: null,
                localizer: new Localizer("zh-CN"),
                addinDirResolver: () => throw new DirectoryNotFoundException("no addin"));

            Assert.False(throwing.TryProbe(out var reason));
            Assert.False(string.IsNullOrEmpty(reason));
            Assert.False(throwing.IsControlAvailable);
            Assert.False(string.IsNullOrEmpty(throwing.GetUnavailableReasonText()));

            var missingDllDir = Path.Combine(Path.GetTempPath(), "topupguard-missing-addin-" + Guid.NewGuid().ToString("N"));
            var noDll = new LenovoChargeProvider(
                inner: null,
                localizer: new Localizer("en-US"),
                addinDirResolver: () => missingDllDir);
            Assert.False(noDll.TryProbe(out var reason2));
            Assert.False(string.IsNullOrEmpty(reason2));
            Assert.False(noDll.IsControlAvailable);
        }

        [Fact]
        public void LenovoProvider_FiltersUnsupportedModesAndVerifiesReadback()
        {
            var inner = new StubLenovoInner
            {
                Mode = ChargeMode.Normal,
                SupportedModes = new List<ChargeMode> { ChargeMode.Normal }
            };
            var p = new LenovoChargeProvider(inner: inner, localizer: new Localizer("zh-CN"));
            Assert.True(p.TryProbe(out _));
            p.EnsureInitialized();

            var options = p.GetLimitOptions();
            Assert.Single(options);
            Assert.Equal("mode-normal", options[0].RegionId);
            Assert.True(p.IsSupportedTarget(new ProtectionTarget { Kind = "mode", OptionId = "Normal" }));
            Assert.False(p.IsSupportedTarget(new ProtectionTarget { Kind = "mode", OptionId = "Storage" }));
            Assert.Equal("Normal", p.GetRecommendedDefaultTarget().OptionId);

            Assert.Throws<BatteryControlException>(() =>
            {
                p.ApplyTarget(new ProtectionTarget { Kind = "mode", OptionId = "Storage" }, TimeSpan.FromSeconds(1));
            });
            Assert.Empty(inner.WrittenModes);

            inner.Mode = ChargeMode.RapidCharge;
            inner.ApplyWriteToMode = false;
            Assert.Throws<BatteryControlException>(() =>
            {
                p.ApplyTarget(new ProtectionTarget { Kind = "mode", OptionId = "Normal" }, TimeSpan.FromSeconds(1));
            });
        }

        [Fact]
        public void ProviderRegistry_SelectsOnlyBrandMatchingCandidate_AndFallsBackOtherwise()
        {
            AssertBrandSelectsOnly("LENOVO", "lenovo");
            AssertBrandSelectsOnly("Dell Inc.", "dell");
            AssertBrandSelectsOnly("HP Inc.", "hp");
            AssertBrandSelectsOnly("Hewlett-Packard Company", "hp");
            AssertBrandSelectsOnly("ASUSTeK COMPUTER INC.", "asus");

            var (wmi, candidates, lenovo, dell, hp, asus, fallback) = BuildCandidates();
            wmi.SetManufacturer("LENOVO");
            lenovo.ProbeResult = false;

            var selectedFallback = ProviderRegistry.Select(wmi, new Localizer("zh-CN"), candidates);
            Assert.Same(fallback, selectedFallback);
            Assert.Equal(1, lenovo.ProbeCallCount);
            Assert.Equal(0, dell.ProbeCallCount);
            Assert.Equal(0, hp.ProbeCallCount);
            Assert.Equal(0, asus.ProbeCallCount);
            Assert.Equal(0, fallback.ProbeCallCount);

            var (wmi2, candidates2, lenovo2, dell2, hp2, asus2, fallback2) = BuildCandidates();
            wmi2.SetManufacturer("Microsoft Corporation");
            Assert.Same(fallback2, ProviderRegistry.Select(wmi2, new Localizer("zh-CN"), candidates2));
            Assert.Equal(0, lenovo2.ProbeCallCount);
            Assert.Equal(0, dell2.ProbeCallCount);
            Assert.Equal(0, hp2.ProbeCallCount);
            Assert.Equal(0, asus2.ProbeCallCount);
            Assert.Equal(0, fallback2.ProbeCallCount);

            var (wmi3, candidates3, lenovo3, dell3, hp3, asus3, fallback3) = BuildCandidates();
            wmi3.SetManufacturer("LENOVO");
            wmi3.OnQuery = (ns, cls) =>
            {
                throw new WmiGatewayException("query denied", true);
            };
            Assert.Same(fallback3, ProviderRegistry.Select(wmi3, new Localizer("zh-CN"), candidates3));
            Assert.Equal(0, lenovo3.ProbeCallCount);
            Assert.Equal(0, dell3.ProbeCallCount);
            Assert.Equal(0, hp3.ProbeCallCount);
            Assert.Equal(0, asus3.ProbeCallCount);

            var (wmi4, candidates4, lenovo4, dell4, _, _, fallback4) = BuildCandidates();
            wmi4.SetManufacturer("LENOVO");
            lenovo4.ProbeAction = () => throw new InvalidOperationException("probe crashed");
            Assert.Same(fallback4, ProviderRegistry.Select(wmi4, new Localizer("zh-CN"), candidates4));
            Assert.Equal(1, lenovo4.ProbeCallCount);
            Assert.Equal(0, dell4.ProbeCallCount);

            var (wmi5, _, _, _, _, _, fallback5) = BuildCandidates();
            wmi5.SetManufacturer("LENOVO");
            Assert.Same(fallback5, ProviderRegistry.Select(wmi5, new Localizer("zh-CN"), new IChargeControlProvider[] { fallback5 }));
            Assert.Equal(0, fallback5.ProbeCallCount);
        }

        [Fact]
        public void ProviderRegistry_CreateDefaultCandidatesAndNullCandidatesSelect_BuildsFourBrandsAndFallsBack()
        {
            var wmi = new FakeWmiGateway();
            var defaults = ProviderRegistry.CreateDefaultCandidates(wmi, new Localizer("zh-CN"));
            Assert.Equal(4, defaults.Count);
            Assert.Equal(new[] { "lenovo", "dell", "hp", "asus" }, defaults.Select(d => d.VendorKey).ToArray());
            Assert.IsType<LenovoChargeProvider>(defaults[0]);

            wmi.SetManufacturer("Dell Inc.");
            var dellReadOnly = ProviderRegistry.Select(wmi, new Localizer("zh-CN"));
            Assert.IsType<DellChargeProvider>(dellReadOnly);
            Assert.Equal("dell", dellReadOnly.VendorKey);
            Assert.False(dellReadOnly.IsControlAvailable);

            var wmiDellProbeFail = new FakeWmiGateway();
            wmiDellProbeFail.SetManufacturer("Dell Inc.");
            wmiDellProbeFail.OnQuery = (ns, cls) =>
            {
                if (string.Equals(cls, "EnumerationAttribute", StringComparison.OrdinalIgnoreCase))
                {
                    throw new WmiGatewayException("namespace missing", false);
                }
                return null;
            };
            var dellFallback = ProviderRegistry.Select(wmiDellProbeFail, new Localizer("zh-CN"));
            Assert.IsType<FallbackChargeProvider>(dellFallback);
            Assert.Equal("fallback", dellFallback.VendorKey);
            Assert.False(dellFallback.IsControlAvailable);

            wmi.SetManufacturer("Microsoft Corporation");
            var selected = ProviderRegistry.Select(wmi, new Localizer("zh-CN"));
            Assert.NotNull(selected);
            Assert.Equal("fallback", selected.VendorKey);
            Assert.False(selected.IsControlAvailable);

            var explicitFallback = new FakeProvider { VendorKey = "fallback", ProbeResult = true };
            Assert.Same(explicitFallback, ProviderRegistry.Select(wmi, new Localizer("zh-CN"),
                new IChargeControlProvider[] { new FakeProvider { VendorKey = "dell" }, explicitFallback }));
            Assert.Equal(0, explicitFallback.ProbeCallCount);
        }

        [Fact]
        public void FakeProvider_FollowsLedgerContract()
        {
            var fake = new FakeProvider();
            Assert.Equal("fake", fake.VendorKey);
            Assert.Equal(SupportLevel.Experimental, fake.SupportLevel);
            Assert.Equal(LimitControlStyle.OptionPills, fake.ControlStyle);
            Assert.True(fake.IsControlAvailable);
            Assert.Equal("hint", fake.GetCardHintText());
            Assert.Equal("unavailable", fake.GetUnavailableReasonText());
            Assert.Equal("Default", fake.GetRecommendedDefaultTarget().OptionId);
            Assert.Null(fake.GetFullChargeTarget());
            Assert.Equal(50, fake.Snapshot.Percent);
            Assert.True(fake.IsSupportedTarget(new ProtectionTarget { Kind = "mode", OptionId = "X" }));
            Assert.False(fake.IsSupportedTarget(null));

            Assert.False(new FakeProvider { ProbeResult = false }.TryProbe(out var rFalse));
            Assert.Equal("fake-probe-false", rFalse);
            Assert.True(fake.TryProbe(out var rTrue));
            Assert.Null(rTrue);
            Assert.Equal(1, fake.ProbeCallCount);

            fake.Snapshot.CurrentTarget = new ProtectionTarget { Kind = "mode", OptionId = "A" };
            var read1 = fake.ReadSnapshot();
            Assert.Equal(1, fake.ReadCount);
            read1.CurrentTarget.OptionId = "B";
            Assert.Equal("A", fake.Snapshot.CurrentTarget.OptionId);

            fake.ReadException = new BatteryControlException("read fail");
            Assert.Throws<BatteryControlException>(() => { fake.ReadSnapshot(); });
            Assert.Equal(2, fake.ReadCount);
            fake.ReadException = null;

            var next = new ApplyResult { Status = ApplyStatus.PendingReboot, IsReadbackCacheOnly = true };
            fake.NextApplyResult = next;
            var target = new ProtectionTarget { Kind = "mode", OptionId = "C" };
            var applied = fake.ApplyTarget(target, TimeSpan.FromSeconds(1));
            Assert.Same(next, applied);
            target.OptionId = "MUTATED";
            Assert.Equal("C", fake.AppliedTargets[0].OptionId);
            Assert.Equal("C", fake.Snapshot.CurrentTarget.OptionId);
            Assert.Equal("C", fake.Snapshot.ActiveOptionId);

            var failing = new FakeProvider { FailAppliesRemaining = 1 };
            Assert.Throws<BatteryControlException>(() =>
            {
                failing.ApplyTarget(new ProtectionTarget { Kind = "mode", OptionId = "D" }, TimeSpan.FromSeconds(1));
            });
            Assert.Null(failing.Snapshot.CurrentTarget);
            Assert.NotNull(failing.ApplyTarget(new ProtectionTarget { Kind = "mode", OptionId = "D" }, TimeSpan.FromSeconds(1)));
            Assert.Equal(2, failing.AppliedTargets.Count);

            var persistent = new FakeProvider { ApplyException = new RequiresElevationException("admin") };
            Assert.Throws<RequiresElevationException>(() =>
            {
                persistent.ApplyTarget(new ProtectionTarget { Kind = "mode", OptionId = "E" }, TimeSpan.FromSeconds(1));
            });
            Assert.Throws<RequiresElevationException>(() =>
            {
                persistent.ApplyTarget(new ProtectionTarget { Kind = "mode", OptionId = "E" }, TimeSpan.FromSeconds(1));
            });
            Assert.Equal(2, persistent.AppliedTargets.Count);
        }

        [Fact]
        public void FakeWmiGateway_FollowsContract()
        {
            var wmi = new FakeWmiGateway();
            wmi.SetManufacturer("ACME");
            var rows = wmi.Query("ROOT\\CIMV2", "win32_computersystem");
            Assert.Single(rows);
            Assert.Equal("ACME", WmiValues.GetStringProp(rows[0], "manufacturer"));
            Assert.Empty(wmi.Query("root\\cimv2", "NoTable"));

            wmi.SetMethods("root\\wmi", "Cls", "A", "B");
            Assert.True(wmi.HasMethod("ROOT\\WMI", "cls", "a"));
            Assert.True(wmi.HasMethod("root\\wmi", "Cls", "B"));
            wmi.SetMethods("root\\wmi", "Cls", "B");
            Assert.False(wmi.HasMethod("root\\wmi", "Cls", "A"));
            Assert.True(wmi.HasMethod("root\\wmi", "Cls", "b"));

            var named = wmi.InvokeByName("ns", "Cls", "Id", 1u, "DoNamed", new Dictionary<string, object> { ["X"] = 2 });
            Assert.Equal(0, named.Value);
            Assert.Equal(0, named.Outputs["ReturnValue"]);
            Assert.Equal(0, named.Outputs["returnvalue"]);

            wmi.DefaultInvokeResults["DoNamed"] = new MethodResult { Value = 7, Outputs = new Dictionary<string, object> { ["ReturnValue"] = 7 } };
            Assert.Equal(7, wmi.InvokeByName("ns", "Cls", null, null, "DoNamed", null).Value);

            var posResult = new MethodResult { Value = "pos" };
            wmi.OnInvoke = call => call.Method == "DoPos" ? posResult : null;
            Assert.Same(posResult, wmi.InvokePositional("ns", "Cls", "Id", "a", "DoPos", new object[] { 1, 2 }));
            Assert.Equal(7, wmi.InvokeByName("ns", "Cls", null, null, "DoNamed", null).Value);

            Assert.Equal(4, wmi.Calls.Count);
            Assert.Equal(3, wmi.InvokesByMethod("donamed").Count());
            var posCall = Assert.Single(wmi.InvokesByMethod("DoPos"));
            Assert.Equal("ns", posCall.Ns);
            Assert.Equal("Cls", posCall.Cls);
            Assert.Equal("Id", posCall.FilterProp);
            Assert.Equal("a", posCall.FilterValue);
            Assert.Equal(new object[] { 1, 2 }, posCall.PositionalArgs);
        }

        private static void AssertBrandSelectsOnly(string manufacturer, string expectedVendor)
        {
            var (wmi, candidates, lenovo, dell, hp, asus, fallback) = BuildCandidates();
            wmi.SetManufacturer(manufacturer);

            var selected = ProviderRegistry.Select(wmi, new Localizer("zh-CN"), candidates);
            Assert.Equal(expectedVendor, selected.VendorKey);

            Assert.Equal(expectedVendor == "lenovo" ? 1 : 0, lenovo.ProbeCallCount);
            Assert.Equal(expectedVendor == "dell" ? 1 : 0, dell.ProbeCallCount);
            Assert.Equal(expectedVendor == "hp" ? 1 : 0, hp.ProbeCallCount);
            Assert.Equal(expectedVendor == "asus" ? 1 : 0, asus.ProbeCallCount);
            Assert.Equal(0, fallback.ProbeCallCount);
        }

        private static (FakeWmiGateway, List<IChargeControlProvider>, FakeProvider, FakeProvider, FakeProvider, FakeProvider, FakeProvider) BuildCandidates()
        {
            var wmi = new FakeWmiGateway();
            var lenovo = new FakeProvider { VendorKey = "lenovo", ProbeResult = true };
            var dell = new FakeProvider { VendorKey = "dell", ProbeResult = true };
            var hp = new FakeProvider { VendorKey = "hp", ProbeResult = true };
            var asus = new FakeProvider { VendorKey = "asus", ProbeResult = true };
            var fallback = new FakeProvider { VendorKey = "fallback", ProbeResult = true };
            var candidates = new List<IChargeControlProvider> { lenovo, dell, hp, asus, fallback };
            return (wmi, candidates, lenovo, dell, hp, asus, fallback);
        }

        private sealed class StubLenovoInner : IBatteryModeController
        {
            public ChargeMode Mode { get; set; } = ChargeMode.Normal;
            public List<ChargeMode> SupportedModes { get; set; } = new List<ChargeMode>
            {
                ChargeMode.Normal,
                ChargeMode.Conservation,
                ChargeMode.RapidCharge
            };
            public int? Percent { get; set; } = 64;
            public bool IsAcOnline { get; set; } = true;
            public BatteryChargeStatusState ChargeState { get; set; } = BatteryChargeStatusState.Charging;
            public List<ChargeMode> WrittenModes { get; } = new List<ChargeMode>();
            public List<TimeSpan> Timeouts { get; } = new List<TimeSpan>();
            public bool ApplyWriteToMode { get; set; } = true;

            public BatterySnapshot ReadSnapshot()
            {
                return new BatterySnapshot
                {
                    Mode = Mode,
                    SupportedModes = new List<ChargeMode>(SupportedModes ?? new List<ChargeMode>()),
                    Percent = Percent,
                    IsAcOnline = IsAcOnline,
                    ChargeState = ChargeState,
                    CycleCount = 12,
                    TemperatureC = 31,
                    VoltageMv = 16000,
                    DesignCapacityMWh = 50000,
                    FullChargeCapacityMWh = 45000,
                    PowerWatts = 25.5
                };
            }

            public void SetModeVerified(ChargeMode mode, TimeSpan verifyTimeout)
            {
                WrittenModes.Add(mode);
                Timeouts.Add(verifyTimeout);
                if (ApplyWriteToMode)
                {
                    Mode = mode;
                }
            }
        }
    }
}
