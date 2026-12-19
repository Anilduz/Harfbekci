using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Harfbekci;

public static class Reporting
{
    public const string ToolUri = "https://github.com/Anilduz/harfbekci";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Text(IReadOnlyList<Finding> findings, int filesChecked)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var f in findings)
        {
            var rule = Rules.Get(f.Kind);
            sb.Append($"{f.Path}:{f.Line}:{f.Column}: {rule.Level} {rule.Id} {rule.Name}: {f.Message}");
            sb.AppendLine($" [{Messages.T("confidence", "güven")} {f.Confidence.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}]");
        }

        var files = findings.Select(f => f.Path).Distinct().Count();
        sb.AppendLine(findings.Count == 0
            ? Messages.T($"harfbekci: {filesChecked} file(s) checked, no corruption found.", $"harfbekci: {filesChecked} dosya kontrol edildi, bozulma yok.")
            : Messages.T($"harfbekci: {findings.Count} problem(s) in {files} file(s) ({filesChecked} checked).",
                $"harfbekci: {files} dosyada {findings.Count} sorun ({filesChecked} dosya kontrol edildi)."));
        return sb.ToString();
    }

    public static string Json(IReadOnlyList<Finding> findings, int filesChecked)
    {
        var root = new JsonObject
        {
            ["tool"] = "harfbekci",
            ["filesChecked"] = filesChecked,
            ["findings"] = new JsonArray(findings.Select(f => (JsonNode)new JsonObject
            {
                ["path"] = f.Path,
                ["line"] = f.Line,
                ["column"] = f.Column,
                ["ruleId"] = f.RuleId,
                ["kind"] = Rules.Get(f.Kind).Name,
                ["message"] = f.Message,
                ["confidence"] = f.Confidence,
                ["found"] = f.Found,
                ["suggestion"] = f.Suggestion,
                ["fixable"] = f.Fixable,
            }).ToArray()),
        };
        return root.ToJsonString(JsonOptions);
    }

    /// <summary>SARIF 2.1.0, as accepted by GitHub code scanning.</summary>
    public static string Sarif(IReadOnlyList<Finding> findings)
    {
        var rules = new JsonArray(Rules.All.Select(r => (JsonNode)new JsonObject
        {
            ["id"] = r.Id,
            ["name"] = r.Name,
            ["shortDescription"] = new JsonObject { ["text"] = r.ShortEn },
            ["fullDescription"] = new JsonObject { ["text"] = $"{r.ShortEn} / {r.ShortTr}" },
            ["helpUri"] = $"{ToolUri}#{r.Id.ToLowerInvariant()}",
            ["defaultConfiguration"] = new JsonObject { ["level"] = r.Level },
        }).ToArray());

        var results = new JsonArray(findings.Select(f => (JsonNode)new JsonObject
        {
            ["ruleId"] = f.RuleId,
            ["ruleIndex"] = Rules.All.ToList().FindIndex(r => r.Kind == f.Kind),
            ["level"] = Rules.Get(f.Kind).Level,
            ["message"] = new JsonObject { ["text"] = f.Message },
            ["locations"] = new JsonArray(new JsonObject
            {
                ["physicalLocation"] = new JsonObject
                {
                    ["artifactLocation"] = new JsonObject { ["uri"] = f.Path, ["uriBaseId"] = "%SRCROOT%" },
                    ["region"] = new JsonObject { ["startLine"] = f.Line, ["startColumn"] = f.Column },
                },
            }),
            ["properties"] = new JsonObject { ["confidence"] = f.Confidence, ["fixable"] = f.Fixable },
        }).ToArray());

        var sarif = new JsonObject
        {
            ["$schema"] = "https://json.schemastore.org/sarif-2.1.0.json",
            ["version"] = "2.1.0",
            ["runs"] = new JsonArray(new JsonObject
            {
                ["tool"] = new JsonObject
                {
                    ["driver"] = new JsonObject
                    {
                        ["name"] = "harfbekci",
                        ["informationUri"] = ToolUri,
                        ["semanticVersion"] = typeof(Reporting).Assembly.GetName().Version?.ToString(3) ?? "0.0.0",
                        ["rules"] = rules,
                    },
                },
                ["results"] = results,
            }),
        };
        return sarif.ToJsonString(JsonOptions);
    }
}
