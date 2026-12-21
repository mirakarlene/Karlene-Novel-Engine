// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Threading.Channels;

namespace KNE;

public static partial class WorkerProtocol<TCheckpoint, TDraft, TSnapshot, TReport, TTiming>
    where TCheckpoint : class where TDraft : class where TSnapshot : class where TReport : class where TTiming : class
{
    /// <summary>Single worker connection. The process owner decides how to handle parent loss.</summary>
    public sealed class WorkerServer(StreamReader requests, TextWriter responses,
        Func<WorkerMessage, IDisposable?>? serializing = null,
        Func<WorkerMessage, string, IDisposable?>? writing = null,
        Func<WorkerRequest, IDisposable?>? measuring = null)
    {
        private readonly BoundedLineReader reader = new(requests);
        private readonly Channel<WorkerRequest> queue = Channel.CreateBounded<WorkerRequest>(1);
        private readonly object outputLock = new();
        private readonly List<TTiming> stages = [];
        private DialogueJournalSnapshot? lastJournal;
        public long ActiveId { get; private set; }

        public async Task<WorkerRequest?> ReadRequestAsync(CancellationToken token = default)
        {
            var line = await reader.ReadLineAsync(token).ConfigureAwait(false);
            return line == null ? null : DecodeRequest(line);
        }

        public void Send(WorkerMessage message)
        {
            if (message.Type == "log" && message.Text is { Length: > 4096 } text)
                message = message with { Text = text[..4096] + "…" };
            // Debug notifications can arrive on a different thread. Never
            // interleave their JSON with a snapshot or a nested system call.
            lock (outputLock)
            {
                string payload;
                using (serializing?.Invoke(message)) payload = EncodeMessage(message);
                using (writing?.Invoke(message, payload))
                {
                    responses.WriteLine(payload);
                    if (responses is not StreamWriter { AutoFlush: true }) responses.Flush();
                }
            }
        }

        public void RecordTiming(TTiming stage)
        {
            lock (stages) if (stages.Count < 1536) stages.Add(stage);
        }

        private void Finish(WorkerMessage message)
        {
            // Trace producers can run concurrently during startup. Drain only
            // after the command has finished so the pipe does not skew timings.
            lock (stages)
            {
                if (stages.Count > 0)
                {
                    foreach (var batch in stages.Chunk(64))
                        Send(new("startup_timings", ActiveId, StartupTimings: batch));
                    stages.Clear();
                }
            }
            if (message.DialogueJournal is { } journal)
            {
                if (ReferenceEquals(journal, lastJournal)) message = message with { DialogueJournal = null };
                else lastJournal = journal;
            }
            Send(message);
        }

        public async Task<SystemReply> CallHostAsync(SystemCall call, CancellationToken token)
        {
            Send(new("system", ActiveId, SystemCall: call));
            // The dispatch loop is awaiting this turn, so only this callback
            // consumes the next slot. Never treat another turn as a reply.
            var reply = await queue.Reader.ReadAsync(token).ConfigureAwait(false);
            if (reply.Command != "system_result" || reply.Id != ActiveId || reply.SystemReply == null)
                throw new InvalidDataException("Нарушен порядок системных ответов.");
            return reply.SystemReply;
        }

        public async Task RunAsync(WorkerRequest first, Func<WorkerRequest, Task<WorkerMessage>> execute,
            Func<WorkerRequest, Exception, WorkerMessage> failure, Action<int> disconnected,
            CancellationToken token = default)
        {
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
            queue.Writer.TryWrite(first);
            // Keep reading independently even when script execution has blocked
            // or disabled the Lua hook. Only the host may terminate the process.
            var pump = Task.Run(() => ReadLoopAsync(disconnected, lifetime.Token));
            try
            {
                await foreach (var request in queue.Reader.ReadAllAsync(token).ConfigureAwait(false))
                {
                    ActiveId = request.Id;
                    using var timing = measuring?.Invoke(request);
                    try { Finish(await execute(request).ConfigureAwait(false)); }
                    catch (Exception error) when (!token.IsCancellationRequested)
                    {
                        Finish(failure(request, error));
                    }
                }
            }
            finally
            {
                lifetime.Cancel();
                await pump.ConfigureAwait(false);
            }
        }

        private async Task ReadLoopAsync(Action<int> disconnected, CancellationToken token)
        {
            try
            {
                while (await ReadRequestAsync(token).ConfigureAwait(false) is { } request)
                    await queue.Writer.WriteAsync(request, token).ConfigureAwait(false);
                disconnected(0);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception error)
            {
                try { Send(new("fatal", Error: error.Message)); }
                finally { disconnected(1); }
            }
            finally { queue.Writer.TryComplete(); }
        }
    }
}
