using System.Text.Json;
using Microsoft.Crm.Sdk.Messages;
using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Metadata;
using Microsoft.Xrm.Sdk.Query;
using XrmPocket.Api.Auth;
using XrmPocket.Api.Connections;

namespace XrmPocket.Api.Tools;

public sealed record PrtStateRequest(string? ConnectionId, string? StepId, bool? Active, bool? DryRun, bool? Confirm, bool? ProductionConfirmed);
public sealed record PrtDeleteRequest(string? ConnectionId, string? StepId, bool? DryRun, bool? Confirm, bool? ProductionConfirmed);
public sealed record PrtCreateRequest(
    string? ConnectionId, string? Name, string? MessageName, string? EntityName, string? PluginTypeId, int? Stage, int? Mode, int? Rank,
    bool? DryRun, bool? Confirm, bool? ProductionConfirmed, string? FilteringAttributes,
    string? PluginAssembly = null, string? PluginTypeName = null, string? UnsecureConfiguration = null, string? SecureConfiguration = null);
public sealed record PrtValidateRequest(string? ConnectionId, string? EntityName, string[]? Attributes);

public static class PrtEndpoints
{
    private const string StepEntity = "sdkmessageprocessingstep";
    private const string SecureEntity = "sdkmessageprocessingstepsecureconfig";
    private static readonly int[] Stages = [10, 20, 40];

    public static void MapPrtEndpoints(this WebApplication app)
    {
        app.MapPost("/api/prt/validate", (PrtValidateRequest request, ConnectionStore store, ConnectionFactory factory) =>
        {
            var profile = string.IsNullOrWhiteSpace(request.ConnectionId) ? store.GetDefault() : store.Get(request.ConnectionId.Trim());
            if (profile == null) return Results.NotFound(new { error = "Verbinding niet gevonden." });
            if (profile.IsMock) return Results.BadRequest(new { error = "Controle werkt alleen op een Dataverse-verbinding." });
            if (string.IsNullOrWhiteSpace(request.EntityName)) return Results.BadRequest(new { error = "Geef een entiteit." });
            try
            {
                var client = factory.GetClient(profile);
                var (valid, invalid) = CheckAttributes(client, request.EntityName.Trim(), request.Attributes ?? []);
                return Results.Ok(new { entity = request.EntityName.Trim().ToLowerInvariant(), valid, invalid });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new { error = ex.GetBaseException().Message });
            }
        });

        app.MapPost("/api/prt/steps/state", (PrtStateRequest request, HttpContext context, ConnectionStore store, ConnectionFactory factory) =>
            Run(context, store, factory, request.ConnectionId, request.DryRun ?? true, request.Confirm ?? false, request.ProductionConfirmed ?? false, "stap activeren/deactiveren",
                client =>
                {
                    if (!Guid.TryParse(request.StepId, out var stepId)) throw new ArgumentException("Ongeldige stap-ID.");
                    if (request.Active is null) throw new ArgumentException("Geef aan of de stap actief moet worden.");
                    var step = client.Retrieve(StepEntity, stepId, new ColumnSet("name", "statecode"));
                    var current = step.GetAttributeValue<OptionSetValue>("statecode")?.Value ?? 0;
                    var target = request.Active.Value ? 0 : 1;
                    return new { action = request.Active.Value ? "activeren" : "deactiveren", stepId, name = step.GetAttributeValue<string>("name"), noChange = current == target };
                },
                (client, _) =>
                {
                    var active = request.Active!.Value;
                    client.Execute(new SetStateRequest
                    {
                        EntityMoniker = new EntityReference(StepEntity, Guid.Parse(request.StepId!)),
                        State = new OptionSetValue(active ? 0 : 1),
                        Status = new OptionSetValue(active ? 1 : 2),
                    });
                    return null;
                }));

        app.MapPost("/api/prt/steps/delete", (PrtDeleteRequest request, HttpContext context, ConnectionStore store, ConnectionFactory factory) =>
            Run(context, store, factory, request.ConnectionId, request.DryRun ?? true, request.Confirm ?? false, request.ProductionConfirmed ?? false, "stap verwijderen",
                client =>
                {
                    if (!Guid.TryParse(request.StepId, out var stepId)) throw new ArgumentException("Ongeldige stap-ID.");
                    var step = client.Retrieve(StepEntity, stepId, new ColumnSet("name"));
                    return new { action = "verwijderen", stepId, name = step.GetAttributeValue<string>("name") };
                },
                (client, _) =>
                {
                    client.Delete(StepEntity, Guid.Parse(request.StepId!));
                    return null;
                }));

        app.MapPost("/api/prt/steps/create", (PrtCreateRequest request, HttpContext context, ConnectionStore store, ConnectionFactory factory) =>
            Run(context, store, factory, request.ConnectionId, request.DryRun ?? true, request.Confirm ?? false, request.ProductionConfirmed ?? false, "stap aanmaken",
                client => BuildCreatePlan(client, request),
                (client, plan) => CreateStep(client, request, (CreatePlan)plan)));
    }

    internal sealed record CreatePlan(Guid MessageId, Guid? FilterId, Guid PluginTypeId, string Summary, object Details);

    /// <summary>Maakt de step aan, inclusief unsecure en secure configuratie. Geeft het nieuwe step-ID terug.</summary>
    internal static Guid CreateStep(ServiceClient client, PrtCreateRequest request, CreatePlan plan)
    {
        var entity = new Entity(StepEntity)
        {
            ["name"] = request.Name!.Trim(),
            ["stage"] = new OptionSetValue(request.Stage!.Value),
            ["mode"] = new OptionSetValue(request.Mode!.Value),
            ["rank"] = request.Rank!.Value,
            ["sdkmessageid"] = new EntityReference("sdkmessage", plan.MessageId),
            ["plugintypeid"] = new EntityReference("plugintype", plan.PluginTypeId),
            ["supporteddeployment"] = new OptionSetValue(0),
        };
        if (plan.FilterId is not null)
            entity["sdkmessagefilterid"] = new EntityReference("sdkmessagefilter", plan.FilterId.Value);
        if (!string.IsNullOrWhiteSpace(request.FilteringAttributes))
            entity["filteringattributes"] = NormalizeAttributes(request.FilteringAttributes);
        if (!string.IsNullOrWhiteSpace(request.UnsecureConfiguration))
            entity["configuration"] = request.UnsecureConfiguration;
        if (!string.IsNullOrWhiteSpace(request.SecureConfiguration))
        {
            var secureId = client.Create(new Entity(SecureEntity) { ["secureconfig"] = request.SecureConfiguration });
            entity["sdkmessageprocessingstepsecureconfigid"] = new EntityReference(SecureEntity, secureId);
        }
        return client.Create(entity);
    }

    internal static (List<string> Valid, List<string> Invalid) CheckAttributes(ServiceClient client, string entityName, IEnumerable<string> attributes)
    {
        var wanted = attributes.Select(a => a.Trim().ToLowerInvariant()).Where(a => a.Length > 0).Distinct().ToList();
        if (wanted.Count == 0) return ([], []);
        var response = (RetrieveEntityResponse)client.Execute(new RetrieveEntityRequest
        {
            LogicalName = entityName.Trim().ToLowerInvariant(),
            EntityFilters = EntityFilters.Attributes,
            RetrieveAsIfPublished = true,
        });
        var known = response.EntityMetadata.Attributes.Select(a => a.LogicalName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return (wanted.Where(known.Contains).ToList(), wanted.Where(a => !known.Contains(a)).ToList());
    }

    internal static string NormalizeAttributes(string attributes) =>
        string.Join(',', attributes.Split(',').Select(a => a.Trim().ToLowerInvariant()).Where(a => a.Length > 0).Distinct());

    /// <summary>Zoekt het plug-in type per omgeving op naam (en optioneel assembly). Een GUID mag ook direct.</summary>
    internal static Guid ResolvePluginType(ServiceClient client, PrtCreateRequest request)
    {
        if (Guid.TryParse(request.PluginTypeId, out var directId)) return directId;
        if (string.IsNullOrWhiteSpace(request.PluginTypeName)) throw new ArgumentException("Geef een plug-in type (naam of ID).");

        var typeQuery = new QueryExpression("plugintype")
        {
            ColumnSet = new ColumnSet("plugintypeid"),
            Criteria = new FilterExpression { Conditions = { new ConditionExpression("typename", ConditionOperator.Equal, request.PluginTypeName.Trim()) } },
            TopCount = 2,
        };
        if (!string.IsNullOrWhiteSpace(request.PluginAssembly))
        {
            var assemblies = client.RetrieveMultiple(new QueryExpression("pluginassembly")
            {
                ColumnSet = new ColumnSet(false),
                Criteria = new FilterExpression { Conditions = { new ConditionExpression("name", ConditionOperator.Equal, request.PluginAssembly.Trim()) } },
                TopCount = 2,
            }).Entities;
            if (assemblies.Count != 1) throw new ArgumentException($"Assembly '{request.PluginAssembly}' is niet gevonden of niet uniek in deze omgeving.");
            typeQuery.Criteria.Conditions.Add(new ConditionExpression("pluginassemblyid", ConditionOperator.Equal, assemblies[0].Id));
        }

        var types = client.RetrieveMultiple(typeQuery).Entities;
        if (types.Count != 1) throw new ArgumentException($"Plug-in type '{request.PluginTypeName}' is niet gevonden of niet uniek in deze omgeving.");
        return types[0].Id;
    }

    internal static CreatePlan BuildCreatePlan(ServiceClient client, PrtCreateRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 100)
            throw new ArgumentException("Geef een stapnaam (maximaal 100 tekens).");
        if (string.IsNullOrWhiteSpace(request.MessageName))
            throw new ArgumentException("Geef een berichtnaam, bijvoorbeeld Update.");
        if (request.Stage is null || !Stages.Contains(request.Stage.Value))
            throw new ArgumentException("Fase moet 10, 20 of 40 zijn.");
        if (request.Mode is not (0 or 1))
            throw new ArgumentException("Modus moet 0 (synchroon) of 1 (asynchroon) zijn.");
        if (request.Rank is null || request.Rank < 1 || request.Rank > 1000)
            throw new ArgumentException("Rang moet tussen 1 en 1000 liggen.");

        var pluginTypeId = ResolvePluginType(client, request);

        var messages = client.RetrieveMultiple(new QueryExpression("sdkmessage")
        {
            ColumnSet = new ColumnSet("sdkmessageid"),
            Criteria = new FilterExpression { Conditions = { new ConditionExpression("name", ConditionOperator.Equal, request.MessageName.Trim()) } },
            TopCount = 2,
        }).Entities;
        if (messages.Count != 1)
            throw new ArgumentException($"Bericht '{request.MessageName}' is niet gevonden of niet uniek.");
        var messageId = messages[0].Id;

        Guid? filterId = null;
        if (!string.IsNullOrWhiteSpace(request.EntityName))
        {
            var filters = client.RetrieveMultiple(new QueryExpression("sdkmessagefilter")
            {
                ColumnSet = new ColumnSet("sdkmessagefilterid"),
                Criteria = new FilterExpression
                {
                    Conditions =
                    {
                        new ConditionExpression("sdkmessageid", ConditionOperator.Equal, messageId),
                        new ConditionExpression("primaryobjecttypecode", ConditionOperator.Equal, request.EntityName.Trim().ToLowerInvariant()),
                    },
                },
                TopCount = 2,
            }).Entities;
            if (filters.Count != 1)
                throw new ArgumentException($"Geen unieke filter voor {request.MessageName} op {request.EntityName}.");
            filterId = filters[0].Id;
        }

        if (!string.IsNullOrWhiteSpace(request.FilteringAttributes))
        {
            if (string.IsNullOrWhiteSpace(request.EntityName))
                throw new ArgumentException("Filterkolommen vereisen een entiteit.");
            var (_, invalidFilter) = CheckAttributes(client, request.EntityName.Trim(), NormalizeAttributes(request.FilteringAttributes).Split(','));
            if (invalidFilter.Count > 0)
                throw new ArgumentException("Onbekende kolommen voor " + request.EntityName.Trim().ToLowerInvariant() + ": " + string.Join(", ", invalidFilter));
        }

        var hasUnsecure = !string.IsNullOrWhiteSpace(request.UnsecureConfiguration);
        var hasSecure = !string.IsNullOrWhiteSpace(request.SecureConfiguration);
        var summary = $"Stap '{request.Name.Trim()}' ({request.PluginTypeName ?? request.PluginTypeId}): {request.MessageName} op {request.EntityName ?? "(geen entiteit)"}, fase {request.Stage}, modus {request.Mode}, rang {request.Rank}, " +
                      $"filterkolommen {(string.IsNullOrWhiteSpace(request.FilteringAttributes) ? "geen" : NormalizeAttributes(request.FilteringAttributes))}, " +
                      $"unsecure configuratie {(hasUnsecure ? "ja" : "nee")}, secure configuratie {(hasSecure ? "ja (waarde verborgen)" : "nee")}.";
        return new CreatePlan(messageId, filterId, pluginTypeId, summary, new { request.Name, request.MessageName, request.EntityName, request.PluginAssembly, request.PluginTypeName, request.Stage, request.Mode, request.Rank });
    }

    private static IResult Run(
        HttpContext context,
        ConnectionStore store,
        ConnectionFactory factory,
        string? connectionId,
        bool dryRun,
        bool confirm,
        bool productionConfirmed,
        string action,
        Func<ServiceClient, object> plan,
        Func<ServiceClient, object, object?> execute)
    {
        var profile = string.IsNullOrWhiteSpace(connectionId) ? store.GetDefault() : store.Get(connectionId.Trim());
        if (profile == null) return Results.NotFound(new { error = "Verbinding niet gevonden." });
        if (profile.IsMock) return Results.BadRequest(new { error = "PRT werkt alleen op een Dataverse-verbinding." });

        var production = IsProduction(profile);
        try
        {
            var client = factory.GetClient(profile);
            var planned = plan(client);
            var writeAllowed = !dryRun && confirm && (!production || productionConfirmed);

            if (!writeAllowed)
            {
                return Results.Ok(new
                {
                    executed = false,
                    dryRun = true,
                    production,
                    connection = profile.Name,
                    needsConfirm = !confirm && !dryRun,
                    needsProductionConfirm = production && !productionConfirmed,
                    plan = planned,
                });
            }

            var result = execute(client, planned);
            Audit(AccessGate.CurrentUsername(context), profile.Name, production, action, planned, "uitgevoerd");
            return Results.Ok(new { executed = true, production, connection = profile.Name, plan = planned, result });
        }
        catch (ArgumentException ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
        catch (Exception ex)
        {
            return Results.BadRequest(new { error = ex.GetBaseException().Message });
        }
    }

    private static bool IsProduction(ConnectionProfile profile) =>
        profile.Environment.Contains("prod", StringComparison.OrdinalIgnoreCase) ||
        profile.Name.Contains("PRD", StringComparison.OrdinalIgnoreCase);

    private static void Audit(string? user, string connection, bool production, string action, object planned, string outcome)
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "xrmpocket");
        Directory.CreateDirectory(directory);
        var entry = new
        {
            timeUtc = DateTimeOffset.UtcNow,
            user,
            connection,
            production,
            action,
            outcome,
            plan = planned,
        };
        File.AppendAllText(Path.Combine(directory, "prt-audit.jsonl"), JsonSerializer.Serialize(entry) + Environment.NewLine);
    }
}
