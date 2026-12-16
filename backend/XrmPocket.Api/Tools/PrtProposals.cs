using System.Reflection.Metadata;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Query;
using XrmPocket.Api.Auth;
using XrmPocket.Api.Connections;

namespace XrmPocket.Api.Tools;

public sealed record PrtAction(
    string? Type, string? StepId, bool? Active, string? Name, string? MessageName, string? EntityName, string? PluginTypeId, int? Stage, int? Mode, int? Rank, string? FilteringAttributes,
    string? PluginAssembly = null, string? PluginTypeName = null, string? UnsecureConfiguration = null, string? SecureConfiguration = null,
    string? SolutionUniqueName = null, string? Version = null, bool? Managed = null, string? DllBase64 = null, string? DllSha256 = null, string? ComponentId = null, int? ComponentType = null, string? FileBase64 = null, string? CurrentValue = null);
public sealed record PrtProposalRequest(string? ConnectionId, string? Title, string? Description, List<PrtAction>? Actions, List<string>? DependsOn = null);
public sealed record PrtDecisionRequest(bool? Approve, bool? ProductionConfirmed, string? Reason, bool? ExtraConfirmed = null, Dictionary<string, string>? EnvVarValues = null);

public sealed record EnvVarValuesRequest(Dictionary<string, string>? Values);

public sealed class PrtProposal
{
    public string Id { get; set; } = "";
    public int Number { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public string? CreatedBy { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string ConnectionId { get; set; } = "";
    public string ConnectionName { get; set; } = "";
    public string ConnectionEnvironment { get; set; } = "";
    public bool Production { get; set; }
    public List<PrtAction> Actions { get; set; } = [];
    public List<string> Plan { get; set; } = [];
    public string Status { get; set; } = "pending";
    public string? DecidedBy { get; set; }
    public DateTimeOffset? DecidedUtc { get; set; }
    public string? DecisionReason { get; set; }
    public List<string> Results { get; set; } = [];
    public string? FailureReason { get; set; }
    public bool PermissionFailure { get; set; }
    public int Attempts { get; set; } = 1;
    public List<string> History { get; set; } = [];
    public List<string> DependsOn { get; set; } = [];
}

public static class PrtProposals
{
    private const string StepEntity = "sdkmessageprocessingstep";
    private const string SecureEntityName = "sdkmessageprocessingstepsecureconfig";
    private const int MaxActions = 50;
    private const string Hidden = "(verborgen)";
    private static IDataProtector? protector;

    public static string Directory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "xrmpocket", "prt-proposals");

    private static IDataProtector Protector => protector ??= DataProtectionProvider
        .Create(new DirectoryInfo(Path.Combine(Directory, "..", "protection-keys")))
        .CreateProtector("XrmPocket.Prt.SecureConfiguration.v1");

    public static void MapPrtProposals(this WebApplication app)
    {
        app.MapPost("/api/prt/proposals", (PrtProposalRequest request, HttpContext context, ConnectionStore store, ConnectionFactory factory) =>
        {
            var profile = ResolveProfile(store, request.ConnectionId);
            if (profile is null) return Results.NotFound(new { error = "Verbinding niet gevonden." });
            if (profile.IsMock) return Results.BadRequest(new { error = "Voorstellen werken alleen op een Dataverse-verbinding." });
            if (string.IsNullOrWhiteSpace(request.Title)) return Results.BadRequest(new { error = "Geef een titel voor het voorstel." });
            var actions = request.Actions ?? [];
            if (actions.Count == 0 || actions.Count > MaxActions)
                return Results.BadRequest(new { error = $"Een voorstel heeft 1 tot {MaxActions} acties nodig." });

            try
            {
                var client = factory.GetClient(profile);
                var importedEnvVars = actions.Where(a => a.Type == "solution-import" && !string.IsNullOrEmpty(a.FileBase64))
                    .SelectMany(a => EnvVarNamesInSolution(a.FileBase64!))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var plan = new List<string>();
                for (var index = 0; index < actions.Count; index++)
                {
                    try
                    {
                        plan.Add($"{index + 1}. {DescribeAndValidate(client, actions[index], importedEnvVars)}");
                    }
                    catch (ArgumentException ex)
                    {
                        return Results.BadRequest(new { error = $"Actie {index + 1}: {ex.Message}" });
                    }
                }

                foreach (var name in MissingEnvVars(client, actions).ToList())
                {
                    actions.Add(new PrtAction("envvar-set", null, null, name, null, null, null, null, null, null, null));
                    plan.Add($"{plan.Count + 1}. Omgevingsvariabele \"{name}\" instellen (nieuw in de import; waarde invullen bij goedkeuring)");
                }

                actions = actions.Select(a => a.Type == "envvar-set" ? a with { CurrentValue = CurrentEnvVar(client, a.Name) } : a).ToList();
                var dependsOn = (request.DependsOn ?? []).Select(d => d.Trim()).Where(d => d.Length > 0).Distinct().ToList();
                foreach (var dependencyId in dependsOn)
                {
                    var dependency = Load(dependencyId);
                    if (dependency is null) return Results.BadRequest(new { error = $"Afhankelijk voorstel '{dependencyId}' bestaat niet." });
                    plan.Add($"Vereist: voorstel #{dependency.Number} moet eerst uitgevoerd zijn (nu: {dependency.Status})");
                }
                var proposal = new PrtProposal
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Number = NextNumber(),
                    CreatedUtc = DateTimeOffset.UtcNow,
                    CreatedBy = AccessGate.CurrentUsername(context),
                    Title = request.Title.Trim(),
                    Description = request.Description?.Trim() ?? "",
                    ConnectionId = profile.Id,
                    ConnectionName = profile.Name,
                    ConnectionEnvironment = profile.Environment,
                    Production = IsProduction(profile),
                    Actions = ProtectSecrets(WithHashes(actions)),
                    Plan = plan,
                    DependsOn = dependsOn,
                };
                Save(proposal);
                return Results.Ok(Public(proposal));
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.GetBaseException().Message });
            }
        });

        app.MapGet("/api/prt/proposals", () =>
            Results.Ok(new { proposals = List().OrderByDescending(p => p.CreatedUtc).Select(Public).ToList(), missing = MissingIds() }));

        app.MapPost("/api/prt/proposals/{id}/retry", (string id, HttpContext context) =>
        {
            using var ticket = EnterDecision(id);
            if (ticket is null) return Results.Conflict(new { error = "Dit voorstel wordt al verwerkt." });
            var proposal = Load(id);
            if (proposal is null) return Results.NotFound(new { error = "Voorstel niet gevonden." });
            if (proposal.Status != "failed")
                return Results.BadRequest(new { error = "Alleen mislukte voorstellen kunnen opnieuw worden geprobeerd." });
            if (!proposal.PermissionFailure)
                return Results.BadRequest(new { error = "Opnieuw proberen kan alleen als de fout door ontbrekende rechten kwam. Corrigeer eerst de oorzaak en dien een nieuw voorstel in." });
            if (proposal.Results.Any(r => r.Contains(": ok")))
                return Results.BadRequest(new { error = "Er is al een actie uitgevoerd. Opnieuw proberen zou die dubbel uitvoeren. Dien een nieuw voorstel in." });

            var user = AccessGate.CurrentUsername(context);
            proposal.History.Add($"poging {proposal.Attempts} mislukt op {DateTimeOffset.UtcNow:O}: {proposal.FailureReason}");
            proposal.Attempts++;
            proposal.Results.Clear();
            proposal.FailureReason = null;
            proposal.PermissionFailure = false;
            proposal.Status = "pending";
            proposal.DecidedBy = null;
            proposal.DecidedUtc = null;
            Save(proposal);
            Audit(user, proposal, "opnieuw in wachtrij", $"poging {proposal.Attempts}");
            return Results.Ok(Public(proposal));
        });

        app.MapPost("/api/prt/proposals/{id}/envvars", (string id, EnvVarValuesRequest request) =>
        {
            var proposal = Load(id);
            if (proposal is null) return Results.NotFound(new { error = "Voorstel niet gevonden." });
            if (proposal.Status != "pending") return Results.BadRequest(new { error = "Alleen wachtende voorstellen kunnen worden aangepast." });
            var values = request.Values ?? new Dictionary<string, string>();
            foreach (var action in proposal.Actions.Where(a => a.Type == "envvar-set" && values.ContainsKey(a.Name ?? "")))
            {
                var value = values[action.Name ?? ""];
                if (string.IsNullOrWhiteSpace(value)) continue;
                var index = proposal.Actions.IndexOf(action);
                proposal.Actions[index] = action with { SecureConfiguration = Protector.Protect(value) };
            }
            Save(proposal);
            return Results.Ok(Public(proposal));
        });

        app.MapPost("/api/prt/proposals/{id}/decision", (string id, PrtDecisionRequest decision, HttpContext context, ConnectionStore store, ConnectionFactory factory) =>
        {
            using var ticket = EnterDecision(id);
            if (ticket is null) return Results.Conflict(new { error = "Dit voorstel wordt al verwerkt. Wacht tot de vorige beslissing klaar is." });
            var proposal = Load(id);
            if (proposal is null) return Results.NotFound(new { error = "Voorstel niet gevonden." });
            if (proposal.Status != "pending") return Results.BadRequest(new { error = $"Dit voorstel is al {proposal.Status}." });
            var user = AccessGate.CurrentUsername(context);

            if (decision.Approve is not true)
            {
                proposal.Status = "rejected";
                proposal.DecidedBy = user;
                proposal.DecidedUtc = DateTimeOffset.UtcNow;
                proposal.DecisionReason = decision.Reason?.Trim();
                Save(proposal);
                Audit(user, proposal, "afgewezen", null);
                return Results.Ok(Public(proposal));
            }

            foreach (var dependencyId in proposal.DependsOn)
            {
                var dependency = Load(dependencyId);
                if (dependency is null)
                    return Results.BadRequest(new { error = $"Afhankelijk voorstel '{dependencyId}' bestaat niet. Goedkeuren kan niet." });
                if (dependency.Status != "executed")
                    return Results.BadRequest(new { error = $"Dit voorstel wacht op voorstel #{dependency.Number} ('{dependency.Title}'). Dat staat nu op '{dependency.Status}'. Keur dit pas goed als dat voorstel uitgevoerd is." });
            }

            if (proposal.Production && decision.ProductionConfirmed != true)
                return Results.BadRequest(new { error = "Dit voorstel gaat over PRODUCTIE. Bevestig dat expliciet." });
            if (proposal.Actions.Any(a => a.Type is "solution-import" or "envvar-set") && decision.ExtraConfirmed != true)
                return Results.BadRequest(new { error = "Dit voorstel importeert of past omgevingsvariabelen aan en schrijft dus in de omgeving. Bevestig dat expliciet." });

            var profile = ResolveProfile(store, proposal.ConnectionId);
            if (profile is null) return Results.NotFound(new { error = "Verbinding niet gevonden." });

            var overrides = decision.EnvVarValues ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var effective = new List<PrtAction>();
            foreach (var action in proposal.Actions)
            {
                if (action.Type != "envvar-set") { effective.Add(Reveal(action)); continue; }
                var value = overrides.TryGetValue(action.Name ?? "", out var given) && !string.IsNullOrWhiteSpace(given)
                    ? given
                    : (string.IsNullOrEmpty(action.SecureConfiguration) ? null : Protector.Unprotect(action.SecureConfiguration));
                if (string.IsNullOrWhiteSpace(value))
                    return Results.BadRequest(new { error = $"Vul een waarde in voor omgevingsvariabele '{action.Name}'." });
                effective.Add(action with { SecureConfiguration = value });
            }

            proposal.DecidedBy = user;
            proposal.DecidedUtc = DateTimeOffset.UtcNow;
            proposal.DecisionReason = decision.Reason?.Trim();
            try
            {
                var client = factory.GetClient(profile);
                for (var index = 0; index < effective.Count; index++)
                {
                    try
                    {
                        var outcome = Apply(client, effective[index]);
                        proposal.Results.Add($"{index + 1}. ok: {outcome}");
                        Audit(user, proposal, "uitgevoerd", $"{index + 1}. {outcome}");
                    }
                    catch (Exception ex)
                    {
                        var message = ex.GetBaseException().Message;
                        proposal.Results.Add($"{index + 1}. FOUT: {message}");
                        proposal.FailureReason = message;
                        proposal.PermissionFailure = IsPermissionError(message);
                        proposal.Status = "failed";
                        Audit(user, proposal, "mislukt", $"{index + 1}. {message}");
                        Save(proposal);
                        return Results.Json(Public(proposal), statusCode: StatusCodes.Status500InternalServerError);
                    }
                }
                proposal.Status = "executed";
                Save(proposal);
                return Results.Ok(Public(proposal));
            }
            catch (Exception ex)
            {
                proposal.Status = "failed";
                proposal.Results.Add("FOUT: " + ex.GetBaseException().Message);
                Save(proposal);
                return Results.BadRequest(new { error = ex.GetBaseException().Message });
            }
        });
    }

    private static readonly HashSet<string> InFlight = new();

    /// <summary>Slot per voorstel: een tweede beslissing terwijl de eerste loopt, krijgt null (409).</summary>
    private static InFlightTicket? EnterDecision(string id)
    {
        lock (InFlight)
        {
            return InFlight.Add(id) ? new InFlightTicket(id) : null;
        }
    }

    internal sealed class InFlightTicket(string id) : IDisposable
    {
        public void Dispose()
        {
            lock (InFlight) InFlight.Remove(id);
        }
    }

    private static (string UniqueName, string Version, bool Managed) ReadSolutionManifest(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64)) throw new ArgumentException("Voeg het solution-bestand (zip, base64) toe.");
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            throw new ArgumentException("Het solution-bestand is geen geldige base64-tekst.");
        }
        using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(bytes), System.IO.Compression.ZipArchiveMode.Read);
        var entry = archive.GetEntry("solution.xml") ?? throw new ArgumentException("De zip bevat geen solution.xml. Dit is geen solution-export.");
        using var stream = entry.Open();
        var manifest = System.Xml.Linq.XDocument.Load(stream).Root?.Element("SolutionManifest")
            ?? throw new ArgumentException("solution.xml heeft geen SolutionManifest.");
        var uniqueName = manifest.Element("UniqueName")?.Value ?? throw new ArgumentException("UniqueName ontbreekt.");
        var version = manifest.Element("Version")?.Value ?? "onbekend";
        var managed = manifest.Element("Managed")?.Value == "1";
        return (uniqueName, version, managed);
    }

    private static IEnumerable<string> MissingEnvVars(ServiceClient client, List<PrtAction> actions)
    {
        var already = actions.Where(a => a.Type == "envvar-set").Select(a => a.Name ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var import in actions.Where(a => a.Type == "solution-import" && !string.IsNullOrEmpty(a.FileBase64)))
        {
            foreach (var name in EnvVarNamesInSolution(import.FileBase64!))
            {
                if (already.Contains(name)) continue;
                if (!HasValueInTarget(client, name)) yield return name;
            }
        }
    }

    private static IEnumerable<string> EnvVarNamesInSolution(string base64)
    {
        byte[] bytes;
        try { bytes = Convert.FromBase64String(base64); }
        catch (FormatException) { yield break; }
        using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(bytes), System.IO.Compression.ZipArchiveMode.Read);
        foreach (var entry in archive.Entries.Where(e => e.FullName.StartsWith("environmentvariabledefinitions/", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith("environmentvariabledefinition.xml", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            using var stream = entry.Open();
            var entryRoot = System.Xml.Linq.XDocument.Load(stream).Root;
            var schema = entryRoot?.Attribute("schemaname")?.Value ?? entryRoot?.Descendants().FirstOrDefault(d => d.Name.LocalName.Equals("SchemaName", StringComparison.OrdinalIgnoreCase))?.Value;
            if (!string.IsNullOrWhiteSpace(schema)) yield return schema;
        }
        var customizations = archive.GetEntry("customizations.xml");
        if (customizations is null) yield break;
        using var customStream = customizations.Open();
        var root = System.Xml.Linq.XDocument.Load(customStream).Root;
        var definitions = root?.Element("EnvironmentVariableDefinitions")?.Elements("EnvironmentVariableDefinition") ?? [];
        foreach (var definition in definitions)
        {
            var schema = definition.Element("SchemaName")?.Value;
            if (!string.IsNullOrWhiteSpace(schema)) yield return schema;
        }
    }

    private static string? CurrentEnvVar(ServiceClient client, string? schemaName)
    {
        if (string.IsNullOrWhiteSpace(schemaName)) return null;
        var definition = client.RetrieveMultiple(new QueryExpression("environmentvariabledefinition")
        {
            ColumnSet = new ColumnSet(false),
            Criteria = new FilterExpression { Conditions = { new ConditionExpression("schemaname", ConditionOperator.Equal, schemaName) } },
            TopCount = 2,
        }).Entities.FirstOrDefault();
        if (definition is null) return null;
        var value = client.RetrieveMultiple(new QueryExpression("environmentvariablevalue")
        {
            ColumnSet = new ColumnSet("value"),
            Criteria = new FilterExpression { Conditions = { new ConditionExpression("environmentvariabledefinitionid", ConditionOperator.Equal, definition.Id) } },
            TopCount = 2,
        }).Entities.FirstOrDefault()?.GetAttributeValue<string>("value");
        if (string.IsNullOrEmpty(value)) return "";
        var secret = schemaName.Contains("key", StringComparison.OrdinalIgnoreCase) || schemaName.Contains("secret", StringComparison.OrdinalIgnoreCase) || schemaName.Contains("password", StringComparison.OrdinalIgnoreCase);
        return secret ? "(aanwezig, verborgen)" : value;
    }

    private static bool HasValueInTarget(ServiceClient client, string schemaName)
    {
        var current = CurrentEnvVar(client, schemaName);
        return !string.IsNullOrEmpty(current);
    }

    private static bool HasValueInTargetOld(ServiceClient client, string schemaName)
    {
        var definition = client.RetrieveMultiple(new QueryExpression("environmentvariabledefinition")
        {
            ColumnSet = new ColumnSet(false),
            Criteria = new FilterExpression { Conditions = { new ConditionExpression("schemaname", ConditionOperator.Equal, schemaName) } },
            TopCount = 2,
        }).Entities.FirstOrDefault();
        if (definition is null) return false;
        var values = client.RetrieveMultiple(new QueryExpression("environmentvariablevalue")
        {
            ColumnSet = new ColumnSet("value"),
            Criteria = new FilterExpression { Conditions = { new ConditionExpression("environmentvariabledefinitionid", ConditionOperator.Equal, definition.Id) } },
            TopCount = 2,
        }).Entities;
        return values.Any(v => !string.IsNullOrEmpty(v.GetAttributeValue<string>("value")));
    }

    private static bool IsPermissionError(string message)
    {
        var text = message.ToLowerInvariant();
        return text.Contains("privilege") && (text.Contains("missing") || text.Contains("does not have") || text.Contains("not have"));
    }

    private static string DescribeAndValidate(ServiceClient client, PrtAction action, IReadOnlySet<string>? importedEnvVars = null)
    {
        switch (action.Type)
        {
            case "state":
            {
                if (!Guid.TryParse(action.StepId, out var stateId)) throw new ArgumentException("Ongeldige stap-ID.");
                if (action.Active is null) throw new ArgumentException("Geef aan of de stap actief moet worden.");
                var step = client.Retrieve(StepEntity, stateId, new ColumnSet("name"));
                return $"Stap \"{step.GetAttributeValue<string>("name")}\" {(action.Active.Value ? "activeren" : "deactiveren")} ({stateId})";
            }
            case "delete":
            {
                if (!Guid.TryParse(action.StepId, out var deleteId)) throw new ArgumentException("Ongeldige stap-ID.");
                var step = client.Retrieve(StepEntity, deleteId, new ColumnSet("name"));
                return $"Stap \"{step.GetAttributeValue<string>("name")}\" verwijderen ({deleteId})";
            }
            case "create":
                return "Aanmaken: " + PrtEndpoints.BuildCreatePlan(client, ToCreateRequest(action)).Summary;
            case "solution-add-assembly":
            {
                var assemblyId = FindSingle(client, "pluginassembly", "name", action.PluginAssembly, "Assembly");
                var solution = FindSolution(client, action.SolutionUniqueName, "uniquename");
                return $"Assembly \"{action.PluginAssembly}\" toevoegen aan solution \"{solution.GetAttributeValue<string>("uniquename")}\" (component {assemblyId})";
            }
            case "solution-version":
            {
                var solution = FindSolution(client, action.SolutionUniqueName, "uniquename", "version");
                if (!System.Version.TryParse(action.Version, out var wanted))
                    throw new ArgumentException("Versie moet het formaat 1.2.3.4 hebben.");
                var current = solution.GetAttributeValue<string>("version");
                if (System.Version.TryParse(current, out var currentVersion) && wanted <= currentVersion)
                    throw new ArgumentException($"Nieuwe versie {wanted} moet hoger zijn dan de huidige versie {current}.");
                return $"Solution \"{solution.GetAttributeValue<string>("uniquename")}\" versie {current} → {wanted}";
            }
            case "solution-export":
            {
                var solution = FindSolution(client, action.SolutionUniqueName, "uniquename", "version");
                return $"Solution \"{solution.GetAttributeValue<string>("uniquename")}\" ({solution.GetAttributeValue<string>("version")}) exporteren als {(action.Managed == true ? "managed" : "unmanaged")}";
            }
            case "assembly-update":
            {
                var (assemblyId, dllName, dllVersion, bytes) = CheckAssemblyUpdate(client, action);
                return $"Bijwerken: assembly \"{dllName}\" naar versie {dllVersion} (SHA256 {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))}, {bytes.Length} bytes). Schrijft de DLL naar de omgeving.";
            }
            case "solution-remove-component":
            {
                var solution = FindSolution(client, action.SolutionUniqueName, "uniquename");
                if (!Guid.TryParse(action.ComponentId, out var componentId) || action.ComponentType is null)
                    throw new ArgumentException("Geef het component-ID en het componenttype.");
                return $"Component {action.ComponentType} ({componentId}) verwijderen uit solution \"{solution.GetAttributeValue<string>("uniquename")}\" (alleen uit de solution, niet uit de omgeving)";
            }
            case "solution-import":
            {
                var manifest = ReadSolutionManifest(action.FileBase64);
                if (!manifest.Managed) throw new ArgumentException("Het bestand is geen managed solution. Importeer alleen de managed-export.");
                if (!string.Equals(manifest.UniqueName, action.SolutionUniqueName, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException($"De zip bevat solution '{manifest.UniqueName}', niet '{action.SolutionUniqueName}'.");
                var installed = client.RetrieveMultiple(new QueryExpression("solution")
                {
                    ColumnSet = new ColumnSet("version"),
                    Criteria = new FilterExpression { Conditions = { new ConditionExpression("uniquename", ConditionOperator.Equal, manifest.UniqueName) } },
                    TopCount = 2,
                }).Entities.FirstOrDefault()?.GetAttributeValue<string>("version");
                return $"Solution \"{manifest.UniqueName}\" importeren als managed: versie {manifest.Version} (in omgeving nu: {installed ?? "niet geïnstalleerd"}). Schrijft in de omgeving.";
            }
            case "step-configure":
            {
                FindSingle(client, "sdkmessageprocessingstep", "name", action.Name, "Stap");
                if (string.IsNullOrWhiteSpace(action.UnsecureConfiguration) || !action.UnsecureConfiguration.StartsWith("/"))
                    throw new ArgumentException("Geef het pad van de unsecure configuratie, bijvoorbeeld /dynamics365-customer-engagement/event/project/created.");
                if (string.IsNullOrWhiteSpace(action.SecureConfiguration))
                    throw new ArgumentException("Geef de naam van de omgevingsvariabele voor de secure configuratie.");
                return $"Stap \"{action.Name}\" configureren: unsecure configuratie {action.UnsecureConfiguration}, secure configuratie verwijst naar omgevingsvariabele \"{action.SecureConfiguration}\". Schrijft in de omgeving.";
            }
            case "envvar-set":
            {
                if (importedEnvVars?.Contains(action.Name ?? "") == true)
                    return $"Omgevingsvariabele \"{action.Name}\" instellen (definitie komt uit de import, waarde verborgen)";
                FindSingle(client, "environmentvariabledefinition", "schemaname", action.Name, "Omgevingsvariabele");
                return $"Omgevingsvariabele \"{action.Name}\" instellen (waarde verborgen). Schrijft in de omgeving.";
            }
            default:
                throw new ArgumentException("Onbekend actietype. Gebruik state, delete, create, solution-add-assembly, solution-version, solution-export, assembly-update, solution-remove-component, solution-import of envvar-set.");
        }
    }

    private static string Apply(ServiceClient client, PrtAction action)
    {
        switch (action.Type)
        {
            case "state":
            {
                var stepId = Guid.Parse(action.StepId!);
                var active = action.Active!.Value;
                var step = client.Retrieve(StepEntity, stepId, new ColumnSet("statecode", "name"));
                var current = step.GetAttributeValue<OptionSetValue>("statecode")?.Value ?? 0;
                if (current == (active ? 0 : 1)) return $"ongewijzigd (stap staat al {(active ? "actief" : "inactief")})";
                client.Execute(new SetStateRequest
                {
                    EntityMoniker = new EntityReference(StepEntity, stepId),
                    State = new OptionSetValue(active ? 0 : 1),
                    Status = new OptionSetValue(active ? 1 : 2),
                });
                return $"stap \"{step.GetAttributeValue<string>("name")}\" {(active ? "geactiveerd" : "gedeactiveerd")}";
            }
            case "delete":
            {
                var stepId = Guid.Parse(action.StepId!);
                var step = client.Retrieve(StepEntity, stepId, new ColumnSet("name"));
                client.Delete(StepEntity, stepId);
                return $"stap \"{step.GetAttributeValue<string>("name")}\" verwijderd";
            }
            case "create":
            {
                var request = ToCreateRequest(action);
                var plan = PrtEndpoints.BuildCreatePlan(client, request);
                var id = PrtEndpoints.CreateStep(client, request, plan);
                return $"stap \"{request.Name!.Trim()}\" aangemaakt ({id})";
            }
            case "solution-add-assembly":
            {
                var assemblyId = FindSingle(client, "pluginassembly", "name", action.PluginAssembly, "Assembly");
                var solution = FindSolution(client, action.SolutionUniqueName, "uniquename");
                var name = solution.GetAttributeValue<string>("uniquename");
                client.Execute(new AddSolutionComponentRequest
                {
                    ComponentId = assemblyId,
                    ComponentType = 91,
                    SolutionUniqueName = name,
                    AddRequiredComponents = false,
                });
                return $"assembly \"{action.PluginAssembly}\" toegevoegd aan solution \"{name}\"";
            }
            case "solution-version":
            {
                var solution = FindSolution(client, action.SolutionUniqueName, "uniquename", "version");
                if (!System.Version.TryParse(action.Version, out var wanted))
                    throw new ArgumentException("Versie moet het formaat 1.2.3.4 hebben.");
                var current = solution.GetAttributeValue<string>("version");
                if (System.Version.TryParse(current, out var currentVersion) && wanted <= currentVersion)
                    throw new ArgumentException($"Nieuwe versie {wanted} moet hoger zijn dan de huidige versie {current}.");
                client.Update(new Entity("solution", solution.Id) { ["version"] = wanted.ToString() });
                return $"solution \"{solution.GetAttributeValue<string>("uniquename")}\" van {current} naar {wanted}";
            }
            case "solution-export":
            {
                var solution = FindSolution(client, action.SolutionUniqueName, "uniquename", "version");
                var name = solution.GetAttributeValue<string>("uniquename");
                var managed = action.Managed == true;
                var response = (ExportSolutionResponse)client.Execute(new ExportSolutionRequest { SolutionName = name, Managed = managed });
                System.IO.Directory.CreateDirectory(ExportsDirectory);
                var fileName = $"{name}_{solution.GetAttributeValue<string>("version")}_{(managed ? "managed" : "unmanaged")}_{DateTime.Now:yyyyMMdd-HHmm}.zip";
                var path = Path.Combine(ExportsDirectory, fileName);
                File.WriteAllBytes(path, response.ExportSolutionFile);
                return $"solution geëxporteerd naar {path}";
            }
            case "assembly-update":
            {
                var (assemblyId, dllName, dllVersion, bytes) = CheckAssemblyUpdate(client, action);
                var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
                client.Update(new Entity("pluginassembly", assemblyId) { ["content"] = action.DllBase64 });
                var after = client.Retrieve("pluginassembly", assemblyId, new ColumnSet("version"));
                var nowVersion = after.GetAttributeValue<string>("version");
                if (nowVersion != dllVersion.ToString())
                    throw new ArgumentException($"Na de update staat de assembly op {nowVersion} in plaats van {dllVersion}.");
                return $"assembly \"{dllName}\" bijgewerkt naar {nowVersion} (SHA256 {sha})";
            }
            case "solution-remove-component":
            {
                var solution = FindSolution(client, action.SolutionUniqueName, "uniquename");
                if (!Guid.TryParse(action.ComponentId, out var componentId) || action.ComponentType is null)
                    throw new ArgumentException("Geef het component-ID en het componenttype.");
                var name = solution.GetAttributeValue<string>("uniquename");
                client.Execute(new RemoveSolutionComponentRequest
                {
                    ComponentId = componentId,
                    ComponentType = action.ComponentType.Value,
                    SolutionUniqueName = name,
                });
                return $"component {componentId} verwijderd uit solution \"{name}\"";
            }
            case "solution-import":
            {
                var manifest = ReadSolutionManifest(action.FileBase64);
                if (!manifest.Managed) throw new ArgumentException("Het bestand is geen managed solution.");
                if (!string.Equals(manifest.UniqueName, action.SolutionUniqueName, StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException($"De zip bevat solution '{manifest.UniqueName}', niet '{action.SolutionUniqueName}'.");
                var bytes = Convert.FromBase64String(action.FileBase64!);
                var response = (ImportSolutionResponse)client.Execute(new ImportSolutionRequest
                {
                    CustomizationFile = bytes,
                    OverwriteUnmanagedCustomizations = false,
                    PublishWorkflows = true,
                    ConvertToManaged = false,
                });
                return $"solution \"{manifest.UniqueName}\" {manifest.Version} geïmporteerd";
            }
            case "step-configure":
            {
                var stepId = FindSingle(client, "sdkmessageprocessingstep", "name", action.Name, "Stap");
                var step = client.Retrieve("sdkmessageprocessingstep", stepId, new ColumnSet("sdkmessageprocessingstepsecureconfigid"));
                var secureRef = step.GetAttributeValue<EntityReference>("sdkmessageprocessingstepsecureconfigid");
                if (secureRef is null)
                {
                    var secureId = client.Create(new Entity(SecureEntityName) { ["secureconfig"] = action.SecureConfiguration });
                    client.Update(new Entity("sdkmessageprocessingstep", stepId)
                    {
                        ["configuration"] = action.UnsecureConfiguration,
                        ["sdkmessageprocessingstepsecureconfigid"] = new EntityReference(SecureEntityName, secureId),
                    });
                }
                else
                {
                    client.Update(new Entity(SecureEntityName, secureRef.Id) { ["secureconfig"] = action.SecureConfiguration });
                    client.Update(new Entity("sdkmessageprocessingstep", stepId) { ["configuration"] = action.UnsecureConfiguration });
                }
                var after = client.Retrieve("sdkmessageprocessingstep", stepId, new ColumnSet("name", "configuration", "sdkmessageprocessingstepsecureconfigid"));
                var linked = after.GetAttributeValue<EntityReference>("sdkmessageprocessingstepsecureconfigid") is not null;
                return $"stap \"{after.GetAttributeValue<string>("name")}\": unsecure={after.GetAttributeValue<string>("configuration")}, secure gekoppeld={linked}, secure verwijst naar omgevingsvariabele \"{action.SecureConfiguration}\"";
            }
            case "envvar-set":
            {
                var definitionId = FindSingle(client, "environmentvariabledefinition", "schemaname", action.Name, "Omgevingsvariabele");
                var existing = client.RetrieveMultiple(new QueryExpression("environmentvariablevalue")
                {
                    ColumnSet = new ColumnSet(false),
                    Criteria = new FilterExpression { Conditions = { new ConditionExpression("environmentvariabledefinitionid", ConditionOperator.Equal, definitionId) } },
                    TopCount = 2,
                }).Entities;
                if (existing.Count > 1) throw new ArgumentException($"Meerdere waarden voor '{action.Name}' gevonden; dat is niet eenduidig.");
                if (existing.Count == 1)
                    client.Update(new Entity("environmentvariablevalue", existing[0].Id) { ["value"] = action.SecureConfiguration });
                else
                    client.Create(new Entity("environmentvariablevalue")
                    {
                        ["environmentvariabledefinitionid"] = new EntityReference("environmentvariabledefinition", definitionId),
                        ["value"] = action.SecureConfiguration,
                    });
                return $"omgevingsvariabele \"{action.Name}\" ingesteld (waarde verborgen)";
            }
            default:
                throw new ArgumentException("Onbekend actietype.");
        }
    }

    /// <summary>Controleert een assembly-update: DLL-identiteit, naam en versie tegen de assembly in de omgeving.</summary>
    private static (Guid AssemblyId, string Name, Version Version, byte[] Bytes) CheckAssemblyUpdate(ServiceClient client, PrtAction action)
    {
        if (string.IsNullOrWhiteSpace(action.DllBase64)) throw new ArgumentException("Voeg de DLL toe (base64).");
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(action.DllBase64);
        }
        catch (FormatException)
        {
            throw new ArgumentException("De DLL is geen geldige base64-tekst.");
        }
        if (bytes.Length > 20 * 1024 * 1024) throw new ArgumentException("De DLL is groter dan 20 MB.");

        var (dllName, dllVersion, dllToken) = ReadAssemblyIdentity(bytes);
        var assemblyId = FindSingle(client, "pluginassembly", "name", action.PluginAssembly, "Assembly");
        var assembly = client.Retrieve("pluginassembly", assemblyId, new ColumnSet("name", "version", "content", "publickeytoken"));
        var assemblyName = assembly.GetAttributeValue<string>("name");
        if (!string.Equals(dllName, assemblyName, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"De DLL heet '{dllName}', maar de assembly in de omgeving heet '{assemblyName}'.");
        var current = assembly.GetAttributeValue<string>("version");
        if (!System.Version.TryParse(current, out var currentVersion))
            throw new ArgumentException($"De versie van de assembly in de omgeving ({current}) kan niet gelezen worden.");
        if (dllVersion < currentVersion)
            throw new ArgumentException($"De DLL in dit voorstel ({dllVersion}) is lager dan de versie in de omgeving ({currentVersion}). Dat wordt niet geaccepteerd.");
        if (dllVersion.Major != currentVersion.Major || dllVersion.Minor != currentVersion.Minor)
            throw new ArgumentException($"Dataverse accepteert alleen een in-place update bij een wijziging van build of revisie. Omgeving {currentVersion}, DLL {dllVersion}. Een major- of minor-wijziging is een nieuwe assembly.");
        var environmentToken = assembly.GetAttributeValue<string>("publickeytoken");
        if (!string.IsNullOrEmpty(environmentToken) && !string.Equals(environmentToken, dllToken, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"De publieke sleutel van de DLL ({dllToken}) wijkt af van de omgeving ({environmentToken}). Gebruik dezelfde sleutel.");
        var environmentBytes = Convert.FromBase64String(assembly.GetAttributeValue<string>("content") ?? "");
        if (dllVersion == currentVersion && !environmentBytes.AsSpan().SequenceEqual(bytes))
            throw new ArgumentException("De DLL heeft dezelfde versie als de omgeving, maar een andere inhoud. Verhoog de versie van de DLL.");
        return (assemblyId, dllName, dllVersion, bytes);
    }

    private static (string Name, Version Version, string PublicKeyToken) ReadAssemblyIdentity(byte[] bytes)
    {
        try
        {
            using var pe = new System.Reflection.PortableExecutable.PEReader(new MemoryStream(bytes));
            var reader = pe.GetMetadataReader();
            var definition = reader.GetAssemblyDefinition();
            var publicKey = reader.GetBlobBytes(definition.PublicKey);
            var token = publicKey.Length == 0 ? "" : Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(publicKey)[^8..].Reverse().ToArray());
            return (reader.GetString(definition.Name), definition.Version, token);
        }
        catch (BadImageFormatException)
        {
            throw new ArgumentException("Het bestand is geen geldige .NET-assembly (DLL).");
        }
    }

    private static List<PrtAction> WithHashes(IEnumerable<PrtAction> actions) =>
        actions.Select(a => string.IsNullOrEmpty(a.DllBase64)
            ? a
            : a with { DllSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Convert.FromBase64String(a.DllBase64))) }).ToList();

    private static Guid FindSingle(ServiceClient client, string entity, string attribute, string? value, string label)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException($"Geef een {label.ToLowerInvariant()}.");
        var found = client.RetrieveMultiple(new QueryExpression(entity)
        {
            ColumnSet = new ColumnSet(false),
            Criteria = new FilterExpression { Conditions = { new ConditionExpression(attribute, ConditionOperator.Equal, value.Trim()) } },
            TopCount = 2,
        }).Entities;
        if (found.Count != 1) throw new ArgumentException($"{label} '{value}' is niet gevonden of niet uniek in deze omgeving.");
        return found[0].Id;
    }

    private static Entity FindSolution(ServiceClient client, string? uniqueName, params string[] columns)
    {
        if (string.IsNullOrWhiteSpace(uniqueName)) throw new ArgumentException("Geef een solution-naam (unieke naam).");
        var found = client.RetrieveMultiple(new QueryExpression("solution")
        {
            ColumnSet = new ColumnSet(columns),
            Criteria = new FilterExpression { Conditions = { new ConditionExpression("uniquename", ConditionOperator.Equal, uniqueName.Trim()) } },
            TopCount = 2,
        }).Entities;
        if (found.Count != 1) throw new ArgumentException($"Solution '{uniqueName}' is niet gevonden of niet uniek.");
        return found[0];
    }

    private static string ExportsDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "xrmpocket", "exports");

    private static PrtCreateRequest ToCreateRequest(PrtAction action) => new(
        null, action.Name, action.MessageName, action.EntityName, action.PluginTypeId, action.Stage, action.Mode, action.Rank,
        true, false, false, action.FilteringAttributes,
        action.PluginAssembly, action.PluginTypeName, action.UnsecureConfiguration, action.SecureConfiguration);

    private static List<PrtAction> ProtectSecrets(IEnumerable<PrtAction> actions) =>
        actions.Select(a => string.IsNullOrEmpty(a.SecureConfiguration) ? a : a with { SecureConfiguration = Protector.Protect(a.SecureConfiguration) }).ToList();

    private static PrtAction Reveal(PrtAction action) =>
        string.IsNullOrEmpty(action.SecureConfiguration) ? action : action with { SecureConfiguration = Protector.Unprotect(action.SecureConfiguration) };

    private static PrtProposal Public(PrtProposal proposal)
    {
        var copy = JsonSerializer.Deserialize<PrtProposal>(JsonSerializer.Serialize(proposal))!;
        copy.Actions = copy.Actions.Select(a => a with
        {
            SecureConfiguration = string.IsNullOrEmpty(a.SecureConfiguration) ? a.SecureConfiguration : Hidden,
            DllBase64 = string.IsNullOrEmpty(a.DllBase64) ? a.DllBase64 : $"(verborgen, {Convert.FromBase64String(a.DllBase64).Length} bytes)",
        }).ToList();
        return copy;
    }

    private static ConnectionProfile? ResolveProfile(ConnectionStore store, string? connectionId) =>
        string.IsNullOrWhiteSpace(connectionId) ? store.GetDefault() : store.Get(connectionId.Trim());

    private static bool IsProduction(ConnectionProfile profile) =>
        profile.Environment.Contains("prod", StringComparison.OrdinalIgnoreCase) ||
        profile.Name.Contains("PRD", StringComparison.OrdinalIgnoreCase);

    private static void Save(PrtProposal proposal)
    {
        System.IO.Directory.CreateDirectory(Directory);
        var path = Path.Combine(Directory, proposal.Id + ".json");
        var isNew = !File.Exists(path);
        File.WriteAllText(path, JsonSerializer.Serialize(proposal, new JsonSerializerOptions { WriteIndented = true }));
        if (isNew)
            AppendRegister(new { id = proposal.Id, number = proposal.Number, createdUtc = proposal.CreatedUtc, createdBy = proposal.CreatedBy, title = proposal.Title, note = "aangemaakt" });
    }

    /// <summary>Volgend nummer, afgeleid van het register: verwijderde voorstellen houden hun nummer, dus er ontstaat geen hergebruik.</summary>
    private static int NextNumber()
    {
        if (!File.Exists(RegisterPath)) return 1;
        var created = File.ReadAllLines(RegisterPath)
            .Count(line => line.Contains("\"note\":\"aangemaakt\""));
        return created + 1;
    }

    private static string RegisterPath => Path.Combine(Directory, "..", "prt-proposals-register.jsonl");

    private static void AppendRegister(object entry)
    {
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(RegisterPath)!);
        File.AppendAllText(RegisterPath, JsonSerializer.Serialize(entry) + Environment.NewLine);
    }

    /// <summary>Aangemaakte voorstellen uit het register waarvan het bestand niet meer bestaat: met nummer, ID en titel.</summary>
    private static List<object> MissingIds()
    {
        if (!File.Exists(RegisterPath)) return [];
        return File.ReadAllLines(RegisterPath)
            .Select(line => JsonSerializer.Deserialize<JsonElement>(line))
            .Where(entry => entry.TryGetProperty("note", out var note) && note.GetString() == "aangemaakt")
            .Where(entry => !File.Exists(Path.Combine(Directory, entry.GetProperty("id").GetString() + ".json")))
            .Select(entry => (object)new
            {
                number = entry.TryGetProperty("number", out var number) ? number.GetInt32() : (int?)null,
                id = entry.GetProperty("id").GetString(),
                title = entry.TryGetProperty("title", out var title) ? title.GetString() : null,
                createdUtc = entry.TryGetProperty("createdUtc", out var created) ? created.GetString() : null,
            })
            .ToList();
    }

    public static void RecordRemoved(string id, string note) =>
        AppendRegister(new { id, note, removedUtc = DateTimeOffset.UtcNow });

    private static PrtProposal? Load(string id)
    {
        if (!id.All(char.IsLetterOrDigit)) return null;
        var path = Path.Combine(Directory, id + ".json");
        return File.Exists(path) ? JsonSerializer.Deserialize<PrtProposal>(File.ReadAllText(path)) : null;
    }

    private static List<PrtProposal> List()
    {
        if (!System.IO.Directory.Exists(Directory)) return [];
        return System.IO.Directory.GetFiles(Directory, "*.json")
            .Select(path => JsonSerializer.Deserialize<PrtProposal>(File.ReadAllText(path)))
            .Where(p => p is not null)
            .Cast<PrtProposal>()
            .ToList();
    }

    private static void Audit(string? user, PrtProposal proposal, string outcome, string? detail)
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "xrmpocket");
        System.IO.Directory.CreateDirectory(directory);
        var entry = new
        {
            timeUtc = DateTimeOffset.UtcNow,
            user,
            proposal = proposal.Id,
            title = proposal.Title,
            connection = proposal.ConnectionName,
            production = proposal.Production,
            outcome,
            detail,
        };
        File.AppendAllText(Path.Combine(directory, "prt-audit.jsonl"), JsonSerializer.Serialize(entry) + Environment.NewLine);
    }
}
