using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;

namespace TopUpGuard.Localization
{
    public sealed class Localizer : ILocalizer
    {
        private const string ZhCn = "zh-CN";
        private const string EnUs = "en-US";

        private static readonly IReadOnlyDictionary<string, string> ZhView =
            new ReadOnlyDictionary<string, string>(StringsZh.Map);
        private static readonly IReadOnlyDictionary<string, string> EnView =
            new ReadOnlyDictionary<string, string>(StringsEn.Map);

        private readonly object _sync = new object();
        private string _language;

        public Localizer(string initialPreference = "auto")
        {
            _language = ResolveLanguage(initialPreference, CultureInfo.InstalledUICulture.Name);
        }

        public string Language
        {
            get
            {
                lock (_sync)
                {
                    return _language;
                }
            }
        }

        public static string ResolveLanguage(string preference, string uiCultureName)
        {
            if (preference == ZhCn)
            {
                return ZhCn;
            }
            if (preference == EnUs)
            {
                return EnUs;
            }

            if (!string.IsNullOrEmpty(uiCultureName)
                && uiCultureName.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
            {
                return ZhCn;
            }
            return EnUs;
        }

        public static IReadOnlyDictionary<string, string> GetDictionary(string language)
        {
            if (language == ZhCn)
            {
                return ZhView;
            }
            if (language == EnUs)
            {
                return EnView;
            }
            throw new ArgumentException("Unsupported language. Expected zh-CN or en-US.", nameof(language));
        }

        public void ApplyPreference(string preference)
        {
            var resolved = ResolveLanguage(preference, CultureInfo.InstalledUICulture.Name);
            lock (_sync)
            {
                _language = resolved;
            }
        }

        public string T(string key)
        {
            string lang;
            lock (_sync)
            {
                lang = _language;
            }

            if (key != null)
            {
                var map = lang == ZhCn ? StringsZh.Map : StringsEn.Map;
                if (map.TryGetValue(key, out var value) && value != null)
                {
                    return value;
                }
                if (StringsEn.Map.TryGetValue(key, out var enValue) && enValue != null)
                {
                    return enValue;
                }
            }

            return key;
        }

        public string F(string key, params object[] args)
        {
            return string.Format(CultureInfo.CurrentCulture, T(key), args ?? new object[0]);
        }
    }
}
