using System;
using System.Collections.Generic;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using Xunit;

namespace TopUpGuard.Tests
{
    public sealed class WmiGatewayAndValuesTests
    {
        [Fact]
        public void AsStringList_HandlesStringArrayAndSingleStringWithoutSplittingSpaces()
        {
            Assert.Equal(new[] { "Standard", "Custom" }, WmiValues.AsStringList(new string[] { "Standard", "Custom" }));

            var single = WmiValues.AsStringList("Maximize my battery health");
            Assert.Single(single);
            Assert.Equal("Maximize my battery health", single[0]);

            Assert.Empty(WmiValues.AsStringList(null));
            Assert.Empty(WmiValues.AsStringList(""));
            Assert.Empty(WmiValues.AsStringList("   "));
            Assert.Empty(WmiValues.AsStringList(123));
            Assert.Equal(new[] { "A", "1" }, WmiValues.AsStringList(new object[] { "A", null, 1 }));

            Assert.True(WmiValues.AsBoolFlag(1u));
            Assert.True(WmiValues.AsBoolFlag(1));
            Assert.True(WmiValues.AsBoolFlag(true));
            Assert.True(WmiValues.AsBoolFlag("true"));
            Assert.True(WmiValues.AsBoolFlag("True"));
            Assert.True(WmiValues.AsBoolFlag("1"));
            Assert.False(WmiValues.AsBoolFlag(0u));
            Assert.False(WmiValues.AsBoolFlag(0));
            Assert.False(WmiValues.AsBoolFlag(false));
            Assert.False(WmiValues.AsBoolFlag("0"));
            Assert.False(WmiValues.AsBoolFlag(null));

            var caseSensitiveRow = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                { "Manufacturer", "Dell Inc." },
                { "Estimate", (uint)42 }
            };
            Assert.Equal("Dell Inc.", WmiValues.GetProp(caseSensitiveRow, "manufacturer"));
            Assert.Equal("Dell Inc.", WmiValues.GetStringProp(caseSensitiveRow, "MANUFACTURER"));
            Assert.Null(WmiValues.GetProp(caseSensitiveRow, "missing"));
            Assert.Null(WmiValues.GetStringProp(caseSensitiveRow, "missing"));
            Assert.Null(WmiValues.GetProp(null, "Manufacturer"));

            Assert.Equal("12", WmiValues.AsString(12));
            Assert.Null(WmiValues.AsString(null));
            Assert.Equal(42, WmiValues.AsNullableInt((uint)42));
            Assert.Equal(42, WmiValues.AsNullableInt("42"));
            Assert.Null(WmiValues.AsNullableInt("not-a-number"));
            Assert.Null(WmiValues.AsNullableInt(null));
            Assert.Equal(42L, WmiValues.AsNullableLong("42"));
            Assert.Null(WmiValues.AsNullableLong("xyz"));
            Assert.Null(WmiValues.AsNullableLong(null));
        }

        [Fact]
        public void SystemManagementWmiGateway_ReadOnlyQueryOnRealWindows_Works()
        {
            var gateway = new SystemManagementWmiGateway();
            var rows = gateway.Query("root\\cimv2", "Win32_ComputerSystem");

            Assert.NotNull(rows);
            Assert.NotEmpty(rows);
            Assert.False(string.IsNullOrWhiteSpace(WmiValues.GetStringProp(rows[0], "Manufacturer")));

            foreach (var row in rows)
            {
                Assert.NotNull(row);
                foreach (var kv in row)
                {
                    Assert.DoesNotContain("password", kv.Key.ToLowerInvariant());
                }
            }

            Assert.True(gateway.HasMethod("root\\cimv2", "Win32_Process", "Create"));
            Assert.False(gateway.HasMethod("root\\cimv2", "Win32_Process", "T3_NoSuchMethod_9F27"));
            Assert.False(gateway.HasMethod("root\\cimv2", "Win32_T3_NoSuchClass_9F27", "Create"));
        }

        [Fact]
        public void MethodResult_WmiGatewayException_AndRequiresElevation_Contracts()
        {
            var outputs = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["ReturnValue"] = 0u,
                ["Status"] = 3u
            };
            var result = new MethodResult { Value = 0u, Outputs = outputs };
            Assert.Equal(0u, result.Value);
            Assert.Equal(3u, result.Outputs["status"]);

            var inner = new InvalidOperationException("inner");
            var wmiEx = new WmiGatewayException("denied", true, inner);
            Assert.Equal("denied", wmiEx.Message);
            Assert.True(wmiEx.IsAccessDenied);
            Assert.Same(inner, wmiEx.InnerException);
            Assert.False(new WmiGatewayException("other", false).IsAccessDenied);

            var elev = new RequiresElevationException("need admin", inner);
            Assert.IsAssignableFrom<BatteryControlException>(elev);
            Assert.True(elev is BatteryControlException);
            Assert.Equal("need admin", elev.Message);
            Assert.Same(inner, elev.InnerException);
            Assert.Null(new RequiresElevationException("plain").InnerException);
        }
    }
}
