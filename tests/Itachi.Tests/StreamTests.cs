using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Itachi.Core;
using Itachi.Core.Guardian;
using Itachi.Service;

namespace Itachi.Tests;

/// <summary>Speaking while the model writes, and changing several files as one task.</summary>
public sealed class StreamTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "itachi-stream-" + Guid.NewGuid().ToString("n"));
    public StreamTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    static (SpeechStream Stream, List<string> Said) Voice(bool economical = false)
    {
        var said = new List<string>();
        return (new SpeechStream(async s => { await foreach (var p in s.Pieces(economical)) lock (said) said.Add(p); }), said);
    }

    [Fact]
    public async Task Sentences_go_out_as_they_are_written_and_nothing_is_said_twice()
    {
        var (s, said) = Voice(); using var _ = s;
        s.Push("Claro, senhor. O sistema"); Assert.True(s.Started);
        s.Push(" está pronto. Versão 3.5 ativa");
        await s.Finish("Claro, senhor. O sistema está pronto. Versão 3.5 ativa.");
        Assert.Equal("Claro, senhor. O sistema está pronto. Versão 3.5 ativa.", string.Join(" ", said));
    }

    [Fact]
    public async Task A_claim_of_having_done_something_waits_for_the_check()
    {
        var (s, said) = Voice(); using var _ = s;
        s.Push("Um momento. Criei o arquivo para você. Mais alguma coisa? ");
        await Task.Delay(200); Assert.Equal(["Um momento."], said);
        await s.Finish("Ainda não fiz isso."); Assert.Equal("Um momento. Ainda não fiz isso.", string.Join(" ", said));
    }

    [Fact]
    public async Task A_voice_that_counts_requests_gets_the_rest_in_one_piece()
    {
        var (s, said) = Voice(economical: true); using var _ = s;
        foreach (var w in new[] { "Primeira. ", "Segunda. ", "Terceira. ", "Quarta. " }) { s.Push(w); await Task.Delay(40); }
        await s.Finish("Primeira. Segunda. Terceira. Quarta."); Assert.Equal(["Primeira.", "Segunda. Terceira. Quarta."], said);
    }

    static MemoryStream Sse(params string[] deltas) => new(Encoding.UTF8.GetBytes(string.Concat(deltas.Select(d => $"data: {{\"choices\":[{{\"delta\":{d}}}]}}\n\n")) + "data: [DONE]\n\n"));

    [Fact]
    public async Task A_streamed_answer_is_put_back_together_tool_calls_included()
    {
        var heard = new List<string>();
        var d = await CloudMind.Assemble(Sse("""{"content":"Olá, "}""", """{"content":"senhor."}""",
            """{"tool_calls":[{"index":0,"id":"a","function":{"name":"press","arguments":"{\"label\":"}}]}""",
            """{"tool_calls":[{"index":0,"function":{"arguments":"\"8\"}"}}]}""",
            """{"tool_calls":[{"index":1,"id":"b","function":{"name":"keys","arguments":"{}"}}]}"""), heard.Add, default);
        var m = d.GetProperty("choices")[0].GetProperty("message");
        Assert.Equal("Olá, senhor.", m.Str("content")); Assert.Equal(["Olá, ", "senhor."], heard);
        Assert.Equal("{\"label\":\"8\"}", m.GetProperty("tool_calls")[0].GetProperty("function").Str("arguments")); Assert.Equal(2, m.GetProperty("tool_calls").GetArrayLength());
    }

    [Fact]
    public async Task A_stream_that_stops_early_is_a_failure_not_an_answer()
    {
        var cut = new MemoryStream(Encoding.UTF8.GetBytes("data: {\"choices\":[{\"delta\":{\"content\":\"meia\"}}]}\n\n"));
        await Assert.ThrowsAsync<IOException>(() => CloudMind.Assemble(cut, _ => { }, default));
    }

    [Fact]
    public async Task The_reply_is_spoken_before_the_model_has_finished()
    {
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); l.Start(); var port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        using var web = new HttpListener(); web.Prefixes.Add($"http://127.0.0.1:{port}/"); web.Start();
        var release = new TaskCompletionSource(); var asked = "";
        var server = Task.Run(async () =>
        {
            var c = await web.GetContextAsync(); asked = await new StreamReader(c.Request.InputStream).ReadToEndAsync();
            c.Response.ContentType = "text/event-stream"; c.Response.SendChunked = true;
            async Task Send(string s) { await c.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(s)); await c.Response.OutputStream.FlushAsync(); }
            await Send("data: {\"choices\":[{\"delta\":{\"content\":\"Primeira frase. \"}}]}\n\n");
            await release.Task;
            await Send("data: {\"choices\":[{\"delta\":{\"content\":\"Segunda.\"},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n");
            c.Response.Close();
        });
        using var k = new Kernel(Path.Combine(_dir, "data"), minds: x => [x.Cloud]);
        foreach (var (key, v) in new[] { ("cloud.provider", "custom"), ("cloud.url", $"http://127.0.0.1:{port}/v1"), ("cloud.model.custom", "m"), ("mind.cloud", "true") }) k.Settings.Set(key, v, Origin.Owner);
        var (s, said) = Voice(); using var _ = s;
        var thinking = k.Cortex.Think("system", [("user", "oi")], [], false, false, null, default, spoken: s);
        for (var i = 0; i < 100 && said.Count == 0; i++) await Task.Delay(30);
        Assert.Equal(["Primeira frase."], said); Assert.False(thinking.IsCompleted);
        release.SetResult(); var t = await thinking; await s.Finish(t.Text); await server;
        Assert.Equal(["Primeira frase.", "Segunda."], said); Assert.Contains("\"stream\":true", asked);
    }

    [Fact]
    public async Task Several_files_take_one_approval_and_one_undo_or_nothing_is_written()
    {
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); l.Start(); var port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        using var web = new HttpListener(); web.Prefixes.Add($"http://127.0.0.1:{port}/"); web.Start();
        _ = Task.Run(async () =>
        {
            while (web.IsListening)
                try
                {
                    var c = await web.GetContextAsync(); var body = await new StreamReader(c.Request.InputStream).ReadToEndAsync();
                    var file = body.Contains("File: ") && body.Split("File: ")[1].Split("\\n")[0].EndsWith("b.js") ? "B" : "A";
                    c.Response.ContentType = "application/json";
                    await c.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(Json.Write(new { choices = new[] { new { message = new { content = $"// {file}\n<<<ITACHI_END>>>" } } } }))); c.Response.Close();
                }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; }
        });
        var work = Path.Combine(_dir, "projeto"); Directory.CreateDirectory(work);
        using var k = new Kernel(Path.Combine(_dir, "data"), minds: x => [x.Cloud]);
        foreach (var (key, v) in new[] { ("cloud.provider", "custom"), ("cloud.url", $"http://127.0.0.1:{port}/v1"), ("cloud.model.custom", "m"), ("mind.cloud", "true"), ("files.folders", work) }) k.Settings.Set(key, v, Origin.Owner);
        var a = Path.Combine(work, "a.js"); var b = Path.Combine(work, "b.js"); File.WriteAllText(a, "antigo\n");
        var id = "";
        var tool = Tools.For(k, k.Assistant, "t", "en", new Run(), (x, _) => id = x, _ => { }).Single(t => t.Name == "project_write");
        var args = JsonSerializer.SerializeToElement(new { goal = "teste", changes = new[] { new { path = a, instructions = "x" }, new { path = b, instructions = "y" } } });

        await tool.Run(args, default);
        Assert.NotEqual("", id); Assert.Equal("antigo\n", File.ReadAllText(a)); Assert.False(File.Exists(b));
        await k.Assistant.Decide(id, true);
        Assert.Equal("// A\n", File.ReadAllText(a)); Assert.Equal("// B\n", File.ReadAllText(b));
        await k.Assistant.Ask("undo", speak: false);
        Assert.Equal("antigo\n", File.ReadAllText(a)); Assert.False(File.Exists(b));

        // the second file changes while the owner is still looking: the first one must not be left changed
        id = ""; await tool.Run(args, default); File.WriteAllText(b, "outro\n");
        await k.Assistant.Decide(id, true);
        Assert.Equal("antigo\n", File.ReadAllText(a)); Assert.Equal("outro\n", File.ReadAllText(b));
    }
}
