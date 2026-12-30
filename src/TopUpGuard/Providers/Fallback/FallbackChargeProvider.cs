using System;
using System.Collections.Generic;
using System.Windows.Forms;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Localization;

namespace TopUpGuard.Providers.Fallback
{
    public sealed class FallbackChargeProvider : IChargeControlProvider
    {
        private readonly IWmiGateway _wmi;
        private readonly ILocalizer _l;
        private readonly Func<bool?> _acOnlineProvider;

        public FallbackChargeProvider(IWmiGateway wmi = null, Func<bool?> acOnlineProvider = null, ILocalizer localizer = null)
        {
            _wmi = wmi ?? new SystemManagementWmiGateway();
            _l = localizer ?? new Localizer("auto");
            _acOnlineProvider = acOnlineProvider ?? (() =>
                SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online ? (bool?)true :
                SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline ? (bool?)false : null);
        }

        public string VendorKey { get { return "fallback"; } }

        public SupportLevel SupportLevel { get { return SupportLevel.ReadOnly; } }

        public LimitControlStyle ControlStyle { get { return LimitControlStyle.OptionPills; } }

        public bool IsControlAvailable { get { return false; } }

        public bool TryProbe(out string reasonUnavailable)
        {
            reasonUnavailable = null;
            return true;
        }

        public void EnsureInitialized()
        {
        }

        public IReadOnlyList<LimitOption> GetLimitOptions()
        {
            return new LimitOption[0];
        }

        public string GetCardHintText()
        {
            return _l.T("FallbackCardHint");
        }

        public string GetUnavailableReasonText()
        {
            return _l.T("FallbackUnavailableHint");
        }

        public ProtectionTarget GetRecommendedDefaultTarget()
        {
            return new ProtectionTarget { Kind = "stop", StopPercent = 80 };
        }

        public ProtectionTarget GetFullChargeTarget()
        {
            return null;
        }

        public bool IsSupportedTarget(ProtectionTarget target)
        {
            return false;
        }

        public ChargeSnapshot ReadSnapshot()
        {
            int? percent = null;
            int? designCapacity = null;
            try
            {
                var rows = _wmi.Query("root\\cimv2", "Win32_Battery");
                if (rows != null && rows.Count > 0)
                {
                    percent = WmiValues.AsNullableInt(WmiValues.GetProp(rows[0], "EstimatedChargeRemaining"));
                    designCapacity = WmiValues.AsNullableInt(WmiValues.GetProp(rows[0], "DesignCapacity"));
                }
            }
            catch
            {
            }

            return new ChargeSnapshot
            {
                Percent = percent,
                DesignCapacityMWh = designCapacity,
                IsAcOnline = SafeAcOnline(),
                IsChargingNow = null,
                CurrentTarget = null,
                ReadbackReliability = ReadbackReliability.None,
                BlockWritesForUnknownState = false,
                IsPendingReboot = false
            };
        }

        public ApplyResult ApplyTarget(ProtectionTarget target, TimeSpan verifyTimeout)
        {
            throw new BatteryControlException(_l.T("FallbackWriteUnsupported"));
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
