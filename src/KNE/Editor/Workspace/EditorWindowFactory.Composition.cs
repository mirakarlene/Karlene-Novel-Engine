// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Workspaces;
using Microsoft.Extensions.DependencyInjection;

namespace KNE;

// Each editor owns its provider, including directly constructed windows.
// Do not pass the provider or IServiceScope into workspace or document code.
internal sealed class EditorComposition : IDisposable
{
    private readonly ServiceProvider root;
    internal WorkspaceSession<ProjectInfo, ScriptDocument> Session { get; }

    internal EditorComposition()
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => new CancellationTokenSource());
        services.AddSingleton(provider =>
        {
            var scopes = provider.GetRequiredService<IServiceScopeFactory>();
            return new WorkspaceSession<ProjectInfo, ScriptDocument>(
                () => new Lifetime(scopes.CreateScope()), project => project.Path, document => document.FilePath);
        });
        root = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        Session = root.GetRequiredService<WorkspaceSession<ProjectInfo, ScriptDocument>>();
    }

    public void Dispose() => root.Dispose();

    private sealed class Lifetime : IWorkspaceScope
    {
        private readonly IServiceScope scope;
        private readonly CancellationTokenSource cancellation;
        public CancellationToken Token { get; }

        internal Lifetime(IServiceScope scope)
        {
            this.scope = scope;
            cancellation = scope.ServiceProvider.GetRequiredService<CancellationTokenSource>();
            Token = cancellation.Token;
        }

        public void Dispose()
        {
            try { cancellation.Cancel(); }
            finally { scope.Dispose(); }
        }
    }
}
