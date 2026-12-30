using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using TopUpGuard.Control;

namespace TopUpGuard.Diagnostics
{
    public sealed class ProviderProbeInfo
    {
        public string VendorKey { get; set; }
        public bool Probed { get; set; }
        public bool Available { get; set; }
        public string Reason { get; set; }
    }

    public sealed class DiagnosticSettingRow
    {
        public string Name { get; set; }
        public string CurrentValue { get; set; }
        public string PossibleValuesText { get; set; }
        public string LowerBound { get; set; }
        public string UpperBound { get; set; }
        public bool IsReadOnly { get; set; }
        public bool RequiresPhysicalPresence { get; set; }
    }

    public sealed class DiagnosticContext
    {
        public string AppVersion { get; set; }
        public string VendorKey { get; set; }
        public string SupportLevel { get; set; }
        public bool IsAdmin { get; set; }
        public string Language { get; set; }
        public string OsVersion { get; set; }
        public string Manufacturer { get; set; }
        public string Model { get; set; }
        public string BiosVersion { get; set; }
        public ChargeSnapshot Snapshot { get; set; }
        public IReadOnlyList<ProviderProbeInfo> ProbeInfos { get; set; }
        public IReadOnlyList<DiagnosticSettingRow> SettingRows { get; set; }
    }

    public static class DiagnosticExporter
    {
        private const string PrivacyNoteText = "Contains model and BIOS version only; safe to attach to a public issue.";
        private const string NS_CIMV2 = "root\\cimv2";
        private const string NS_DELL_BIOS = "root\\dcim\\sysman\\biosattributes";
        private const string NS_HP = "root\\HP\\InstrumentedBIOS";

        public static Action<string> OpenFolderAndSelectFile { get; set; }

        public static Func<Task<string>> OverrideExportForTest { get; set; }

        public static string ExportForProvider(IWmiGateway wmi, IChargeControlProvider activeProvider, string appVersion, string targetDir = null)
        {
            var ctx = CollectContext(wmi, activeProvider, appVersion);
            string json = BuildDiagnosticsJson(ctx);
            string savedPath = SaveToFirstAvailableDirectory(json, targetDir);

            var openHook = OpenFolderAndSelectFile;
            if (openHook != null)
            {
                openHook(savedPath);
            }
            else
            {
                try
                {
                    Process.Start("explorer.exe", "/select,\"" + savedPath + "\"");
                }
                catch
                {
                }
            }

            return savedPath;
        }

        public static DiagnosticContext CollectContext(IWmiGateway wmi, IChargeControlProvider activeProvider, string appVersion)
        {
            var ctx = new DiagnosticContext
            {
                AppVersion = appVersion,
                IsAdmin = CheckIsAdmin(),
                Language = GetLanguage(),
                Snapshot = SafeReadActiveSnapshot(wmi, activeProvider)
            };

            if (activeProvider != null)
            {
                try { ctx.VendorKey = activeProvider.VendorKey; } catch { }
                try { ctx.SupportLevel = activeProvider.SupportLevel.ToString(); } catch { }
            }

            var errorsByVendor = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

            try
            {
                if (wmi != null)
                {
                    var csRows = wmi.Query(NS_CIMV2, "Win32_ComputerSystem");
                    if (csRows != null && csRows.Count > 0)
                    {
                        ctx.Manufacturer = WmiValues.GetStringProp(csRows[0], "Manufacturer");
                        ctx.Model = WmiValues.GetStringProp(csRows[0], "Model");
                    }
                }
            }
            catch (Exception ex)
            {
                AddError(errorsByVendor, "system", "Win32_ComputerSystem: " + ex.Message);
            }

            try
            {
                if (wmi != null)
                {
                    var biosRows = wmi.Query(NS_CIMV2, "Win32_BIOS");
                    if (biosRows != null && biosRows.Count > 0)
                    {
                        ctx.BiosVersion = WmiValues.GetStringProp(biosRows[0], "SMBIOSBIOSVersion")
                            ?? WmiValues.GetStringProp(biosRows[0], "Version");
                    }
                }
            }
            catch (Exception ex)
            {
                AddError(errorsByVendor, "system", "Win32_BIOS: " + ex.Message);
            }

            try
            {
                string osVersion = null;
                if (wmi != null)
                {
                    var osRows = wmi.Query(NS_CIMV2, "Win32_OperatingSystem");
                    if (osRows != null && osRows.Count > 0)
                    {
                        osVersion = WmiValues.GetStringProp(osRows[0], "Version");
                    }
                }
                ctx.OsVersion = !string.IsNullOrWhiteSpace(osVersion) ? osVersion : Environment.OSVersion.VersionString;
            }
            catch (Exception ex)
            {
                ctx.OsVersion = Environment.OSVersion.VersionString;
                AddError(errorsByVendor, "system", "Win32_OperatingSystem: " + ex.Message);
            }

            var probes = new List<ProviderProbeInfo>();
            if (wmi != null)
            {
                IReadOnlyList<IChargeControlProvider> candidates;
                try
                {
                    candidates = ProviderRegistry.CreateDefaultCandidates(wmi, null);
                }
                catch (Exception ex)
                {
                    candidates = new IChargeControlProvider[0];
                    AddError(errorsByVendor, ctx.VendorKey ?? "system", "candidates: " + ex.Message);
                }

                foreach (var candidate in candidates)
                {
                    if (candidate == null)
                    {
                        continue;
                    }

                    string vendorKey = candidate.VendorKey ?? string.Empty;
                    try
                    {
                        bool ok = candidate.TryProbe(out string reason);
                        string why = reason;
                        if (!ok && string.IsNullOrWhiteSpace(why))
                        {
                            try { why = candidate.GetUnavailableReasonText(); } catch { }
                        }

                        probes.Add(new ProviderProbeInfo
                        {
                            VendorKey = vendorKey,
                            Probed = true,
                            Available = ok,
                            Reason = Clean(why)
                        });
                    }
                    catch (Exception ex)
                    {
                        probes.Add(new ProviderProbeInfo
                        {
                            VendorKey = vendorKey,
                            Probed = true,
                            Available = false,
                            Reason = Clean(ex.Message)
                        });
                    }
                }
            }

            var rawRows = new List<DiagnosticSettingRow>();
            CollectDellRows(wmi, "EnumerationAttribute", rawRows, errorsByVendor);
            CollectDellRows(wmi, "IntegerAttribute", rawRows, errorsByVendor);

            var hpFlags = new Dictionary<string, IReadOnlyDictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
            if (wmi != null)
            {
                try
                {
                    var settingRows = wmi.Query(NS_HP, "HP_BIOSSetting");
                    if (settingRows != null)
                    {
                        foreach (var settingRow in settingRows)
                        {
                            string settingName = WmiValues.GetStringProp(settingRow, "Name");
                            if (!string.IsNullOrEmpty(settingName) && !hpFlags.ContainsKey(settingName))
                            {
                                hpFlags[settingName] = settingRow;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    AddError(errorsByVendor, "hp", "HP_BIOSSetting: " + ex.Message);
                }
            }

            CollectHpRows(wmi, "HP_BIOSEnumeration", rawRows, hpFlags, errorsByVendor);
            CollectHpRows(wmi, "HP_BIOSInteger", rawRows, hpFlags, errorsByVendor);

            foreach (var pair in errorsByVendor)
            {
                string combined = string.Join("; ", pair.Value.Where(m => !string.IsNullOrWhiteSpace(m)));
                if (string.IsNullOrWhiteSpace(combined))
                {
                    continue;
                }

                string cleanReason = Clean(combined);
                var existing = probes.FirstOrDefault(p => string.Equals(p.VendorKey, pair.Key, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    existing.Reason = string.IsNullOrWhiteSpace(existing.Reason)
                        ? cleanReason
                        : existing.Reason + "; " + cleanReason;
                }
                else
                {
                    probes.Add(new ProviderProbeInfo
                    {
                        VendorKey = pair.Key,
                        Probed = false,
                        Available = false,
                        Reason = cleanReason
                    });
                }
            }

            ctx.ProbeInfos = probes;
            ctx.SettingRows = FilterSettingRows(rawRows);
            return ctx;
        }

        public static string BuildDiagnosticsJson(DiagnosticContext ctx)
        {
            var safe = ctx ?? new DiagnosticContext();
            var snap = safe.Snapshot;

            var probes = new List<DiagnosticsProbeDto>();
            if (safe.ProbeInfos != null)
            {
                foreach (var p in safe.ProbeInfos)
                {
                    if (p == null)
                    {
                        continue;
                    }

                    probes.Add(new DiagnosticsProbeDto
                    {
                        VendorKey = Clean(p.VendorKey),
                        Probed = p.Probed,
                        Available = p.Available,
                        Reason = Clean(p.Reason)
                    });
                }
            }

            var filteredRows = FilterSettingRows(safe.SettingRows ?? new List<DiagnosticSettingRow>());
            var settings = new List<DiagnosticsSettingDto>();
            foreach (var r in filteredRows)
            {
                if (r == null)
                {
                    continue;
                }

                settings.Add(new DiagnosticsSettingDto
                {
                    Name = Clean(r.Name),
                    CurrentValue = Clean(r.CurrentValue),
                    PossibleValuesText = Clean(r.PossibleValuesText),
                    LowerBound = Clean(r.LowerBound),
                    UpperBound = Clean(r.UpperBound),
                    IsReadOnly = r.IsReadOnly,
                    RequiresPhysicalPresence = r.RequiresPhysicalPresence
                });
            }

            var dto = new DiagnosticsDto
            {
                App = new DiagnosticsAppDto
                {
                    Version = Clean(safe.AppVersion),
                    SupportLevelOfActiveProvider = Clean(safe.SupportLevel),
                    ActiveProviderVendorKey = Clean(safe.VendorKey),
                    IsAdminProcess = safe.IsAdmin,
                    Language = Clean(safe.Language)
                },
                System = new DiagnosticsSystemDto
                {
                    OsVersion = Clean(safe.OsVersion),
                    Manufacturer = Clean(safe.Manufacturer),
                    Model = Clean(safe.Model),
                    BiosVersion = Clean(safe.BiosVersion)
                },
                Battery = new DiagnosticsBatteryDto
                {
                    Percent = snap != null ? snap.Percent : (int?)null,
                    IsAcOnline = snap != null ? snap.IsAcOnline : (bool?)null,
                    CycleCount = snap != null ? snap.CycleCount : (int?)null,
                    TemperatureC = snap != null ? snap.TemperatureC : (int?)null,
                    VoltageMv = snap != null ? snap.VoltageMv : (int?)null,
                    DesignCapacityMWh = snap != null ? snap.DesignCapacityMWh : (int?)null,
                    FullChargeCapacityMWh = snap != null ? snap.FullChargeCapacityMWh : (int?)null
                },
                ProviderProbes = probes,
                ChargeSettings = settings,
                PrivacyNote = PrivacyNoteText
            };

            var serializer = new DataContractJsonSerializer(typeof(DiagnosticsDto));
            using (var ms = new MemoryStream())
            {
                serializer.WriteObject(ms, dto);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static IReadOnlyList<DiagnosticSettingRow> FilterSettingRows(IEnumerable<DiagnosticSettingRow> rawRows)
        {
            var result = new List<DiagnosticSettingRow>();
            if (rawRows == null)
            {
                return result;
            }

            foreach (var row in rawRows)
            {
                if (row == null || ContainsSensitiveName(row.Name))
                {
                    continue;
                }

                result.Add(row);
            }

            return result;
        }

        public static string SanitizeText(string text)
        {
            if (text == null)
            {
                return null;
            }

            if (text.Length == 0)
            {
                return string.Empty;
            }

            string result = Regex.Replace(
                text,
                @"[A-Za-z]:\\Users\\[^\\/\r\n""']+",
                @"C:\Users\<user>",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            result = Regex.Replace(
                result,
                @"/Users/[^/\s""']+",
                "/Users/<user>",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return result;
        }

        private static string Clean(string text)
        {
            string sanitized = SanitizeText(text);
            if (sanitized == null)
            {
                return null;
            }

            return Regex.Replace(
                sanitized,
                @"pass(word|wd)",
                "[redacted]",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        private static bool ContainsSensitiveName(string name)
        {
            return !string.IsNullOrEmpty(name)
                && (name.IndexOf("password", StringComparison.OrdinalIgnoreCase) >= 0
                    || name.IndexOf("passwd", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static bool IsBatteryRelated(string name)
        {
            return !string.IsNullOrEmpty(name)
                && (name.IndexOf("Batt", StringComparison.OrdinalIgnoreCase) >= 0
                    || name.IndexOf("Charge", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static void CollectDellRows(
            IWmiGateway wmi,
            string className,
            List<DiagnosticSettingRow> output,
            Dictionary<string, List<string>> errorsByVendor)
        {
            if (wmi == null)
            {
                return;
            }

            IReadOnlyList<IReadOnlyDictionary<string, object>> rows;
            try
            {
                rows = wmi.Query(NS_DELL_BIOS, className);
            }
            catch (Exception ex)
            {
                AddError(errorsByVendor, "dell", className + ": " + ex.Message);
                return;
            }

            if (rows == null)
            {
                return;
            }

            foreach (var row in rows)
            {
                try
                {
                    string name = WmiValues.GetStringProp(row, "AttributeName");
                    if (!IsBatteryRelated(name) || ContainsSensitiveName(name))
                    {
                        continue;
                    }

                    object rawPossible = WmiValues.GetProp(row, "PossibleValue") ?? WmiValues.GetProp(row, "PossibleValues");
                    output.Add(new DiagnosticSettingRow
                    {
                        Name = Clean(name),
                        CurrentValue = Clean(FormatValue(WmiValues.GetProp(row, "CurrentValue") ?? WmiValues.GetProp(row, "Value"))),
                        PossibleValuesText = Clean(string.Join(", ", WmiValues.AsStringList(rawPossible))),
                        LowerBound = Clean(FormatValue(WmiValues.GetProp(row, "LowerBound")) ?? string.Empty),
                        UpperBound = Clean(FormatValue(WmiValues.GetProp(row, "UpperBound")) ?? string.Empty),
                        IsReadOnly = WmiValues.AsBoolFlag(WmiValues.GetProp(row, "IsReadOnly")),
                        RequiresPhysicalPresence = WmiValues.AsBoolFlag(WmiValues.GetProp(row, "RequiresPhysicalPresence"))
                    });
                }
                catch (Exception ex)
                {
                    AddError(errorsByVendor, "dell", className + " row: " + ex.Message);
                }
            }
        }

        private static void CollectHpRows(
            IWmiGateway wmi,
            string className,
            List<DiagnosticSettingRow> output,
            Dictionary<string, IReadOnlyDictionary<string, object>> hpFlags,
            Dictionary<string, List<string>> errorsByVendor)
        {
            if (wmi == null)
            {
                return;
            }

            IReadOnlyList<IReadOnlyDictionary<string, object>> rows;
            try
            {
                rows = wmi.Query(NS_HP, className);
            }
            catch (Exception ex)
            {
                AddError(errorsByVendor, "hp", className + ": " + ex.Message);
                return;
            }

            if (rows == null)
            {
                return;
            }

            foreach (var row in rows)
            {
                try
                {
                    string name = WmiValues.GetStringProp(row, "Name");
                    if (!IsBatteryRelated(name) || ContainsSensitiveName(name))
                    {
                        continue;
                    }

                    object rawPossible = WmiValues.GetProp(row, "PossibleValues") ?? WmiValues.GetProp(row, "PossibleValue");
                    IReadOnlyDictionary<string, object> flagRow = null;
                    if (hpFlags != null)
                    {
                        hpFlags.TryGetValue(name, out flagRow);
                    }

                    output.Add(new DiagnosticSettingRow
                    {
                        Name = Clean(name),
                        CurrentValue = Clean(FormatValue(WmiValues.GetProp(row, "Value") ?? WmiValues.GetProp(row, "CurrentValue"))),
                        PossibleValuesText = Clean(string.Join(", ", WmiValues.AsStringList(rawPossible))),
                        LowerBound = Clean(FormatValue(WmiValues.GetProp(row, "LowerBound")) ?? string.Empty),
                        UpperBound = Clean(FormatValue(WmiValues.GetProp(row, "UpperBound")) ?? string.Empty),
                        IsReadOnly = ReadBoolFlag("IsReadOnly", flagRow, row),
                        RequiresPhysicalPresence = ReadBoolFlag("RequiresPhysicalPresence", flagRow, row)
                    });
                }
                catch (Exception ex)
                {
                    AddError(errorsByVendor, "hp", className + " row: " + ex.Message);
                }
            }
        }

        private static bool ReadBoolFlag(string propName, IReadOnlyDictionary<string, object> primary, IReadOnlyDictionary<string, object> fallback)
        {
            object raw = WmiValues.GetProp(primary, propName);
            if (raw == null)
            {
                raw = WmiValues.GetProp(fallback, propName);
            }

            return WmiValues.AsBoolFlag(raw);
        }

        private static string FormatValue(object value)
        {
            if (value == null)
            {
                return null;
            }

            if (value is string s)
            {
                return s;
            }

            if (value is IEnumerable)
            {
                return string.Join(", ", WmiValues.AsStringList(value));
            }

            return WmiValues.AsString(value);
        }

        private static void AddError(Dictionary<string, List<string>> errorsByVendor, string vendorKey, string message)
        {
            string key = string.IsNullOrWhiteSpace(vendorKey) ? "system" : vendorKey;
            if (!errorsByVendor.TryGetValue(key, out var list) || list == null)
            {
                list = new List<string>();
                errorsByVendor[key] = list;
            }

            if (!string.IsNullOrWhiteSpace(message))
            {
                list.Add(message);
            }
        }

        private static ChargeSnapshot SafeReadActiveSnapshot(IWmiGateway wmi, IChargeControlProvider activeProvider)
        {
            if (activeProvider != null)
            {
                try
                {
                    var snap = activeProvider.ReadSnapshot();
                    if (snap != null)
                    {
                        return snap;
                    }
                }
                catch
                {
                }
            }

            int? percent = null;
            int? designCapacity = null;
            try
            {
                if (wmi != null)
                {
                    var rows = wmi.Query(NS_CIMV2, "Win32_Battery");
                    if (rows != null && rows.Count > 0)
                    {
                        percent = WmiValues.AsNullableInt(WmiValues.GetProp(rows[0], "EstimatedChargeRemaining"));
                        designCapacity = WmiValues.AsNullableInt(WmiValues.GetProp(rows[0], "DesignCapacity"));
                    }
                }
            }
            catch
            {
            }

            return new ChargeSnapshot
            {
                Percent = percent,
                DesignCapacityMWh = designCapacity,
                CurrentTarget = null,
                ReadbackReliability = ReadbackReliability.None
            };
        }

        private static string SaveToFirstAvailableDirectory(string json, string targetDir)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(targetDir))
            {
                candidates.Add(targetDir);
            }

            try { candidates.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)); } catch { }
            try { candidates.Add(Environment.GetFolderPath(Environment.SpecialFolder.Desktop)); } catch { }
            try { candidates.Add(Path.GetTempPath()); } catch { }

            Exception lastError = null;
            foreach (var dir in candidates)
            {
                if (string.IsNullOrWhiteSpace(dir))
                {
                    continue;
                }

                try
                {
                    Directory.CreateDirectory(dir);
                    string baseName = "TopUpGuard-diagnostics-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                    string fullPath = Path.GetFullPath(Path.Combine(dir, baseName + ".json"));
                    if (File.Exists(fullPath))
                    {
                        fullPath = Path.GetFullPath(Path.Combine(
                            dir,
                            baseName + "-" + DateTime.Now.ToString("fff", CultureInfo.InvariantCulture) + ".json"));
                    }

                    File.WriteAllText(fullPath, json, new UTF8Encoding(false));
                    return fullPath;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            throw new IOException("Unable to write diagnostics JSON to any candidate directory.", lastError);
        }

        private static bool CheckIsAdmin()
        {
            try
            {
                using (var identity = WindowsIdentity.GetCurrent())
                {
                    if (identity == null)
                    {
                        return false;
                    }

                    var principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        private static string GetLanguage()
        {
            try
            {
                string name = CultureInfo.CurrentUICulture != null ? CultureInfo.CurrentUICulture.Name : null;
                return string.IsNullOrWhiteSpace(name) ? "en-US" : name;
            }
            catch
            {
                return "en-US";
            }
        }

        [DataContract]
        private sealed class DiagnosticsDto
        {
            [DataMember(Name = "app", Order = 1)]
            public DiagnosticsAppDto App { get; set; }

            [DataMember(Name = "system", Order = 2)]
            public DiagnosticsSystemDto System { get; set; }

            [DataMember(Name = "battery", Order = 3)]
            public DiagnosticsBatteryDto Battery { get; set; }

            [DataMember(Name = "providerProbes", Order = 4)]
            public List<DiagnosticsProbeDto> ProviderProbes { get; set; }

            [DataMember(Name = "chargeSettings", Order = 5)]
            public List<DiagnosticsSettingDto> ChargeSettings { get; set; }

            [DataMember(Name = "privacyNote", Order = 6)]
            public string PrivacyNote { get; set; }
        }

        [DataContract]
        private sealed class DiagnosticsAppDto
        {
            [DataMember(Name = "version", Order = 1)]
            public string Version { get; set; }

            [DataMember(Name = "supportLevelOfActiveProvider", Order = 2)]
            public string SupportLevelOfActiveProvider { get; set; }

            [DataMember(Name = "activeProviderVendorKey", Order = 3)]
            public string ActiveProviderVendorKey { get; set; }

            [DataMember(Name = "isAdminProcess", Order = 4)]
            public bool IsAdminProcess { get; set; }

            [DataMember(Name = "language", Order = 5)]
            public string Language { get; set; }
        }

        [DataContract]
        private sealed class DiagnosticsSystemDto
        {
            [DataMember(Name = "osVersion", Order = 1)]
            public string OsVersion { get; set; }

            [DataMember(Name = "manufacturer", Order = 2)]
            public string Manufacturer { get; set; }

            [DataMember(Name = "model", Order = 3)]
            public string Model { get; set; }

            [DataMember(Name = "biosVersion", Order = 4)]
            public string BiosVersion { get; set; }
        }

        [DataContract]
        private sealed class DiagnosticsBatteryDto
        {
            [DataMember(Name = "percent", Order = 1)]
            public int? Percent { get; set; }

            [DataMember(Name = "isAcOnline", Order = 2)]
            public bool? IsAcOnline { get; set; }

            [DataMember(Name = "cycleCount", Order = 3)]
            public int? CycleCount { get; set; }

            [DataMember(Name = "temperatureC", Order = 4)]
            public int? TemperatureC { get; set; }

            [DataMember(Name = "voltageMv", Order = 5)]
            public int? VoltageMv { get; set; }

            [DataMember(Name = "designCapacityMWh", Order = 6)]
            public int? DesignCapacityMWh { get; set; }

            [DataMember(Name = "fullChargeCapacityMWh", Order = 7)]
            public int? FullChargeCapacityMWh { get; set; }
        }

        [DataContract]
        private sealed class DiagnosticsProbeDto
        {
            [DataMember(Name = "vendorKey", Order = 1)]
            public string VendorKey { get; set; }

            [DataMember(Name = "probed", Order = 2)]
            public bool Probed { get; set; }

            [DataMember(Name = "available", Order = 3)]
            public bool Available { get; set; }

            [DataMember(Name = "reason", Order = 4)]
            public string Reason { get; set; }
        }

        [DataContract]
        private sealed class DiagnosticsSettingDto
        {
            [DataMember(Name = "name", Order = 1)]
            public string Name { get; set; }

            [DataMember(Name = "currentValue", Order = 2)]
            public string CurrentValue { get; set; }

            [DataMember(Name = "possibleValuesText", Order = 3)]
            public string PossibleValuesText { get; set; }

            [DataMember(Name = "lowerBound", Order = 4)]
            public string LowerBound { get; set; }

            [DataMember(Name = "upperBound", Order = 5)]
            public string UpperBound { get; set; }

            [DataMember(Name = "isReadOnly", Order = 6)]
            public bool IsReadOnly { get; set; }

            [DataMember(Name = "requiresPhysicalPresence", Order = 7)]
            public bool RequiresPhysicalPresence { get; set; }
        }
    }
}
