using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using TopUpGuard.Battery;
using TopUpGuard.Control;
using TopUpGuard.Localization;

namespace TopUpGuard.Providers.Hp
{
    public sealed class HpChargeProvider : IChargeControlProvider
    {
        private const string NS_CIMV2 = "root\\cimv2";
        private const string NS_HP = "root\\HP\\InstrumentedBIOS";

        private static readonly string[] HealthValueCandidates =
        {
            "Maximize my battery health",
            "Maximize battery health",
            "Better battery health"
        };

        private static readonly string[] StandardValueCandidates =
        {
            "Let HP manage my battery charging",
            "Standard",
            "Normal",
            "HP default"
        };

        private static readonly string[] IntegerNameWhitelist =
        {
            "Charge Threshold",
            "Maximum Battery Charge",
            "Battery Charge Limit",
            "Charge Limit"
        };

        private static readonly int[] StepCandidates = { 60, 70, 80, 90 };

        private readonly IWmiGateway _wmi;
        private readonly ILocalizer _l;
        private readonly Func<ulong> _tickCount64;
        private readonly Func<bool?> _acOnlineProvider;

        private bool _probed;
        private List<IReadOnlyDictionary<string, object>> _enumRows = new List<IReadOnlyDictionary<string, object>>();
        private List<IReadOnlyDictionary<string, object>> _intRows = new List<IReadOnlyDictionary<string, object>>();
        private List<IReadOnlyDictionary<string, object>> _settingRows = new List<IReadOnlyDictionary<string, object>>();

        private bool _isEnumMode;
        private string _enumSettingName;
        private string _healthOptionId;
        private string _standardOptionId;
        private string _intSettingName;
        private int? _intLb;
        private int? _intUb;

        private ProtectionTarget _pendingTarget;
        private ulong _pendingTick;

        [DllImport("kernel32.dll")]
        private static extern ulong GetTickCount64();

        public HpChargeProvider(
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
        }

        public string VendorKey { get { return "hp"; } }

        public SupportLevel SupportLevel { get { return SupportLevel.Experimental; } }

        public LimitControlStyle ControlStyle { get { return LimitControlStyle.OptionPills; } }

        public bool IsControlAvailable
        {
            get
            {
                if (!_probed)
                {
                    return false;
                }

                if (_isEnumMode)
                {
                    return _healthOptionId != null || _standardOptionId != null;
                }

                return HasNumericStepOption();
            }
        }

        private int StopLow { get { return Math.Max(20, _intLb ?? 20); } }
        private int StopHigh { get { return Math.Min(100, _intUb ?? 100); } }

        public bool TryProbe(out string reasonUnavailable)
        {
            reasonUnavailable = null;
            _probed = false;
            _isEnumMode = false;
            _enumSettingName = null;
            _healthOptionId = null;
            _standardOptionId = null;
            _intSettingName = null;
            _intLb = null;
            _intUb = null;

            try
            {
                var csRows = _wmi.Query(NS_CIMV2, "Win32_ComputerSystem");
                string manufacturer = csRows != null && csRows.Count > 0
                    ? WmiValues.GetStringProp(csRows[0], "Manufacturer") ?? string.Empty
                    : string.Empty;
                bool isHp = manufacturer.IndexOf("hewlett-packard", StringComparison.OrdinalIgnoreCase) >= 0
                    || manufacturer.IndexOf("hp", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!isHp)
                {
                    reasonUnavailable = _l.T("HpUnavailableHint");
                    return false;
                }

                var enumRows = _wmi.Query(NS_HP, "HP_BIOSEnumeration");
                _enumRows = enumRows != null
                    ? new List<IReadOnlyDictionary<string, object>>(enumRows)
                    : new List<IReadOnlyDictionary<string, object>>();

                _intRows = QueryListOrEmpty("HP_BIOSInteger");
                _settingRows = QueryListOrEmpty("HP_BIOSSetting");

                var bhmRow = _enumRows.FirstOrDefault(r =>
                {
                    string name = WmiValues.GetStringProp(r, "Name");
                    return string.Equals(name, "Battery Health Manager", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(name, "Battery Health Charging", StringComparison.OrdinalIgnoreCase);
                });

                if (bhmRow != null)
                {
                    _isEnumMode = true;
                    _enumSettingName = WmiValues.GetStringProp(bhmRow, "Name");
                    var possible = WmiValues.AsStringList(WmiValues.GetProp(bhmRow, "PossibleValues"));
                    _healthOptionId = PickFirstByPriority(HealthValueCandidates, possible);
                    _standardOptionId = PickFirstByPriority(StandardValueCandidates, possible);
                }
                else
                {
                    _isEnumMode = false;
                    foreach (var candidateName in IntegerNameWhitelist)
                    {
                        bool selected = false;
                        foreach (var row in _intRows)
                        {
                            if (!string.Equals(WmiValues.GetStringProp(row, "Name"), candidateName, StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            int? lb = WmiValues.AsNullableInt(WmiValues.GetProp(row, "LowerBound"));
                            int? ub = WmiValues.AsNullableInt(WmiValues.GetProp(row, "UpperBound"));
                            if (!lb.HasValue || !ub.HasValue || lb.Value >= ub.Value)
                            {
                                continue;
                            }

                            int low = Math.Max(20, lb.Value);
                            int high = Math.Min(100, ub.Value);
                            if (low >= high)
                            {
                                continue;
                            }

                            _intSettingName = WmiValues.GetStringProp(row, "Name");
                            _intLb = lb;
                            _intUb = ub;
                            selected = true;
                            break;
                        }

                        if (selected)
                        {
                            break;
                        }
                    }
                }

                _probed = true;
                return true;
            }
            catch
            {
                _probed = false;
                reasonUnavailable = _l.T("HpUnavailableHint");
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

            int index = 0;
            if (_isEnumMode)
            {
                if (_healthOptionId != null)
                {
                    list.Add(new LimitOption
                    {
                        RegionId = "opt-" + index.ToString(CultureInfo.InvariantCulture),
                        Id = "hp-health",
                        Title = _l.T("HpHealthTitle"),
                        Subtitle = _l.T("HpHealthSubtitle"),
                        IconKey = "plug",
                        Target = new ProtectionTarget { Kind = "mode", OptionId = _healthOptionId }
                    });
                    index++;
                }

                if (_standardOptionId != null)
                {
                    list.Add(new LimitOption
                    {
                        RegionId = "opt-" + index.ToString(CultureInfo.InvariantCulture),
                        Id = "hp-standard",
                        Title = _l.T("HpFullTitle"),
                        Subtitle = "100%",
                        IconKey = "plug",
                        Target = new ProtectionTarget { Kind = "mode", OptionId = _standardOptionId }
                    });
                    index++;
                }

                return list;
            }

            foreach (var pct in StepCandidates)
            {
                if (pct < StopLow || pct > StopHigh)
                {
                    continue;
                }

                string text = pct.ToString(CultureInfo.InvariantCulture);
                list.Add(new LimitOption
                {
                    RegionId = "opt-" + index.ToString(CultureInfo.InvariantCulture),
                    Id = "stop:" + text,
                    Title = text + "%",
                    Subtitle = _l.T("StopAtShort"),
                    IconKey = "plug",
                    Target = new ProtectionTarget { Kind = "stop", StopPercent = pct }
                });
                index++;
            }

            return list;
        }

        public string GetCardHintText()
        {
            if (!IsControlAvailable)
            {
                return _l.T("HpUnavailableHint");
            }

            if (GetFullChargeTarget() == null)
            {
                return _l.T("HpCardHint") + " " + _l.T("HpFullChargeUnavailableHint");
            }

            return _l.T("HpCardHint");
        }

        public string GetUnavailableReasonText()
        {
            return _l.T("HpUnavailableHint");
        }

        public ProtectionTarget GetRecommendedDefaultTarget()
        {
            if (_isEnumMode)
            {
                string optionId = _healthOptionId ?? _standardOptionId;
                if (optionId != null)
                {
                    return new ProtectionTarget { Kind = "mode", OptionId = optionId };
                }

                return new ProtectionTarget { Kind = "mode", OptionId = HealthValueCandidates[0] };
            }

            var options = GetLimitOptions();
            if (options.Count > 0 && options[0].Target != null)
            {
                return options[0].Target.Clone();
            }

            return new ProtectionTarget { Kind = "stop", StopPercent = 80 };
        }

        public static bool IsKnownFullChargeModeOption(string optionId)
        {
            if (string.IsNullOrEmpty(optionId)) return false;
            foreach (var candidate in StandardValueCandidates)
            {
                if (string.Equals(candidate, optionId, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public ProtectionTarget GetFullChargeTarget()
        {
            if (!IsControlAvailable)
            {
                return null;
            }

            if (_isEnumMode)
            {
                return _standardOptionId != null
                    ? new ProtectionTarget { Kind = "mode", OptionId = _standardOptionId }
                    : null;
            }

            if (_intUb.HasValue && _intUb.Value >= 99)
            {
                return new ProtectionTarget { Kind = "stop", StopPercent = _intUb.Value };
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
                if (!_isEnumMode || string.IsNullOrEmpty(target.OptionId))
                {
                    return false;
                }

                return (_healthOptionId != null && string.Equals(target.OptionId, _healthOptionId, StringComparison.OrdinalIgnoreCase))
                    || (_standardOptionId != null && string.Equals(target.OptionId, _standardOptionId, StringComparison.OrdinalIgnoreCase));
            }

            if (string.Equals(target.Kind, "stop", StringComparison.OrdinalIgnoreCase))
            {
                if (_isEnumMode || _intSettingName == null || !target.StopPercent.HasValue)
                {
                    return false;
                }

                int value = target.StopPercent.Value;
                return (value >= StopLow && value <= StopHigh)
                    || (_intUb.HasValue && _intUb.Value >= 99 && value == _intUb.Value);
            }

            return false;
        }

        public ChargeSnapshot ReadSnapshot()
        {
            ProtectionTarget realTarget = null;
            if (_probed)
            {
                try
                {
                    var rows = _wmi.Query(NS_HP, _isEnumMode ? "HP_BIOSEnumeration" : "HP_BIOSInteger");
                    string settingName = _isEnumMode ? _enumSettingName : _intSettingName;
                    var row = FindRowByName(rows, settingName);
                    if (row != null)
                    {
                        object rawValue = WmiValues.GetProp(row, "Value");
                        if (_isEnumMode)
                        {
                            string text = WmiValues.AsString(rawValue);
                            if (!string.IsNullOrWhiteSpace(text))
                            {
                                realTarget = new ProtectionTarget { Kind = "mode", OptionId = text };
                            }
                        }
                        else
                        {
                            int? iv = WmiValues.AsNullableInt(rawValue);
                            if (iv.HasValue)
                            {
                                realTarget = new ProtectionTarget { Kind = "stop", StopPercent = iv.Value };
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    throw new BatteryControlException(ex.Message, ex);
                }
            }

            bool isPending = false;
            ProtectionTarget currentTarget = realTarget;
            if (_pendingTarget != null)
            {
                ulong now = SafeTick();
                if (now < _pendingTick || (realTarget != null && realTarget.Equals(_pendingTarget)))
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
                ReadbackReliability = _probed ? ReadbackReliability.VerifiedReadback : ReadbackReliability.None,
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
                throw new BatteryControlException(!IsControlAvailable ? _l.T("HpUnavailableHint") : _l.T("ErrorUnsupportedTarget"));
            }

            string settingName;
            string valueToWrite;
            string valueClass;
            IReadOnlyDictionary<string, object> targetRow;

            if (_isEnumMode)
            {
                settingName = _enumSettingName;
                valueToWrite = ResolveCanonicalModeValue(target.OptionId);
                valueClass = "HP_BIOSEnumeration";
                targetRow = FindRowByName(_enumRows, settingName);
            }
            else
            {
                settingName = _intSettingName;
                valueToWrite = target.StopPercent.Value.ToString(CultureInfo.InvariantCulture);
                valueClass = "HP_BIOSInteger";
                targetRow = FindRowByName(_intRows, settingName);
            }

            if (ReadFlag(settingName, targetRow, "IsReadOnly") != 0)
            {
                throw new BatteryControlException(_l.T("ErrorBiosReadOnly"));
            }

            if (ReadFlag(settingName, targetRow, "RequiresPhysicalPresence") != 0)
            {
                throw new BatteryControlException(_l.T("ErrorPhysicalPresenceRequired"));
            }

            MethodResult result;
            try
            {
                result = _wmi.InvokeByName(
                    NS_HP,
                    "HP_BIOSSettingInterface",
                    null,
                    null,
                    "SetBIOSSetting",
                    new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "Name", settingName },
                        { "Value", valueToWrite }
                    });
            }
            catch (WmiGatewayException wex) when (wex.IsAccessDenied)
            {
                throw new RequiresElevationException(_l.T("ErrorRequiresElevation"), wex);
            }
            catch (WmiGatewayException wex)
            {
                throw new BatteryControlException(wex.Message, wex);
            }

            object rawReturn = result != null ? result.Value : null;
            if (rawReturn == null && result != null && result.Outputs != null
                && result.Outputs.TryGetValue("ReturnValue", out var rv))
            {
                rawReturn = rv;
            }

            long ret = WmiValues.AsNullableLong(rawReturn) ?? -1;
            if (ret != 0)
            {
                throw new BatteryControlException(_l.F("ErrorBiosWriteFailedFormat", ret));
            }

            bool matched = false;
            try
            {
                var freshRows = _wmi.Query(NS_HP, valueClass);
                var freshRow = FindRowByName(freshRows, settingName);
                if (freshRow != null)
                {
                    object rawValue = WmiValues.GetProp(freshRow, "Value");
                    if (_isEnumMode)
                    {
                        matched = string.Equals(WmiValues.AsString(rawValue), valueToWrite, StringComparison.OrdinalIgnoreCase);
                    }
                    else
                    {
                        matched = (WmiValues.AsNullableInt(rawValue) ?? int.MinValue) == target.StopPercent.Value;
                    }
                }
            }
            catch
            {
                matched = false;
            }

            if (matched)
            {
                _pendingTarget = null;
                return new ApplyResult { Status = ApplyStatus.Applied };
            }

            _pendingTarget = target.Clone();
            _pendingTick = SafeTick();
            return new ApplyResult { Status = ApplyStatus.PendingReboot };
        }

        private bool HasNumericStepOption()
        {
            if (_isEnumMode || _intSettingName == null)
            {
                return false;
            }

            foreach (var pct in StepCandidates)
            {
                if (pct >= StopLow && pct <= StopHigh)
                {
                    return true;
                }
            }

            return false;
        }

        private int ReadFlag(string settingName, IReadOnlyDictionary<string, object> targetRow, string propName)
        {
            var settingRow = FindRowByName(_settingRows, settingName);
            object raw = settingRow != null ? WmiValues.GetProp(settingRow, propName) : null;
            if (raw == null)
            {
                raw = WmiValues.GetProp(targetRow, propName);
            }

            if (raw == null)
            {
                return 0;
            }

            return WmiValues.AsNullableInt(raw) ?? (WmiValues.AsBoolFlag(raw) ? 1 : 0);
        }

        private string ResolveCanonicalModeValue(string optionId)
        {
            if (_healthOptionId != null && string.Equals(optionId, _healthOptionId, StringComparison.OrdinalIgnoreCase))
            {
                return _healthOptionId;
            }
            if (_standardOptionId != null && string.Equals(optionId, _standardOptionId, StringComparison.OrdinalIgnoreCase))
            {
                return _standardOptionId;
            }
            return optionId;
        }

        private List<IReadOnlyDictionary<string, object>> QueryListOrEmpty(string className)
        {
            try
            {
                var rows = _wmi.Query(NS_HP, className);
                return rows != null
                    ? new List<IReadOnlyDictionary<string, object>>(rows)
                    : new List<IReadOnlyDictionary<string, object>>();
            }
            catch
            {
                return new List<IReadOnlyDictionary<string, object>>();
            }
        }

        private static string PickFirstByPriority(string[] priorities, IReadOnlyList<string> possibleValues)
        {
            if (possibleValues == null)
            {
                return null;
            }

            foreach (var candidate in priorities)
            {
                foreach (var actual in possibleValues)
                {
                    if (string.Equals(actual, candidate, StringComparison.OrdinalIgnoreCase))
                    {
                        return actual;
                    }
                }
            }

            return null;
        }

        private static IReadOnlyDictionary<string, object> FindRowByName(
            IEnumerable<IReadOnlyDictionary<string, object>> rows,
            string name)
        {
            if (rows == null || name == null)
            {
                return null;
            }

            foreach (var row in rows)
            {
                if (row != null
                    && string.Equals(WmiValues.GetStringProp(row, "Name"), name, StringComparison.OrdinalIgnoreCase))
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
