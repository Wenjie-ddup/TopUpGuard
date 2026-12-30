using System;
using System.Collections.Generic;
using System.Linq;
using TopUpGuard.Battery;
using TopUpGuard.Localization;
using TopUpGuard.Providers.Lenovo;

namespace TopUpGuard.Control
{
    public static class ProviderRegistry
    {
        public static IChargeControlProvider Select(IWmiGateway wmi, ILocalizer localizer, IReadOnlyList<IChargeControlProvider> candidates = null)
        {
            var pool = candidates ?? CreateDefaultCandidates(wmi, localizer);
            if (pool == null)
            {
                pool = new IChargeControlProvider[0];
            }

            string manufacturer = string.Empty;
            try
            {
                if (wmi != null)
                {
                    var rows = wmi.Query("root\\cimv2", "Win32_ComputerSystem");
                    if (rows != null && rows.Count > 0)
                    {
                        manufacturer = WmiValues.GetStringProp(rows[0], "Manufacturer") ?? string.Empty;
                    }
                }
            }
            catch
            {
                manufacturer = string.Empty;
            }

            var brand = MatchBrandVendorKey(manufacturer);
            if (brand != null)
            {
                var candidate = pool.FirstOrDefault(c => c != null
                    && string.Equals(c.VendorKey, brand, StringComparison.OrdinalIgnoreCase));
                if (candidate != null)
                {
                    try
                    {
                        if (candidate.TryProbe(out _))
                        {
                            return candidate;
                        }
                    }
                    catch
                    {
                    }
                }
            }

            var fallback = pool.FirstOrDefault(c => c != null
                && string.Equals(c.VendorKey, "fallback", StringComparison.OrdinalIgnoreCase));
            if (fallback != null)
            {
                return fallback;
            }

            return CreateFallback(wmi, localizer);
        }

        public static IReadOnlyList<IChargeControlProvider> CreateDefaultCandidates(IWmiGateway wmi, ILocalizer localizer)
        {
            return new IChargeControlProvider[]
            {
                new LenovoChargeProvider(localizer: localizer)
            };
        }

        private static string MatchBrandVendorKey(string manufacturer)
        {
            if (string.IsNullOrEmpty(manufacturer))
            {
                return null;
            }

            var m = manufacturer.ToLowerInvariant();
            if (m.Contains("lenovo")) return "lenovo";
            if (m.Contains("dell")) return "dell";
            if (m.Contains("hp") || m.Contains("hewlett-packard") || m.Contains("hp inc")) return "hp";
            if (m.Contains("asus")) return "asus";
            return null;
        }

        private static IChargeControlProvider CreateFallback(IWmiGateway wmi, ILocalizer localizer)
        {
            return new InternalReadOnlyFallbackProvider(wmi, localizer);
        }

        private sealed class InternalReadOnlyFallbackProvider : IChargeControlProvider
        {
            private readonly IWmiGateway _wmi;
            private readonly ILocalizer _l;

            public InternalReadOnlyFallbackProvider(IWmiGateway wmi, ILocalizer localizer)
            {
                _wmi = wmi;
                _l = localizer;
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
                return _l != null ? _l.T("FallbackCardHint") : string.Empty;
            }

            public string GetUnavailableReasonText()
            {
                return _l != null ? _l.T("FallbackUnavailableHint") : string.Empty;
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
                try
                {
                    if (_wmi != null)
                    {
                        var rows = _wmi.Query("root\\cimv2", "Win32_Battery");
                        if (rows != null && rows.Count > 0)
                        {
                            percent = WmiValues.AsNullableInt(WmiValues.GetProp(rows[0], "EstimatedChargeRemaining"));
                        }
                    }
                }
                catch
                {
                }

                return new ChargeSnapshot
                {
                    Percent = percent,
                    CurrentTarget = null,
                    ReadbackReliability = ReadbackReliability.None,
                    BlockWritesForUnknownState = false
                };
            }

            public ApplyResult ApplyTarget(ProtectionTarget target, TimeSpan verifyTimeout)
            {
                throw new BatteryControlException("Charge control is not available on this model.");
            }
        }
    }
}
