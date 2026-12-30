using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TopUpGuard.Localization;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class LocalizationTests
    {
        [Fact]
        public void ResolveLanguage_PrefixAndFallbackMatrix()
        {
            Assert.Equal("zh-CN", Localizer.ResolveLanguage("zh-CN", "en-US"));
            Assert.Equal("en-US", Localizer.ResolveLanguage("en-US", "zh-CN"));

            foreach (var culture in new[] { "zh-CN", "zh-TW", "zh-Hant", "zh-HK", "zh-Hans" })
            {
                Assert.Equal("zh-CN", Localizer.ResolveLanguage("auto", culture));
            }

            foreach (var culture in new[] { "en-US", "de-DE", "ja-JP" })
            {
                Assert.Equal("en-US", Localizer.ResolveLanguage("auto", culture));
            }

            Assert.Equal("en-US", Localizer.ResolveLanguage("auto", ""));
            Assert.Equal("en-US", Localizer.ResolveLanguage("auto", null));

            Assert.Equal("zh-CN", Localizer.ResolveLanguage("fr-FR", "zh-CN"));
            Assert.Equal("en-US", Localizer.ResolveLanguage("fr-FR", "de-DE"));

            Assert.False(string.IsNullOrWhiteSpace(Localizer.GetDictionary("zh-CN")["AppTitle"]));
            Assert.Throws<ArgumentException>(() => Localizer.GetDictionary("fr-FR"));
            Assert.Throws<ArgumentException>(() => Localizer.GetDictionary(""));
            Assert.Throws<ArgumentException>(() => Localizer.GetDictionary(null));
        }

        [Fact]
        public void Dictionaries_HaveIdenticalKeysAndPlaceholders_AndNonEmptyValues()
        {
            var zh = Localizer.GetDictionary("zh-CN");
            var en = Localizer.GetDictionary("en-US");

            Assert.True(zh.Count >= 120, "Expected at least 120 zh-CN keys, got " + zh.Count);
            Assert.True(en.Count >= 120, "Expected at least 120 en-US keys, got " + en.Count);
            Assert.True(new HashSet<string>(zh.Keys, StringComparer.Ordinal).SetEquals(en.Keys));

            foreach (var key in zh.Keys)
            {
                Assert.False(string.IsNullOrWhiteSpace(zh[key]), "Empty zh value for " + key);
                Assert.False(string.IsNullOrWhiteSpace(en[key]), "Empty en value for " + key);

                var zhPh = ExtractPlaceholders(zh[key]);
                var enPh = ExtractPlaceholders(en[key]);
                Assert.True(zhPh.SetEquals(enPh), "Placeholder mismatch for key " + key);
            }

            Assert.Contains("TopUpGuard", en["AppTitle"]);
            Assert.Contains("充满", zh["TopUpCta"]);
            Assert.Contains("100%", en["TopUpCta"]);

            var requiredKeys = new[]
            {
                "StatusProtectDefaultRestored",
                "ErrorBiosPasswordProtected",
                "ErrorRequiresElevation",
                "ErrorAlreadyAdminWriteRejected",
                "StatusPendingRebootApplied",
                "ErrorInvalidRangeOrder",
                "StatusReadOnlyUnavailable",
                "DiagExported",
                "LangMenu"
            };

            foreach (var key in requiredKeys)
            {
                Assert.True(zh.ContainsKey(key), "Missing zh key " + key);
                Assert.True(en.ContainsKey(key), "Missing en key " + key);
                Assert.NotEqual(zh[key], en[key]);
            }

            Assert.Contains("重启", zh["StatusPendingRebootApplied"]);
            Assert.Contains("语言", zh["LangMenu"]);
            Assert.Contains("Language", en["LangMenu"]);
            Assert.Contains("BIOS", zh["ErrorBiosPasswordProtected"]);
            Assert.Contains("密码", zh["ErrorBiosPasswordProtected"]);
            Assert.Contains("起充", zh["ErrorInvalidRangeOrder"]);
            Assert.Contains("停充", zh["ErrorInvalidRangeOrder"]);
        }

        [Fact]
        public void InstanceLocalizer_SwitchingLanguageDoesNotAffectAnotherInstance()
        {
            ILocalizer zh = new Localizer("zh-CN");
            ILocalizer en = new Localizer("en-US");

            Assert.Equal("zh-CN", zh.Language);
            Assert.Equal("en-US", en.Language);
            Assert.NotEqual(zh.T("TopUpCta"), en.T("TopUpCta"));

            var zhCtaBefore = zh.T("TopUpCta");
            zh.ApplyPreference("en-US");
            Assert.Equal("en-US", zh.Language);
            Assert.Equal("en-US", en.Language);
            Assert.Equal(en.T("TopUpCta"), zh.T("TopUpCta"));
            Assert.NotEqual(zhCtaBefore, zh.T("TopUpCta"));

            zh.ApplyPreference("zh-CN");
            Assert.Equal("zh-CN", zh.Language);
            Assert.Equal("en-US", en.Language);

            Assert.Contains("2", zh.F("TopUpHoursFormat", 2));
            Assert.Contains("小时", zh.F("TopUpHoursFormat", 2));
            Assert.Contains("2", en.F("TopUpHoursFormat", 2));

            foreach (var kv in Localizer.GetDictionary("zh-CN"))
            {
                if (kv.Value.Contains("{0}"))
                {
                    var formatted = zh.F(kv.Key, 123);
                    Assert.False(string.IsNullOrWhiteSpace(formatted));
                    Assert.DoesNotContain("{0}", formatted);
                }
            }

            Assert.Equal("NonExistentLocalizationKey_12345", zh.T("NonExistentLocalizationKey_12345"));
            zh.ApplyPreference("auto");
            Assert.True(zh.Language == "zh-CN" || zh.Language == "en-US");
            Assert.Equal("en-US", en.Language);
        }

        [Fact]
        public void GetDictionary_ReturnsReadOnlyViewForBothLanguages()
        {
            foreach (var lang in new[] { "zh-CN", "en-US" })
            {
                var dict = Localizer.GetDictionary(lang);
                var mutableView = Assert.IsAssignableFrom<IDictionary<string, string>>(dict);
                Assert.True(mutableView.IsReadOnly);
                var originalTitle = dict["AppTitle"];

                Assert.Throws<NotSupportedException>(() => mutableView.Add("__readonly_probe__", "x"));
                Assert.Throws<NotSupportedException>(() => mutableView["AppTitle"] = "mutated-title");
                Assert.Throws<NotSupportedException>(() => mutableView.Remove("AppTitle"));

                Assert.False(dict.ContainsKey("__readonly_probe__"));
                Assert.Equal(originalTitle, dict["AppTitle"]);
            }
        }

        private static HashSet<string> ExtractPlaceholders(string value)
        {
            return new HashSet<string>(
                Regex.Matches(value, @"\{\d+\}").Cast<Match>().Select(m => m.Value),
                StringComparer.Ordinal);
        }
    }
}
