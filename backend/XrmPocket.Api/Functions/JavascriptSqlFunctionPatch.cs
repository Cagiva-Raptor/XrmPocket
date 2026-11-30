using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using MarkMpn.Sql4Cds.Engine;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace XrmPocket.Api.Functions;

internal static class JavascriptSqlFunctionPatch
{
    private static readonly object Gate = new();
    private static bool _installed;

    public static void Install()
    {
        if (_installed) return;
        lock (Gate)
        {
            if (_installed) return;
            var type = typeof(Sql4CdsConnection).Assembly.GetType("MarkMpn.Sql4Cds.Engine.ExecutionPlan.ExpressionExtensions")
                       ?? throw new InvalidOperationException("SQL 4 CDS expression engine niet gevonden.");
            var target = type.GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                .Single(method => method.Name == "GetMethod" && method.GetParameters().Any(parameter => parameter.Name == "paramTypes"));
            var harmony = new Harmony("XrmPocket.JavascriptSqlFunctions");
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(JavascriptSqlFunctionPatch), nameof(Prefix)));
            _installed = true;
        }
    }

    public static bool Prefix(
        object func,
        DataTypeReference[] paramTypes,
        string[] paramCacheKeys,
        ref Expression[] paramExpressions,
        ref DataTypeReference sqlType,
        ref string cacheKey,
        ref MethodInfo __result)
    {
        var name = (string?)(func.GetType().GetProperty("FunctionName")?.GetValue(func)?.GetType().GetProperty("Value")?.GetValue(func.GetType().GetProperty("FunctionName")?.GetValue(func))) ?? "";
        if (!JavascriptFunctionRegistry.Contains(name)) return true;

        var count = paramExpressions.Length;
        if (count is < 1 or > 8)
            throw new InvalidOperationException($"JavaScript-functie '{name}' ondersteunt 1 t/m 8 argumenten.");

        var definition = typeof(JavascriptSqlFunctions).GetMethod($"Invoke{count}", BindingFlags.Public | BindingFlags.Static)
                         ?? throw new InvalidOperationException($"JavaScript-functie '{name}' heeft een ongeldig argumentaantal.");
        __result = definition.MakeGenericMethod(paramExpressions.Select(expression => expression.Type).ToArray());
        paramExpressions = new[] { Expression.Constant(name) }.Concat(paramExpressions).ToArray();
        sqlType = paramTypes[0];
        cacheKey = $"xp.js.{name.ToUpperInvariant()}({string.Join(',', paramCacheKeys)})";
        return false;
    }
}
