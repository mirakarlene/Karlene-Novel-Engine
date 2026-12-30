// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed partial class BrowserPanel
{
    private string FolderLabel(string path,double width)
    {
        if (metrics.Measure(path,14).Width <= width) return path;
        var suffix = Path.DirectorySeparatorChar+Path.GetFileName(path);
        double prefix = width-metrics.Measure(suffix,14).Width;
        return prefix > 40 ? Fit(path,prefix)+suffix : Fit(path,width);
    }

    private void Browser(UiRect r,bool reveal)
    {
        double heading = Math.Max(38,metrics.Shape(Intro,14,r.Width)?.Metrics.Height ?? 56);
        parts.Add(Node("intro",new(r.X,r.Y,r.Width,heading),Intro,wrap:true,color:Muted));
        double x = r.X, y = r.Y+heading+12, end = r.X+r.Width;
        if (Model.Folder != "")
        {
            Button("back",new(x,y,90,34),"← Назад",Back);
            x += 100;
        }
        string path = Path.Combine(Model.RootPath,Model.Folder);
        parts.Add(Node("directory",new(x,y,end-x-190,34),FolderLabel(path,end-x-206),fill:Background,
            padding:7,name:"Текущая папка проекта · "+path));
        Button("tiles",new(end-180,y,84,34),"Плитки",() => ViewMode(false),!Model.Table);
        Button("table",new(end-92,y,92,34),"Таблица",() => ViewMode(true),Model.Table);
        y += 44;
        var entries = Model.Files;
        double unit = (r.Width-194)/4;
        if (Model.Table)
        {
            void Header(BrowserOrder order,double left,double width,string title) =>
                Button("sort/"+order,new(left,y,width,34),title+(Model.Sort == order ? Model.Descending ? " ↓" : " ↑" : ""),
                    () => { Model.Order(order); Layout(true); });
            Header(BrowserOrder.Name,r.X,unit,"Имя файла");
            Header(BrowserOrder.Path,r.X+unit,2*unit,"Путь");
            Header(BrowserOrder.Kind,r.X+3*unit,unit,"Тип");
            parts.Add(Node("actions",new(r.X+4*unit,y,180,34),"Действия",fill:Surface,padding:7));
            y += 36;
        }
        double height = r.Y+r.Height-y;
        // Size tiles for the longest name in this directory. The model
        // computes the bound when the projection changes, never on scroll.
        int pitch = Model.Table ? 38 : Math.Clamp(96+20*((Model.LongestName+13)/14),128,Math.Clamp((int)height,128,296));
        columns = Model.Table ? 1 : Math.Max(1,(int)((r.Width-12)/158));
        filePage = Math.Max(1,(int)(height/pitch));
        int count = (entries.Length+columns-1)/columns;
        int index = reveal ? Array.FindIndex(entries,f => f.Path == Model.Selected) : -1;
        firstFile = Offset(firstFile,filePage,count,index < 0 ? -1 : index/columns);
        List<UiElement> rows = [];
        for (int i=firstFile*columns;i<Math.Min(entries.Length,(firstFile+filePage)*columns);i++)
        {
            var item = entries[i];
            bool selected = Model.Selected == item.Path;
            double left = i%columns*158+4, top = (i/columns-firstFile)*pitch;
            string key = "file/"+item.Path;
            string icon = "icon/"+item.Path;
            Icons[icon] = item;
            var content = new List<UiElement>();
            if (Model.Table)
            {
                content.Add(Node(icon,new(4,8,20,20),image:icon));
                content.Add(Node("name",new(32,8,unit-35,22),Fit(item.Name,unit-35)));
                content.Add(Node("path",new(unit,8,2*unit-5,22),Fit(item.Path,2*unit-5)));
                content.Add(Node("type",new(3*unit,8,unit-5,22),Fit(item.Kind,unit-5)));
            }
            else
            {
                content.Add(Node(icon,new(51,8,48,48),image:icon));
                var label = item.Name;
                if (metrics.Shape(label,14,134)?.Metrics.Height > pitch-78)
                {
                    int low = 0, high = label.Length;
                    while (low+1 < high)
                    {
                        int mid = (low+high)/2;
                        if (metrics.Shape(label[..mid]+"…",14,134)?.Metrics.Height <= pitch-78) low = mid;
                        else high = mid;
                    }
                    if (low > 0 && char.IsHighSurrogate(label[low-1])) low--;
                    label = label[..low]+"…";
                }
                var dx = Math.Max(8,(150-metrics.Measure(label,14).Width)/2);
                content.Add(Node("name",new(dx,64,Math.Min(134,150-dx),pitch-78),label,wrap:true));
            }
            var box = Model.Table ? new UiRect(0,top,4*unit,36) : new UiRect(left,top+4,150,pitch-8);
            rows.Add(Node(key,box,role:"row",name:item.Path+" · "+item.Kind,selected:selected,skip:true,
                click:() => PickFile(item),fill:selected ? Selected : null,stroke:selected ? Accent : null,
                children:content.ToArray()));
            if (Model.Table)
                rows.Add(Node("actions/"+item.Path,new(4*unit,top,180,35),"Действия…","button",
                    () => Menu(item,end-194,y+top+35),Surface,name:"Действия · "+item.Name,padding:7,skip:true));
        }
        AddList("files","Файлы и папки проекта",new(r.X,y,r.Width,height),rows,firstFile,filePage,count);
    }

    private void Menu(BrowserItem item,double x,double y)
    {
        Model.Select(item.Path);
        menu = Model.Request(BrowserVerb.Open,item.Path);
        menuX = x;
        menuY = y;
        Layout();
        Focus("menu/0");
    }

    private void Popup(BrowserRequest request,double w,double h)
    {
        double x = Math.Clamp(menuX,0,w-184), y = Math.Clamp(menuY,0,h-172);
        string[] labels = [Model.Get(request.Path)!.Folder ? "Открыть" : "Редактировать",
            "Переименовать","Дублировать","Переместить","Удалить"];
        BrowserVerb[] verbs = [BrowserVerb.Open,BrowserVerb.Rename,BrowserVerb.Duplicate,BrowserVerb.Move,BrowserVerb.Delete];
        parts.Add(Node("shade",new(0,0,w,h),role:"group",name:"Закрыть меню",click:Dismiss));
        for (int i=0;i<verbs.Length;i++)
        {
            var verb = verbs[i];
            Button("menu/"+i,new(x,y+34*i,184,34),labels[i],() =>
            {
                Dismiss();
                if (Model.Current(request)) Open(Model.Get(request.Path)!,verb);
            });
        }
    }

    private void Dismiss()
    {
        menu = null;
        Layout();
        Focus("files");
    }

    private void ViewMode(bool table)
    {
        Model.Table = table;
        firstFile = 0;
        Layout(true);
    }

    private void PickTree(BrowserItem item)
    {
        Extension = null;
        ShowingAnalysis = false;
        if (twice && !item.Folder) { Open(item); return; }
        if (Testing!=null || Code!=null || Debug!=null) Command?.Invoke("navigation.files",null);
        if (item.Folder)
        {
            if (twice) Model.Toggle(item.Path);
            Scenes = null;
        }
        treeSelection = item.Path;
        Model.Navigate(item.Folder ? item.Path : item.Parent,item.Folder ? null : item.Path);
        firstFile = 0;
        Layout(true);
    }

    private void PickFile(BrowserItem item)
    {
        Model.Select(item.Path);
        if (twice) Open(item);
        else Layout();
    }

    private void Open(BrowserItem item,BrowserVerb verb = BrowserVerb.Open)
    {
        if (item.Folder && verb == BrowserVerb.Open)
        {
            PickTree(item);
            return;
        }
        send(Model.Request(verb,item.Path));
    }

    private void Back()
    {
        Model.Back();
        treeSelection = Model.Selected;
        firstFile = 0;
        Layout(true);
    }
}
