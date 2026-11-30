using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace XrmPocket.Api.Functions;

internal static class UserFunctionExpander
{
    public static bool Contains(string sql, IReadOnlyCollection<string> names)
    {
        if (names.Count == 0) return false;
        var parser = new TSql170Parser(true, SqlEngineType.All);
        using var reader = new StringReader(sql);
        var script = parser.Parse(reader, out var errors);
        if (errors.Count > 0) return false;
        var visitor = new NameVisitor(names.ToHashSet(StringComparer.OrdinalIgnoreCase));
        script.Accept(visitor);
        return visitor.Found;
    }

    private sealed class NameVisitor(HashSet<string> names) : TSqlFragmentVisitor
    {
        public bool Found { get; private set; }
        public override void ExplicitVisit(FunctionCall node)
        {
            if (names.Contains(node.FunctionName?.Value ?? "")) Found = true;
            base.ExplicitVisit(node);
        }
    }

    private const int MaxDepth = 16;

    public static string Expand(string sql, IReadOnlyList<UserFunction> functions)
    {
        var byName = functions.ToDictionary(function => function.Name, StringComparer.OrdinalIgnoreCase);
        if (byName.Count == 0) return sql;

        var current = sql;
        for (var pass = 0; pass < MaxDepth; pass++)
        {
            var calls = FindCalls(current, byName);
            if (calls.Count == 0) return current;

            var expanded = false;
            var result = current;
            foreach (var call in calls.OrderByDescending(call => call.Offset))
            {
                var function = byName[call.Name];
                if (call.Arguments.Count != function.Parameters.Count)
                    throw new FunctionExpansionException($"Functie {function.Name} verwacht {function.Parameters.Count} argumenten, maar kreeg {call.Arguments.Count}.");

                var body = function.Body;
                for (var i = 0; i < function.Parameters.Count; i++)
                    body = ReplaceIdentifier(body, function.Parameters[i], $"({call.Arguments[i]})");
                result = result.Remove(call.Offset, call.Length).Insert(call.Offset, $"({body})");
                expanded = true;
            }

            if (!expanded) return result;
            current = result;
        }

        throw new FunctionExpansionException($"Functies zijn te diep of recursief (maximaal {MaxDepth} uitbreidingen).");
    }

    private static List<(int Offset, int Length, string Name, List<string> Arguments)> FindCalls(string sql, Dictionary<string, UserFunction> functions)
    {
        var parser = new TSql170Parser(true, SqlEngineType.All);
        using var reader = new StringReader(sql);
        var script = parser.Parse(reader, out var errors);
        if (errors.Count > 0) return [];

        var visitor = new FunctionVisitor(sql, functions);
        script.Accept(visitor);
        return visitor.Calls;
    }

    private static string ReplaceIdentifier(string expression, string identifier, string replacement)
    {
        var parser = new TSql170Parser(true, SqlEngineType.All);
        var wrapped = "SELECT " + expression;
        using var reader = new StringReader(wrapped);
        var script = parser.Parse(reader, out var errors);
        if (errors.Count > 0)
            throw new FunctionExpansionException($"Functiebestanddeel is geen geldige SQL-expressie: {errors[0].Message}");

        var visitor = new ParameterVisitor(identifier);
        script.Accept(visitor);
        var result = expression;
        foreach (var (offset, length) in visitor.Matches.OrderByDescending(match => match.Offset))
            result = result.Remove(offset - "SELECT ".Length, length).Insert(offset - "SELECT ".Length, replacement);
        return result;
    }

    private sealed class ParameterVisitor(string parameter) : TSqlFragmentVisitor
    {
        public List<(int Offset, int Length)> Matches { get; } = [];

        public override void ExplicitVisit(ColumnReferenceExpression node)
        {
            if (node.MultiPartIdentifier?.Identifiers.Count == 1 &&
                node.MultiPartIdentifier.Identifiers[0].Value.Equals(parameter, StringComparison.OrdinalIgnoreCase))
                Matches.Add((node.StartOffset, node.FragmentLength));
            base.ExplicitVisit(node);
        }
    }

    private sealed class FunctionVisitor(string sql, IReadOnlyDictionary<string, UserFunction> functions) : TSqlFragmentVisitor
    {
        public List<(int Offset, int Length, string Name, List<string> Arguments)> Calls { get; } = [];

        public override void ExplicitVisit(FunctionCall node)
        {
            var name = node.FunctionName?.Value ?? "";
            if (functions.ContainsKey(name))
            {
                var arguments = node.Parameters.Select(parameter => sql.Substring(parameter.StartOffset, parameter.FragmentLength)).ToList();
                Calls.Add((node.StartOffset, node.FragmentLength, name, arguments));
            }
            base.ExplicitVisit(node);
        }
    }
}

public sealed class FunctionExpansionException(string message) : Exception(message);
