using System.Text.Json;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using Jint;

namespace XrmPocket.Api.Functions;

public sealed record UserFunction(string Name, IReadOnlyList<string> Parameters, string Body, string? Description = null, string Language = "sql");
public sealed record SaveUserFunctionRequest(string? Name, List<string>? Parameters, string? Body, string? Description, string? Language);

public sealed class UserFunctionStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly string _path;
    private readonly object _gate = new();

    public UserFunctionStore()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "xrmpocket");
        Directory.CreateDirectory(folder);
        _path = Path.Combine(folder, "functions.json");
    }

    public IReadOnlyList<UserFunction> List()
    {
        lock (_gate)
        {
            if (!File.Exists(_path)) return [];
            return JsonSerializer.Deserialize<List<UserFunction>>(File.ReadAllText(_path), JsonOptions) ?? [];
        }
    }

    public UserFunction Save(UserFunction function)
    {
        if (!IsIdentifier(function.Name)) throw new ArgumentException("Functienaam is ongeldig.");
        if (function.Parameters.Count == 0 || function.Parameters.Any(parameter => !IsIdentifier(parameter)))
            throw new ArgumentException("Parameternaam is ongeldig.");
        if (function.Parameters.Distinct(StringComparer.OrdinalIgnoreCase).Count() != function.Parameters.Count)
            throw new ArgumentException("Parameternamen moeten uniek zijn.");
        var language = string.IsNullOrWhiteSpace(function.Language) ? "sql" : function.Language.ToLowerInvariant();
        if (language is not ("sql" or "javascript")) throw new ArgumentException("Language moet sql of javascript zijn.");
        if (function.Parameters.Count > 8) throw new ArgumentException("JavaScript-functies ondersteunen maximaal 8 parameters.");
        if (string.IsNullOrWhiteSpace(function.Body)) throw new ArgumentException("Functiebestanddeel is leeg.");
        if (language == "javascript")
        {
            try { new Engine().Execute($"function __xp({string.Join(", ", function.Parameters)}) {{ {function.Body} }}"); }
            catch (Exception ex) { throw new ArgumentException($"JavaScript-functie is ongeldig: {ex.Message}"); }
        }
        else
        {
            var parser = new TSql170Parser(true, SqlEngineType.All);
            using var bodyReader = new StringReader("SELECT " + function.Body);
            parser.Parse(bodyReader, out var errors);
            if (errors.Count > 0) throw new ArgumentException($"Functiebestanddeel is ongeldig: {errors[0].Message}");
        }

        lock (_gate)
        {
            var all = List().Where(item => !item.Name.Equals(function.Name, StringComparison.OrdinalIgnoreCase)).ToList();
            all.Add(function with { Name = function.Name.Trim(), Body = function.Body.Trim(), Language = language });
            all.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            File.WriteAllText(_path, JsonSerializer.Serialize(all, JsonOptions));
            return all.Single(item => item.Name.Equals(function.Name, StringComparison.OrdinalIgnoreCase));
        }
    }

    public bool Delete(string name)
    {
        lock (_gate)
        {
            var all = List();
            var next = all.Where(item => !item.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (next.Count == all.Count) return false;
            File.WriteAllText(_path, JsonSerializer.Serialize(next, JsonOptions));
            return true;
        }
    }

    private static bool IsIdentifier(string value) =>
        !string.IsNullOrWhiteSpace(value) &&
        char.IsLetter(value[0]) &&
        value.All(character => char.IsLetterOrDigit(character) || character == '_');
}
