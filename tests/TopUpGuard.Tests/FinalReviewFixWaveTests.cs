using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Diagnostics;
using TopUpGuard.Localization;
using TopUpGuard.Policy;
using TopUpGuard.Providers.Asus;
using TopUpGuard.Service;
using TopUpGuard.Tests.Fakes;
using TopUpGuard.UI;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class FinalReviewFixWaveTests
    {
        private static readonly DateTimeOffset NowUtc = new DateTimeOffset(2026, 12, 30, 8, 0, 0, TimeSpan.Zero);

        [Fact]
        public void OnTick_CacheOnlyReadback_NonSessionNeverAutoWrites_StillSanitizesDefault()
        {
            var provider = new FakeProvider
            {
                IsControlAvailable = true,
                RecommendedTarget = StopTarget(80),
                FullTarget = StopTarget(100)
            };
            var state = new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = StopTarget(80)
            };
            var snap = new ChargeSnapshot
            {
                CurrentTarget = StopTarget(100),
                ReadbackReliability = ReadbackReliability.CacheOnlyReadback,
                IsAcOnline = true,
                Percent = 50
            };

            for (var i = 0; i < 5; i++)
            {
                var d = PolicyEngine.OnTick(state, snap, StopTarget(80), provider, NowUtc.AddMinutes(i));
                Assert.Null(d.Target);
                Assert.Equal("steady", d.Reason);
                Assert.False(d.StateChanged);
            }

            var respectState = new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = StopTarget(80),
                RespectExternalModeChange = true
            };
            var respectDecision = PolicyEngine.OnTick(respectState, snap, null, provider, NowUtc);
            Assert.Null(respectDecision.Target);
            Assert.Equal("steady", respectDecision.Reason);

            provider.SupportedPredicate = t => t != null && string.Equals(t.Kind, "stop", StringComparison.Ordinal);
            var sanitizeState = new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = ModeTarget("NotSupportedAnymore")
            };
            var sanitizeDecision = PolicyEngine.OnTick(sanitizeState, snap, null, provider, NowUtc);
            Assert.Null(sanitizeDecision.Target);
            Assert.Equal("steady", sanitizeDecision.Reason);
            Assert.True(sanitizeDecision.StateChanged);
            Assert.Equal(StopTarget(80), sanitizeState.DefaultProtection);
        }

        [Fact]
        public void OnTick_CacheOnlyReadback_ActiveSessionSkipsTopUpKeep_ButNoneReadbackStillKeeps()
        {
            var provider = new FakeProvider
            {
                IsControlAvailable = true,
                RecommendedTarget = StopTarget(80),
                FullTarget = StopTarget(100)
            };

            foreach (var current in new[] { StopTarget(80), null })
            {
                var state = MakeSessionState(StopTarget(80), NowUtc.AddHours(1));
                var snap = new ChargeSnapshot
                {
                    CurrentTarget = current,
                    ReadbackReliability = ReadbackReliability.CacheOnlyReadback,
                    IsAcOnline = true,
                    Percent = 50
                };
                var d = PolicyEngine.OnTick(state, snap, null, provider, NowUtc);
                Assert.Null(d.Target);
                Assert.Equal("topup-active", d.Reason);
                Assert.NotNull(state.TemporarySession);
            }

            var noneState = MakeSessionState(StopTarget(80), NowUtc.AddHours(1));
            var noneSnap = new ChargeSnapshot
            {
                CurrentTarget = null,
                ReadbackReliability = ReadbackReliability.None,
                IsAcOnline = true,
                Percent = 50
            };
            var noneDecision = PolicyEngine.OnTick(noneState, noneSnap, null, provider, NowUtc);
            Assert.Equal("topup-keep", noneDecision.Reason);
            Assert.Equal(StopTarget(100), noneDecision.Target);

            var verifiedState = MakeSessionState(StopTarget(80), NowUtc.AddHours(1));
            var verifiedSnap = new ChargeSnapshot
            {
                CurrentTarget = StopTarget(80),
                ReadbackReliability = ReadbackReliability.VerifiedReadback,
                IsAcOnline = true,
                Percent = 50
            };
            var verifiedDecision = PolicyEngine.OnTick(verifiedState, verifiedSnap, null, provider, NowUtc);
            Assert.Equal("topup-keep", verifiedDecision.Reason);
            Assert.Equal(StopTarget(100), verifiedDecision.Target);
        }

        [Fact]
        public void OnTick_CacheOnlyReadback_SessionRestoreTriggersStillRestoreOnce()
        {
            var provider = new FakeProvider
            {
                IsControlAvailable = true,
                RecommendedTarget = StopTarget(80),
                FullTarget = StopTarget(100)
            };

            var timeoutState = MakeSessionState(StopTarget(80), NowUtc.AddMinutes(-1));
            var timeoutSnap = new ChargeSnapshot
            {
                CurrentTarget = StopTarget(100),
                ReadbackReliability = ReadbackReliability.CacheOnlyReadback,
                IsAcOnline = true,
                Percent = 50
            };
            var timeoutD = PolicyEngine.OnTick(timeoutState, timeoutSnap, null, provider, NowUtc);
            Assert.Equal("topup-timeout", timeoutD.Reason);
            Assert.Equal(StopTarget(80), timeoutD.Target);
            Assert.Null(timeoutState.TemporarySession);

            var followUp = PolicyEngine.OnTick(timeoutState, timeoutSnap, StopTarget(80), provider, NowUtc.AddSeconds(5));
            Assert.Null(followUp.Target);
            Assert.Equal("steady", followUp.Reason);

            var unplugState = MakeSessionState(StopTarget(80), NowUtc.AddHours(1));
            var unplugSnap = new ChargeSnapshot
            {
                CurrentTarget = StopTarget(100),
                ReadbackReliability = ReadbackReliability.CacheOnlyReadback,
                IsAcOnline = false,
                Percent = 50
            };
            var unplugD = PolicyEngine.OnTick(unplugState, unplugSnap, null, provider, NowUtc);
            Assert.Equal("topup-unplug", unplugD.Reason);
            Assert.Equal(StopTarget(80), unplugD.Target);
            Assert.Null(unplugState.TemporarySession);

            var fullState = MakeSessionState(StopTarget(80), NowUtc.AddHours(1));
            var fullSnap = new ChargeSnapshot
            {
                CurrentTarget = StopTarget(100),
                ReadbackReliability = ReadbackReliability.CacheOnlyReadback,
                IsAcOnline = true,
                Percent = 99
            };
            var fullD = PolicyEngine.OnTick(fullState, fullSnap, null, provider, NowUtc);
            Assert.Equal("topup-full", fullD.Reason);
            Assert.Equal(StopTarget(80), fullD.Target);
            Assert.Null(fullState.TemporarySession);

            var noFullProvider = new FakeProvider
            {
                IsControlAvailable = true,
                RecommendedTarget = StopTarget(80),
                FullTarget = null
            };
            var noFullState = MakeSessionState(StopTarget(80), NowUtc.AddHours(1));
            var noFullD = PolicyEngine.OnTick(noFullState, timeoutSnap, null, noFullProvider, NowUtc);
            Assert.Null(noFullState.TemporarySession);
            Assert.NotNull(noFullD.Target);
            Assert.Equal(StopTarget(80), noFullD.Target);
        }

        [Fact]
        public async Task AsusCacheOnlyReadback_RealProviderAndCoordinator_DoNotLoopFirmwareWrites()
        {
            const string nsWmi = "root\\wmi";
            const string clsAtk = "AsusAtkWmi_WMNB";
            var wmi = new FakeWmiGateway();
            wmi.SetManufacturer("ASUSTeK COMPUTER INC.");
            wmi.SetRows(nsWmi, clsAtk, new Dictionary<string, object> { ["Name"] = "AsusAtkWmi_WMNB" });
            wmi.SetMethods(nsWmi, clsAtk, "DEVS", "DSTS");
            wmi.SetRows("root\\cimv2", "Win32_Battery", new Dictionary<string, object> { ["EstimatedChargeRemaining"] = 60 });
            wmi.OnInvoke = call =>
            {
                if (string.Equals(call.Method, "DSTS", StringComparison.OrdinalIgnoreCase))
                {
                    return new MethodResult
                    {
                        Value = 100L,
                        Outputs = new Dictionary<string, object> { ["ReturnValue"] = 100L }
                    };
                }
                if (string.Equals(call.Method, "DEVS", StringComparison.OrdinalIgnoreCase))
                {
                    return new MethodResult
                    {
                        Value = 0L,
                        Outputs = new Dictionary<string, object> { ["ReturnValue"] = 0L }
                    };
                }
                return null;
            };

            var l = new Localizer("zh-CN");
            var dir = Path.Combine(Path.GetTempPath(), "TopUpGuardTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var selected = ProviderRegistry.Select(wmi, l);
                Assert.IsType<AsusChargeProvider>(selected);
                Assert.True(selected.IsControlAvailable);

                var c = new BatteryCoordinator(
                    selected,
                    new StateStore(Path.Combine(dir, "state.json")),
                    new AppLogger(Path.Combine(dir, "logs")),
                    localizer: l,
                    isAdminProcess: () => true);

                await c.InitializeAsync();
                Assert.Empty(wmi.InvokesByMethod("DEVS"));

                await c.RequestApplyTargetAsync(StopTarget(80));

                var devs = Assert.Single(wmi.InvokesByMethod("DEVS"));
                Assert.NotNull(devs.PositionalArgs);
                Assert.Equal(2, devs.PositionalArgs.Length);
                Assert.Equal(0x00120057L, Convert.ToInt64(devs.PositionalArgs[0], CultureInfo.InvariantCulture));
                Assert.Equal(80L, Convert.ToInt64(devs.PositionalArgs[1], CultureInfo.InvariantCulture));
                Assert.Null(c.LastError);
                Assert.EndsWith(l.T("CacheReadbackSuffix"), c.StatusNotice, StringComparison.Ordinal);

                for (var i = 0; i < 5; i++)
                {
                    await c.TickAsync();
                }

                Assert.Single(wmi.InvokesByMethod("DEVS"));
                Assert.Null(c.LastError);
                Assert.False(c.IsInCooldown);
                Assert.Equal("steady", c.LastDecision.Reason);
                Assert.EndsWith(l.T("CacheReadbackSuffix"), c.StatusNotice, StringComparison.Ordinal);
            }
            finally
            {
                DeleteQuietly(dir);
            }
        }

        [Theory]
        [InlineData("IsPasswordSet", true)]
        [InlineData("ispasswordset", true)]
        [InlineData("ISPASSWORDSET", true)]
        [InlineData("AdminPassword", false)]
        [InlineData("Password", false)]
        [InlineData("PasswordHash", false)]
        [InlineData("AdminPasswd", false)]
        [InlineData("PasswordStatus", false)]
        [InlineData("password", false)]
        [InlineData("passwd", false)]
        [InlineData("IsPasswordSetExtra", false)]
        [InlineData("Model", true)]
        [InlineData("Manufacturer", true)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void WmiGateway_IsPropertyNameAllowed_ExemptsOnlyExactIsPasswordSet(string propertyName, bool expected)
        {
            var method = typeof(SystemManagementWmiGateway).GetMethod("IsPropertyNameAllowed", BindingFlags.Public | BindingFlags.Static);
            Assert.NotNull(method);
            var actual = (bool)method.Invoke(null, new object[] { propertyName });
            Assert.Equal(expected, actual);
        }

        [Theory]
        [InlineData("Dell Inc.", "dell")]
        [InlineData("HP Inc.", "hp")]
        [InlineData("ASUSTeK COMPUTER INC.", "asus")]
        [InlineData("LENOVO", "lenovo")]
        public void ProviderRegistry_SelectsBrandWhenTryProbeTrueRegardlessOfControlAvailable_AndOnTickReadOnly(string manufacturer, string brandKey)
        {
            var wmi = new FakeWmiGateway();
            wmi.SetManufacturer(manufacturer);
            var brand = new FakeProvider
            {
                VendorKey = brandKey,
                ProbeResult = true,
                IsControlAvailable = false,
                RecommendedTarget = StopTarget(80),
                FullTarget = StopTarget(100)
            };
            var fallback = new FakeProvider { VendorKey = "fallback", ProbeResult = true };
            var candidates = new List<IChargeControlProvider> { brand, fallback };

            var selected = ProviderRegistry.Select(wmi, new Localizer("zh-CN"), candidates);

            Assert.Same(brand, selected);
            Assert.Equal(1, brand.ProbeCallCount);
            Assert.Equal(0, fallback.ProbeCallCount);

            var state = MakeSessionState(StopTarget(80), NowUtc.AddHours(1));
            var snap = new ChargeSnapshot
            {
                CurrentTarget = StopTarget(60),
                ReadbackReliability = ReadbackReliability.VerifiedReadback,
                BlockWritesForUnknownState = false,
                IsAcOnline = true,
                Percent = 50
            };
            var tick = PolicyEngine.OnTick(state, snap, null, selected, NowUtc);
            Assert.Null(tick.Target);
            Assert.Equal("read-only", tick.Reason);
            Assert.Null(state.TemporarySession);
            Assert.Empty(brand.AppliedTargets);

            var startupState = MakeSessionState(StopTarget(80), NowUtc.AddHours(1));
            var startup = PolicyEngine.OnStartup(startupState, snap, selected, NowUtc);
            Assert.Null(startup.Target);
            Assert.Equal("read-only", startup.Reason);
            Assert.Empty(brand.AppliedTargets);
        }

        [Fact]
        public void CrossIntegrity_EventAndMutexSecurityHelpers_ProduceCrossIlDaclAndCreateWithoutPrivilegeTrap()
        {
            var showSecMethod = typeof(TrayApplicationContext).GetMethod("CreateShowEventSecurity", BindingFlags.Public | BindingFlags.Static);
            Assert.NotNull(showSecMethod);
            var eventSec = Assert.IsType<EventWaitHandleSecurity>(showSecMethod.Invoke(null, null));

            var programType = typeof(StartupHandover).Assembly.GetType("TopUpGuard.Program");
            Assert.NotNull(programType);
            var mutexSecMethod = programType.GetMethod("CreateSingleInstanceMutexSecurity", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(mutexSecMethod);
            var mutexSec = Assert.IsType<MutexSecurity>(mutexSecMethod.Invoke(null, null));

            AssertCrossIlDaclRules(eventSec.GetSecurityDescriptorSddlForm(AccessControlSections.Access));
            AssertCrossIlDaclRules(mutexSec.GetSecurityDescriptorSddlForm(AccessControlSections.Access));

            var eventName = "Local\\TopUpGuard.Tests.F4." + Guid.NewGuid().ToString("N");
            using (var ev = new EventWaitHandle(false, EventResetMode.AutoReset, eventName, out var evCreated, eventSec))
            {
                Assert.True(evCreated);
                using (var opened = EventWaitHandle.OpenExisting(eventName, EventWaitHandleRights.Modify))
                {
                    Assert.True(opened.Set());
                }
            }

            var mutexName = "Local\\TopUpGuard.Tests.F4." + Guid.NewGuid().ToString("N");
            using (var mx = new Mutex(true, mutexName, out var mxCreated, mutexSec))
            {
                Assert.True(mxCreated);
                mx.ReleaseMutex();
            }
        }

        [Fact]
        public void CrossIntegrity_TryApplyMediumIntegrityLabel_SetsMediumLabelAndPreservesDacl()
        {
            var helperType = typeof(TrayApplicationContext).Assembly.GetType("TopUpGuard.KernelObjectSecurity");
            Assert.NotNull(helperType);
            var applyMethod = helperType.GetMethod("TryApplyMediumIntegrityLabel", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(applyMethod);
            var showSecMethod = typeof(TrayApplicationContext).GetMethod("CreateShowEventSecurity", BindingFlags.Public | BindingFlags.Static);
            Assert.NotNull(showSecMethod);

            var eventName = "Local\\TopUpGuard.Tests.F4Lbl." + Guid.NewGuid().ToString("N");
            using (var ev = new EventWaitHandle(false, EventResetMode.AutoReset, eventName, out var created, (EventWaitHandleSecurity)showSecMethod.Invoke(null, null)))
            {
                Assert.True(created);
                applyMethod.Invoke(null, new object[] { ev.SafeWaitHandle });

                var labelBytes = ReadLabelSecurityBytes(ev.SafeWaitHandle.DangerousGetHandle());
                Assert.True(ContainsBytes(labelBytes, MediumLabelSidBytes()), "Medium integrity SID S-1-16-8192 missing from label security descriptor");

                var daclSddl = ev.GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access);
                AssertCrossIlDaclRules(daclSddl);

                using (var opened = EventWaitHandle.OpenExisting(eventName, EventWaitHandleRights.Modify))
                {
                    Assert.True(opened.Set());
                }
            }
        }

        [Fact]
        public void ViewModel_NonLenovoRangeTarget_CareBadgeAndNeutralAcPower_InBothLanguages()
        {
            foreach (var culture in new[] { "zh-CN", "en-US" })
            {
                var l = new Localizer(culture);
                var target = new ProtectionTarget { Kind = "range", StartPercent = 50, StopPercent = 80 };
                var input = NonLenovoBaseInputs(l, target, LimitControlStyle.ChargeRange);
                input.Options = new List<LimitOption>
                {
                    new LimitOption { RegionId = "range-standard", Id = "Standard", Title = l.T("OptTitleStandard"), Target = ModeTarget("Standard") }
                };
                SetFullChargeTarget(input, ModeTarget("Standard"));

                var vm = DashboardViewModelBuilder.Build(input);
                Assert.Equal(l.T("BadgeConservation"), vm.BadgeText);
                Assert.NotEqual(l.T("BadgeNormal"), vm.BadgeText);
                Assert.Equal(l.T("PowerAcConnected"), vm.PowerStatusText);
                var expectedAc = culture == "zh-CN" ? "电源已接通" : "AC power connected";
                Assert.Equal(expectedAc, l.T("PowerAcConnected"));
                Assert.DoesNotContain("未充电", vm.PowerStatusText);
                Assert.DoesNotContain("Not charging", vm.PowerStatusText);
                Assert.Equal(l.T("BadgeExperimental"), vm.ModeCardTopRightText);
            }
        }

        [Fact]
        public void ViewModel_Badges_FullTargetsCareTargetsAndLenovoModes_AreAccurate()
        {
            var zh = new Localizer("zh-CN");
            var en = new Localizer("en-US");

            var asusStop60 = NonLenovoBaseInputs(zh, StopTarget(60), LimitControlStyle.OptionPills);
            SetFullChargeTarget(asusStop60, StopTarget(100));
            Assert.Equal(zh.T("BadgeConservation"), DashboardViewModelBuilder.Build(asusStop60).BadgeText);

            var asusStop100 = NonLenovoBaseInputs(zh, StopTarget(100), LimitControlStyle.OptionPills);
            SetFullChargeTarget(asusStop100, StopTarget(100));
            Assert.Equal(zh.T("BadgeNormal"), DashboardViewModelBuilder.Build(asusStop100).BadgeText);

            var stop100NoFullProp = NonLenovoBaseInputs(en, StopTarget(100), LimitControlStyle.OptionPills);
            Assert.Equal(en.T("BadgeNormal"), DashboardViewModelBuilder.Build(stop100NoFullProp).BadgeText);

            var hpStandardString = NonLenovoBaseInputs(en, ModeTarget("Standard"), LimitControlStyle.OptionPills);
            Assert.Equal(en.T("BadgeNormal"), DashboardViewModelBuilder.Build(hpStandardString).BadgeText);

            var sessionState = new PolicyState
            {
                TemporarySession = new TemporaryTopUpSession { StartedUtc = NowUtc, DeadlineUtc = NowUtc.AddHours(1) }
            };
            var sessionInput = NonLenovoBaseInputs(zh, StopTarget(60), LimitControlStyle.OptionPills);
            sessionInput.State = sessionState;
            Assert.Equal(zh.T("BadgeTopUpActive"), DashboardViewModelBuilder.Build(sessionInput).BadgeText);

            foreach (var pair in new[] { new[] { "Storage", "BadgeConservation" }, new[] { "Normal", "BadgeNormal" }, new[] { "Quick", "BadgeRapid" } })
            {
                var input = NonLenovoBaseInputs(zh, ModeTarget(pair[0]), LimitControlStyle.VendorModes);
                Assert.Equal(zh.T(pair[1]), DashboardViewModelBuilder.Build(input).BadgeText);
            }
        }

        [Fact]
        public void UiTextAndTrayColor_HpHealthAndAsusStop_ShowTargetNotFullCharge_AndCorrectColors()
        {
            var method = typeof(TrayApplicationContext).GetMethod("ResolveTrayColor", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(method);
            var green = Color.FromArgb(52, 211, 153);
            var amber = Color.FromArgb(251, 191, 36);

            foreach (var culture in new[] { "zh-CN", "en-US" })
            {
                var l = new Localizer(culture);
                var state = new PolicyState();

                var asusSnap = new ChargeSnapshot
                {
                    Percent = 55,
                    IsAcOnline = true,
                    CurrentTarget = StopTarget(60)
                };
                var asusTip = UiText.FormatTrayTooltip(asusSnap, state, NowUtc, l);
                Assert.Contains("60%", asusTip);
                Assert.DoesNotContain("满充", asusTip);
                Assert.DoesNotContain("Full Charge", asusTip);
                Assert.Equal(green, (Color)method.Invoke(null, new object[] { asusSnap, state }));
                Assert.Equal(l.T("BadgeConservation"), DashboardViewModelBuilder.Build(NonLenovoBaseInputs(l, StopTarget(60), LimitControlStyle.OptionPills)).BadgeText);

                var hpHealthTarget = ModeTarget("Maximize my battery health");
                var hpFullTarget = ModeTarget("Let HP manage my battery charging");
                var hpSnap = new ChargeSnapshot
                {
                    Percent = 72,
                    IsAcOnline = true,
                    CurrentTarget = hpHealthTarget
                };
                var hpTip = UiText.FormatTrayTooltip(hpSnap, state, NowUtc, l);
                Assert.DoesNotContain("满充", hpTip);
                Assert.DoesNotContain("Full Charge", hpTip);
                Assert.Equal(green, (Color)method.Invoke(null, new object[] { hpSnap, state }));

                var hpInput = NonLenovoBaseInputs(l, hpHealthTarget, LimitControlStyle.OptionPills);
                SetFullChargeTarget(hpInput, hpFullTarget);
                Assert.Equal(l.T("BadgeConservation"), DashboardViewModelBuilder.Build(hpInput).BadgeText);

                hpInput.Snapshot.CurrentTarget = hpFullTarget.Clone();
                Assert.Equal(l.T("BadgeNormal"), DashboardViewModelBuilder.Build(hpInput).BadgeText);

                Assert.Equal(amber, (Color)method.Invoke(null, new object[] { new ChargeSnapshot { CurrentTarget = ModeTarget("Standard") }, new PolicyState() }));

                Assert.Contains(l.T("ModeStorageTitle"), UiText.FormatTrayTooltip(new ChargeSnapshot { Percent = 70, CurrentTarget = ModeTarget("Storage") }, state, NowUtc, l));
                Assert.Contains(l.T("ModeNormalTitle"), UiText.FormatTrayTooltip(new ChargeSnapshot { Percent = 70, CurrentTarget = ModeTarget("Normal") }, state, NowUtc, l));
                Assert.Equal(amber, (Color)method.Invoke(null, new object[] { new ChargeSnapshot { CurrentTarget = ModeTarget("Normal") }, state }));
            }
        }

        [Fact]
        public void ViewModel_BuildPowerStatus_ChargingNotChargingUnknownAndBatteryBranches()
        {
            foreach (var culture in new[] { "zh-CN", "en-US" })
            {
                var l = new Localizer(culture);

                var charging = NonLenovoBaseInputs(l, ModeTarget("Normal"), LimitControlStyle.VendorModes);
                charging.Snapshot.IsAcOnline = true;
                charging.Snapshot.IsChargingNow = true;
                charging.Snapshot.PowerWatts = null;
                Assert.Equal(l.T("PowerAcCharging"), DashboardViewModelBuilder.Build(charging).PowerStatusText);

                var notCharging = NonLenovoBaseInputs(l, ModeTarget("Storage"), LimitControlStyle.VendorModes);
                notCharging.Snapshot.IsAcOnline = true;
                notCharging.Snapshot.IsChargingNow = false;
                notCharging.Snapshot.PowerWatts = null;
                Assert.Equal(l.T("PowerAcNotCharging"), DashboardViewModelBuilder.Build(notCharging).PowerStatusText);

                var unknown = NonLenovoBaseInputs(l, StopTarget(80), LimitControlStyle.OptionPills);
                unknown.Snapshot.IsAcOnline = true;
                unknown.Snapshot.IsChargingNow = null;
                unknown.Snapshot.PowerWatts = null;
                var unknownText = DashboardViewModelBuilder.Build(unknown).PowerStatusText;
                Assert.Equal(l.T("PowerAcConnected"), unknownText);
                Assert.DoesNotContain("未充电", unknownText);
                Assert.DoesNotContain("Not charging", unknownText);
                Assert.DoesNotContain(" W", unknownText);

                var onBattery = NonLenovoBaseInputs(l, StopTarget(80), LimitControlStyle.OptionPills);
                onBattery.Snapshot.IsAcOnline = false;
                onBattery.Snapshot.IsChargingNow = null;
                Assert.Equal(l.T("PowerBatterySupplyDetail"), DashboardViewModelBuilder.Build(onBattery).PowerStatusText);
            }
        }

        [Theory]
        [InlineData(false, "ErrorRequiresElevation")]
        [InlineData(true, "ErrorAlreadyAdminWriteRejected")]
        public async Task ViewModel_ElevationFailureInCooldown_ShowsGuidanceWithCoralNotCooldown(bool isAdmin, string expectedKey)
        {
            var dir = Path.Combine(Path.GetTempPath(), "TopUpGuardTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var l = new Localizer("zh-CN");
                var file = Path.Combine(dir, "state.json");
                new StateStore(file).Save(new PolicyState
                {
                    HasUserPreference = true,
                    DefaultProtection = ModeTarget("Storage")
                });
                var fake = new FakeProvider
                {
                    Snapshot = new ChargeSnapshot
                    {
                        CurrentTarget = ModeTarget("Storage"),
                        IsAcOnline = true,
                        Percent = 50
                    },
                    ApplyException = new RequiresElevationException("denied")
                };
                var c = new BatteryCoordinator(
                    fake,
                    new StateStore(file),
                    new AppLogger(Path.Combine(dir, "logs")),
                    localizer: l,
                    isAdminProcess: () => isAdmin);

                await c.InitializeAsync();
                await c.RequestApplyTargetAsync(new ProtectionTarget { Kind = "stop", StopPercent = 70 });

                Assert.True(c.IsInCooldown);
                Assert.False(string.IsNullOrWhiteSpace(c.LastError));
                Assert.Equal(l.T(expectedKey), c.StatusNotice);

                var vm = DashboardViewModelBuilder.Build(new DashboardInputs
                {
                    Snapshot = c.LastSnapshot,
                    State = c.State,
                    LastError = c.LastError,
                    StatusNotice = c.StatusNotice,
                    IsInCooldown = c.IsInCooldown,
                    IsManualBusy = c.IsManualBusy,
                    NowUtc = NowUtc,
                    Localizer = l,
                    ControlStyle = fake.ControlStyle,
                    SupportLevel = fake.SupportLevel,
                    IsControlAvailable = fake.IsControlAvailable
                });

                Assert.Equal(l.T(expectedKey), vm.StatusText);
                Assert.NotEqual(l.T("StatusCooldown"), vm.StatusText);
                Assert.Equal(AccentTone.Coral, vm.StatusTone);
            }
            finally
            {
                DeleteQuietly(dir);
            }
        }

        [Fact]
        public void ViewModel_NonErrorCooldown_StillShowsCooldown_AndCooldownTextHasNoClickClaim()
        {
            var zh = new Localizer("zh-CN");
            var en = new Localizer("en-US");

            var zhInput = NonLenovoBaseInputs(zh, StopTarget(80), LimitControlStyle.OptionPills);
            zhInput.IsInCooldown = true;
            zhInput.LastError = null;
            zhInput.StatusNotice = "some earlier notice";
            var zhVm = DashboardViewModelBuilder.Build(zhInput);
            Assert.Equal(zh.T("StatusCooldown"), zhVm.StatusText);
            Assert.Equal(AccentTone.Amber, zhVm.StatusTone);

            Assert.Equal("写入冷却中（暂缓自动重试）", zh.T("StatusCooldown"));
            Assert.Equal("Cooling down after failed write (auto-retry paused)", en.T("StatusCooldown"));
            Assert.DoesNotContain("点击", zh.T("StatusCooldown"));
            Assert.DoesNotContain("click", en.T("StatusCooldown").ToLowerInvariant());
        }

        [Fact]
        public void Handover_OldProcessExited_RetriesMutexAcquireUntilSuccessWithoutTrailingSleep()
        {
            var seq = new List<string>();
            var acquireCalls = 0;
            var sleeps = new List<int>();

            var ok = StartupHandover.WaitAndAcquireMutex(
                4321,
                pid => { seq.Add("check"); return false; },
                ms => { seq.Add("sleep"); sleeps.Add(ms); },
                () =>
                {
                    acquireCalls++;
                    seq.Add("acquire");
                    return acquireCalls >= 3;
                },
                maxWaitAttempts: 10,
                sleepStepMs: 25);

            Assert.True(ok);
            Assert.Equal(3, acquireCalls);
            Assert.Equal(2, sleeps.Count);
            Assert.Equal(new[] { "check", "acquire", "sleep", "check", "acquire", "sleep", "check", "acquire" }, seq);
            Assert.All(sleeps, s => Assert.Equal(25, s));
        }

        [Fact]
        public void Handover_OldProcessExited_AllAcquireAttemptsFail_ExhaustsBudgetExactly()
        {
            var acquireCalls = 0;
            var sleepCalls = 0;

            var ok = StartupHandover.WaitAndAcquireMutex(
                4321,
                pid => false,
                ms => { sleepCalls++; },
                () => { acquireCalls++; return false; },
                maxWaitAttempts: 5,
                sleepStepMs: 10);

            Assert.False(ok);
            Assert.Equal(5, acquireCalls);
            Assert.Equal(5, sleepCalls);
        }

        [Fact]
        public void AppLogger_WriteAfterDateChange_RunsRetentionCleanupOncePerDay()
        {
            var dir = Path.Combine(Path.GetTempPath(), "TopUpGuardTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var logger = new AppLogger(dir);
                var field = typeof(AppLogger).GetField("_lastCleanupDate", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(field);
                Assert.Equal(DateTime.Today, (DateTime)field.GetValue(logger));

                var oldFile = Path.Combine(dir, "topupguard-20000101.log");
                File.WriteAllText(oldFile, "expired");
                File.SetLastWriteTimeUtc(oldFile, DateTime.UtcNow.AddDays(-30));

                var recentFile = Path.Combine(dir, "topupguard-20990101.log");
                File.WriteAllText(recentFile, "recent");
                File.SetLastWriteTimeUtc(recentFile, DateTime.UtcNow.AddDays(-2));

                Assert.True(File.Exists(oldFile));
                field.SetValue(logger, DateTime.Today.AddDays(-1));

                logger.Info("after-midnight-entry");

                Assert.False(File.Exists(oldFile));
                Assert.True(File.Exists(recentFile));
                Assert.Equal(DateTime.Today, (DateTime)field.GetValue(logger));

                var todayFile = Path.Combine(dir, "topupguard-" + DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log");
                Assert.True(File.Exists(todayFile));
                Assert.Contains("after-midnight-entry", File.ReadAllText(todayFile));

                logger.Info("second-entry-same-day");
                var lines = File.ReadAllLines(todayFile);
                Assert.Contains(lines, l => l.Contains("after-midnight-entry"));
                Assert.Contains(lines, l => l.Contains("second-entry-same-day"));
            }
            finally
            {
                DeleteQuietly(dir);
            }
        }

        private static ProtectionTarget ModeTarget(string id)
        {
            return new ProtectionTarget { Kind = "mode", OptionId = id };
        }

        private static ProtectionTarget StopTarget(int stop)
        {
            return new ProtectionTarget { Kind = "stop", StopPercent = stop };
        }

        private static PolicyState MakeSessionState(ProtectionTarget defaultTarget, DateTimeOffset deadline)
        {
            return new PolicyState
            {
                HasUserPreference = true,
                DefaultProtection = defaultTarget.Clone(),
                TemporarySession = new TemporaryTopUpSession
                {
                    StartedUtc = NowUtc.AddMinutes(-10),
                    DeadlineUtc = deadline,
                    RestoreOnFull = true,
                    RestoreOnUnplug = true,
                    RestoreTargetSnapshot = defaultTarget.Clone()
                }
            };
        }

        private static DashboardInputs NonLenovoBaseInputs(ILocalizer l, ProtectionTarget currentTarget, LimitControlStyle style)
        {
            return new DashboardInputs
            {
                Snapshot = new ChargeSnapshot
                {
                    Percent = 60,
                    IsAcOnline = true,
                    IsChargingNow = null,
                    PowerWatts = null,
                    CurrentTarget = currentTarget != null ? currentTarget.Clone() : null
                },
                State = new PolicyState
                {
                    HasUserPreference = true,
                    DefaultProtection = currentTarget != null ? currentTarget.Clone() : null
                },
                LastError = null,
                StatusNotice = l.T("StatusReady"),
                NowUtc = NowUtc,
                ControlStyle = style,
                SupportLevel = SupportLevel.Experimental,
                IsControlAvailable = true,
                FullChargeTargetAvailable = true,
                Options = new List<LimitOption>(),
                Localizer = l
            };
        }

        private static void SetFullChargeTarget(DashboardInputs input, ProtectionTarget fullTarget)
        {
            var prop = typeof(DashboardInputs).GetProperty("FullChargeTarget", BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(prop);
            prop.SetValue(input, fullTarget, null);
        }

        private static void AssertCrossIlDaclRules(string daclSddl)
        {
            Assert.False(string.IsNullOrWhiteSpace(daclSddl));
            Assert.Contains("BU", daclSddl);
            Assert.Contains("0x100002", daclSddl);
        }

        private static byte[] MediumLabelSidBytes()
        {
            return new byte[] { 0x01, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x10, 0x00, 0x20, 0x00, 0x00 };
        }

        private static bool ContainsBytes(byte[] haystack, byte[] needle)
        {
            if (haystack == null || needle == null || needle.Length == 0 || haystack.Length < needle.Length) return false;
            for (var i = 0; i <= haystack.Length - needle.Length; i++)
            {
                var match = true;
                for (var j = 0; j < needle.Length; j++)
                {
                    if (haystack[i + j] != needle[j])
                    {
                        match = false;
                        break;
                    }
                }
                if (match) return true;
            }
            return false;
        }

        private static byte[] ReadLabelSecurityBytes(IntPtr handle)
        {
            var buffer = Marshal.AllocHGlobal(1024);
            try
            {
                uint needed;
                var ok = GetKernelObjectSecurity(handle, 0x10, buffer, 1024, out needed);
                if (!ok || needed == 0) return new byte[0];
                var bytes = new byte[needed];
                Marshal.Copy(buffer, bytes, 0, (int)needed);
                return bytes;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetKernelObjectSecurity(IntPtr handle, uint requestedInformation, IntPtr securityDescriptor, uint length, out uint lengthNeeded);

        [Fact]
        public void OnTick_CacheOnlyReadback_StaleCurrentEqualsRestore_StillWritesRestoreOnce()
        {
            var provider = new FakeProvider
            {
                IsControlAvailable = true,
                RecommendedTarget = StopTarget(80),
                FullTarget = StopTarget(100)
            };
            var state = MakeSessionState(StopTarget(80), NowUtc.AddHours(-1));
            var snap = new ChargeSnapshot
            {
                CurrentTarget = StopTarget(80),
                ReadbackReliability = ReadbackReliability.CacheOnlyReadback,
                IsAcOnline = true,
                Percent = 50
            };

            var d = PolicyEngine.OnTick(state, snap, StopTarget(100), provider, NowUtc);
            Assert.Equal("topup-timeout", d.Reason);
            Assert.Null(state.TemporarySession);
            Assert.Equal(StopTarget(80), d.Target);

            var next = PolicyEngine.OnTick(state, snap, StopTarget(80), provider, NowUtc.AddMinutes(1));
            Assert.Null(next.Target);
            Assert.Equal("steady", next.Reason);
        }

        [Fact]
        public void OnStartup_CacheOnlyReadback_ExpiredSessionStaleCurrentEqualsRestore_RestoresOnce()
        {
            var provider = new FakeProvider
            {
                IsControlAvailable = true,
                RecommendedTarget = StopTarget(80),
                FullTarget = StopTarget(100)
            };
            var state = MakeSessionState(StopTarget(80), NowUtc.AddMinutes(-30));
            var snap = new ChargeSnapshot
            {
                CurrentTarget = StopTarget(80),
                ReadbackReliability = ReadbackReliability.CacheOnlyReadback,
                IsAcOnline = true,
                Percent = 50
            };

            var d = PolicyEngine.OnStartup(state, snap, provider, NowUtc);
            Assert.Equal("startup-topup-expired", d.Reason);
            Assert.Null(state.TemporarySession);
            Assert.Equal(StopTarget(80), d.Target);

            var next = PolicyEngine.OnTick(state, snap, d.Target, provider, NowUtc.AddMinutes(1));
            Assert.Null(next.Target);
            Assert.Equal("steady", next.Reason);
        }

        [Fact]
        public async Task AsusCacheOnlyReadback_StaticDstsEqualsRestore_TimeoutWritesExactlyOneRealRestore()
        {
            const string nsWmi = "root\\wmi";
            const string clsAtk = "AsusAtkWmi_WMNB";
            var wmi = new FakeWmiGateway();
            wmi.SetManufacturer("ASUSTeK COMPUTER INC.");
            wmi.SetRows(nsWmi, clsAtk, new Dictionary<string, object> { ["Name"] = "AsusAtkWmi_WMNB" });
            wmi.SetMethods(nsWmi, clsAtk, "DEVS", "DSTS");
            wmi.SetRows("root\\cimv2", "Win32_Battery", new Dictionary<string, object> { ["EstimatedChargeRemaining"] = 60 });
            wmi.OnInvoke = call =>
            {
                if (string.Equals(call.Method, "DSTS", StringComparison.OrdinalIgnoreCase))
                {
                    return new MethodResult
                    {
                        Value = 80L,
                        Outputs = new Dictionary<string, object> { ["ReturnValue"] = 80L }
                    };
                }
                if (string.Equals(call.Method, "DEVS", StringComparison.OrdinalIgnoreCase))
                {
                    return new MethodResult
                    {
                        Value = 0L,
                        Outputs = new Dictionary<string, object> { ["ReturnValue"] = 0L }
                    };
                }
                return null;
            };

            var l = new Localizer("zh-CN");
            var dir = Path.Combine(Path.GetTempPath(), "TopUpGuardTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var stateFile = Path.Combine(dir, "state.json");
            try
            {
                var provider = new AsusChargeProvider(wmi, l, new Func<bool?>(() => true));
                string probeReason;
                Assert.True(provider.TryProbe(out probeReason), probeReason);
                Assert.True(provider.IsControlAvailable);
                var now = NowUtc;
                var c = new BatteryCoordinator(
                    provider,
                    new StateStore(stateFile),
                    new AppLogger(Path.Combine(dir, "logs")),
                    localizer: l,
                    clock: () => now,
                    isAdminProcess: () => true);

                await c.InitializeAsync();
                Assert.Empty(wmi.InvokesByMethod("DEVS"));

                await c.RequestStartTopUpAsync(TimeSpan.FromHours(2), true, true);
                Assert.NotNull(c.State.TemporarySession);
                var devsAfterStart = Assert.Single(wmi.InvokesByMethod("DEVS"));
                Assert.Equal(100L, Convert.ToInt64(devsAfterStart.PositionalArgs[1], CultureInfo.InvariantCulture));

                now = now.AddHours(3);
                await c.TickAsync();

                var devsAfterTimeout = wmi.InvokesByMethod("DEVS").ToList();
                Assert.Equal(2, devsAfterTimeout.Count);
                Assert.Equal(80L, Convert.ToInt64(devsAfterTimeout[1].PositionalArgs[1], CultureInfo.InvariantCulture));
                Assert.Null(c.State.TemporarySession);
                Assert.Null(new StateStore(stateFile).Load().TemporarySession);
                Assert.Null(c.LastError);

                for (var i = 0; i < 3; i++)
                {
                    await c.TickAsync();
                }

                Assert.Equal(2, wmi.InvokesByMethod("DEVS").Count());
                Assert.Null(c.LastError);
                Assert.False(c.IsInCooldown);
            }
            finally
            {
                DeleteQuietly(dir);
            }
        }

        [Fact]
        public void ResolveTrayColor_HpFullChargeModeOption_IsAmberWhileHealthModeIsGreen()
        {
            var method = typeof(TrayApplicationContext).GetMethod("ResolveTrayColor", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(method);
            var state = new PolicyState { DefaultProtection = new ProtectionTarget { Kind = "mode", OptionId = "Maximize my battery health" } };

            foreach (var fullOption in new[] { "Let HP manage my battery charging", "HP default", "Standard" })
            {
                var snap = new ChargeSnapshot { CurrentTarget = new ProtectionTarget { Kind = "mode", OptionId = fullOption } };
                var color = (Color)method.Invoke(null, new object[] { snap, state });
                Assert.Equal(Color.FromArgb(251, 191, 36), color);
            }

            var healthSnap = new ChargeSnapshot { CurrentTarget = new ProtectionTarget { Kind = "mode", OptionId = "Maximize my battery health" } };
            Assert.Equal(Color.FromArgb(52, 211, 153), (Color)method.Invoke(null, new object[] { healthSnap, state }));
        }

        [Fact]
        public void ReadOnlyViewModel_UsesReadOnlyBadgeAndTitleNotUnknown()
        {
            var l = new Localizer("en-US");
            var provider = new FakeProvider
            {
                IsControlAvailable = false,
                SupportLevel = SupportLevel.ReadOnly,
                ControlStyle = LimitControlStyle.OptionPills
            };
            provider.Snapshot.CurrentTarget = null;
            provider.Snapshot.Percent = 75;

            var vm = DashboardViewModelBuilder.Build(new DashboardInputs
            {
                Snapshot = provider.ReadSnapshot(),
                State = new PolicyState { DefaultProtection = StopTarget(80) },
                IsControlAvailable = false,
                SupportLevel = SupportLevel.ReadOnly,
                ControlStyle = LimitControlStyle.OptionPills,
                Options = provider.GetLimitOptions(),
                Localizer = l,
                NowUtc = NowUtc
            });

            Assert.Equal(l.T("BadgeReadOnly"), vm.BadgeText);
            Assert.Equal(l.T("ReadOnlyModeTitle"), vm.ModeTitleText);
            Assert.NotEqual(l.T("BadgeUnknown"), vm.BadgeText);
        }

        [Fact]
        public void BrandHeaderAndEnglishPowerStrings_FitPublicPresentation()
        {
            Assert.Equal("TopUpGuard", new Localizer("zh-CN").T("AppHeaderTitle"));
            Assert.Equal("TopUpGuard", new Localizer("en-US").T("AppHeaderTitle"));
            var enNotCharging = new Localizer("en-US").T("PowerAcNotCharging") + " · 0.0 W";
            Assert.True(enNotCharging.Length <= 33, enNotCharging);
        }

        [Fact]
        public void GhostButtonFitFont_RefreshFitsFooterLabelBox()
        {
            var m = typeof(MainForm).GetMethod("FitFontForWidth", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(m);
            var baseFont = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
            using (baseFont)
            using (var bmp = new Bitmap(200, 50))
            using (var g = Graphics.FromImage(bmp))
            {
                var fitted = (Font)m.Invoke(null, new object[] { g, "Refresh", baseFont, 42f });
                Assert.NotNull(fitted);
                using (fitted)
                {
                    Assert.True(g.MeasureString("Refresh", fitted).Width <= 43f, "fitted width=" + g.MeasureString("Refresh", fitted).Width);
                }
            }
        }

        [Fact]
        public void ModeCardRenderer_AllAdaptiveStyles_RenderToBitmapWithoutThrow()
        {
            var l = new Localizer("en-US");
            foreach (var style in new[] { LimitControlStyle.OptionPills, LimitControlStyle.ChargeRange })
            {
                var options = style == LimitControlStyle.OptionPills
                    ? new List<LimitOption>
                    {
                        new LimitOption { RegionId = "opt-0", Id = "opt-0", Title = "60% limit", Subtitle = l.T("StopAtShort"), Target = StopTarget(60) },
                        new LimitOption { RegionId = "opt-1", Id = "opt-1", Title = "80% limit", Subtitle = l.T("StopAtShort"), Target = StopTarget(80) }
                    }
                    : new List<LimitOption>
                    {
                        new LimitOption { RegionId = "range-standard", Id = "range-standard", Title = l.T("DellStandardShort"), Target = new ProtectionTarget { Kind = "mode", OptionId = "Standard" } },
                        new LimitOption { RegionId = "stop-80", Id = "stop-80", Title = "80%", Target = new ProtectionTarget { Kind = "range", StopPercent = 80 } }
                    };
                var vm = DashboardViewModelBuilder.Build(new DashboardInputs
                {
                    Snapshot = new ChargeSnapshot { CurrentTarget = StopTarget(80), Percent = 80, IsAcOnline = true },
                    State = new PolicyState { DefaultProtection = StopTarget(80) },
                    IsControlAvailable = true,
                    SupportLevel = SupportLevel.Experimental,
                    ControlStyle = style,
                    Options = options,
                    Localizer = l,
                    NowUtc = NowUtc
                });
                var profile = vm.BuildControlProfile();
                var regions = DashboardLayout.GetRegions(profile);
                using (var bmp = new Bitmap(904, 1444))
                using (var g = Graphics.FromImage(bmp))
                {
                    ModeCardRenderer.Draw(g, vm, regions, new ThemePalette(PaletteMode.Dark), null, null);
                }
            }
        }

        [Fact]
        public void CopyAndNormalizeLegacyState_PersistsDefaultProtectionAndLanguageToDiskImmediately()
        {
            var root = Path.Combine(Path.GetTempPath(), "TopUpGuardTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var legacyDir = Path.Combine(root, "legacy");
                Directory.CreateDirectory(legacyDir);
                var legacyPath = Path.Combine(legacyDir, "state.json");
                const string legacyJson = "{\"DefaultMode\":2,\"HasUserPreference\":true,\"RespectExternalModeChange\":false}";
                File.WriteAllText(legacyPath, legacyJson);
                var newPath = Path.Combine(root, "new", "state.json");

                var copied = StateStore.CopyAndNormalizeLegacyState(newPath, legacyPath);

                Assert.True(copied);
                Assert.True(File.Exists(newPath));
                var diskText = File.ReadAllText(newPath);
                Assert.Contains("DefaultProtection", diskText);
                Assert.Contains("LanguagePreference", diskText);
                var loaded = new StateStore(newPath).Load();
                Assert.Equal("mode", loaded.DefaultProtection.Kind);
                Assert.Equal("Quick", loaded.DefaultProtection.OptionId);
                Assert.Equal("auto", loaded.LanguagePreference);
                Assert.Equal(legacyJson, File.ReadAllText(legacyPath));
            }
            finally
            {
                DeleteQuietly(root);
            }
        }

        [Fact]
        public void CopyAndNormalizeLegacyState_CorruptLegacyBacksUpAndWritesValidNormalizedState()
        {
            var root = Path.Combine(Path.GetTempPath(), "TopUpGuardTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var legacyPath = Path.Combine(root, "legacy.json");
                File.WriteAllText(legacyPath, "{\"Version\":1,\"Default");
                var newPath = Path.Combine(root, "target", "state.json");

                var copied = StateStore.CopyAndNormalizeLegacyState(newPath, legacyPath);

                Assert.True(copied);
                var loaded = new StateStore(newPath).Load();
                Assert.NotNull(loaded.DefaultProtection);
                Assert.Equal("Storage", loaded.DefaultProtection.OptionId);
                Assert.Equal("auto", loaded.LanguagePreference);
                Assert.Single(Directory.GetFiles(Path.GetDirectoryName(newPath), "state.json.corrupt-*.bak"));
            }
            finally
            {
                DeleteQuietly(root);
            }
        }

        [Fact]
        public void CopyAndNormalizeLegacyState_DoesNotOverwriteExistingTarget()
        {
            var root = Path.Combine(Path.GetTempPath(), "TopUpGuardTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var legacyPath = Path.Combine(root, "legacy.json");
                File.WriteAllText(legacyPath, "{\"DefaultMode\":2,\"HasUserPreference\":true}");
                var newPath = Path.Combine(root, "state.json");
                const string existing = "{\"Version\":1,\"DefaultMode\":0,\"HasUserPreference\":true,\"LanguagePreference\":\"en-US\"}";
                File.WriteAllText(newPath, existing);

                var copied = StateStore.CopyAndNormalizeLegacyState(newPath, legacyPath);

                Assert.False(copied);
                Assert.Equal(existing, File.ReadAllText(newPath));
            }
            finally
            {
                DeleteQuietly(root);
            }
        }

        private static void DeleteQuietly(string dir)
        {
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
            catch
            {
            }
        }
    }
}
