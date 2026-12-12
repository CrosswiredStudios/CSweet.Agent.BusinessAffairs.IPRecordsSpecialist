using CSweet.Agent.SDK;
using System.Text.Json;

namespace CSweet.Agent.BusinessAffairs.IPRecordsSpecialist;

public sealed class ChecklistAgent : CSweetAgentBase
{
    public const string Capability = "business-affairs.ip-inventory.v1";
    public override string AgentId => "com.csweet.business-affairs.ip-records-specialist";
    public override string Version => "0.1.0";

    protected override Task<AgentWorkResult> ExecuteCapabilityCoreAsync(AgentCapabilityRequest request,
        AgentRuntimeContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request.Capability != Capability)
            return Task.FromResult(AgentWorkResult.Failure("Unsupported capability."));
        var checks = ValidateAndReview(request.Arguments);
        return Task.FromResult(checks == null
            ? AgentWorkResult.Failure("Supply a supported topic and unique evidence categories only.", "review.invalid")
            : AgentWorkResult.Success(new { checks }));
    }

    private static string[]? ValidateAndReview(JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Object || input.EnumerateObject().Count() != 3 ||
            !input.TryGetProperty("idempotencyKey", out var id) || id.ValueKind != JsonValueKind.String ||
            id.GetString() is not { Length: > 0 and <= 128 } key ||
            !key.All(c => char.IsAsciiLetterOrDigit(c) || c is ':' or '_' or '-') ||
            !input.TryGetProperty("topic", out var kind) || kind.ValueKind != JsonValueKind.String ||
            !input.TryGetProperty("facts", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > 8)
            return null;

        var topic = kind.GetString();
        string[]? categories = topic switch
        {
            "patent" => ["contributors", "timeline", "description", "drawings", "references", "agreements"],
            "trademark" => ["mark", "goods", "examples", "timeline", "references"],
            "copyright" => ["work", "creators", "publication", "agreements"],
            "license" => ["asset", "source", "terms", "permissions", "attribution"],
            _ => null
        };
        if (categories == null) return null;
        HashSet<string> fields = [];
        HashSet<string> facts = [];
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } fact || !facts.Add(fact)) return null;
            if (fact.StartsWith("have=", StringComparison.Ordinal))
            {
                if (!categories.Contains(fact[5..])) return null;
                continue;
            }
            var pair = fact.Split('=', 2);
            if (pair.Length != 2 || !fields.Add(pair[0])) return null;
            string[] allowed = pair[0] switch
            {
                "applicant" => ["individual", "company", "unknown"],
                "disclosed" => ["yes", "no", "unknown"],
                _ => []
            };
            if (!allowed.Contains(pair[1])) return null;
        }

        return Review(topic!, facts);
    }

    private static string[]? Review(string topic, HashSet<string> facts)
    {
        if (topic != "patent" && facts.Any(x => !x.StartsWith("have=", StringComparison.Ordinal))) return null;
        bool Missing(string name) => !facts.Contains("have=" + name);
        List<string> checks = [];
        switch (topic)
        {
            case "patent":
                if (!facts.Contains("applicant=individual")) checks.Add("representation");
                if (!facts.Contains("disclosed=no")) checks.Add("disclosure");
                if (Missing("contributors")) checks.Add("contributors");
                if (Missing("description") || Missing("drawings")) checks.Add("technical");
                if (Missing("timeline")) checks.Add("examples");
                if (Missing("references")) checks.Add("references");
                if (Missing("agreements")) checks.Add("rights");
                break;
            case "trademark":
                if (Missing("mark") || Missing("goods")) checks.Add("mark");
                if (Missing("examples") || Missing("timeline")) checks.Add("examples");
                if (Missing("references")) checks.Add("references");
                break;
            case "copyright":
                if (Missing("creators")) checks.Add("contributors");
                if (Missing("work") || Missing("publication")) checks.Add("publication");
                if (Missing("agreements")) checks.Add("rights");
                break;
            case "license":
                if (Missing("source") || Missing("terms") || Missing("permissions")) checks.Add("rights");
                if (Missing("attribution")) checks.Add("attribution");
                if (Missing("asset")) checks.Add("examples");
                break;
        }
        if (checks.Count == 0) checks.Add("rights");
        return checks.Take(3).ToArray();
    }
}
