// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using Xunit;
using Wire = KNE.WorkerProtocol<string, string, string, string, string>;

namespace KNE.Tests.Phase3;

public sealed class IpcTests
{
    [Theory]
    [InlineData(15_999_999, true, true)]
    [InlineData(16_000_000, false, true)]
    [InlineData(16_000_000, true, false)]
    [InlineData(16_000_001, false, false)]
    public async Task GameChannelCountsCrBeforeTrimmingInBothDirections(int length, bool crlf, bool valid)
    {
        static StreamReader Line(string json, int length, bool crlf) =>
            new(new MemoryStream(Encoding.UTF8.GetBytes(json.PadRight(length) + (crlf ? "\r\n" : "\n"))));

        using var request = Line(Wire.EncodeRequest(new(7, "start")), length, crlf);
        var server = new Wire.WorkerServer(request, TextWriter.Null);
        if (valid) Assert.Equal("start", (await server.ReadRequestAsync())!.Command);
        else await Assert.ThrowsAsync<InvalidDataException>(() => server.ReadRequestAsync());

        using var response = Line(Wire.EncodeMessage(new("result", 7, Snapshot: "OK")), length, crlf);
        var client = new Wire.WorkerClient(response, TextWriter.Null);
        Task<Wire.WorkerMessage> Exchange() => client.ExchangeAsync(new(7, "start"), _ => { },
            (_, _) => throw new NotSupportedException(), default);
        if (valid) Assert.Equal("OK", (await Exchange()).Snapshot);
        else await Assert.ThrowsAsync<InvalidDataException>(Exchange);
    }

    [Fact]
    public void HostPayloadsKeepTheOriginalJsonShape()
    {
        // Compare with raw fields, not just a round trip through the new types.
        var request = new WorkerRequest(13, "start_preview", EditorSource: new("game/main.lua", "return 1"));
        using var sent = JsonDocument.Parse(EncodeRequest(request));
        Assert.Equal("""{"FilePath":"game/main.lua","Source":"return 1","EntryFunction":null,"StepCommands":true,"SceneTest":false,"Seed":null,"LuaDebug":false}""",
            sent.RootElement.GetProperty("EditorSource").GetRawText());
        Assert.Equal(request, DecodeRequest(EncodeRequest(request)));

        const string failure = """
            {"Type":"error","Id":13,"Text":null,"Snapshot":null,"Checkpoint":null,"Error":"bad","ErrorType":"IOException","Report":{"ProjectName":"demo","ProjectTitle":"Demo","ProjectPath":"demo","OccurredAt":"2026-01-01T00:00:00+00:00","OperatingSystem":"Windows","DeviceName":"host","Architecture":"X64","ErrorType":"IOException","Message":"bad","File":"main.lua","Line":5,"Details":"","Operation":"start","TransitionFailure":true,"PluginFailure":false,"Frame":null},"InputHandled":false,"SystemCall":null}
            """;
        var message = DecodeMessage(failure);
        Assert.True(message.Report!.TransitionFailure);
        Assert.Equal(failure, EncodeMessage(message));
    }

    [Fact]
    public async Task WorkerSkipsAutomaticCheckpointButRejectsExplicitCaptureOfInvalidState()
    {
        using var project = new TempProject();
        project.Write("game/scenes/main.krl", "function main() state.bad = function() end; d(nil, 'visible') end");
        var logs = new List<string>();
        await using var session = new ProcessGameSession(await project.LoadAsync(), logs.Add);
        await session.StartAsync();
        Assert.Equal("visible", session.Story.Text);
        Assert.Contains(logs, line => line.Contains("Сохранение недоступно"));
        var error = await Record.ExceptionAsync(() => session.CaptureCheckpointAsync());
        Assert.NotNull(error);
        Assert.Contains("state", error.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.AdvanceAsync());
    }

    // Split both directions inside UTF-8 and JSON tokens while leaving the
    // writer open. A read that waits for a full buffer will deadlock here.
    private sealed class Fragmented(Stream stream) : Stream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) =>
            stream.ReadAsync(buffer[..Math.Min(3, buffer.Length)], token);
        protected override void Dispose(bool disposing) { if (disposing) stream.Dispose(); base.Dispose(disposing); }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() { }
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private static (StreamReader, StreamWriter) Link()
    {
        var pipe = new Pipe();
        return (new(new Fragmented(pipe.Reader.AsStream())), new(pipe.Writer.AsStream(), new UTF8Encoding(false)) { AutoFlush = true });
    }

    private static Wire.WorkerMessage Failure(Wire.WorkerRequest request, Exception error) =>
        new("error", request.Id, Error: error.Message, ErrorType: error.GetType().Name);

    [Fact]
    public async Task DuplexCarriesDraftTimingsLogsJournalAndNestedSystemRepliesInOrder()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var (input, requests) = Link();
        var (responses, output) = Link();
        using var read = input;
        using var write = requests;
        using var receive = responses;
        using var send = output;
        var client = new Wire.WorkerClient(responses, requests);
        var server = new Wire.WorkerServer(input, output);
        var journal = new DialogueJournalSnapshot(new(1, 100), 1, [new(1, "", "Мира", false)]);
        var events = new List<Wire.WorkerMessage>();
        int disconnected = -1;
        async Task<Wire.WorkerMessage> Execute(Wire.WorkerRequest request)
        {
            if (request.Command == "inspect_opening")
            {
                for (int i = 0; i < 1600; i++) server.RecordTiming(i.ToString());
                server.Send(new("log", Text: new string('я', 4100)));
                return new("result", request.Id, Opening: new(request.EditorSource!, false));
            }
            if (request.Command == "prepare_opening") return new("result", request.Id);
            if (request.Command == "unknown") throw new InvalidDataException("unknown");
            server.Send(new("debug_paused"));
            var reply = await server.CallHostAsync(new("read", JsonSerializer.SerializeToElement("⛄")), limit.Token);
            server.Send(new("debug_running"));
            server.Send(new("variables", request.Id, Snapshot: "данные"));
            return new("result", request.Id, Snapshot: reply.Error ?? reply.Value.GetString(), DialogueJournal: journal);
        }

        Task<Wire.WorkerMessage> Call(long id, string command) => client.ExchangeAsync(
            new(id, command, EditorSource: id == 1 ? "черновик" : null), events.Add,
            (call, _) => Task.FromResult(id switch
            {
                3 => SystemReply.From(call.Arguments.GetString()),
                4 => SystemReply.Failure("отказ"),
                _ => throw new IOException("сбой")
            }), limit.Token);

        var opening = Call(1, "inspect_opening");
        var first = await server.ReadRequestAsync(limit.Token);
        var serving = server.RunAsync(first!, Execute, Failure, code => disconnected = code, limit.Token);
        Assert.Equal("черновик", (await opening).Opening!.EntryPath);
        Assert.Equal(new string('я', 4096) + "…", events[0].Text);
        var chunks = events.Skip(1).ToArray();
        Assert.Equal(24, chunks.Length);
        Assert.All(chunks, part => Assert.Equal(64, part.StartupTimings!.Length));
        Assert.Equal(Enumerable.Range(0, 1536).Select(i => i.ToString()), chunks.SelectMany(m => m.StartupTimings!));
        events.Clear();
        Assert.Null((await Call(2, "prepare_opening")).Snapshot);
        var result = await Call(3, "start");
        Assert.Equal("⛄", result.Snapshot);
        Assert.Equal("Мира", Assert.Single(result.DialogueJournal!.Entries).Text);
        Assert.Equal(["debug_paused", "debug_running", "variables"], events.Select(message => message.Type));
        var denied = await Call(4, "advance");
        Assert.Null(denied.DialogueJournal);
        Assert.Equal("отказ", denied.Snapshot);
        Assert.Equal("Мета и система: сбой", (await Call(5, "advance")).Snapshot);
        Assert.Equal("unknown", (await Call(6, "unknown")).Error);
        requests.Close();
        await serving.WaitAsync(limit.Token);
        Assert.Equal(0, disconnected);
    }

    [Theory]
    [InlineData("result", 8, "wrong")]
    [InlineData("system", 7, null)]
    [InlineData("startup_timings", 7, null)]
    [InlineData("result", 7, null)]
    [InlineData("unknown", 7, "unexpected")]
    public async Task ClientRejectsMalformedEnvelope(string kind, long id, string? snapshot)
    {
        var payload = Wire.EncodeMessage(new(kind, id, Snapshot: snapshot));
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadReply(payload));
    }

    private static async Task ReadReply(string line)
    {
        using var reader = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(line)));
        var client = new Wire.WorkerClient(reader, TextWriter.Null);
        await client.ExchangeAsync(new(7, "start"), _ => { }, (_, _) => throw new NotSupportedException(), default);
    }

    [Fact]
    public async Task CorruptJsonFatalAndEofAreNotGameErrors()
    {
        Assert.Throws<JsonException>(() => Wire.DecodeRequest("{"));
        Assert.Throws<InvalidDataException>(() => Wire.DecodeRequest("null"));
        await Assert.ThrowsAsync<JsonException>(() => ReadReply("}"));
        await Assert.ThrowsAsync<IOException>(() => ReadReply(""));
        var fatal = await Assert.ThrowsAsync<IOException>(() => ReadReply(Wire.EncodeMessage(new("fatal", Error: "fatal"))));
        Assert.Equal("fatal", fatal.Message);
    }

    [Theory]
    [InlineData(9, "advance")]
    [InlineData(8, "system_result")]
    [InlineData(9, "system_result", true)]
    public async Task ServerRequiresReplyToTheActiveSystemCall(long id, string command, bool missing = false)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        string payload = Wire.EncodeRequest(new(id, command, SystemReply: missing ? null : SystemReply.From(true)));
        using var input = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(payload)));
        using var output = new StringWriter();
        var server = new Wire.WorkerServer(input, output);
        await server.RunAsync(new(9, "input"), async request =>
        {
            await server.CallHostAsync(new("write", JsonSerializer.SerializeToElement(1)), limit.Token);
            return new("result", request.Id, Snapshot: "unexpected");
        }, Failure, _ => { }, limit.Token);
        var messages = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Select(Wire.DecodeMessage).ToArray();
        Assert.Equal(["system", "error"], messages.Select(m => m.Type));
        Assert.Equal("Нарушен порядок системных ответов.", messages[1].Error);
    }

    [Fact]
    public async Task CancellationWhileWaitingForSystemDoesNotIssueAnotherTurn()
    {
        var payload = Wire.EncodeMessage(new("system", 1, SystemCall: new("wait", JsonSerializer.SerializeToElement(1))));
        using var reader = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(payload)));
        using var output = new StringWriter();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var client = new Wire.WorkerClient(reader, output);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<Wire.WorkerMessage> Call() => client.ExchangeAsync(new(1, "start"), _ => { }, async (_, token) =>
        {
            entered.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            return SystemReply.From(false);
        }, stop.Token);
        var pending = Call();
        await entered.Task.WaitAsync(stop.Token);
        await Assert.ThrowsAsync<InvalidOperationException>(Call);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(Wire.EncodeRequest(new(1, "start")) + Environment.NewLine, output.ToString());
    }
}
