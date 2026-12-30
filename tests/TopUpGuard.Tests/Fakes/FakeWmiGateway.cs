using System;
using System.Collections.Generic;
using System.Linq;
using TopUpGuard.Control;

namespace TopUpGuard.Tests.Fakes
{
    public sealed class RecordedWmiCall
    {
        public string Ns;
        public string Cls;
        public string Method;
        public string FilterProp;
        public object FilterValue;
        public IDictionary<string, object> NamedArgs;
        public object[] PositionalArgs;
    }

    public sealed class FakeWmiGateway : IWmiGateway
    {
        public Dictionary<string, List<Dictionary<string, object>>> Tables { get; } =
            new Dictionary<string, List<Dictionary<string, object>>>(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> MethodNames { get; } =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public List<RecordedWmiCall> Calls { get; } = new List<RecordedWmiCall>();

        public Func<RecordedWmiCall, MethodResult> OnInvoke { get; set; }

        public Func<string, string, IReadOnlyList<IReadOnlyDictionary<string, object>>> OnQuery { get; set; }

        public Dictionary<string, MethodResult> DefaultInvokeResults { get; } =
            new Dictionary<string, MethodResult>(StringComparer.OrdinalIgnoreCase);

        public IEnumerable<RecordedWmiCall> InvokesByMethod(string methodName)
        {
            return Calls.Where(c => string.Equals(c.Method, methodName, StringComparison.OrdinalIgnoreCase));
        }

        public void SetRows(string ns, string cls, params Dictionary<string, object>[] rows)
        {
            var list = new List<Dictionary<string, object>>();
            if (rows != null)
            {
                foreach (var row in rows)
                {
                    if (row != null)
                    {
                        list.Add(new Dictionary<string, object>(row, StringComparer.OrdinalIgnoreCase));
                    }
                }
            }

            Tables[TableKey(ns, cls)] = list;
        }

        public void AddRow(string ns, string cls, Dictionary<string, object> row)
        {
            if (row == null)
            {
                return;
            }

            var key = TableKey(ns, cls);
            if (!Tables.TryGetValue(key, out var list))
            {
                list = new List<Dictionary<string, object>>();
                Tables[key] = list;
            }

            list.Add(new Dictionary<string, object>(row, StringComparer.OrdinalIgnoreCase));
        }

        public void SetMethods(string ns, string cls, params string[] methods)
        {
            var prefix = ns + "|" + cls + "|";
            var existing = MethodNames.Where(m => m.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var item in existing)
            {
                MethodNames.Remove(item);
            }

            if (methods == null)
            {
                return;
            }

            foreach (var method in methods)
            {
                if (method != null)
                {
                    MethodNames.Add(prefix + method);
                }
            }
        }

        public void SetManufacturer(string manufacturer)
        {
            SetRows("root\\cimv2", "Win32_ComputerSystem", new Dictionary<string, object>
            {
                { "Manufacturer", manufacturer }
            });
        }

        public IReadOnlyList<IReadOnlyDictionary<string, object>> Query(string ns, string className)
        {
            if (OnQuery != null)
            {
                var custom = OnQuery(ns, className);
                if (custom != null)
                {
                    return custom;
                }
            }

            if (!Tables.TryGetValue(TableKey(ns, className), out var rows))
            {
                return new List<IReadOnlyDictionary<string, object>>();
            }

            return rows.Cast<IReadOnlyDictionary<string, object>>().ToList();
        }

        public bool HasMethod(string ns, string className, string methodName)
        {
            return MethodNames.Contains(ns + "|" + className + "|" + methodName);
        }

        public MethodResult InvokeByName(string ns, string className, string instanceFilterProp, object instanceFilterValue, string methodName, IDictionary<string, object> namedArgs)
        {
            return RecordInvoke(new RecordedWmiCall
            {
                Ns = ns,
                Cls = className,
                Method = methodName,
                FilterProp = instanceFilterProp,
                FilterValue = instanceFilterValue,
                NamedArgs = namedArgs != null
                    ? new Dictionary<string, object>(namedArgs, StringComparer.OrdinalIgnoreCase)
                    : null
            });
        }

        public MethodResult InvokePositional(string ns, string className, string instanceFilterProp, object instanceFilterValue, string methodName, object[] positionalArgs)
        {
            return RecordInvoke(new RecordedWmiCall
            {
                Ns = ns,
                Cls = className,
                Method = methodName,
                FilterProp = instanceFilterProp,
                FilterValue = instanceFilterValue,
                PositionalArgs = positionalArgs != null ? (object[])positionalArgs.Clone() : null
            });
        }

        private MethodResult RecordInvoke(RecordedWmiCall call)
        {
            Calls.Add(call);

            MethodResult result = null;
            if (OnInvoke != null)
            {
                result = OnInvoke(call);
            }

            if (result != null)
            {
                return result;
            }

            if (call.Method != null
                && DefaultInvokeResults.TryGetValue(call.Method, out var defaults)
                && defaults != null)
            {
                return defaults;
            }

            return new MethodResult
            {
                Value = 0,
                Outputs = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                {
                    ["ReturnValue"] = 0
                }
            };
        }

        private static string TableKey(string ns, string cls)
        {
            return ns + "|" + cls;
        }
    }
}
