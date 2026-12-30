// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using System.Diagnostics;
using Protocol = KNE.WorkerProtocol<KNE.SessionCheckpoint, KNE.Player.Native.PreviewDraft, KNE.RuntimeSnapshot, KNE.StorySnapshot, object>;
using KNE.Plugins.Sdk;
using Xunit;

namespace KNE.Player.Native.Tests;

public sealed class ExtensionReviewTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("kne-v2-").FullName;
    private readonly string grants = Directory.CreateTempSubdirectory("kne-consent-").FullName;
    private string Manifest => Path.Combine(root,"plugins","logic.kneplugin.json");
    private string Source => Path.Combine(root,"plugins","logic.lua");

    public ExtensionReviewTests()
    {
        Directory.CreateDirectory(Path.Combine(root,"plugins"));
        File.WriteAllText(Manifest,"""
            {"apiVersion":2,"id":"logic","source":"plugins/logic.lua","roles":["Editor","Worker"],
             "permissions":["Blocks"],"loadOnDemand":true,"contributions":[{"kind":"Block","id":"count"}]}
            """);
        File.WriteAllText(Source,"""
            function kne_invoke(id,action,payload)
                kne_set_state('{"count":1}')
                return "1"
            end
            """);
    }

    private ExtensionCatalog Inspect() => ExtensionCatalog.Inspect(root,ExtensionRole.Worker,"limited",b=>b);
    private Task Approve(ExtensionCatalog catalog,Func<bool> ask,string game="one") =>
        ExtensionCatalog.AuthorizeAsync([catalog],new(grants,game),(_,_)=>Task.FromResult(ask()),true);

    [Fact]
    public async Task DenialDoesNotRunOrPersistAndEachByteMatters()
    {
        var first=Inspect();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>first.StartAsync());
        await Assert.ThrowsAsync<OperationCanceledException>(()=>Approve(first,()=>false));
        Assert.Empty(Directory.GetFiles(grants));
        int asked=0;
        bool Allow() { asked++; return true; }
        await Approve(Inspect(),Allow);
        await Approve(Inspect(),Allow);
        Assert.Equal(1,asked);
        await Approve(Inspect(),Allow,"two");
        File.AppendAllText(Manifest," ");
        await Approve(Inspect(),Allow);
        File.WriteAllBytes(Source,[0xEF,0xBB,0xBF,..File.ReadAllBytes(Source)]);
        await Approve(Inspect(),Allow);
        Assert.Equal(4,asked);
        Assert.Single(Directory.GetFiles(Path.Combine(root,"plugins"),"*.json"));
    }

    [Fact]
    public async Task RejectReplacementDuringPromptAndAfterDeferredApproval()
    {
        await Assert.ThrowsAsync<InvalidDataException>(()=>Approve(Inspect(),()=>{File.AppendAllText(Source," ");return true;}));
        Assert.Empty(Directory.GetFiles(grants));
        var review=Inspect();
        await Approve(review,()=>true);
        var worker=Inspect();
        worker.Accept(review.Ticket());
        await using var active=await worker.StartAsync();
        File.AppendAllText(Source,"\nerror('must not execute')");
        Assert.Throws<UnauthorizedAccessException>(()=>Inspect().Accept(review.Ticket()));
        await Assert.ThrowsAsync<InvalidDataException>(()=>active.IncludeAsync("logic"));
    }

    [Fact]
    public async Task ReviewedBlockAndStateAreBoundToThisSession()
    {
        var review=Inspect();
        await Approve(review,()=>true);
        await using var session=await review.StartAsync();
        var data=JsonElement.Parse("{}");
        Assert.Equal(1,await session.ExecuteBlockAsync("count",data,1));
        var saved=await session.CaptureAsync(data);
        Assert.Equal(1,ExtensionSnapshot.Read(saved)["logic"].GetProperty("count").GetInt32());
        await session.RestoreAsync(data);
        Assert.Empty(ExtensionSnapshot.Read(await session.CaptureAsync(data)));
    }

    [Fact]
    public void V1AndPolicyViolationsAreRejectedBeforeExecution()
    {
        var v2=File.ReadAllText(Manifest);
        File.WriteAllText(Manifest,"{\"apiVersion\":1}");
        Assert.Contains("SDK v2",Assert.Throws<InvalidDataException>(()=>Inspect()).Message);
        File.WriteAllText(Manifest,v2.Replace("\"Blocks\"","\"Blocks\",\"Network\""));
        Directory.CreateDirectory(Path.Combine(root,"engine"));
        File.WriteAllText(Path.Combine(root,"engine","security.json"),"{\"allow_network\":false}");
        Assert.Contains("Network",Assert.Throws<InvalidOperationException>(()=>Inspect()).Message);
    }

    [Fact]
    public async Task EditorExamplesNeedTrustAndReturnRealControls()
    {
        foreach (var path in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory,"examples")))
            File.Copy(path,Path.Combine(root,"plugins",Path.GetFileName(path)));
        Assert.Throws<InvalidOperationException>(()=>ExtensionCatalog.Inspect(root,ExtensionRole.Editor,"limited",b=>b));
        var review=ExtensionCatalog.Inspect(root,ExtensionRole.Editor,"trusted",b=>b);
        var decisions=new List<bool>();
        await ExtensionCatalog.AuthorizeAsync([review],new(grants,"game"),(_,trust)=>
        {
            decisions.Add(trust);
            return Task.FromResult(true);
        },true);
        Assert.Single(decisions,t=>t);
        await using var active=await review.StartAsync();
        foreach(var id in new[]{"sample.demo.tab","sample.lua.tab"})
            Assert.Contains(await active.DescribeAsync(id,default),i=>i.Kind==ViewItemKind.Action);
    }

    [Fact]
    public async Task GameComponentRequiresSeparateTrustAndAPlayerGrant()
    {
        foreach (var path in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory,"component")))
            File.Copy(path,Path.Combine(root,"plugins",Path.GetFileName(path)));
        var catalog=ExtensionCatalog.Inspect(root,ExtensionRole.Player,"trusted",b=>b);
        var order=new List<bool>();
        await Assert.ThrowsAsync<OperationCanceledException>(()=>ExtensionCatalog.AuthorizeAsync([catalog],
            new(grants,"project"),(_,trust)=>{order.Add(trust);return Task.FromResult(trust);},true));
        Assert.Equal([true,false],order);
        Assert.Empty(Directory.GetFiles(grants));
        await Approve(catalog,()=>true);
        await using var player=await catalog.StartAsync();
        Assert.NotNull(await player.ComponentAsync("card",default));
    }

    [Fact]
    public async Task TrustIsSeparateFromGrantsAndBoundToTheBuildAndCode()
    {
        foreach (var path in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory,"examples"),"Demo.*"))
            File.Copy(path,Path.Combine(root,"plugins",Path.GetFileName(path)));
        var decisions=new List<bool>();
        async Task Review(string version,bool allow)
        {
            decisions.Clear();
            var review=ExtensionCatalog.Inspect(root,ExtensionRole.Editor,"trusted",b=>b);
            await ExtensionCatalog.AuthorizeAsync([review],new(grants,"game"),(_,trust)=>
            {
                decisions.Add(trust);
                return Task.FromResult(allow);
            },true,gameRevision:version);
        }
        await Assert.ThrowsAsync<OperationCanceledException>(()=>Review("a",false));
        Assert.Equal([true],decisions);
        await Review("a",true);
        Assert.Equal([true,false,false],decisions);
        await Review("a",false);
        Assert.Empty(decisions);
        await Review("b",true);
        Assert.Equal([true],decisions);
        File.AppendAllText(Path.Combine(root,"plugins","Demo.cs")," ");
        await Review("b",true);
        Assert.Equal([true,false],decisions);
    }

    [Fact]
    public void LongRequestPaginatesWithoutSkippingPathCharactersOrDefaultingToYes()
    {
        using var fonts=new KNE.Graphics.Typography.TextEngine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts));
        using var page=new KNE.Player.UI.LidaraPage(fonts,"Segoe UI","ru",()=>null);
        var theme=new KNE.Rendering.SceneTheme(Font:"Segoe UI");
        var text=string.Concat(Enumerable.Repeat("Каталог/🌐/расширение",240));
        var pages=page.ExtensionPrompts("Права расширения",text,"Разрешить",theme);
        Assert.True(pages.Length>1);
        Assert.Equal(text,string.Concat(pages.Select(p=>p.Single(i=>i.Id=="question").Text)));
        foreach(var items in pages)
        {
            page.Build("permission",items,theme,"no");
            Assert.Equal("no",page.FocusedAction);
            Assert.Equal(items==pages[^1]?"Разрешить":"Далее",items.Single(i=>i.Id=="yes").Text);
        }
    }

    [Fact]
    public async Task HeadlessWorkerRunsReviewedBlockAndReplaysWithoutExecutingItTwice()
    {
        var sample=Path.Combine(AppContext.BaseDirectory,"E-v2");
        foreach (var path in Directory.GetFiles(sample,"*",SearchOption.AllDirectories))
        {
            string target=Path.Combine(root,Path.GetRelativePath(sample,path));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(path,target,true);
        }
        var scene=Path.Combine(root,"game","scenes","main.krl");
        string source=File.ReadAllText(scene);
        foreach (string id in new[]{"profile","count"})
        {
            var invalid=new PreviewDraft("game/scenes/main.krl",source.Replace(id,"missing"),1,null,"main",true);
            Assert.Contains("missing",Assert.Throws<UnsupportedProjectException>(()=>new GameProject(root,invalid)).Message);
        }
        var project=new GameProject(root);
        var worker=project.Modules(ExtensionRole.Worker)!;
        var player=project.Modules(ExtensionRole.Player)!;
        await Approve(worker,()=>true);
        await Approve(player,()=>true);
        await using var forms=await player.StartAsync();
        Assert.Contains(await forms.DescribeAsync("profile",default),item=>item.Kind==ViewItemKind.Input);
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var start=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"KNE.Player.Native.exe"))
        {
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            UseShellExecute=false,CreateNoWindow=true,ArgumentList={"--worker",root}
        };
        using var child=Process.Start(start)!;
        try
        {
            var client=new Protocol.WorkerClient(child.StandardOutput,child.StandardInput);
            int screens=0;
            Task<Protocol.WorkerMessage> Call(Protocol.WorkerRequest request)=>client.ExchangeAsync(request,
                _=>{},(call,_)=>
                {
                    Assert.Equal("kne_show_extension",call.Operation);
                    Assert.Equal("profile",call.Arguments[0].GetString());
                    screens++;
                    return Task.FromResult(SystemReply.From(true));
                },limit.Token);
            var admission=JsonSerializer.Serialize(new {Revision=project.RevisionId,Grants=worker.Ticket()});
            var first=await Call(new(1,"prepare_opening",Text:admission));
            Assert.Null(first.Error);
            var next=await Call(new(2,"start"));
            Assert.Null(next.Error);
            Assert.Equal("Ready",next.Snapshot!.Story.Text);
            var point=(await Call(new(3,"checkpoint"))).Checkpoint!;
            Assert.Equal(1,ExtensionSnapshot.Read(point.State)["logic"].GetProperty("count").GetInt32());
            point=point with {State=ExtensionSnapshot.Merge(point.State,new Dictionary<string,JsonElement>
                {["inactive"]=JsonElement.Parse("[1,null]")})};
            Assert.Null((await Call(new(4,"restore",Checkpoint:point))).Error);
            var done=await Call(new(5,"advance"));
            Assert.Null(done.Error);
            Assert.Equal("Done",done.Snapshot!.Story.Text);
            var after=(await Call(new(6,"checkpoint"))).Checkpoint!;
            Assert.Equal(2,ExtensionSnapshot.Read(after.State)["inactive"].GetArrayLength());
            Assert.Null((await Call(new(7,"restore",Checkpoint:after))).Error);
            Assert.Equal(1,screens);
        }
        finally
        {
            child.StandardInput.Close();
            await child.WaitForExitAsync(limit.Token);
            Assert.True(child.ExitCode==0,await child.StandardError.ReadToEndAsync());
        }
    }

    public void Dispose()
    {
        Directory.Delete(root,true);
        Directory.Delete(grants,true);
    }
}
