using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Itachi.Core;
using static Itachi.Control.Kit;

namespace Itachi.Control;

/// <summary>Which models do which work, in order, and which skills the agent may use.</summary>
sealed partial class Window_
{
    static readonly (string Id, string Title, string About)[] Kinds =
    [
        ("fast", "FAST", "Conversation, simple commands and quick answers."),
        ("vision", "VISION", "Screenshots, finding things on screen and deciding where to act."),
        ("coder", "CODER", "Writing code, fixing bugs and reading projects."),
        ("smart", "SMART", "Planning, hard reasoning and long tasks."),
    ];
    string? _adding;

    async Task Models_()
    {
        var turn = _turn; var all = await Call("ai.roles"); if (turn != _turn) return;
        var providers = all.GetProperty("providers").EnumerateArray().Select(p => (Id: p.Str("id")!, Name: p.Str("name")!, Key: p.Bool("key") == true)).ToList();
        var nvidia = providers.Any(p => p.Id == "nvidia" && p.Key);
        Put(Text("Each kind of work has a main model and as many backups as you like. When one reaches its limit or fails, the next takes over with the same conversation. Voice conversations use Gemini Live, set under Voice.", 15, Mist));
        Put(Row("NVIDIA NIM key", nvidia ? "A key is saved. Paste a new one to replace it, and press Enter." : "Paste it and press Enter. NVIDIA's model then leads VISION, CODER and SMART.",
            Side(Secret("ai.nvidia", () => Go("Models")), Link("Get a key", "https://build.nvidia.com/settings/api-keys"))));
        Put(Row("Send screenshots to the vision model", "Off: I never send a picture of your screen online. On: when a task needs looking, the whole screen goes to the VISION service, including anything private that is visible.",
            Switch("Send screenshots", On("vision.cloud"), Keep("vision.cloud"))));
        foreach (var role in all.GetProperty("roles").EnumerateArray()) Category(role, providers);
    }

    void Category(JsonElement role, List<(string Id, string Name, bool Key)> providers)
    {
        var id = role.Str("role")!; var kind = Kinds.First(k => k.Id == id);
        var config = JsonNode.Parse(role.GetProperty("config").GetRawText())!.AsObject();
        var targets = config["targets"]!.AsArray(); var state = role.GetProperty("state").EnumerateArray().ToList();
        async Task Store(string said = "Saved.") { await Call("ai.roles.set", new { role = id, config = config.ToJsonString() }); await Go("Models"); Say?.Invoke(said); }
        async Task Move(int from, int to) { var item = targets[from]!; targets.RemoveAt(from); targets.Insert(to, item); await Store(); }

        Put(Head(kind.Title), Text(kind.About, 15, Mist));
        for (var i = 0; i < targets.Count; i++)
        {
            var at = i; var t = targets[at]!.AsObject(); var s = state[at];
            var ready = s.Bool("ready") == true; var resting = s.Num("resting") ?? 0; var sees = s.Bool("vision") == true;
            var service = providers.FirstOrDefault(p => p.Id == (string?)t["provider"]).Name;
            var word = !ready ? "Needs a key or a model name" : resting > 0 ? $"Resting {resting:0} s after a failure" : "Ready";
            var buttons = new List<UIElement>();
            if (at > 0) buttons.Add(Do("Up", () => Move(at, at - 1)));
            if (at < targets.Count - 1) buttons.Add(Do("Down", () => Move(at, at + 1)));
            buttons.Add(Do(sees ? "Sees images" : "Text only", () => { t["vision"] = !sees; return Store(); }, Mist));
            if (targets.Count > 1) buttons.Add(Do("Remove", () => { targets.RemoveAt(at); return Store("Removed."); }, Mist));
            Put(Row($"{(at == 0 ? "Main" : $"Backup {at}")}:  {(string?)t["model"]}", $"{service}. {word}.", Side([.. buttons]), ready ? Ice : Amber));
        }

        if (_adding != id) Put(Do("Add a model", () => { _adding = id; _addingTo = null; return Go("Models"); }).Gap(t: 8));
        else
        {
            var usable = providers.Where(p => p.Key).Select(p => (p.Id, p.Name)).ToArray();
            var chosen = _addingTo ?? usable.FirstOrDefault().Id ?? "gemini"; var list = new StackPanel();
            async Task Add(string model)
            {
                if (model.Length == 0) return;
                targets.Add(new JsonObject { ["provider"] = chosen, ["model"] = model }); _adding = null; await Store("Added as the last backup. Use Up to move it.");
            }
            Put(Row("Service", "Only services with a saved key are listed.", Pick("Service", usable, chosen, v => { _addingTo = v; return Go("Models"); })));
            Put(Row("Model name", "Type it and press Enter, or choose from the list.", Side(Field("Model name", "", Add, 300), Do("Show models", async () =>
            {
                var r = await Call("ai.models", new { id = chosen });
                Offer(list, r.GetProperty("models").EnumerateArray().Select(m => (m.ToString(), m.ToString())).ToArray(), null, Add);
            }))), list);
        }

        string Number(string name) => config[name]?.ToString() ?? "";
        Func<string, Task> Set(string name, bool whole = false) => v =>
        {
            v = v.Replace(',', '.');
            if (v.Length == 0) config.Remove(name);
            else if (!double.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, out var n)) throw new ArgumentException("Type a number.");
            else config[name] = whole ? JsonValue.Create((int)n) : JsonValue.Create(n);
            return Store();
        };
        Put(Row("Temperature", "0 to 2. Lower is steadier. Empty leaves the service's own.", Field($"{id} temperature", Number("temperature"), Set("temperature"), 80)),
            Row("Top P", "Above 0 up to 1. Empty leaves the service's own.", Field($"{id} top p", Number("topP"), Set("topP"), 80)),
            Row("Most output tokens", "256 to 131072. Empty follows the size of the request.", Field($"{id} tokens", Number("maxTokens"), Set("maxTokens", true), 100)),
            Row("Reasoning", "How long it thinks before answering. Auto follows how hard the request is.", Pick($"{id} reasoning", [("", "Auto"), ("none", "None"), ("low", "Low"), ("high", "High")], (string?)config["reasoning"] ?? "", v => { config["reasoning"] = v; return Store(); })),
            Row("Extra instructions", "Added to what every model in this category is told. Press Enter.", Field($"{id} instructions", (string?)config["prompt"] ?? "", v => { config["prompt"] = v; return Store(); }, 420)));
        Put(Side(Do("Test", async () =>
        {
            Say?.Invoke($"Testing {kind.Title}.");
            var r = await Call("ai.roles.test", new { role = id }); var said = $"{kind.Title}: {r.Str("model")} answered in {r.Num("ms") / 1000:0.0} s.";
            await Go("Models"); Say?.Invoke(said);
        }), Do("Back to the starting list", async () => { await Call("ai.roles.set", new { role = id, config = "" }); await Go("Models"); }, Mist)).Gap(t: 8));
    }
    string? _addingTo;

    async Task Skills_()
    {
        var turn = _turn; var list = await Call("skills"); var flows = await Call("workflows"); if (turn != _turn) return;
        Put(Text("What I can do when I think with a model. A skill that is off isn't offered to any model, in text or voice. Direct commands such as “open Chrome” don't depend on these.", 15, Mist));
        foreach (var group in list.EnumerateArray().GroupBy(s => s.Str("group")!))
        {
            Put(Head(group.Key));
            foreach (var s in group)
            {
                var name = s.Str("name")!; var title = char.ToUpper(name[0]) + name[1..].Replace('_', ' ');
                Put(Row(title, s.Str("about"), Switch(title, s.Bool("on") == true, async v => { await Call("skills.set", new { name, on = v }); Say?.Invoke("Saved."); })));
            }
        }
        Put(Head("Your own phrases"));
        if (flows.GetArrayLength() == 0) Put(Text("None yet. Try “when I say film time, open OBS, then do not disturb”.", 15, Mist));
        foreach (var w in flows.EnumerateArray())
        {
            var name = w.Str("name")!;
            Put(Row(name, string.Join(", then ", w.GetProperty("steps").EnumerateArray().Select(x => x.ToString())), Do("Forget", async () => { await Call("workflows.forget", new { name }); await Go("Skills"); }, Mist)));
        }
    }
}
