using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;

namespace TopUpGuard.Control
{
    public static class WmiValues
    {
        public static IReadOnlyList<string> AsStringList(object value)
        {
            if (value is string s)
            {
                return string.IsNullOrWhiteSpace(s) ? new string[0] : new[] { s };
            }

            if (value is IEnumerable enumerable)
            {
                var list = new List<string>();
                foreach (var item in enumerable)
                {
                    if (item != null)
                    {
                        list.Add(item.ToString());
                    }
                }
                return list;
            }

            return new string[0];
        }

        public static string AsString(object value)
        {
            return value == null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        public static int? AsNullableInt(object value)
        {
            if (value == null)
            {
                return null;
            }

            try
            {
                return Convert.ToInt32(value, CultureInfo.InvariantCulture);
            }
            catch
            {
                return null;
            }
        }

        public static long? AsNullableLong(object value)
        {
            if (value == null)
            {
                return null;
            }

            try
            {
                return Convert.ToInt64(value, CultureInfo.InvariantCulture);
            }
            catch
            {
                return null;
            }
        }

        public static bool AsBoolFlag(object value)
        {
            if (value is bool b)
            {
                return b;
            }

            if (value is byte || value is sbyte || value is short || value is ushort
                || value is int || value is uint || value is long || value is ulong
                || value is float || value is double || value is decimal)
            {
                return Convert.ToDouble(value, CultureInfo.InvariantCulture) != 0d;
            }

            if (value is string s)
            {
                return s == "1" || string.Equals(s, "true", StringComparison.OrdinalIgnoreCase);
            }

            return false;
        }

        public static object GetProp(IReadOnlyDictionary<string, object> row, string key)
        {
            if (row == null)
            {
                return null;
            }

            foreach (var kv in row)
            {
                if (StringComparer.OrdinalIgnoreCase.Equals(kv.Key, key))
                {
                    return kv.Value;
                }
            }

            return null;
        }

        public static string GetStringProp(IReadOnlyDictionary<string, object> row, string key)
        {
            return AsString(GetProp(row, key));
        }
    }
}
