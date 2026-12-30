// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE.Editor.UI;

using Lidara.UI.Core;

internal sealed record RecentItem(string Path,string Label,string Time,bool Available,string? Image);
internal sealed record WorkspaceTab(string Id,string Title);
internal sealed record WorkspaceState(bool Home,string Title,RecentItem[] Recent,WorkspaceTab[] Tabs);

internal sealed partial class BrowserPanel
{
    private WorkspaceState? shell;
    internal string? Decoration { get; set; }
    internal bool WelcomeVisible=>shell?.Home==true && Sheet==null && Decoration!=null;
    private int firstRecent,recentPage,firstTab;
    internal Action<string,string?>? Command { get; set; }

    internal void Mount(WorkspaceState next)
    {
        if (shell?.Home != next.Home)
        {
            Cancel();
            menu = null;
            Scenes = null;
            firstRecent = firstTab = 0;
            epoch++;
        }
        shell = next;
        Layout();
    }

    private void PageRecent(int delta)
    {
        firstRecent += delta;
        Layout();
    }

    private void ActionButton(string action,string label,double x,double y,double width,double height=36)
    {
        double left = Math.Max(0,(width-metrics.Measure(label,14).Width)/2);
        // Quantize only the label inset, preserving the button origin and hit area.
        double scale = View.Projection.Scale;
        left = Math.Max(0, Math.Round(left * scale) / scale);
        parts.Add(Node(action,new(x,y,width,height),role:"button",click:() => Command!(action,null),
            fill:action == "new" ? Accent : Surface,stroke:0xff686079,name:label,
            children:[Node("caption",new(left,(height-20)/2,width-left,20),label,
                color:Available?.Invoke(action)==false ? Muted : action == "new" ? Background : Foreground)]));
    }

    private void Welcome(double w,double h)
    {
        var state = shell!;
        recentPage = Math.Min(4,(int)((h-306)/84));
        firstRecent = Offset(firstRecent,recentPage,state.Recent.Length,-1);
        double x = w/2-340, y = (h-306-84*Math.Min(recentPage,state.Recent.Length))/2;
        parts.Add(Node("logo",new(w/2-480,y,960,125),image:"logo",name:"Karlene Novel Engine"));
        double offset = Math.Max(0,(w-metrics.Measure(state.Title,23).Width)/2);
        parts.Add(Node("greeting",new(offset,y+137,w-offset,34),state.Title,size:23));
        ActionButton("new","Создать проект",x+60,y+195,154,44);
        ActionButton("file.open","Открыть проект",x+224,y+195,150,44);
        ActionButton("general.settings","Настройки",x+384,y+195,120,44);
        ActionButton("general.help","Помощь",x+514,y+195,106,44);
        parts.Add(Node("heading",new(x+15,y+259,640,26),"Последние проекты",size:16));
        for (int i=firstRecent;i<Math.Min(firstRecent+recentPage,state.Recent.Length);i++)
        {
            var row = state.Recent[i];
            double top = y+290+(i-firstRecent)*84;
            int indent = row.Image == null ? 10 : 60;
            uint ink = row.Available ? Foreground : Muted;
            parts.Add(Node("recent/"+row.Path,new(x+5,top,632,78),role:"button",
                click:() => Command!("recent",row.Path),fill:row.Available ? Surface : Background,
                stroke:0xff686079,name:row.Label+" · "+row.Path+" · "+row.Time,children:[
                    Node("icon",new(10,19,40,40),image:row.Image),
                    Node("name",new(indent,7,620-indent,21),Fit(row.Label,620-indent),color:ink),
                    Node("path",new(indent,30,620-indent,21),Fit(row.Path,620-indent),color:ink),
                    Node("time",new(indent,54,620-indent,18),row.Time,color:Muted,size:11)]));
            Button("forget/"+row.Path,new(x+643,top,32,78),"×",() => Command!("forget",row.Path),
                name:"Убрать из списка · "+row.Label);
        }
        if (WorkTime.Length+Status.Length != 0) parts.Add(Node("status",new(8,h-24,w-16,24),Fit(WorkTime+Status,w-16),"status"));
        Root.SetContent(Node("welcome/"+epoch,new(0,0,w,h),role:"group",name:"Karlene Novel Engine",
            fill:WelcomeVisible?null:Palette?.Background??0xff241e32,children:parts.ToArray()));
        Root.TryPresent();
    }

    private void ProjectChrome(double w,double h)
    {
        parts.Add(Node("title",new(0,0,w-826,40),Fit(shell!.Title,(w-826)*14/24),size:24));
        ActionButton("project","Параметры проекта",w-814,0,164);
        ActionButton("scene","Параметры сцены",w-642,0,154);
        ActionButton("appearance","Оформление",w-480,0,130);
        ActionButton("translations","Диалоги / переводы",w-342,0,168);
        Button("navigator",new(w-166,0,166,36),"Навигатор сцен",Navigate,Scenes != null);
        // Keep the navigator's own tab and both scroll controls outside
        // the document hit rectangles even at the minimum window width.
        int x = Scenes == null ? 228 : 430;
        int count = Math.Max(1,(int)((w-x-80)/200));
        var tabs = shell.Tabs;
        firstTab = Offset(firstTab,count,tabs.Length,-1);
        if (firstTab > 0) Button("earlier",new(x,52,36,36),"←",() => { firstTab--; Layout(); },name:"Предыдущие вкладки");
        if (tabs.Length > count) x += 40;
        for (int i=firstTab;i<Math.Min(firstTab+count,tabs.Length);i++,x+=200)
        {
            var tab = tabs[i];
            Button("document/"+tab.Id,new(x,52,160,36),Fit(tab.Title,143),() => Command!("document",tab.Id),tab.Id == Testing || tab.Id == Code?.Id || tab.Id == Debug?.Id || tab.Id == Extension?.Id || tab.Id == Analysis?.Id && ShowingAnalysis,name:tab.Title);
            Button("dismiss/"+tab.Id,new(x+160,52,34,36),"×",() => Command!("dismiss",tab.Id),name:"Закрыть "+tab.Title);
        }
        if (firstTab+count < tabs.Length)
            Button("later",new(x,52,36,36),"→",() => { firstTab++; Layout(); },name:"Следующие вкладки");

        double bottom = h-116;
        ActionButton("home","Главный экран",0,bottom,130);
        ActionButton("file.save_all","Сохранить всё",136,bottom,130);
        ActionButton("file.new","Создать файл",278,bottom,126);
        ActionButton("import","Импорт файла",410,bottom,126);
        bool wrap = w < 1110;
        ActionButton("navigation.files","Список файлов",wrap ? 0 : 548,wrap ? bottom+42 : bottom,132);
        ActionButton("navigation.refresh","Обновить",wrap ? 138 : 686,wrap ? bottom+42 : bottom,106);
        ActionButton("debug.analyze","Анализ проекта",w-302,bottom,142);
        ActionButton("debug.run","Запустить проект",w-154,bottom,154);
        if (ExtensionsEnabled) ActionButton("extensions","Расширения",278,bottom+42,140);
        ActionButton("debug.build","Собрать релиз",w-154,bottom+42,154);
    }

    internal void Navigate()
    {
        if (Scenes != null) Focus("map");
        else send(Model.Request(BrowserVerb.Refresh,""));
    }

    internal bool AllowTesting { get; set; }
    internal string? Testing { get; private set; }

    internal void PresentTesting(string id)
    {
        ShowFiles();
        Cancel();
        Root.Input.ClearFocus();
        Testing=id;
        firstTab=Math.Max(0,Array.FindIndex(shell!.Tabs,t=>t.Id==id));
        Layout();
    }

    internal void ShowFiles()
    {
        if (Testing!=null || ShowingAnalysis || Extension != null || Code!=null || Debug!=null) { Testing=null; Code=null; Debug=null; debugControls=null; ShowingAnalysis = false; Extension = null; Layout(); }
        if (Scenes != null) CloseTab();
    }
}
