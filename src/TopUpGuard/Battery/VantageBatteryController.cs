using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace TopUpGuard.Battery
{
    public sealed class VantageBatteryController : IBatteryModeController
    {
        private const string ContractDllName = "BatteryManagementContract.dll";
        private const string AgentDllName = "IdeaBatteryAgent.dll";
        private const BindingFlags AllMethods = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        private static readonly object StaticSync = new object();
        private static bool _resolveAttached;
        private static string _resolveDirectory;

        private readonly string _addinDir;
        private readonly Func<bool> _acOnline;
        private readonly object _sync = new object();

        private bool _initialized;
        private object _agent;
        private Type _requestType;
        private Type _modeType;
        private PropertyInfo _requestModeProperty;
        private MethodInfo _getModeMethod;
        private MethodInfo _setModeMethod;
        private MethodInfo _getSupportedMethod;
        private MethodInfo _getInfoMethod;

        public VantageBatteryController(string addinDir = null, Func<bool> acOnlineProvider = null)
        {
            _addinDir = addinDir ?? VantagePathResolver.ResolveLatestAddinDir();
            _acOnline = acOnlineProvider ?? DefaultAcOnline;
        }

        public string AddinDirectory
        {
            get { return _addinDir; }
        }

        public BatterySnapshot ReadSnapshot()
        {
            lock (_sync)
            {
                EnsureInitialized();

                var snapshot = new BatterySnapshot();
                try
                {
                    snapshot.Mode = ReadMode();
                }
                catch (Exception ex)
                {
                    throw new BatteryControlException("Failed to read battery charge mode: " + Unwrap(ex).Message, Unwrap(ex));
                }

                try
                {
                    snapshot.SupportedModes = ReadSupportedModes();
                }
                catch
                {
                }

                try
                {
                    snapshot.IsAcOnline = _acOnline();
                }
                catch
                {
                    snapshot.IsAcOnline = false;
                }

                try
                {
                    FillBatteryInformation(snapshot);
                }
                catch
                {
                }

                return snapshot;
            }
        }

        public void SetModeVerified(ChargeMode mode, TimeSpan verifyTimeout)
        {
            if (mode != ChargeMode.Normal && mode != ChargeMode.Conservation && mode != ChargeMode.RapidCharge)
            {
                throw new ArgumentOutOfRangeException(nameof(mode));
            }

            lock (_sync)
            {
                EnsureInitialized();

                var supported = ReadSupportedModesSafe();
                if (supported.Count > 0 && !supported.Contains(mode))
                {
                    throw new InvalidOperationException("Charge mode is not supported by this firmware: " + mode);
                }

                var current = ReadMode();
                if (current == ChargeMode.Unknown)
                {
                    throw new BatteryControlException("Current charge mode is Unknown; refusing to write.");
                }

                if (current == mode)
                {
                    return;
                }

                try
                {
                    var request = Activator.CreateInstance(_requestType);
                    _requestModeProperty.SetValue(request, Enum.Parse(_modeType, ToVantageName(mode)), null);
                    _setModeMethod.Invoke(_agent, new[] { request });
                }
                catch (Exception ex)
                {
                    throw new BatteryControlException("SetBatteryChargeMode failed: " + Unwrap(ex).Message, Unwrap(ex));
                }

                var stopwatch = Stopwatch.StartNew();
                var lastMode = ReadMode();
                while (lastMode != mode)
                {
                    if (stopwatch.Elapsed >= verifyTimeout)
                    {
                        throw new BatteryControlException("Firmware did not switch to " + mode + "; last observed: " + lastMode);
                    }

                    Thread.Sleep(50);
                    lastMode = ReadMode();
                }
            }
        }

        private void EnsureInitialized()
        {
            if (_initialized)
            {
                return;
            }

            lock (StaticSync)
            {
                _resolveDirectory = _addinDir;
                if (!_resolveAttached)
                {
                    AppDomain.CurrentDomain.AssemblyResolve += ResolveDependency;
                    _resolveAttached = true;
                }
            }

            SetDllDirectory(_addinDir);

            var contractAssembly = Assembly.LoadFrom(Path.Combine(_addinDir, ContractDllName));
            var agentAssembly = Assembly.LoadFrom(Path.Combine(_addinDir, AgentDllName));

            var agentType = agentAssembly.GetType("IdeaNotebookAddin.BatteryAgent", true);
            _requestType = contractAssembly.GetType("Lenovo.Modern.Contracts.BatteryManagement.BatteryMgmtRequest", true);
            _modeType = contractAssembly.GetType("Lenovo.Modern.Contracts.BatteryManagement.BatteryChargeModeType", true);

            var getInstance = agentType.GetMethod("GetInstance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            _getModeMethod = FindMethod(agentType, "GetBatteryChargeMode", 0);
            _setModeMethod = FindMethod(agentType, "SetBatteryChargeMode", 1);
            _getSupportedMethod = FindMethod(agentType, "GetSupportedChargingMode", 0);
            _getInfoMethod = FindMethod(agentType, "GetBatteryInformation", 0);
            _requestModeProperty = _requestType.GetProperty("BatteryChargeMode", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

            if (getInstance == null || _getModeMethod == null || _setModeMethod == null || _requestModeProperty == null)
            {
                throw new BatteryControlException("Required Vantage battery methods were not found in " + _addinDir);
            }

            try
            {
                _agent = getInstance.Invoke(null, null);
            }
            catch (Exception ex)
            {
                throw new BatteryControlException("Vantage BatteryAgent.GetInstance failed: " + Unwrap(ex).Message, Unwrap(ex));
            }

            if (_agent == null)
            {
                throw new BatteryControlException("Vantage BatteryAgent instance was null.");
            }

            _initialized = true;
        }

        private static MethodInfo FindMethod(Type type, string name, int parameterCount)
        {
            return type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == name && m.GetParameters().Length == parameterCount);
        }

        private ChargeMode ReadMode()
        {
            try
            {
                var response = _getModeMethod.Invoke(_agent, null);
                if (response == null)
                {
                    return ChargeMode.Unknown;
                }

                object value;
                if (response.GetType().IsEnum)
                {
                    value = response;
                }
                else
                {
                    var prop = response.GetType().GetProperty("BatteryChargeMode", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    value = prop == null ? null : prop.GetValue(response, null);
                }

                if (value == null)
                {
                    return ChargeMode.Unknown;
                }

                return ParseModeName(value.ToString());
            }
            catch (Exception ex)
            {
                throw new BatteryControlException("GetBatteryChargeMode failed: " + Unwrap(ex).Message, Unwrap(ex));
            }
        }

        private List<ChargeMode> ReadSupportedModes()
        {
            var list = new List<ChargeMode>();
            if (_getSupportedMethod == null)
            {
                return list;
            }

            var raw = _getSupportedMethod.Invoke(_agent, null);
            if (raw == null)
            {
                return list;
            }

            var bits = Convert.ToInt64(raw);
            if ((bits & 1L) != 0) list.Add(ChargeMode.Normal);
            if ((bits & 2L) != 0) list.Add(ChargeMode.Conservation);
            if ((bits & 4L) != 0) list.Add(ChargeMode.RapidCharge);
            return list;
        }

        private List<ChargeMode> ReadSupportedModesSafe()
        {
            try
            {
                return ReadSupportedModes();
            }
            catch
            {
                return new List<ChargeMode>();
            }
        }

        private void FillBatteryInformation(BatterySnapshot snapshot)
        {
            if (_getInfoMethod == null)
            {
                return;
            }

            var info = _getInfoMethod.Invoke(_agent, null);
            if (info == null)
            {
                return;
            }

            var listProp = info.GetType().GetProperty("BatteryInformationList");
            var list = listProp == null ? null : listProp.GetValue(info, null) as IEnumerable;
            if (list == null)
            {
                return;
            }

            object first = null;
            foreach (var item in list)
            {
                if (item != null)
                {
                    first = item;
                    break;
                }
            }

            if (first == null)
            {
                return;
            }

            snapshot.Percent = GetNullableInt(first, "RemainingPercent");
            snapshot.CycleCount = GetNullableInt(first, "CycleCount");
            snapshot.DesignCapacityMWh = GetNullableInt(first, "DesignCapacity");
            snapshot.FullChargeCapacityMWh = GetNullableInt(first, "FullChargeCapacity");
            snapshot.TemperatureC = GetNullableInt(first, "Temperature");

            var chargeStatus = first.GetType().GetProperty("ChargeStatus");
            var statusValue = chargeStatus == null ? null : chargeStatus.GetValue(first, null);
            snapshot.ChargeState = ParseChargeStatus(statusValue == null ? null : statusValue.ToString());

            var voltage = GetNullableInt(first, "Voltage");
            snapshot.VoltageMv = voltage;
            var current = GetNullableInt(first, "Current");
            if (voltage.HasValue && current.HasValue)
            {
                snapshot.PowerWatts = Math.Abs((double)voltage.Value * current.Value) / 1000000d;
            }
        }

        private static int? GetNullableInt(object target, string propertyName)
        {
            var prop = target.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (prop == null)
            {
                return null;
            }

            var value = prop.GetValue(target, null);
            if (value == null || value == DBNull.Value)
            {
                return null;
            }

            return Convert.ToInt32(value);
        }

        private static BatteryChargeStatusState ParseChargeStatus(string name)
        {
            switch (name)
            {
                case "Charging": return BatteryChargeStatusState.Charging;
                case "Discharging": return BatteryChargeStatusState.Discharging;
                case "NoActivity": return BatteryChargeStatusState.NoActivity;
                default: return BatteryChargeStatusState.Other;
            }
        }

        private static ChargeMode ParseModeName(string name)
        {
            switch (name)
            {
                case "Normal": return ChargeMode.Normal;
                case "Storage": return ChargeMode.Conservation;
                case "Quick": return ChargeMode.RapidCharge;
                default: return ChargeMode.Unknown;
            }
        }

        private static string ToVantageName(ChargeMode mode)
        {
            switch (mode)
            {
                case ChargeMode.Normal: return "Normal";
                case ChargeMode.Conservation: return "Storage";
                case ChargeMode.RapidCharge: return "Quick";
                default: throw new ArgumentOutOfRangeException(nameof(mode));
            }
        }

        private static bool DefaultAcOnline()
        {
            return SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Online;
        }

        private static Assembly ResolveDependency(object sender, ResolveEventArgs args)
        {
            string dir;
            lock (StaticSync)
            {
                dir = _resolveDirectory;
            }

            if (string.IsNullOrEmpty(dir))
            {
                return null;
            }

            var name = new AssemblyName(args.Name).Name;
            var loaded = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, name, StringComparison.OrdinalIgnoreCase));
            if (loaded != null)
            {
                return loaded;
            }

            var candidate = Path.Combine(dir, name + ".dll");
            if (!File.Exists(candidate))
            {
                return null;
            }

            try
            {
                return Assembly.LoadFrom(candidate);
            }
            catch
            {
                return null;
            }
        }

        private static Exception Unwrap(Exception ex)
        {
            while ((ex is TargetInvocationException || ex is AggregateException) && ex.InnerException != null)
            {
                ex = ex.InnerException;
            }
            return ex;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetDllDirectory(string lpPathName);
    }
}
