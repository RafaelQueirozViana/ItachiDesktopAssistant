using System.Text.Json;
using System.Text.RegularExpressions;
using Itachi.Core;
using Itachi.Core.Store;

namespace Itachi.Service;

/// <summary>What a request is for. Each has its own models, in order, and its own parameters.</summary>
public enum Role { Fast, Vision, Coder, Smart }

/// <summary>One model on one service. Vision is null when it is guessed from the model's name.</summary>
public sealed record ModelRef(string Provider, string Model, bool? Vision = null);

public sealed record RoleConfig
{
    public List<ModelRef> Targets { get; init; } = [];
    public double? Temperature { get; init; }
    public double? TopP { get; init; }
    public int? MaxTokens { get; init; }
    /// <summary>"none", "low", "high", or empty to follow how hard the request is.</summary>
    public string Reasoning { get; init; } = "";
    public string Prompt { get; init; } = "";
}

public static class Roles
{
    public const string Nemotron = "nvidia/nemotron-3.5-super-vl-120b-a12b";
    public static string Name(Role r) => r.ToString().ToLowerInvariant();
    public static string Key(Role r) => "ai.role." + Name(r);
    public static Role Parse(string? name) => Enum.TryParse<Role>(name, true, out var r) && Enum.IsDefined(r) ? r : throw new ArgumentException("Unknown category.");

    /// <summary>What the owner saved, or a starting point that keeps their current model for quick work.</summary>
    public static RoleConfig Load(Settings s, Role role)
    {
        var start = Default(s, role);
        if (s.Get(Key(role)) is not { Length: > 0 } json) return start;
        try
        {
            var saved = Json.Read<RoleConfig>(json);
            return saved.Targets is { Count: > 0 } ? saved with { Reasoning = saved.Reasoning ?? "", Prompt = saved.Prompt ?? "" } : start;
        }
        catch (JsonException) { return start; }
    }

    public static RoleConfig Default(Settings s, Role role)
    {
        var provider = Provider.Of(s.Get("cloud.provider", "gemini")) ?? Provider.All[0];
        var mine = new ModelRef(provider.Id, s.Get("cloud.model." + provider.Id) is { Length: > 0 } m ? m : provider.Id == "gemini" ? s.Get("gemini.model", "gemini-flash-latest") : "");
        var list = new List<ModelRef>();
        // NVIDIA joins the lists once its key has been saved.
        if (role != Role.Fast && s.Flag("ai.nvidia")) list.Add(new("nvidia", Nemotron));
        if (role == Role.Coder)
        {
            var code = s.Get("cloud.code." + provider.Id) is { Length: > 0 } own ? own : provider.Id == "gemini" ? "gemini-3.8-flash" : null;
            if (code != null) list.Add(new(provider.Id, code));
        }
        if (!list.Any(t => t.Provider == mine.Provider && t.Model == mine.Model)) list.Add(mine);
        return role switch
        {
            Role.Vision => new() { Targets = list, Temperature = .2, MaxTokens = 4096, Reasoning = "low", Prompt = "Describe only what is really visible. Name buttons and fields by the exact text on them." },
            Role.Coder => new() { Targets = list, Temperature = .2, TopP = .95, MaxTokens = 24000, Reasoning = "high", Prompt = "Work like a careful senior engineer: read before changing, keep the project's style, and never invent APIs." },
            Role.Smart => new() { Targets = list, Temperature = .6, MaxTokens = 16000, Reasoning = "high", Prompt = "Plan before acting, and check the result of each step." },
            _ => new() { Targets = list },
        };
    }

    /// <summary>Checks what the settings window sends before it is stored.</summary>
    public static string Clean(string json)
    {
        RoleConfig c;
        try { c = Json.Read<RoleConfig>(json); } catch (JsonException) { throw new ArgumentException("That configuration can't be read."); }
        var targets = (c.Targets ?? []).Where(t => !string.IsNullOrWhiteSpace(t.Model)).Select(t => t with { Model = t.Model.Trim() }).DistinctBy(t => (t.Provider, t.Model)).ToList();
        if (targets.Any(t => Provider.Of(t.Provider) == null)) throw new ArgumentException("Unknown AI service.");
        if (c.Temperature is < 0 or > 2) throw new ArgumentException("Temperature goes from 0 to 2.");
        if (c.TopP is <= 0 or > 1) throw new ArgumentException("Top P goes from above 0 to 1.");
        if (c.MaxTokens is < 256 or > 131072) throw new ArgumentException("Output tokens go from 256 to 131072.");
        var reasoning = c.Reasoning ?? "";
        if (reasoning is not ("" or "none" or "low" or "high")) throw new ArgumentException("Reasoning is none, low, high or automatic.");
        var prompt = (c.Prompt ?? "").Trim(); if (prompt.Length > 4000) throw new ArgumentException("That prompt is too long (4000 characters at most).");
        return Json.Write(c with { Targets = targets, Reasoning = reasoning, Prompt = prompt });
    }

    public static bool Sees(ModelRef t) => t.Vision ?? Regex.IsMatch(t.Model, @"(^|[\-/_.])vl([\-/_.]|$)|vision|gemini|gpt-4o|gpt-[5-9]|claude|llama-?4|pixtral|llava", RegexOptions.IgnoreCase);

    static readonly Regex Code = new(@"\b(c[oó]digo|code|coding|bug|debug|depur\w*|stack ?trace|exception|fun[cç](ão|ões)|function|m[ée]todo|refator\w*|refactor\w*|compil\w*|programa[rçt]\w*|programming|script|endpoint|html|css|javascript|typescript|python|sql|teste unit[aá]rio|unit tests?)\b|c#|\.(cs|js|jsx|ts|tsx|py|java|html|css|json|cpp|go|rs|php)\b", RegexOptions.IgnoreCase);

    /// <summary>Programming goes to Coder, hard thinking to Smart, everything else to Fast. Screenshots reach Vision through their own tool.</summary>
    public static Role For(string text, bool deep) => Code.IsMatch(text) ? Role.Coder : deep ? Role.Smart : Role.Fast;
}
