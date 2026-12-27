using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Itachi.Core;
using Itachi.Service;

namespace Itachi.Tests;

/// <summary>Categories, backups and skills, against a stand-in service on this PC.</summary>
public sealed class RoleTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "itachi-roles-" + Guid.NewGuid().ToString("n"));
    readonly HttpListener _web = new(); readonly List<JsonNode> _asked = []; readonly List<string> _told = []; readonly Kernel k;
    Func<string, JsonNode, (int Code, object Body)> _answer = (_, _) => (200, Says("ok"));

    public RoleTests()
    {
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); l.Start(); var port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        _web.Prefixes.Add($"http://127.0.0.1:{port}/"); _web.Start(); _ = Task.Run(Serve);
        k = new Kernel(Path.Combine(_dir, "data"), minds: x => [x.Cloud]);
        Set("cloud.provider", "custom"); Set("cloud.url", $"http://127.0.0.1:{port}/v1"); Set("cloud.model.custom", "a"); Set("mind.cloud", "true");
        k.Cloud.Notice += _told.Add;
    }
    public void Dispose() { k.Dispose(); _web.Close(); try { Directory.Delete(_dir, true); } catch (IOException) { } }
    void Set(string key, string v) => k.Settings.Set(key, v, Origin.Owner);
    async Task Serve()
    {
        while (_web.IsListening)
            try
            {
                var c = await _web.GetContextAsync(); var body = JsonNode.Parse(await new StreamReader(c.Request.InputStream, Encoding.UTF8).ReadToEndAsync())!;
                lock (_asked) _asked.Add(body);
                var (code, o) = _answer((string)body["model"]!, body); c.Response.StatusCode = code; c.Response.ContentType = "application/json";
                await c.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(Json.Write(o))); c.Response.Close();
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; }
    }
    static object Says(string t) => new { choices = new[] { new { message = new { role = "assistant", content = t } } } };
    static object Calls(string tool) => new { choices = new[] { new { message = new { role = "assistant", content = "", tool_calls = new[] { new { id = "c1", type = "function", function = new { name = tool, arguments = "{}" } } } } } } };
    void Fast(params string[] models) => Set("ai.role.fast", Roles.Clean(Json.Write(new RoleConfig { Targets = [.. models.Select(m => new ModelRef("custom", m))] })));
    Task<Thought> Ask(params Tool[] tools) => k.Cortex.Think("system", [("user", "hello")], tools, false, false, null, default);
    string[] Models => [.. _asked.Select(a => (string)a["model"]!)];

    [Fact]
    public async Task A_limit_moves_to_the_backup_says_so_and_leaves_the_first_one_resting()
    {
        Fast("a", "b", "c"); _answer = (m, _) => m == "a" ? (429, new { error = new { message = "slow down" } }) : (200, Says("from " + m));
        Assert.Equal("from b", (await Ask()).Text); Assert.Equal("from b", (await Ask()).Text);
        Assert.Equal(["a", "b", "b"], Models); Assert.Contains(_told, t => t.Contains("falhou"));
        k.Cloud.Reset(); await Ask(); Assert.Equal("a", Models[3]);
    }

    [Fact]
    public async Task A_failure_in_the_middle_of_a_task_keeps_the_context_and_repeats_no_action()
    {
        Fast("a", "b"); var ran = 0;
        _answer = (m, body) => m == "b" ? (200, Says("done")) : body["messages"]!.AsArray().Any(x => (string?)x!["role"] == "tool") ? (503, new { }) : (200, Calls("act"));
        var t = await Ask(new Tool("act", "acts", new { type = "object" }, (_, _) => { ran++; return Task.FromResult("acted"); }));
        Assert.Equal("done", t.Text); Assert.Equal(1, ran);
        Assert.Contains(_asked[^1]["messages"]!.AsArray(), x => (string?)x!["role"] == "tool" && (string?)x["content"] == "acted");
    }

    [Fact]
    public async Task When_every_model_fails_the_reason_reaches_the_caller()
    {
        Fast("a", "b"); _answer = (_, _) => (500, new { });
        var e = await Assert.ThrowsAsync<HttpRequestException>(() => Ask()); Assert.Contains("problem", e.Message); Assert.Equal(["a", "b"], Models);
    }

    [Fact]
    public async Task A_picture_only_goes_to_a_model_that_can_see()
    {
        Set("ai.role.vision", Json.Write(new RoleConfig { Targets = [new("custom", "blind"), new("custom", "eyes", true)] }));
        var ask = new JsonArray(new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = "data:image/jpeg;base64,AA==" } });
        await k.Cloud.Write(Role.Vision, "look", ask, 100, default); Assert.Equal(["eyes"], Models);
    }

    [Fact]
    public void Nvidia_gets_the_options_its_api_takes()
    {
        var messages = new JsonArray(new JsonObject { ["role"] = "system", ["content"] = "s" }, new JsonObject { ["role"] = "assistant", ["tool_calls"] = new JsonArray(new JsonObject { ["id"] = "1", ["extra_content"] = new JsonObject() }) });
        var body = CloudMind.Body("nvidia", Roles.Nemotron, new RoleConfig { Temperature = .2, MaxTokens = 24000, Reasoning = "none", Prompt = "be careful" }, messages, null, true, 900, null, false, _ => true);
        Assert.Equal("none", (string?)body["reasoning_effort"]); Assert.Equal(24000, (int)body["max_tokens"]!); Assert.False((bool)body["stream"]!);
        Assert.Contains("be careful", (string?)body["messages"]![0]!["content"]); Assert.Null(body["messages"]![1]!["tool_calls"]![0]!["extra_content"]);
        Assert.Equal("s", (string?)messages[0]!["content"]); // the caller's conversation isn't changed
    }

    [Fact]
    public void The_owners_model_stays_for_quick_work_and_nvidia_joins_the_others_once_it_has_a_key()
    {
        Assert.Equal("a", Roles.Load(k.Settings, Role.Fast).Targets[0].Model);
        Assert.DoesNotContain(Roles.Load(k.Settings, Role.Smart).Targets, t => t.Provider == "nvidia");
        Set("ai.nvidia", "true");
        foreach (var r in new[] { Role.Vision, Role.Coder, Role.Smart }) Assert.Equal(Roles.Nemotron, Roles.Load(k.Settings, r).Targets[0].Model);
        Assert.Equal("a", Roles.Load(k.Settings, Role.Fast).Targets.Single().Model);
        Assert.True(CloudMind.Away(k.Settings)); // one category now reaches outside this PC
    }

    [Fact]
    public void Bad_settings_are_refused_and_requests_find_their_category()
    {
        Assert.Throws<ArgumentException>(() => Roles.Clean("""{"targets":[{"provider":"nobody","model":"m"}]}"""));
        Assert.Throws<ArgumentException>(() => Roles.Clean("""{"temperature":9}"""));
        Assert.Equal(Role.Coder, Roles.For("corrige esse bug no código", false));
        Assert.Equal(Role.Coder, Roles.For("open index.html and fix it", true));
        Assert.Equal(Role.Smart, Roles.For("plan my week", true));
        Assert.Equal(Role.Fast, Roles.For("que horas são", false));
    }

    [Fact]
    public void A_skill_switched_off_is_no_longer_offered()
    {
        Tool[] Offered() => [.. Tools.For(k, k.Assistant, "t", "en", new Run(), (_, _) => { }, _ => { })];
        Assert.Contains(Offered(), t => t.Name == "file_write");
        Skills.Set(k, "file_write", false); Assert.DoesNotContain(Offered(), t => t.Name == "file_write");
        Skills.Set(k, "file_write", true); Assert.Contains(Offered(), t => t.Name == "file_write");
    }

    [Fact]
    public void The_settings_window_and_the_core_agree_on_the_field_names()
    {
        Set("ai.nvidia", "true");
        var sent = JsonNode.Parse(Json.Write(k.Cloud.Describe(Role.Coder)))!;
        Assert.Equal("coder", (string?)sent["role"]); Assert.Equal("nvidia", (string?)sent["config"]!["targets"]![0]!["provider"]);
        Assert.Equal(.95, (double)sent["config"]!["topP"]!); Assert.Equal(24000, (int)sent["config"]!["maxTokens"]!); Assert.NotNull(sent["state"]![0]!["vision"]);
        // what the window sends back, reordered, is what the core then uses
        var config = sent["config"]!.AsObject(); var targets = config["targets"]!.AsArray(); var first = targets[0]!; targets.RemoveAt(0); targets.Add(first);
        Set("ai.role.coder", Roles.Clean(config.ToJsonString()));
        var saved = Roles.Load(k.Settings, Role.Coder); Assert.Equal("nvidia", saved.Targets[^1].Provider); Assert.Equal(.95, saved.TopP);
    }
}
