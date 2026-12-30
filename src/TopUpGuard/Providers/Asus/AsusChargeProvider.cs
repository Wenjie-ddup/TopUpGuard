using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Forms;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Localization;

namespace TopUpGuard.Providers.Asus
{
    public sealed class AsusChargeProvider : IChargeControlProvider
    {
        private const string NS_CIMV2 = "root\\cimv2";
        private const string NS_WMI = "root\\wmi";
        private const string CLS_ATK = "AsusAtkWmi_WMNB";
        private const long RsocDeviceId = 0x00120057L;

        private static readonly int[] PresetPercents = { 60, 70, 80, 100 };

        private readonly IWmiGateway _wmi;
        private readonly ILocalizer _l;
        private readonly Func<bool?> _acOnlineProvider;

        private bool _probed;
        private ProtectionTarget _lastWrittenTarget;

        public AsusChargeProvider(
            IWmiGateway wmi = null,
            ILocalizer localizer = null,
            Func<bool?> acOnlineProvider = null)
        {
            _wmi = wmi ?? new SystemManagementWmiGateway();
            _l = localizer ?? new Localizer("auto");
            _acOnlineProvider = acOnlineProvider ?? (() =>
                SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online ? (bool?)true :
                SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline ? (bool?)false : null);
        }

        public string VendorKey { get { return "asus"; } }

        public SupportLevel SupportLevel { get { return SupportLevel.Experimental; } }

        public LimitControlStyle ControlStyle { get { return LimitControlStyle.OptionPills; } }

        public bool IsControlAvailable { get { return _probed; } }

        public bool TryProbe(out string reasonUnavailable)
        {
            reasonUnavailable = null;
            _probed = false;

            try
            {
                var csRows = _wmi.Query(NS_CIMV2, "Win32_ComputerSystem");
                string manufacturer = csRows != null && csRows.Count > 0
                    ? WmiValues.GetStringProp(csRows[0], "Manufacturer") ?? string.Empty
                    : string.Empty;

                if (manufacturer.IndexOf("asus", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    reasonUnavailable = _l.T("AsusUnavailableHint");
                    return false;
                }

                var atkRows = _wmi.Query(NS_WMI, CLS_ATK);
                bool hasInstance = atkRows != null && atkRows.Count > 0;
                bool hasDevs = _wmi.HasMethod(NS_WMI, CLS_ATK, "DEVS");
                bool hasDsts = _wmi.HasMethod(NS_WMI, CLS_ATK, "DSTS");

                if (!hasInstance || !hasDevs || !hasDsts)
                {
                    reasonUnavailable = _l.T("AsusUnavailableHint");
                    return false;
                }

                _probed = true;
                return true;
            }
            catch
            {
                _probed = false;
                reasonUnavailable = _l.T("AsusUnavailableHint");
                return false;
            }
        }

        public void EnsureInitialized()
        {
            if (!_probed)
            {
                TryProbe(out _);
            }
        }

        public IReadOnlyList<LimitOption> GetLimitOptions()
        {
            var list = new List<LimitOption>();
            for (int i = 0; i < PresetPercents.Length; i++)
            {
                int pct = PresetPercents[i];
                string text = pct.ToString(CultureInfo.InvariantCulture);
                list.Add(new LimitOption
                {
                    RegionId = "opt-" + i.ToString(CultureInfo.InvariantCulture),
                    Id = "stop:" + text,
                    Title = _l.F("AsusPresetTitleFormat", pct),
                    Subtitle = _l.T("StopAtShort"),
                    IconKey = pct >= 100 ? "plug" : "leaf",
                    Target = MakeStopTarget(pct)
                });
            }

            return list;
        }

        public string GetCardHintText()
        {
            return IsControlAvailable ? _l.T("AsusCardHint") : _l.T("AsusUnavailableHint");
        }

        public string GetUnavailableReasonText()
        {
            return _l.T("AsusUnavailableHint");
        }

        public ProtectionTarget GetRecommendedDefaultTarget()
        {
            return MakeStopTarget(80);
        }

        public ProtectionTarget GetFullChargeTarget()
        {
            return MakeStopTarget(100);
        }

        public bool IsSupportedTarget(ProtectionTarget target)
        {
            return target != null
                && string.Equals(target.Kind, "stop", StringComparison.OrdinalIgnoreCase)
                && target.StopPercent.HasValue
                && target.StopPercent.Value >= 20
                && target.StopPercent.Value <= 100;
        }

        public ChargeSnapshot ReadSnapshot()
        {
            int? percent = null;
            try
            {
                var batRows = _wmi.Query(NS_CIMV2, "Win32_Battery");
                if (batRows != null && batRows.Count > 0)
                {
                    percent = WmiValues.AsNullableInt(WmiValues.GetProp(batRows[0], "EstimatedChargeRemaining"));
                }
            }
            catch
            {
            }

            long? dstsValue = null;
            try
            {
                var result = _wmi.InvokePositional(NS_WMI, CLS_ATK, null, null, "DSTS", new object[] { RsocDeviceId });
                dstsValue = TryConvertInt64(ExtractReturnValue(result));
            }
            catch (WmiGatewayException wex) when (wex.IsAccessDenied)
            {
                throw new RequiresElevationException(_l.T("ErrorRequiresElevation"), wex);
            }
            catch
            {
                dstsValue = null;
            }

            ProtectionTarget currentTarget;
            ReadbackReliability reliability;
            if (dstsValue.HasValue && dstsValue.Value >= 1L && dstsValue.Value <= 100L)
            {
                currentTarget = MakeStopTarget((int)dstsValue.Value);
                reliability = ReadbackReliability.CacheOnlyReadback;
            }
            else if (_lastWrittenTarget != null)
            {
                currentTarget = _lastWrittenTarget.Clone();
                reliability = ReadbackReliability.CacheOnlyReadback;
            }
            else
            {
                currentTarget = null;
                reliability = ReadbackReliability.None;
            }

            return new ChargeSnapshot
            {
                CurrentTarget = currentTarget,
                ReadbackReliability = reliability,
                BlockWritesForUnknownState = false,
                IsPendingReboot = false,
                ActiveOptionId = currentTarget != null ? currentTarget.OptionId : null,
                Percent = percent,
                IsAcOnline = SafeAcOnline(),
                IsChargingNow = null
            };
        }

        public ApplyResult ApplyTarget(ProtectionTarget target, TimeSpan verifyTimeout)
        {
            if (!IsSupportedTarget(target))
            {
                throw new BatteryControlException(_l.T("ErrorUnsupportedTarget"));
            }

            int percent = target.StopPercent.Value;
            MethodResult result;
            try
            {
                result = _wmi.InvokePositional(
                    NS_WMI, CLS_ATK, null, null, "DEVS", new object[] { RsocDeviceId, (long)percent });
            }
            catch (WmiGatewayException wex) when (wex.IsAccessDenied)
            {
                throw new RequiresElevationException(_l.T("ErrorRequiresElevation"), wex);
            }
            catch (WmiGatewayException wex)
            {
                throw new BatteryControlException(wex.Message, wex);
            }

            object rawReturn = ExtractReturnValue(result);
            long? code = TryConvertInt64(rawReturn);
            if (!code.HasValue || code.Value < 0L || code.Value > 0x7FFFFFFFL)
            {
                throw new BatteryControlException(_l.F("ErrorBiosWriteFailedFormat", rawReturn ?? "null"));
            }

            _lastWrittenTarget = target.Clone();
            return new ApplyResult
            {
                Status = ApplyStatus.Applied,
                IsReadbackCacheOnly = true
            };
        }

        private static ProtectionTarget MakeStopTarget(int percent)
        {
            return new ProtectionTarget
            {
                Kind = "stop",
                StopPercent = percent
            };
        }

        private static object ExtractReturnValue(MethodResult result)
        {
            if (result == null)
            {
                return null;
            }

            if (result.Value != null)
            {
                return result.Value;
            }

            if (result.Outputs != null && result.Outputs.TryGetValue("ReturnValue", out var rv))
            {
                return rv;
            }

            return null;
        }

        private static long? TryConvertInt64(object raw)
        {
            if (raw == null || raw is string s && string.IsNullOrWhiteSpace(s))
            {
                return null;
            }

            try
            {
                return Convert.ToInt64(raw, CultureInfo.InvariantCulture);
            }
            catch
            {
                return null;
            }
        }

        private bool? SafeAcOnline()
        {
            try
            {
                return _acOnlineProvider != null ? _acOnlineProvider() : null;
            }
            catch
            {
                return null;
            }
        }
    }
}
