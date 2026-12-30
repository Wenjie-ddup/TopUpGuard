using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading.Tasks;
using System.Xml;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Diagnostics;
using TopUpGuard.Localization;
using TopUpGuard.Providers.Asus;
using TopUpGuard.Tests.Fakes;
using Xunit;

namespace TopUpGuard.Tests
{
    [Xunit.CollectionDefinition("DiagnosticExporterHooks", DisableParallelization = true)]
    public sealed class DiagnosticExporterHooksCollection
    {
    }

    [Collection("DiagnosticExporterHooks")]
    public sealed class DiagnosticExporterTests
    {
        private const string NS_BIOS_DELL = "root\\dcim\\sysman\\biosattributes";
        private const string NS_SEC_DELL = "root\\dcim\\sysman\\wmisecurity";
        private const string NS_HP = "root\\HP\\InstrumentedBIOS";

        [Fact]
        public void BuildDiagnosticsJson_StripsPasswordRowsSecretsAndUserPaths()
        {
            var ctx = new DiagnosticContext
            {
                AppVersion = "1.0.0",
                VendorKey = "hp",
                SupportLevel = "Experimental",
                IsAdmin = false,
                Language = "en-US",
                OsVersion = "10.0.22631",
                Manufacturer = "HP",
                Model = "EliteBook 840 G11",
                BiosVersion = "Q78 Ver. 01.12",
                Snapshot = new ChargeSnapshot
                {
                    Percent = 64,
                    IsAcOnline = true,
                    CycleCount = 123,
                    DesignCapacityMWh = 45000
                },
                ProbeInfos = new List<ProviderProbeInfo>
                {
                    new ProviderProbeInfo
                    {
                        VendorKey = "hp",
                        Probed = true,
                        Available = false,
                        Reason = "at C:\\Users\\Alice\\AppData\\secret.dll"
                    }
                },
                SettingRows = new List<DiagnosticSettingRow>
                {
                    new DiagnosticSettingRow { Name = "AdminPassword", CurrentValue = "SUPER_SECRET_PWD_999" },
                    new DiagnosticSettingRow { Name = "BatteryPassword", PossibleValuesText = "SECRET123" },
                    new DiagnosticSettingRow { Name = "Charge Threshold", CurrentValue = "80", PossibleValuesText = "60, 70, 80" }
                }
            };

            string json = DiagnosticExporter.BuildDiagnosticsJson(ctx);

            AssertValidJson(json);
            Assert.DoesNotContain("SUPER_SECRET_PWD_999", json);
            Assert.DoesNotContain("SECRET123", json);
            Assert.DoesNotContain("Alice", json);
            Assert.DoesNotContain("alice", json.ToLowerInvariant());
            Assert.DoesNotContain("password", json.ToLowerInvariant());
            Assert.DoesNotContain("SerialNumber", json);
            Assert.DoesNotContain("MachineSN", json);
            Assert.DoesNotContain("UUID", json);
            Assert.DoesNotContain("MacAddress", json);
            Assert.DoesNotContain("MACAddress", json);
            Assert.Contains("EliteBook 840 G11", json);
            Assert.Contains("Charge Threshold", json);
            Assert.Contains("60, 70, 80", json);
            Assert.Contains("<user>", json);
            Assert.Contains("AppData", json);
            Assert.Contains("Contains model and BIOS version only; safe to attach to a public issue.", json);
        }

        [Fact]
        public void BuildDiagnosticsJson_DefenseInDepthFiltersCallerRowsAndScrubsSensitiveWordsEverywhere()
        {
            var ctx = new DiagnosticContext
            {
                AppVersion = "v C:\\Users\\Bob\\app.dll",
                VendorKey = "dell",
                SupportLevel = "Experimental",
                Model = "TestBook 14",
                BiosVersion = "1.2.3",
                Snapshot = null,
                ProbeInfos = new List<ProviderProbeInfo>
                {
                    new ProviderProbeInfo
                    {
                        VendorKey = "dell",
                        Probed = true,
                        Available = false,
                        Reason = "passWord query failed under /Users/Alice/data"
                    }
                },
                SettingRows = new List<DiagnosticSettingRow>
                {
                    new DiagnosticSettingRow { Name = "ChargePasswdRule", LowerBound = "BOUND_SECRET", UpperBound = "UPPER_SECRET" },
                    new DiagnosticSettingRow { Name = "Battery Charge Limit", CurrentValue = "75", LowerBound = "20", UpperBound = "90", PossibleValuesText = "50, 75" }
                }
            };

            string json = DiagnosticExporter.BuildDiagnosticsJson(ctx);
            string lower = json.ToLowerInvariant();

            AssertValidJson(json);
            Assert.DoesNotContain("password", lower);
            Assert.DoesNotContain("passwd", lower);
            Assert.DoesNotContain("BOUND_SECRET", json);
            Assert.DoesNotContain("UPPER_SECRET", json);
            Assert.DoesNotContain("Alice", json);
            Assert.DoesNotContain("Bob", json);
            Assert.Contains("TestBook 14", json);
            Assert.Contains("Battery Charge Limit", json);
            Assert.Contains("50, 75", json);

            string nullJson = DiagnosticExporter.BuildDiagnosticsJson(null);
            AssertValidJson(nullJson);
            Assert.DoesNotContain("password", nullJson.ToLowerInvariant());
        }

        [Fact]
        public void SanitizeText_HandlesNullWindowsAndPosixPaths()
        {
            Assert.Null(DiagnosticExporter.SanitizeText(null));
            Assert.Equal(string.Empty, DiagnosticExporter.SanitizeText(string.Empty));
            Assert.Equal(@"C:\Users\<user>\AppData\secret.dll", DiagnosticExporter.SanitizeText(@"C:\Users\Alice\AppData\secret.dll"));
            Assert.Equal(@"C:\Users\<user>\dir", DiagnosticExporter.SanitizeText(@"d:\users\Bob Smith\dir"));
            Assert.Equal("/Users/<user>/Library/x", DiagnosticExporter.SanitizeText("/Users/Alice/Library/x"));
            Assert.Equal("Battery threshold 80%", DiagnosticExporter.SanitizeText("Battery threshold 80%"));
        }

        [Fact]
        public void FilterSettingRows_RemovesPasswordAndPasswdNamesNullSafe()
        {
            Assert.Empty(DiagnosticExporter.FilterSettingRows(null));

            var filtered = DiagnosticExporter.FilterSettingRows(new[]
            {
                null,
                new DiagnosticSettingRow { Name = "AdminPassword" },
                new DiagnosticSettingRow { Name = "batteryPASSWD" },
                new DiagnosticSettingRow { Name = "Battery Charge" }
            });

            var row = Assert.Single(filtered);
            Assert.Equal("Battery Charge", row.Name);
        }

        [Fact]
        public void CollectContext_ReadOnlyCollectionBuildsContextDropsSecretsAndNeverQueriesPasswordObject()
        {
            var wmi = CreateRichDiagnosticWmi();
            var queriedClasses = new List<string>();
            wmi.OnQuery = (ns, cls) =>
            {
                queriedClasses.Add(cls);
                return null;
            };

            var active = new FakeProvider
            {
                VendorKey = "hp",
                SupportLevel = SupportLevel.Experimental,
                Snapshot = new ChargeSnapshot { Percent = 58, IsAcOnline = true, DesignCapacityMWh = 47000 }
            };

            var ctx = DiagnosticExporter.CollectContext(wmi, active, "2.3.4");

            Assert.Equal("2.3.4", ctx.AppVersion);
            Assert.Equal("hp", ctx.VendorKey);
            Assert.Equal("Experimental", ctx.SupportLevel);
            Assert.Equal("Dell Inc.", ctx.Manufacturer);
            Assert.Equal("TestBook 14", ctx.Model);
            Assert.Equal("B.04.05", ctx.BiosVersion);
            Assert.Equal("10.0.22631", ctx.OsVersion);
            Assert.NotNull(ctx.Snapshot);
            Assert.Equal(58, ctx.Snapshot.Percent);
            Assert.NotNull(ctx.ProbeInfos);
            Assert.Contains(ctx.ProbeInfos, p => p.VendorKey == "lenovo");
            Assert.Contains(ctx.ProbeInfos, p => p.VendorKey == "dell");
            Assert.Contains(ctx.ProbeInfos, p => p.VendorKey == "hp");
            Assert.Contains(ctx.ProbeInfos, p => p.VendorKey == "asus");
            Assert.NotNull(ctx.SettingRows);
            Assert.Contains(ctx.SettingRows, r => r.Name == "PrimaryBattChargeCfg");
            Assert.Contains(ctx.SettingRows, r => r.Name == "CustomChargeStop");
            Assert.Contains(ctx.SettingRows, r => r.Name == "Battery Health Manager");
            Assert.Contains(ctx.SettingRows, r => r.Name == "Charge Threshold");
            Assert.Contains(ctx.SettingRows, r => r.Name == "Battery Health Manager" && r.RequiresPhysicalPresence);
            Assert.DoesNotContain(ctx.SettingRows, r => r.Name.IndexOf("password", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.DoesNotContain(ctx.SettingRows, r => r.Name.IndexOf("passwd", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.DoesNotContain("PasswordObject", queriedClasses);
            Assert.Empty(wmi.Calls);

            string json = DiagnosticExporter.BuildDiagnosticsJson(ctx);
            AssertValidJson(json);
            Assert.Contains("TestBook 14", json);
            Assert.Contains("PrimaryBattChargeCfg", json);
            Assert.Contains("60, 70, 80", json);
            Assert.Contains("Standard, Maximize my battery health", json);
            Assert.DoesNotContain("password", json.ToLowerInvariant());
            Assert.DoesNotContain("SERIAL_SHOULD_NOT_LEAK", json);
            Assert.DoesNotContain("BAT_SN_LEAK", json);
            Assert.DoesNotContain("DELL_PWD_LEAK", json);
            Assert.DoesNotContain("HP_PWD_LEAK", json);

            wmi.OnQuery = (ns, cls) => throw new WmiGatewayException("query denied at C:\\Users\\Alice\\x.dll", true);
            var ctxFail = DiagnosticExporter.CollectContext(wmi, active, "2.3.4");
            string failJson = DiagnosticExporter.BuildDiagnosticsJson(ctxFail);
            AssertValidJson(failJson);
            Assert.DoesNotContain("Alice", failJson);
            Assert.DoesNotContain("password", failJson.ToLowerInvariant());
        }

        [Fact]
        public void ExportForProvider_ReadOnlyCollection_NeverInvokesWriteMethodsAndWritesFile()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            var targetDir = Path.Combine(tempRoot, "nested", "out");
            string openedPath = null;

            try
            {
                Assert.Null(DiagnosticExporter.OpenFolderAndSelectFile);
                Assert.Null(DiagnosticExporter.OverrideExportForTest);

                var wmi = CreateRichDiagnosticWmi();
                wmi.SetRows("root\\wmi", "AsusAtkWmi_WMNB", new Dictionary<string, object> { ["Name"] = "AsusAtkWmi_WMNB" });
                wmi.SetMethods("root\\wmi", "AsusAtkWmi_WMNB", "DEVS", "DSTS");

                wmi.OnQuery = (ns, cls) =>
                {
                    if (string.Equals(cls, "HP_BIOSSetting", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new WmiGatewayException("optional flags failed at C:\\Users\\Alice\\AppData\\flags.dll", false);
                    }
                    return null;
                };
                wmi.OnInvoke = call =>
                {
                    if (string.Equals(call.Method, "DSTS", StringComparison.OrdinalIgnoreCase))
                    {
                        return new MethodResult { Value = 80u };
                    }
                    throw new InvalidOperationException("Unexpected write invoke: " + call.Method);
                };

                DiagnosticExporter.OpenFolderAndSelectFile = path => { openedPath = path; };
                DiagnosticExporter.OverrideExportForTest = () => Task.FromResult("override-must-not-be-used");

                var active = new AsusChargeProvider(wmi, new Localizer("en-US"));
                string savedPath = DiagnosticExporter.ExportForProvider(wmi, active, "1.0.0", targetDir);

                Assert.False(string.IsNullOrWhiteSpace(savedPath));
                Assert.True(File.Exists(savedPath));
                Assert.Equal(Path.GetFullPath(targetDir), Path.GetDirectoryName(savedPath));
                Assert.StartsWith("TopUpGuard-diagnostics-", Path.GetFileName(savedPath));
                Assert.EndsWith(".json", Path.GetFileName(savedPath));
                Assert.Equal(savedPath, openedPath);

                string fileJson = File.ReadAllText(savedPath, Encoding.UTF8);
                AssertValidJson(fileJson);
                Assert.Contains("TestBook 14", fileJson);
                Assert.Contains("1.0.0", fileJson);
                Assert.Contains("Charge Threshold", fileJson);
                Assert.Contains("PrimaryBattChargeCfg", fileJson);
                Assert.Contains("60, 70, 80", fileJson);
                Assert.Contains("<user>", fileJson);

                string lower = fileJson.ToLowerInvariant();
                Assert.DoesNotContain("alice", lower);
                Assert.DoesNotContain("password", lower);
                Assert.DoesNotContain("DELL_PWD_LEAK", fileJson);
                Assert.DoesNotContain("HP_PWD_LEAK", fileJson);
                Assert.DoesNotContain("SERIAL_SHOULD_NOT_LEAK", fileJson);
                Assert.DoesNotContain("BAT_SN_LEAK", fileJson);
                Assert.DoesNotContain("SerialNumber", fileJson);
                Assert.DoesNotContain("override-must-not-be-used", fileJson);

                var forbidden = new HashSet<string>(new[] { "DEVS", "SetAttribute", "SetBIOSSetting", "SetNewPassword" }, StringComparer.OrdinalIgnoreCase);
                Assert.DoesNotContain(wmi.Calls, c => c.Method != null && forbidden.Contains(c.Method));
                Assert.DoesNotContain(wmi.Calls, c => !string.Equals(c.Method, "DSTS", StringComparison.OrdinalIgnoreCase));
            }
            finally
            {
                DiagnosticExporter.OpenFolderAndSelectFile = null;
                DiagnosticExporter.OverrideExportForTest = null;
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, true);
                }
            }

            Assert.Null(DiagnosticExporter.OpenFolderAndSelectFile);
            Assert.Null(DiagnosticExporter.OverrideExportForTest);
        }

        [Fact]
        public async Task Hooks_DefaultNullAndOverrideSettable_AndCollectContextToleratesActiveReadFailureAsync()
        {
            Assert.Null(DiagnosticExporter.OverrideExportForTest);
            Assert.Null(DiagnosticExporter.OpenFolderAndSelectFile);

            try
            {
                DiagnosticExporter.OverrideExportForTest = () => Task.FromResult("override-result");
                Assert.NotNull(DiagnosticExporter.OverrideExportForTest);
                Assert.Equal("override-result", await DiagnosticExporter.OverrideExportForTest());
            }
            finally
            {
                DiagnosticExporter.OverrideExportForTest = null;
            }

            Assert.Null(DiagnosticExporter.OverrideExportForTest);

            var wmi = new FakeWmiGateway();
            wmi.SetRows("root\\cimv2", "Win32_Battery", new Dictionary<string, object>
            {
                ["EstimatedChargeRemaining"] = 41
            });
            var active = new FakeProvider
            {
                VendorKey = "lenovo",
                SupportLevel = SupportLevel.Verified,
                ReadException = new BatteryControlException("provider read failed")
            };

            var ctx = DiagnosticExporter.CollectContext(wmi, active, "9.9.9");
            Assert.NotNull(ctx.Snapshot);
            Assert.Equal(41, ctx.Snapshot.Percent);
            string json = DiagnosticExporter.BuildDiagnosticsJson(ctx);
            AssertValidJson(json);
            Assert.Contains("41", json);
            Assert.Empty(wmi.Calls);
        }

        private static void AssertValidJson(string json)
        {
            Assert.False(string.IsNullOrWhiteSpace(json));
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            using (var reader = JsonReaderWriterFactory.CreateJsonReader(ms, XmlDictionaryReaderQuotas.Max))
            {
                reader.MoveToContent();
                Assert.Equal("root", reader.LocalName);
                while (reader.Read())
                {
                }
            }
        }

        private static FakeWmiGateway CreateRichDiagnosticWmi()
        {
            var wmi = new FakeWmiGateway();
            wmi.SetRows("root\\cimv2", "Win32_ComputerSystem", new Dictionary<string, object>
            {
                ["Manufacturer"] = "Dell Inc.",
                ["Model"] = "TestBook 14",
                ["SerialNumber"] = "SERIAL_SHOULD_NOT_LEAK_CS",
                ["UUID"] = "UUID_SHOULD_NOT_LEAK"
            });
            wmi.SetRows("root\\cimv2", "Win32_BIOS", new Dictionary<string, object>
            {
                ["SMBIOSBIOSVersion"] = "B.04.05",
                ["Version"] = "DELL - B.04.05",
                ["SerialNumber"] = "SERIAL_SHOULD_NOT_LEAK_BIOS"
            });
            wmi.SetRows("root\\cimv2", "Win32_OperatingSystem", new Dictionary<string, object>
            {
                ["Version"] = "10.0.22631"
            });
            wmi.SetRows("root\\cimv2", "Win32_Battery", new Dictionary<string, object>
            {
                ["EstimatedChargeRemaining"] = 58,
                ["DesignCapacity"] = 47000,
                ["SerialNumber"] = "BAT_SN_LEAK"
            });

            wmi.SetRows(NS_BIOS_DELL, "EnumerationAttribute",
                new Dictionary<string, object>
                {
                    ["AttributeName"] = "PrimaryBattChargeCfg",
                    ["CurrentValue"] = "Custom",
                    ["PossibleValue"] = new[] { "Standard", "Custom" }
                },
                new Dictionary<string, object>
                {
                    ["AttributeName"] = "BatteryAdminPassword",
                    ["CurrentValue"] = "DELL_PWD_LEAK_ENUM"
                },
                new Dictionary<string, object>
                {
                    ["AttributeName"] = "WiFi",
                    ["CurrentValue"] = "On",
                    ["PossibleValue"] = new[] { "On", "Off" }
                });
            wmi.SetRows(NS_BIOS_DELL, "IntegerAttribute",
                new Dictionary<string, object>
                {
                    ["AttributeName"] = "CustomChargeStop",
                    ["CurrentValue"] = "80",
                    ["LowerBound"] = 20u,
                    ["UpperBound"] = 100u,
                    ["PossibleValue"] = new[] { "60", "70", "80" }
                });
            wmi.SetRows(NS_SEC_DELL, "PasswordObject", new Dictionary<string, object>
            {
                ["NameId"] = "Admin",
                ["IsPasswordSet"] = 1u,
                ["Password"] = "DELL_PWD_LEAK_OBJECT"
            });

            wmi.SetRows(NS_HP, "HP_BIOSEnumeration",
                new Dictionary<string, object>
                {
                    ["Name"] = "Battery Health Manager",
                    ["Value"] = "Standard",
                    ["PossibleValues"] = new[] { "Standard", "Maximize my battery health" },
                    ["IsReadOnly"] = 0u,
                    ["RequiresPhysicalPresence"] = 0u
                },
                new Dictionary<string, object>
                {
                    ["Name"] = "BatteryPasswdRule",
                    ["Value"] = "HP_PWD_LEAK_ENUM"
                });
            wmi.SetRows(NS_HP, "HP_BIOSInteger", new Dictionary<string, object>
            {
                ["Name"] = "Charge Threshold",
                ["Value"] = 75u,
                ["LowerBound"] = 20u,
                ["UpperBound"] = 100u
            });
            wmi.SetRows(NS_HP, "HP_BIOSSetting", new Dictionary<string, object>
            {
                ["Name"] = "Battery Health Manager",
                ["IsReadOnly"] = 0u,
                ["RequiresPhysicalPresence"] = 1u
            });

            return wmi;
        }
    }
}
