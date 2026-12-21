// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

public static partial class WorkerProtocol<TCheckpoint, TDraft, TSnapshot, TReport, TTiming>
    where TCheckpoint : class where TDraft : class where TSnapshot : class where TReport : class where TTiming : class
{
    /// <summary>One exchange at a time. The owner supplies and closes both streams.</summary>
    public sealed class WorkerClient(StreamReader responses, TextWriter requests)
    {
        private readonly BoundedLineReader reader = new(responses);
        private int busy;

        private async Task WriteAsync(WorkerRequest request, CancellationToken token)
        {
            await requests.WriteLineAsync(EncodeRequest(request).AsMemory(), token).ConfigureAwait(false);
            await requests.FlushAsync(token).ConfigureAwait(false);
        }

        public async Task<WorkerMessage> ExchangeAsync(WorkerRequest request, Action<WorkerMessage> notify,
            Func<SystemCall, CancellationToken, Task<SystemReply>> system, CancellationToken token,
            Func<IDisposable?>? writing = null, Func<IDisposable?>? reading = null)
        {
            // A nested system_result is part of this turn. Another caller must
            // never read its response or enqueue a competing command.
            if (Interlocked.Exchange(ref busy, 1) != 0)
                throw new InvalidOperationException("Предыдущий запрос Lua ещё выполняется.");
            try
            {
                using (writing?.Invoke())
                    await WriteAsync(request, token).ConfigureAwait(false);
                using var incoming = reading?.Invoke();
                while (true)
                {
                    var line = await reader.ReadLineAsync(token).ConfigureAwait(false)
                        ?? throw new IOException("Рабочий процесс Lua завершился неожиданно.");
                    var message = DecodeMessage(line);
                    // Debug and log messages may be emitted outside the active
                    // command. Keep their original uncorrelated IDs on the wire.
                    if (message.Type is "log" or "debug_paused" or "debug_running" or "variables")
                    {
                        notify(message);
                        continue;
                    }
                    if (message.Type == "fatal") throw new IOException(message.Error);
                    if (message.Id != request.Id) throw new InvalidDataException("Нарушен порядок ответов Lua.");
                    switch (message.Type)
                    {
                        case "startup_timings" when message.StartupTimings != null:
                            notify(message);
                            break;
                        case "system" when message.SystemCall is { } call:
                            SystemReply reply;
                            try { reply = await system(call, token).ConfigureAwait(false); }
                            catch (Exception error) when (error is not OperationCanceledException)
                            {
                                reply = SystemReply.Failure("Мета и система: " + error.Message);
                            }
                            await WriteAsync(new(request.Id, "system_result", SystemReply: reply), token).ConfigureAwait(false);
                            break;
                        case "error":
                        case "result" when message.Snapshot != null || request.Command is "inspect_opening" or "prepare_opening":
                            return message;
                        default:
                            throw new InvalidDataException("Некорректный ответ Lua.");
                    }
                }
            }
            finally { Volatile.Write(ref busy, 0); }
        }
    }
}
