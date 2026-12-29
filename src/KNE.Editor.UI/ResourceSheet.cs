// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed record ResourceItem(string Name,bool Folder);
internal sealed record ResourceListing(string Directory,string? Parent,ResourceItem[] Items);

/// <summary>One directory snapshot. All disk operations belong to the host.</summary>
internal sealed class ResourceSheet(string title,string root,string[] drives,FormColors colors) : CommandForm(title,colors)
{
    internal string SuggestedName { get; init; }="";
    internal readonly TextValue Location=new("location","Текущая папка",root);
    internal readonly TextValue Name=new("name","Имя файла","");
    internal ResourceListing Listing { get; private set; }=new(root,null,[]);
    internal bool Loading { get; set; }
    internal string Requested { get; private set; }="";
    private int selected=-1,first,firstDrive,page=1,generation;
    private const int Step=34;
    private string Row(int i)=>"resource/"+generation+"/"+i;

    internal void Present(ResourceListing listing)
    {
        Listing=listing;
        Location.Replace(listing.Directory);
        Name.Replace(SuggestedName);
        first=0;
        selected=-1;
        generation++;
        Error="";
        NextFocus=listing.Items.Length>0?Row(0):"name";
    }

    private void Select(int index)
    {
        selected=index;
        first=Math.Clamp(first,index-page+1,index);
        if (Location.Text!=Listing.Directory) Location.Replace(Listing.Directory);
        Name.Replace(Listing.Items[index].Name);
        NextFocus=Row(index);
        Error="";
    }

    internal override void Changed(string key)
    {
        base.Changed(key);
        if (key=="name") selected=-1;
    }

    internal override void Invoke(string action)
    {
        if (action=="cancel") { Send(action); return; }
        if (Loading) return;
        Error="";
        var path=action switch
        {
            "up"=>Listing.Parent,
            "project"=>root,
            "location"=>Location.Text,
            "open" when Location.Text!=Listing.Directory=>Location.Text,
            "open"=>Name.Text,
            _ when action.StartsWith("drive/")=>drives[int.Parse(action[6..])],
            _=>null
        };
        if (string.IsNullOrWhiteSpace(path))
        {
            Error="Укажите папку или имя файла.";
            return;
        }
        Requested=path;
        Send(action=="open" && Location.Text==Listing.Directory?"open":"navigate");
    }

    internal override bool Key(string? focused,UiKey key,bool shift)
    {
        if (key==UiKey.Escape) { Send("cancel"); return true; }
        if (Loading) return true;
        if (key==UiKey.Enter && focused is "location" or "name")
        {
            Invoke(focused=="location"?"location":"open");
            return true;
        }
        if (focused?.StartsWith("resource/")!=true) return false;
        int i=int.Parse(focused[(focused.LastIndexOf('/')+1)..]);
        if (key==UiKey.Backspace && Listing.Parent!=null) { Invoke("up"); return true; }
        if (key==UiKey.Enter) { Select(i); Invoke("open"); return true; }
        int target=key switch
        {
            UiKey.Up=>i-1,UiKey.Down=>i+1,UiKey.Home=>0,UiKey.End=>Listing.Items.Length-1,
            UiKey.PageUp=>i-page,UiKey.PageDown=>i+page,_=>int.MinValue
        };
        if (target==int.MinValue) return false;
        Select(Math.Clamp(target,0,Listing.Items.Length-1));
        return true;
    }

    internal override void Scroll(string key,int offset)
    {
        if (key=="drives") firstDrive=Math.Clamp(offset,0,Math.Max(0,drives.Length-page+1));
        if (key=="entries") first=Math.Clamp(offset,0,Math.Max(0,Listing.Items.Length-page));
    }

    internal override bool Wheel(double x,double y,int steps)
    {
        if (x<180) Scroll("drives",firstDrive-steps*3);
        else Scroll("entries",first-steps*3);
        return true;
    }

    internal override void Draw(FormSurface s,double width,double height)
    {
        Location.Enabled=Name.Enabled=!Loading;
        s.Button("up",new(16,16,96,34),"Вверх",!Loading && Listing.Parent!=null);
        s.Field(Location,new(120,16,width-136,34));
        page=Math.Max(1,(int)((height-186)/Step));
        Scroll("entries",first);
        Scroll("drives",firstDrive);
        s.Label("places",new(16,62,148,22),"Расположение");
        s.Button("project",new(16,88,148,32),"Проект",!Loading,Listing.Directory==root,"Проект · "+root);
        s.Group("drives",new(16,122,148,(page-1)*Step),()=>
        {
            for (int i=firstDrive;i<Math.Min(drives.Length,firstDrive+page-1);i++)
                s.Button("drive/"+i,new(0,(i-firstDrive)*Step,148,32),drives[i],!Loading,Listing.Directory==drives[i]);
        },new(firstDrive,page-1,drives.Length),"Диски");
        double w=width-196;
        s.Label("fileHeader",new(186,62,w-110,22),"Имя");
        s.Label("typeHeader",new(width-113,62,94,22),"Тип");
        // Only visible rows become UI elements. Changing folders invalidates
        // provider IDs so queued clicks cannot act on a different file.
        var items=Listing.Items;
        int tab=selected>=first && selected<first+page?selected:first;
        s.Group("entries",new(180,88,w,page*Step),()=>
        {
            for (int i=first;i<Math.Min(items.Length,first+page);i++)
            {
                int index=i;
                int y=(i-first)*Step;
                var entry=items[i];
                string kind=entry.Folder?"Папка":"Файл";
                s.Button(Row(i),new(0,y,w,32),s.Fit(entry.Name,w-118),!Loading,i==selected,
                    entry.Name+" · "+kind,()=>Select(index),"row",skip:i!=tab);
                s.Label("type/"+i,new(w-97,y+6,92,22),kind,ink:Colors.Muted);
            }
            if (items.Length==0 && !Loading)
                s.Label("empty",new(6,6,w-12,24),"Папка пуста",ink:Colors.Muted);
        },new(first,page,items.Length),"Папки и файлы",role:"table");
        string status=Loading?"Чтение папки…":Error;
        s.Label("resourceStatus",new(16,height-94,width-32,40),s.Fit(status,width-32),ink:Colors.Text,status:true);
        s.Label("nameLabel",new(16,height-43,94,24),"Имя файла");
        s.Field(Name,new(116,height-50,width-356,34));
        s.Button("open",new(width-232,height-50,104,34),"Открыть",!Loading);
        s.Button("cancel",new(width-120,height-50,104,34),"Отмена");
    }
}
