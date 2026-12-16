using System.Text.RegularExpressions;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace XrmPocket.Api.Query;

internal static class SqlColumnLabels
{
    public static IReadOnlyList<IReadOnlyList<string>> Parse(string sql)
    {
        var parser = new TSql170Parser(true);
        var script = parser.Parse(new StringReader(sql), out var errors);
        if (errors.Count > 0) return [];
        var visitor = new SelectVisitor(sql);
        script.Accept(visitor);
        return visitor.Labels;
    }

    public static string ForColumn(string name, IReadOnlyList<IReadOnlyList<string>> labels, int resultIndex, int columnIndex)
    {
        if (!string.IsNullOrWhiteSpace(name)) return name;
        if (resultIndex >= labels.Count || columnIndex >= labels[resultIndex].Count)
            return $"Expressie {columnIndex + 1}";

        var expression = labels[resultIndex][columnIndex];
        expression = Regex.Replace(expression, "[<>&\"'`\\p{Cc}]", "");
        expression = Regex.Replace(expression, @"\s+", " ").Trim();
        return expression.Length == 0 ? $"Expressie {columnIndex + 1}" : expression[..Math.Min(50, expression.Length)];
    }

    private sealed class SelectVisitor(string sql) : TSqlFragmentVisitor
    {
        public List<IReadOnlyList<string>> Labels { get; } = [];

        public override void ExplicitVisit(SelectStatement node)
        {
            var query = node.QueryExpression;
            while (query is BinaryQueryExpression binary) query = binary.FirstQueryExpression;
            while (query is QueryParenthesisExpression parentheses) query = parentheses.QueryExpression;
            if (query is not QuerySpecification specification) return;

            // A star expands to an unknown number of columns. Do not guess offsets.
            Labels.Add(specification.SelectElements.Any(element => element is SelectStarExpression)
                ? []
                : specification.SelectElements.Select(element => element is SelectScalarExpression scalar
                    ? sql.Substring(scalar.Expression.StartOffset, scalar.Expression.FragmentLength)
                    : "").ToArray());
            // Nested subqueries do not produce separate result grids.
        }
    }
}
