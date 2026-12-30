// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

internal sealed class PluginAssets(NativePolicy policy) : IDisposable
{
    private const int Limit = 256 * 1024;
    private readonly Lazy<HttpClient> http = new(() => new HttpClient { Timeout = TimeSpan.FromSeconds(30) });

    public async Task<byte[]> SendAsync(HttpRequestMessage request, CancellationToken token = default)
    {

        if (!policy.AllowNetwork) throw new InvalidOperationException("Внешние запросы запрещены политикой проекта.");
        if (request.RequestUri is not { IsAbsoluteUri: true } uri || uri.Scheme is not ("https" or "http")) throw new ArgumentException("Требуется абсолютный HTTP(S) URL.");
        using var response = await http.Value.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > Limit) throw new InvalidDataException("Ответ больше 256 КиБ.");
        await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var target = new MemoryStream(); byte[] buffer = new byte[32768]; int read;
        while ((read = await source.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
        {
            if (target.Length + read > Limit) throw new InvalidDataException("Ответ больше 256 КиБ.");
            target.Write(buffer, 0, read);
        }
        return target.ToArray();
    }
    public void Dispose()
    {
        if (http.IsValueCreated) http.Value.Dispose();
    }
}
