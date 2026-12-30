using System;
using System.Collections.Generic;
using System.Linq;
using TopUpGuard.Localization;
using TopUpGuard.Providers.Asus;
using TopUpGuard.Providers.Dell;
using TopUpGuard.Providers.Fallback;
using TopUpGuard.Providers.Hp;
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
                    && !string.Equals(c.VendorKey, "fallback", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(c.VendorKey, brand, StringComparison.OrdinalIgnoreCase));
                if (candidate != null)
                {
                    try
                    {
                        if (candidate.TryProbe(out _) && candidate.IsControlAvailable)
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

        public static IReadOnlyList<IChargeControlProvider> CreateDefaultCandidates(IWmiGateway wmi = null, ILocalizer localizer = null)
        {
            return new IChargeControlProvider[]
            {
                new LenovoChargeProvider(localizer: localizer),
                new DellChargeProvider(wmi, localizer),
                new HpChargeProvider(wmi, localizer),
                new AsusChargeProvider(wmi, localizer)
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

        private static IChargeControlProvider CreateFallback(IWmiGateway wmi, ILocalizer localizer = null)
        {
            return new FallbackChargeProvider(wmi, null, localizer);
        }
    }
}
