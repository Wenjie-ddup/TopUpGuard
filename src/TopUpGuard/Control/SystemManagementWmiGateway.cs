using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Management;

namespace TopUpGuard.Control
{
    public sealed class SystemManagementWmiGateway : IWmiGateway
    {
        public IReadOnlyList<IReadOnlyDictionary<string, object>> Query(string ns, string className)
        {
            try
            {
                var list = new List<IReadOnlyDictionary<string, object>>();
                var scope = new ManagementScope(ns);
                scope.Connect();

                using (var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM " + className)))
                using (var results = searcher.Get())
                {
                    foreach (ManagementBaseObject item in results)
                    {
                        using (item)
                        {
                            var mo = item as ManagementObject;
                            if (mo == null)
                            {
                                continue;
                            }

                            var row = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                            foreach (PropertyData p in mo.Properties)
                            {
                                if (p == null || !IsPropertyNameAllowed(p.Name))
                                {
                                    continue;
                                }

                                if (!IsSafePropertyValue(p.Value))
                                {
                                    continue;
                                }

                                row[p.Name] = p.Value;
                            }

                            list.Add(row);
                        }
                    }
                }

                return list;
            }
            catch (Exception ex)
            {
                throw Wrap(ex);
            }
        }

        public static bool IsPropertyNameAllowed(string propertyName)
        {
            if (string.IsNullOrEmpty(propertyName))
            {
                return false;
            }

            if (string.Equals(propertyName, "IsPasswordSet", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return propertyName.IndexOf("password", StringComparison.OrdinalIgnoreCase) < 0
                && propertyName.IndexOf("passwd", StringComparison.OrdinalIgnoreCase) < 0;
        }

        public bool HasMethod(string ns, string className, string methodName)
        {
            try
            {
                using (var mc = new ManagementClass(ns, className, null))
                {
                    if (mc.Methods.Count == 0)
                    {
                        return false;
                    }

                    return mc.Methods.Cast<MethodData>().Any(m => string.Equals(m.Name, methodName, StringComparison.Ordinal));
                }
            }
            catch (ManagementException mex) when (
                mex.ErrorCode == ManagementStatus.InvalidClass
                || mex.ErrorCode == ManagementStatus.NotFound
                || mex.ErrorCode == ManagementStatus.InvalidNamespace)
            {
                return false;
            }
            catch (Exception ex)
            {
                throw Wrap(ex);
            }
        }

        public MethodResult InvokeByName(string ns, string className, string instanceFilterProp, object instanceFilterValue, string methodName, IDictionary<string, object> namedArgs)
        {
            return Invoke(ns, className, instanceFilterProp, instanceFilterValue, methodName, namedArgs, null);
        }

        public MethodResult InvokePositional(string ns, string className, string instanceFilterProp, object instanceFilterValue, string methodName, object[] positionalArgs)
        {
            return Invoke(ns, className, instanceFilterProp, instanceFilterValue, methodName, null, positionalArgs);
        }

        private static MethodResult Invoke(string ns, string className, string filterProp, object filterVal, string methodName, IDictionary<string, object> namedArgs, object[] positionalArgs)
        {
            try
            {
                var scope = new ManagementScope(ns);
                scope.Connect();

                using (var mo = FindInstance(scope, className, filterProp, filterVal))
                using (var inParams = mo.GetMethodParameters(methodName))
                {
                    if (inParams != null)
                    {
                        var props = inParams.Properties.Cast<PropertyData>().ToList();
                        if (namedArgs != null)
                        {
                            foreach (var kv in namedArgs)
                            {
                                var pd = props.FirstOrDefault(p => string.Equals(p.Name, kv.Key, StringComparison.OrdinalIgnoreCase));
                                if (pd != null)
                                {
                                    inParams[pd.Name] = ConvertArg(kv.Value, pd.Type);
                                }
                            }
                        }
                        else if (positionalArgs != null)
                        {
                            for (int i = 0; i < positionalArgs.Length && i < props.Count; i++)
                            {
                                inParams[props[i].Name] = ConvertArg(positionalArgs[i], props[i].Type);
                            }
                        }
                    }

                    using (var outParams = mo.InvokeMethod(methodName, inParams, null))
                    {
                        var outputs = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                        if (outParams != null)
                        {
                            foreach (PropertyData pd in outParams.Properties)
                            {
                                if (pd != null && pd.Name != null)
                                {
                                    outputs[pd.Name] = pd.Value;
                                }
                            }
                        }

                        object value = null;
                        if (outputs.TryGetValue("ReturnValue", out var returnValue))
                        {
                            value = returnValue;
                        }
                        else if (outputs.Count == 1)
                        {
                            value = outputs.Values.First();
                        }

                        return new MethodResult
                        {
                            Value = value,
                            Outputs = outputs
                        };
                    }
                }
            }
            catch (Exception ex)
            {
                throw Wrap(ex);
            }
        }

        private static ManagementObject FindInstance(ManagementScope scope, string cls, string filterProp, object filterVal)
        {
            using (var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM " + cls)))
            using (var results = searcher.Get())
            {
                foreach (ManagementBaseObject item in results)
                {
                    var mo = item as ManagementObject;
                    if (mo == null)
                    {
                        item.Dispose();
                        continue;
                    }

                    if (MatchesFilter(mo, filterProp, filterVal))
                    {
                        return mo;
                    }

                    mo.Dispose();
                }
            }

            throw new WmiGatewayException("Instance not found", false, null);
        }

        private static bool MatchesFilter(ManagementObject mo, string filterProp, object filterVal)
        {
            if (filterProp == null)
            {
                return true;
            }

            foreach (PropertyData pd in mo.Properties)
            {
                if (pd != null && string.Equals(pd.Name, filterProp, StringComparison.OrdinalIgnoreCase))
                {
                    return string.Equals(
                        WmiValues.AsString(pd.Value),
                        WmiValues.AsString(filterVal),
                        StringComparison.OrdinalIgnoreCase);
                }
            }

            return false;
        }

        private static object ConvertArg(object val, CimType type)
        {
            if (val == null || val == DBNull.Value || val is Array)
            {
                return val == DBNull.Value ? null : val;
            }

            switch (type)
            {
                case CimType.UInt8:
                    return Convert.ToByte(val, CultureInfo.InvariantCulture);
                case CimType.SInt8:
                    return Convert.ToSByte(val, CultureInfo.InvariantCulture);
                case CimType.UInt16:
                    return Convert.ToUInt16(val, CultureInfo.InvariantCulture);
                case CimType.SInt16:
                    return Convert.ToInt16(val, CultureInfo.InvariantCulture);
                case CimType.UInt32:
                    return Convert.ToUInt32(val, CultureInfo.InvariantCulture);
                case CimType.SInt32:
                    return Convert.ToInt32(val, CultureInfo.InvariantCulture);
                case CimType.UInt64:
                    return Convert.ToUInt64(val, CultureInfo.InvariantCulture);
                case CimType.SInt64:
                    return Convert.ToInt64(val, CultureInfo.InvariantCulture);
                case CimType.Real32:
                    return Convert.ToSingle(val, CultureInfo.InvariantCulture);
                case CimType.Real64:
                    return Convert.ToDouble(val, CultureInfo.InvariantCulture);
                case CimType.Boolean:
                    return val is bool b ? b : WmiValues.AsBoolFlag(val);
                case CimType.String:
                    return Convert.ToString(val, CultureInfo.InvariantCulture);
                default:
                    return val;
            }
        }

        private static bool IsSafePropertyValue(object value)
        {
            if (value == null || value is ManagementBaseObject)
            {
                return false;
            }

            if (value is string || value is byte[] || value.GetType().IsValueType)
            {
                return true;
            }

            if (value is IEnumerable enumerable)
            {
                foreach (var item in enumerable)
                {
                    if (item is ManagementBaseObject)
                    {
                        return false;
                    }
                }
                return true;
            }

            return false;
        }

        private static WmiGatewayException Wrap(Exception ex)
        {
            if (ex is WmiGatewayException wge)
            {
                return wge;
            }

            if (ex is ManagementException mex)
            {
                bool denied = mex.ErrorCode == ManagementStatus.AccessDenied
                    || ((uint)mex.HResult & 0xFFFFu) == 5u
                    || mex.ErrorCode == ManagementStatus.PrivilegeNotHeld;
                return new WmiGatewayException(mex.Message, denied, mex);
            }

            if (ex is UnauthorizedAccessException uae)
            {
                return new WmiGatewayException(uae.Message, true, uae);
            }

            return new WmiGatewayException(ex.Message, false, ex);
        }
    }
}
