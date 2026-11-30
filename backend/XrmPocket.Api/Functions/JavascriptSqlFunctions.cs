using System.Data.SqlTypes;
using Jint;

namespace XrmPocket.Api.Functions;

internal static class JavascriptSqlFunctions
{
    public static SqlString Invoke1<T1>(string name, T1 value) => Invoke(name, value);
    public static SqlString Invoke2<T1, T2>(string name, T1 value1, T2 value2) => Invoke(name, value1, value2);
    public static SqlString Invoke3<T1, T2, T3>(string name, T1 value1, T2 value2, T3 value3) => Invoke(name, value1, value2, value3);
    public static SqlString Invoke4<T1, T2, T3, T4>(string name, T1 value1, T2 value2, T3 value3, T4 value4) => Invoke(name, value1, value2, value3, value4);
    public static SqlString Invoke5<T1, T2, T3, T4, T5>(string name, T1 value1, T2 value2, T3 value3, T4 value4, T5 value5) => Invoke(name, value1, value2, value3, value4, value5);
    public static SqlString Invoke6<T1, T2, T3, T4, T5, T6>(string name, T1 value1, T2 value2, T3 value3, T4 value4, T5 value5, T6 value6) => Invoke(name, value1, value2, value3, value4, value5, value6);
    public static SqlString Invoke7<T1, T2, T3, T4, T5, T6, T7>(string name, T1 value1, T2 value2, T3 value3, T4 value4, T5 value5, T6 value6, T7 value7) => Invoke(name, value1, value2, value3, value4, value5, value6, value7);
    public static SqlString Invoke8<T1, T2, T3, T4, T5, T6, T7, T8>(string name, T1 value1, T2 value2, T3 value3, T4 value4, T5 value5, T6 value6, T7 value7, T8 value8) => Invoke(name, value1, value2, value3, value4, value5, value6, value7, value8);

    private static SqlString Invoke(string name, params object?[] values)
    {
        var definition = JavascriptFunctionRegistry.Resolve(name) ?? throw new InvalidOperationException($"JavaScript-functie '{name}' is niet geladen.");
        var arguments = values.Select(Unwrap).ToArray();
        var engine = new Engine(options => options
            .TimeoutInterval(TimeSpan.FromSeconds(2))
            .MaxStatements(10_000)
            .Strict());

        for (var i = 0; i < arguments.Length; i++)
            engine.SetValue($"__arg{i}", arguments[i]);

        var call = string.Join(", ", definition.Parameters.Select((_, index) => $"__arg{index}"));
        var value = engine.Evaluate($"(function({string.Join(", ", definition.Parameters)}) {{ {definition.Body} }})({call})");
        if (value.IsNull() || value.IsUndefined()) return SqlString.Null;
        return new SqlString(value.AsString());
    }

    private static object? Unwrap(object? value)
    {
        if (value is null) return null;
        if (value is System.Data.SqlTypes.INullable nullable && nullable.IsNull) return null;
        return value switch
        {
            SqlString sqlString => sqlString.Value,
            SqlInt16 sqlInt16 => sqlInt16.Value,
            SqlInt32 sqlInt32 => sqlInt32.Value,
            SqlInt64 sqlInt64 => sqlInt64.Value,
            SqlDecimal sqlDecimal => sqlDecimal.Value,
            SqlDouble sqlDouble => sqlDouble.Value,
            SqlBoolean sqlBoolean => sqlBoolean.Value,
            SqlDateTime sqlDateTime => sqlDateTime.Value,
            SqlGuid sqlGuid => sqlGuid.Value,
            _ => value
        };
    }
}

internal static class JavascriptFunctionRegistry
{
    private static readonly AsyncLocal<IReadOnlyDictionary<string, UserFunction>?> Current = new();

    public static IDisposable Push(IReadOnlyList<UserFunction> functions)
    {
        var previous = Current.Value;
        Current.Value = functions
            .Where(function => string.Equals(function.Language, "javascript", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(function => function.Name, StringComparer.OrdinalIgnoreCase);
        return new Scope(previous);
    }

    public static bool Contains(string name) => Current.Value?.ContainsKey(name) == true;
    public static UserFunction? Resolve(string name) => Current.Value is not null && Current.Value.TryGetValue(name, out var function) ? function : null;

    private sealed class Scope(IReadOnlyDictionary<string, UserFunction>? previous) : IDisposable
    {
        public void Dispose() => Current.Value = previous;
    }
}
