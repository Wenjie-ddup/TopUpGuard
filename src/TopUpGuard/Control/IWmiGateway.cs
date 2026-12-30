using System;
using System.Collections.Generic;

namespace TopUpGuard.Control
{
    public interface IWmiGateway
    {
        IReadOnlyList<IReadOnlyDictionary<string, object>> Query(string ns, string className);

        bool HasMethod(string ns, string className, string methodName);

        MethodResult InvokeByName(string ns, string className, string instanceFilterProp, object instanceFilterValue, string methodName, IDictionary<string, object> namedArgs);

        MethodResult InvokePositional(string ns, string className, string instanceFilterProp, object instanceFilterValue, string methodName, object[] positionalArgs);
    }

    public sealed class MethodResult
    {
        public object Value { get; set; }
        public IReadOnlyDictionary<string, object> Outputs { get; set; }
    }

    public class WmiGatewayException : Exception
    {
        public WmiGatewayException(string message, bool isAccessDenied, Exception inner = null)
            : base(message, inner)
        {
            IsAccessDenied = isAccessDenied;
        }

        public bool IsAccessDenied { get; }
    }
}
