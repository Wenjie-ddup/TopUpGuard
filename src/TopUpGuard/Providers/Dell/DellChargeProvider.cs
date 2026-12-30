using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Localization;

namespace TopUpGuard.Providers.Dell
{
    public sealed class DellChargeProvider : IChargeControlProvider
    {
        private const string NS_CIMV2 = "root\\cimv2";
        private const string NS_BIOS = "root\\dcim\\sysman\\biosattributes";
        private const string NS_SEC = "root\\dcim\\sysman\\wmisecurity";
        private const string CL_CFG = "PrimaryBattChargeCfg";
        private const string CL_START = "CustomChargeStart";
        private const string CL_STOP = "CustomChargeStop";
        private const string CL_IFACE = "BIOSAttributeInterface";

        private static readonly string[] PresetModes = { "Standard", "Express", "Auto" };
        private static readonly int[] StopCandidates = { 60, 70, 80, 90 };
        private static readonly int[] StartCandidates = { 40, 50, 60 };

        private readonly IWmiGateway _wmi;
        private readonly ILocalizer _l;
        private readonly Func<ulong> _tickCount64;
        private readonly Func<bool?> _acOnlineProvider;

        private bool _probed;
        private List<string> _primaryPossible = new List<string>();
        private bool _customCapable;
        private string _customCanonical = "Custom";
        private string _standardCanonical;
        private int? _startLower;
        private int? _startUpper;
        private int? _stopLower;
        private int? _stopUpper;

        private ProtectionTarget _pendingTarget;
        private ulong _pendingTick;

        [DllImport("kernel32.dll")]
        private static extern ulong GetTickCount64();

        public DellChargeProvider(
            IWmiGateway wmi = null,
            ILocalizer localizer = null,
            Func<ulong> tickCount64 = null,
            Func<bool?> acOnlineProvider = null)
        {
            _wmi = wmi ?? new SystemManagementWmiGateway();
            _l = localizer ?? new Localizer("auto");
            _tickCount64 = tickCount64 ?? (() => GetTickCount64());
            _acOnlineProvider = acOnlineProvider ?? (() =>
                SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online ? (bool?)true :
                SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline ? (bool?)false : null);
            ControlStyle = LimitControlStyle.ChargeRange;
        }

        public string VendorKey { get { return "dell"; } }

        public SupportLevel SupportLevel { get { return SupportLevel.Experimental; } }

        public LimitControlStyle ControlStyle { get; private set; }

        public bool IsControlAvailable
        {
            get
            {
                if (!_probed)
                {
                    return false;
                }

                return HasValidRangeTarget() || HasPresetMode();
            }
        }

        private int StartLow { get { return Math.Max(20, _startLower ?? 20); } }
        private int StartHigh { get { return Math.Min(100, _startUpper ?? 100); } }
        private int StopLow { get { return Math.Max(20, _stopLower ?? 20); } }
        private int StopHigh { get { return Math.Min(100, _stopUpper ?? 100); } }

        public bool TryProbe(out string reasonUnavailable)
        {
            reasonUnavailable = null;
            _probed = false;
            _customCapable = false;
            _primaryPossible = new List<string>();
            _standardCanonical = null;
            _startLower = null;
            _startUpper = null;
            _stopLower = null;
            _stopUpper = null;

            try
            {
                var csRows = _wmi.Query(NS_CIMV2, "Win32_ComputerSystem");
                string manufacturer = csRows != null && csRows.Count > 0
                    ? WmiValues.GetStringProp(csRows[0], "Manufacturer") ?? string.Empty
                    : string.Empty;

                if (manufacturer.IndexOf("dell", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    reasonUnavailable = _l.T("DellUnavailableHint");
                    return false;
                }

                var enumRows = _wmi.Query(NS_BIOS, "EnumerationAttribute");
                var primaryRow = FindRowByProp(enumRows, "AttributeName", CL_CFG);
                if (primaryRow != null)
                {
                    foreach (var s in WmiValues.AsStringList(WmiValues.GetProp(primaryRow, "PossibleValue")))
                    {
                        if (!string.IsNullOrWhiteSpace(s)
                            && !_primaryPossible.Any(p => string.Equals(p, s, StringComparison.OrdinalIgnoreCase)))
                        {
                            _primaryPossible.Add(s);
                        }
                    }
                }

                IReadOnlyList<IReadOnlyDictionary<string, object>> intRows;
                try
                {
                    intRows = _wmi.Query(NS_BIOS, "IntegerAttribute") ?? new List<IReadOnlyDictionary<string, object>>();
                }
                catch
                {
                    intRows = new List<IReadOnlyDictionary<string, object>>();
                }

                var startRow = FindRowByProp(intRows, "AttributeName", CL_START);
                var stopRow = FindRowByProp(intRows, "AttributeName", CL_STOP);
                if (startRow != null)
                {
                    _startLower = ReadBound(startRow, "LowerBound", "MinValue");
                    _startUpper = ReadBound(startRow, "UpperBound", "MaxValue");
                }
                if (stopRow != null)
                {
                    _stopLower = ReadBound(stopRow, "LowerBound", "MinValue");
                    _stopUpper = ReadBound(stopRow, "UpperBound", "MaxValue");
                }

                _customCanonical = FindCanonicalPossible("Custom") ?? "Custom";
                _standardCanonical = FindCanonicalPossible("Standard");
                _customCapable = FindCanonicalPossible("Custom") != null && startRow != null && stopRow != null;
                _probed = true;

                if (_customCapable && HasValidRangeTarget())
                {
                    ControlStyle = LimitControlStyle.ChargeRange;
                }
                else
                {
                    ControlStyle = LimitControlStyle.OptionPills;
                }

                return true;
            }
            catch
            {
                _probed = false;
                reasonUnavailable = _l.T("DellUnavailableHint");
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
            if (!IsControlAvailable)
            {
                return list;
            }

            if (ControlStyle == LimitControlStyle.ChargeRange)
            {
                if (_standardCanonical != null)
                {
                    list.Add(new LimitOption
                    {
                        RegionId = "range-standard",
                        Id = "range-standard",
                        Title = _l.T("DellStandardShort"),
                        Subtitle = "100%",
                        IconKey = "plug",
                        Target = new ProtectionTarget { Kind = "mode", OptionId = _standardCanonical }
                    });
                }

                foreach (var stop in StopCandidates)
                {
                    if (!IsStopSlotEnabled(stop))
                    {
                        continue;
                    }

                    string text = stop.ToString(CultureInfo.InvariantCulture);
                    list.Add(new LimitOption
                    {
                        RegionId = "stop-" + text,
                        Id = "stop-" + text,
                        Title = text + "%",
                        Subtitle = _l.T("StopAtShort"),
                        IconKey = "plug",
                        Target = new ProtectionTarget { Kind = "range", StartPercent = null, StopPercent = stop }
                    });
                }

                foreach (var start in StartCandidates)
                {
                    if (!IsStartSlotEnabled(start))
                    {
                        continue;
                    }

                    string text = start.ToString(CultureInfo.InvariantCulture);
                    list.Add(new LimitOption
                    {
                        RegionId = "start-" + text,
                        Id = "start-" + text,
                        Title = text + "%",
                        Subtitle = _l.T("StartAtLabel"),
                        IconKey = "plug",
                        Target = new ProtectionTarget { Kind = "range", StartPercent = start, StopPercent = null }
                    });
                }

                return list;
            }

            int index = 0;
            foreach (var mode in PresetModes)
            {
                var canonical = FindCanonicalPossible(mode);
                if (canonical == null)
                {
                    continue;
                }

                list.Add(new LimitOption
                {
                    RegionId = "opt-" + index.ToString(CultureInfo.InvariantCulture),
                    Id = canonical,
                    Title = ModeTitle(canonical),
                    Subtitle = canonical,
                    IconKey = "plug",
                    Target = new ProtectionTarget { Kind = "mode", OptionId = canonical }
                });
                index++;
            }

            return list;
        }

        public string GetCardHintText()
        {
            if (!IsControlAvailable)
            {
                return _l.T("DellUnavailableHint");
            }

            return ControlStyle == LimitControlStyle.ChargeRange ? _l.T("DellRangeHint") : _l.T("DellModeHint");
        }

        public string GetUnavailableReasonText()
        {
            return _l.T("DellUnavailableHint");
        }

        public ProtectionTarget GetRecommendedDefaultTarget()
        {
            if (HasValidRangeTarget())
            {
                if (IsWithin(50, StartLow, StartHigh) && IsWithin(80, StopLow, StopHigh))
                {
                    return RangeTarget(50, 80);
                }

                foreach (var start in StartCandidates)
                {
                    if (!IsStartSlotEnabled(start))
                    {
                        continue;
                    }

                    foreach (var stop in StopCandidates)
                    {
                        if (stop > start && IsStopSlotEnabled(stop))
                        {
                            return RangeTarget(start, stop);
                        }
                    }
                }

                for (int s = StartLow; s <= StartHigh && s < StopHigh; s++)
                {
                    int minStop = Math.Max(StopLow, s + 1);
                    if (minStop <= StopHigh)
                    {
                        int chosenStop = Math.Min(StopHigh, Math.Max(minStop, s + 10));
                        if (chosenStop > s)
                        {
                            return RangeTarget(s, chosenStop);
                        }
                    }
                }
            }

            var options = GetLimitOptions();
            if (options.Count > 0 && options[0].Target != null)
            {
                return options[0].Target.Clone();
            }

            return new ProtectionTarget { Kind = "mode", OptionId = _standardCanonical ?? "Standard" };
        }

        public ProtectionTarget GetFullChargeTarget()
        {
            if (!IsControlAvailable)
            {
                return null;
            }

            if (_standardCanonical != null)
            {
                return new ProtectionTarget { Kind = "mode", OptionId = _standardCanonical };
            }

            if (HasValidRangeTarget() && StopHigh >= 100 && StartLow <= Math.Min(StartHigh, 99))
            {
                int start = IsWithin(50, StartLow, StartHigh) ? 50 : StartLow;
                return RangeTarget(start, 100);
            }

            return null;
        }

        public bool IsSupportedTarget(ProtectionTarget target)
        {
            if (!IsControlAvailable || target == null || target.Kind == null)
            {
                return false;
            }

            if (string.Equals(target.Kind, "mode", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(target.OptionId))
                {
                    return false;
                }

                return _primaryPossible.Any(p => string.Equals(p, target.OptionId, StringComparison.OrdinalIgnoreCase));
            }

            if (string.Equals(target.Kind, "range", StringComparison.OrdinalIgnoreCase))
            {
                if (!HasValidRangeTarget() || !target.StartPercent.HasValue || !target.StopPercent.HasValue)
                {
                    return false;
                }

                int start = target.StartPercent.Value;
                int stop = target.StopPercent.Value;
                return start >= StartLow && start <= StartHigh
                    && stop >= StopLow && stop <= StopHigh
                    && start < stop;
            }

            return false;
        }

        public ChargeSnapshot ReadSnapshot()
        {
            IReadOnlyDictionary<string, object> cfgRow = null;
            IReadOnlyDictionary<string, object> startRow = null;
            IReadOnlyDictionary<string, object> stopRow = null;

            try
            {
                var enumRows = _wmi.Query(NS_BIOS, "EnumerationAttribute");
                cfgRow = FindRowByProp(enumRows, "AttributeName", CL_CFG);
            }
            catch (Exception ex)
            {
                throw new BatteryControlException(ex.Message, ex);
            }

            try
            {
                var intRows = _wmi.Query(NS_BIOS, "IntegerAttribute");
                startRow = FindRowByProp(intRows, "AttributeName", CL_START);
                stopRow = FindRowByProp(intRows, "AttributeName", CL_STOP);
            }
            catch
            {
            }

            ProtectionTarget realTarget = null;
            string curCfg = cfgRow != null ? WmiValues.GetStringProp(cfgRow, "CurrentValue") : null;
            if (!string.IsNullOrWhiteSpace(curCfg))
            {
                if (string.Equals(curCfg, "Custom", StringComparison.OrdinalIgnoreCase))
                {
                    int? curStart = ReadCurrentInt(startRow);
                    int? curStop = ReadCurrentInt(stopRow);
                    if (curStart.HasValue && curStop.HasValue)
                    {
                        realTarget = RangeTarget(curStart.Value, curStop.Value);
                    }
                    else
                    {
                        realTarget = new ProtectionTarget { Kind = "mode", OptionId = curCfg };
                    }
                }
                else
                {
                    realTarget = new ProtectionTarget { Kind = "mode", OptionId = curCfg };
                }
            }

            bool changePending = ReadChangePending(cfgRow, startRow, stopRow);
            bool isPending = false;
            ProtectionTarget currentTarget = realTarget;

            if (_pendingTarget != null)
            {
                ulong now = SafeTick();
                if (now < _pendingTick)
                {
                    _pendingTarget = null;
                }
                else if (realTarget != null && realTarget.Equals(_pendingTarget) && !changePending)
                {
                    _pendingTarget = null;
                }
                else
                {
                    currentTarget = _pendingTarget.Clone();
                    isPending = true;
                }
            }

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

            return new ChargeSnapshot
            {
                CurrentTarget = currentTarget,
                ReadbackReliability = ReadbackReliability.VerifiedReadback,
                BlockWritesForUnknownState = false,
                IsPendingReboot = isPending,
                ActiveOptionId = currentTarget != null && string.Equals(currentTarget.Kind, "mode", StringComparison.Ordinal) ? currentTarget.OptionId : null,
                Percent = percent,
                IsAcOnline = SafeAcOnline(),
                IsChargingNow = null
            };
        }

        public ApplyResult ApplyTarget(ProtectionTarget target, TimeSpan verifyTimeout)
        {
            if (!IsSupportedTarget(target))
            {
                if (!IsControlAvailable)
                {
                    throw new BatteryControlException(_l.T("DellUnavailableHint"));
                }

                if (target != null
                    && string.Equals(target.Kind, "range", StringComparison.OrdinalIgnoreCase)
                    && target.StartPercent.HasValue && target.StopPercent.HasValue
                    && target.StartPercent.Value >= target.StopPercent.Value)
                {
                    throw new BatteryControlException(_l.T("ErrorInvalidRangeOrder"));
                }

                throw new BatteryControlException(_l.T("ErrorUnsupportedTarget"));
            }

            if (IsBiosAdminPasswordSet())
            {
                throw new BatteryControlException(_l.T("ErrorBiosPasswordProtected"));
            }

            var writes = new List<KeyValuePair<string, string>>();
            string expectedMode = null;

            if (string.Equals(target.Kind, "mode", StringComparison.OrdinalIgnoreCase))
            {
                expectedMode = FindCanonicalPossible(target.OptionId) ?? target.OptionId;
                writes.Add(new KeyValuePair<string, string>(CL_CFG, expectedMode));
            }
            else
            {
                string curCfg;
                int? curStart;
                int? curStop;
                TryReadCurrentValues(out curCfg, out curStart, out curStop);

                if (!string.Equals(curCfg, "Custom", StringComparison.OrdinalIgnoreCase))
                {
                    writes.Add(new KeyValuePair<string, string>(CL_CFG, _customCanonical));
                }

                int newStart = target.StartPercent.Value;
                int newStop = target.StopPercent.Value;
                string startText = newStart.ToString(CultureInfo.InvariantCulture);
                string stopText = newStop.ToString(CultureInfo.InvariantCulture);

                if (curStart.HasValue && newStart < curStart.Value)
                {
                    if (newStart != curStart.Value)
                    {
                        writes.Add(new KeyValuePair<string, string>(CL_START, startText));
                    }
                    if (!curStop.HasValue || newStop != curStop.Value)
                    {
                        writes.Add(new KeyValuePair<string, string>(CL_STOP, stopText));
                    }
                }
                else
                {
                    if (!curStop.HasValue || newStop != curStop.Value)
                    {
                        writes.Add(new KeyValuePair<string, string>(CL_STOP, stopText));
                    }
                    if (!curStart.HasValue || newStart != curStart.Value)
                    {
                        writes.Add(new KeyValuePair<string, string>(CL_START, startText));
                    }
                }
            }

            foreach (var kv in writes)
            {
                WriteAttribute(kv.Key, kv.Value);
            }

            bool matched = false;
            bool changePending = false;
            try
            {
                var enumRows = _wmi.Query(NS_BIOS, "EnumerationAttribute");
                var cfgRow = FindRowByProp(enumRows, "AttributeName", CL_CFG);
                string cfgValue = cfgRow != null ? WmiValues.GetStringProp(cfgRow, "CurrentValue") : null;

                IReadOnlyDictionary<string, object> startRow = null;
                IReadOnlyDictionary<string, object> stopRow = null;
                if (expectedMode != null)
                {
                    matched = string.Equals(cfgValue, expectedMode, StringComparison.OrdinalIgnoreCase);
                }
                else
                {
                    var intRows = _wmi.Query(NS_BIOS, "IntegerAttribute");
                    startRow = FindRowByProp(intRows, "AttributeName", CL_START);
                    stopRow = FindRowByProp(intRows, "AttributeName", CL_STOP);
                    matched = string.Equals(cfgValue, "Custom", StringComparison.OrdinalIgnoreCase)
                        && (ReadCurrentInt(startRow) ?? -1) == target.StartPercent.Value
                        && (ReadCurrentInt(stopRow) ?? -1) == target.StopPercent.Value;
                }

                changePending = ReadChangePending(cfgRow, startRow, stopRow);
            }
            catch
            {
                matched = false;
            }

            if (matched && !changePending)
            {
                _pendingTarget = null;
                return new ApplyResult { Status = ApplyStatus.Applied };
            }

            _pendingTarget = target.Clone();
            _pendingTick = SafeTick();
            return new ApplyResult { Status = ApplyStatus.PendingReboot };
        }

        private void WriteAttribute(string name, string value)
        {
            MethodResult result;
            try
            {
                var args = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                {
                    { "SecType", (uint)0 },
                    { "SecHndCount", (uint)0 },
                    { "SecHandle", new byte[0] },
                    { "AttributeName", name },
                    { "AttributeValue", value }
                };
                result = _wmi.InvokeByName(NS_BIOS, CL_IFACE, null, null, "SetAttribute", args);
            }
            catch (WmiGatewayException wex) when (wex.IsAccessDenied)
            {
                throw new RequiresElevationException(_l.T("ErrorRequiresElevation"), wex);
            }
            catch (WmiGatewayException wex)
            {
                throw new BatteryControlException(wex.Message, wex);
            }

            object rawStatus = result != null && result.Outputs != null && result.Outputs.TryGetValue("Status", out var sv)
                ? sv
                : (result != null ? result.Value : null);
            int status = WmiValues.AsNullableInt(rawStatus) ?? -1;

            if (status == 3)
            {
                throw new RequiresElevationException(_l.T("ErrorRequiresElevation"));
            }

            if (status != 0)
            {
                throw new BatteryControlException(_l.F("ErrorBiosWriteFailedFormat", status));
            }
        }

        private bool IsBiosAdminPasswordSet()
        {
            try
            {
                var rows = _wmi.Query(NS_SEC, "PasswordObject");
                if (rows == null)
                {
                    return false;
                }

                foreach (var row in rows)
                {
                    if (string.Equals(WmiValues.GetStringProp(row, "NameId"), "Admin", StringComparison.OrdinalIgnoreCase))
                    {
                        return WmiValues.AsBoolFlag(WmiValues.GetProp(row, "IsPasswordSet"));
                    }
                }
            }
            catch
            {
            }

            return false;
        }

        private void TryReadCurrentValues(out string cfgValue, out int? start, out int? stop)
        {
            cfgValue = null;
            start = null;
            stop = null;
            try
            {
                var cfgRow = FindRowByProp(_wmi.Query(NS_BIOS, "EnumerationAttribute"), "AttributeName", CL_CFG);
                cfgValue = cfgRow != null ? WmiValues.GetStringProp(cfgRow, "CurrentValue") : null;
            }
            catch
            {
            }

            try
            {
                var intRows = _wmi.Query(NS_BIOS, "IntegerAttribute");
                start = ReadCurrentInt(FindRowByProp(intRows, "AttributeName", CL_START));
                stop = ReadCurrentInt(FindRowByProp(intRows, "AttributeName", CL_STOP));
            }
            catch
            {
            }
        }

        private bool ReadChangePending(
            IReadOnlyDictionary<string, object> cfgRow,
            IReadOnlyDictionary<string, object> startRow,
            IReadOnlyDictionary<string, object> stopRow)
        {
            if (WmiValues.AsBoolFlag(WmiValues.GetProp(cfgRow, "IsChangePending"))
                || WmiValues.AsBoolFlag(WmiValues.GetProp(startRow, "IsChangePending"))
                || WmiValues.AsBoolFlag(WmiValues.GetProp(stopRow, "IsChangePending")))
            {
                return true;
            }

            if (WmiValues.GetProp(cfgRow, "IsChangePending") != null
                || WmiValues.GetProp(startRow, "IsChangePending") != null
                || WmiValues.GetProp(stopRow, "IsChangePending") != null)
            {
                return false;
            }

            try
            {
                var ifaceRows = _wmi.Query(NS_BIOS, CL_IFACE);
                if (ifaceRows != null)
                {
                    foreach (var row in ifaceRows)
                    {
                        if (WmiValues.AsBoolFlag(WmiValues.GetProp(row, "IsChangePending")))
                        {
                            return true;
                        }
                    }
                }
            }
            catch
            {
            }

            return false;
        }

        private bool HasPresetMode()
        {
            return PresetModes.Any(m => FindCanonicalPossible(m) != null);
        }

        private string FindCanonicalPossible(string value)
        {
            foreach (var p in _primaryPossible)
            {
                if (string.Equals(p, value, StringComparison.OrdinalIgnoreCase))
                {
                    return p;
                }
            }

            return null;
        }

        private string ModeTitle(string optionId)
        {
            if (string.Equals(optionId, "Standard", StringComparison.OrdinalIgnoreCase))
            {
                return _l.T("OptTitleStandard");
            }
            if (string.Equals(optionId, "Express", StringComparison.OrdinalIgnoreCase))
            {
                return _l.T("OptTitleExpress");
            }
            if (string.Equals(optionId, "Auto", StringComparison.OrdinalIgnoreCase))
            {
                return _l.T("OptTitleAuto");
            }

            return optionId;
        }

        private bool HasValidRangeTarget()
        {
            if (!_customCapable)
            {
                return false;
            }

            int sLow = StartLow;
            int sHigh = StartHigh;
            int pLow = StopLow;
            int pHigh = StopHigh;
            int maxStart = Math.Min(sHigh, pHigh - 1);

            for (int s = sLow; s <= maxStart; s++)
            {
                if (Math.Max(pLow, s + 1) <= pHigh)
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsStopSlotEnabled(int stop)
        {
            if (!_customCapable || stop < StopLow || stop > StopHigh)
            {
                return false;
            }

            return StartLow <= StartHigh && StartLow < stop;
        }

        private bool IsStartSlotEnabled(int start)
        {
            if (!_customCapable || start < StartLow || start > StartHigh)
            {
                return false;
            }

            return StopLow <= StopHigh && StopHigh > start;
        }

        private static ProtectionTarget RangeTarget(int start, int stop)
        {
            return new ProtectionTarget { Kind = "range", StartPercent = start, StopPercent = stop };
        }

        private static bool IsWithin(int value, int low, int high)
        {
            return value >= low && value <= high;
        }

        private static int? ReadBound(IReadOnlyDictionary<string, object> row, string primaryKey, string fallbackKey)
        {
            var primary = WmiValues.AsNullableInt(WmiValues.GetProp(row, primaryKey));
            return primary ?? WmiValues.AsNullableInt(WmiValues.GetProp(row, fallbackKey));
        }

        private static int? ReadCurrentInt(IReadOnlyDictionary<string, object> row)
        {
            if (row == null)
            {
                return null;
            }

            var direct = WmiValues.AsNullableInt(WmiValues.GetProp(row, "CurrentValue"));
            if (direct.HasValue)
            {
                return direct;
            }

            var list = WmiValues.AsStringList(WmiValues.GetProp(row, "CurrentValue"));
            return list.Count > 0 ? WmiValues.AsNullableInt(list[0]) : null;
        }

        private static IReadOnlyDictionary<string, object> FindRowByProp(
            IReadOnlyList<IReadOnlyDictionary<string, object>> rows,
            string propName,
            string expectedValue)
        {
            if (rows == null)
            {
                return null;
            }

            foreach (var row in rows)
            {
                if (row != null
                    && string.Equals(WmiValues.GetStringProp(row, propName), expectedValue, StringComparison.OrdinalIgnoreCase))
                {
                    return row;
                }
            }

            return null;
        }

        private ulong SafeTick()
        {
            try
            {
                return _tickCount64 != null ? _tickCount64() : 0UL;
            }
            catch
            {
                return 0UL;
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
