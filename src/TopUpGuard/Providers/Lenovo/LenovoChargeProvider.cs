using System;
using System.Collections.Generic;
using System.IO;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Localization;

namespace TopUpGuard.Providers.Lenovo
{
    public sealed class LenovoChargeProvider : IChargeControlProvider
    {
        private IBatteryModeController _inner;
        private readonly Func<string> _addinDirResolver;
        private readonly bool _injectedInner;
        private bool _probedAvailable;
        private List<ChargeMode> _supportedCache;
        private readonly ILocalizer _l;

        public LenovoChargeProvider(
            IBatteryModeController inner = null,
            ILocalizer localizer = null,
            Func<string> addinDirResolver = null)
        {
            _inner = inner;
            _injectedInner = inner != null;
            _l = localizer ?? new Localizer("auto");
            _addinDirResolver = addinDirResolver ?? (() => VantagePathResolver.ResolveLatestAddinDir());
        }

        public string VendorKey
        {
            get { return "lenovo"; }
        }

        public SupportLevel SupportLevel
        {
            get { return SupportLevel.Verified; }
        }

        public LimitControlStyle ControlStyle
        {
            get { return LimitControlStyle.VendorModes; }
        }

        public bool IsControlAvailable
        {
            get
            {
                if (!_probedAvailable && !_injectedInner)
                {
                    return false;
                }

                if (_supportedCache == null || _supportedCache.Count == 0)
                {
                    return true;
                }

                return _supportedCache.Contains(ChargeMode.Conservation)
                    || _supportedCache.Contains(ChargeMode.Normal)
                    || _supportedCache.Contains(ChargeMode.RapidCharge);
            }
        }

        public bool TryProbe(out string reasonUnavailable)
        {
            reasonUnavailable = null;
            if (_injectedInner)
            {
                _probedAvailable = true;
                return true;
            }

            try
            {
                var dir = _addinDirResolver();
                if (!string.IsNullOrEmpty(dir)
                    && File.Exists(Path.Combine(dir, "IdeaBatteryAgent.dll")))
                {
                    _probedAvailable = true;
                    return true;
                }

                _probedAvailable = false;
                reasonUnavailable = _l.T("LenovoUnavailableHint");
                return false;
            }
            catch (Exception ex)
            {
                _probedAvailable = false;
                reasonUnavailable = string.IsNullOrEmpty(ex.Message) ? _l.T("LenovoUnavailableHint") : ex.Message;
                return false;
            }
        }

        public void EnsureInitialized()
        {
            try
            {
                if (_inner == null)
                {
                    _inner = new VantageBatteryController(_addinDirResolver());
                }

                var snap = _inner.ReadSnapshot();
                _supportedCache = snap?.SupportedModes != null
                    ? new List<ChargeMode>(snap.SupportedModes)
                    : new List<ChargeMode>();
            }
            catch (BatteryControlException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new BatteryControlException("Failed to initialize Lenovo battery component: " + ex.Message, ex);
            }
        }

        public IReadOnlyList<LimitOption> GetLimitOptions()
        {
            var list = new List<LimitOption>();

            if (IsModeKnownSupported(ChargeMode.Conservation))
            {
                list.Add(new LimitOption
                {
                    RegionId = "mode-conservation",
                    Id = "Storage",
                    Title = _l.T("ModeStorageTitle"),
                    Subtitle = _l.T("ModeStorageBandSubtitle"),
                    IconKey = "leaf",
                    Target = Mode("Storage")
                });
            }

            if (IsModeKnownSupported(ChargeMode.Normal))
            {
                list.Add(new LimitOption
                {
                    RegionId = "mode-normal",
                    Id = "Normal",
                    Title = _l.T("ModeNormalTitle"),
                    Subtitle = "100%",
                    IconKey = "plug",
                    Target = Mode("Normal")
                });
            }

            if (IsModeKnownSupported(ChargeMode.RapidCharge))
            {
                list.Add(new LimitOption
                {
                    RegionId = "mode-rapid",
                    Id = "Quick",
                    Title = _l.T("ModeQuickTitle"),
                    Subtitle = "100%",
                    IconKey = "bolt",
                    Target = Mode("Quick")
                });
            }

            return list;
        }

        public string GetCardHintText()
        {
            return _l.T("LenovoBandHint");
        }

        public string GetUnavailableReasonText()
        {
            return _l.T("LenovoUnavailableHint");
        }

        public ProtectionTarget GetRecommendedDefaultTarget()
        {
            if (_supportedCache != null && _supportedCache.Count > 0 && !_supportedCache.Contains(ChargeMode.Conservation))
            {
                foreach (var mode in _supportedCache)
                {
                    var target = ProtectionTargetForMode(mode);
                    if (target != null)
                    {
                        return target;
                    }
                }
            }

            return Mode("Storage");
        }

        public ProtectionTarget GetFullChargeTarget()
        {
            return Mode("Normal");
        }

        public bool IsSupportedTarget(ProtectionTarget target)
        {
            if (!IsControlAvailable || target == null || target.Kind != "mode")
            {
                return false;
            }

            if (!TryParseOptionId(target.OptionId, out var mode))
            {
                return false;
            }

            return _supportedCache == null || _supportedCache.Count == 0 || _supportedCache.Contains(mode);
        }

        public ChargeSnapshot ReadSnapshot()
        {
            EnsureInnerReady();
            var s = _inner.ReadSnapshot();
            _supportedCache = s?.SupportedModes != null
                ? new List<ChargeMode>(s.SupportedModes)
                : new List<ChargeMode>();

            var currentTarget = s != null && s.Mode != ChargeMode.Unknown ? ProtectionTargetForMode(s.Mode) : null;
            var isUnknown = s == null || s.Mode == ChargeMode.Unknown;

            return new ChargeSnapshot
            {
                CurrentTarget = currentTarget,
                ReadbackReliability = ReadbackReliability.VerifiedReadback,
                BlockWritesForUnknownState = isUnknown,
                IsPendingReboot = false,
                ActiveOptionId = currentTarget?.OptionId,
                Percent = s?.Percent,
                IsAcOnline = s?.IsAcOnline,
                IsChargingNow = s != null && s.ChargeState == BatteryChargeStatusState.Charging,
                CycleCount = s?.CycleCount,
                TemperatureC = s?.TemperatureC,
                VoltageMv = s?.VoltageMv,
                DesignCapacityMWh = s?.DesignCapacityMWh,
                FullChargeCapacityMWh = s?.FullChargeCapacityMWh,
                PowerWatts = s?.PowerWatts
            };
        }

        public ApplyResult ApplyTarget(ProtectionTarget target, TimeSpan verifyTimeout)
        {
            if (!IsSupportedTarget(target) || !TryParseOptionId(target.OptionId, out var mode))
            {
                throw new BatteryControlException("Unsupported Lenovo charge target.");
            }

            EnsureInnerReady();
            _inner.SetModeVerified(mode, verifyTimeout);

            var after = _inner.ReadSnapshot();
            _supportedCache = after?.SupportedModes != null
                ? new List<ChargeMode>(after.SupportedModes)
                : new List<ChargeMode>();

            if (after == null || after.Mode != mode)
            {
                throw new BatteryControlException("Read-back mode mismatch after set: expected " + mode
                    + ", got " + (after == null ? "null" : after.Mode.ToString()));
            }

            return new ApplyResult { Status = ApplyStatus.Applied };
        }

        private void EnsureInnerReady()
        {
            if (_inner == null)
            {
                EnsureInitialized();
            }
        }

        private bool IsModeKnownSupported(ChargeMode mode)
        {
            return _supportedCache == null || _supportedCache.Count == 0 || _supportedCache.Contains(mode);
        }

        private static bool TryParseOptionId(string optionId, out ChargeMode mode)
        {
            if (string.Equals(optionId, "Storage", StringComparison.OrdinalIgnoreCase))
            {
                mode = ChargeMode.Conservation;
                return true;
            }
            if (string.Equals(optionId, "Normal", StringComparison.OrdinalIgnoreCase))
            {
                mode = ChargeMode.Normal;
                return true;
            }
            if (string.Equals(optionId, "Quick", StringComparison.OrdinalIgnoreCase))
            {
                mode = ChargeMode.RapidCharge;
                return true;
            }

            mode = ChargeMode.Unknown;
            return false;
        }

        private static ProtectionTarget ProtectionTargetForMode(ChargeMode mode)
        {
            switch (mode)
            {
                case ChargeMode.Conservation:
                    return Mode("Storage");
                case ChargeMode.Normal:
                    return Mode("Normal");
                case ChargeMode.RapidCharge:
                    return Mode("Quick");
                default:
                    return null;
            }
        }

        private static ProtectionTarget Mode(string optionId)
        {
            return new ProtectionTarget { Kind = "mode", OptionId = optionId };
        }
    }
}
