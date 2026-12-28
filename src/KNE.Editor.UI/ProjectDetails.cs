// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE.Editor.UI;

internal sealed partial class ProjectSheet
{
    private void Build(FormSurface s,double width)
    {
        double w=width-24, full=w-24, span=(full-12)/2, left=24,right=left+span+12;
        Card(s,"test","Тестовый билд",12,12,w,111);
        Row(s,"testMode",left,46,span);
        Path("testPath",right,46,span);
        s.Label("testHint",new(left,74,span,44),TestHint,11,Colors.Muted,true);

        Card(s,"release","Релизный билд · Windows x64",12,131,w,178);
        Row(s,"releaseMode",left,165,full);
        s.Label("releaseHint",new(left,193,full,38),ReleaseHint,11,Colors.Muted,true);
        Path("releasePath",left,234,full);
        Row(s,"saveLocation",left,266,full);
        s.Label("sdk",new(12,320,w,41),"Для сборки нужен .NET 11 SDK и доступ к пакетам NuGet. Тестовый EXE использует выбранный релизный профиль; MSIX тестируется как EXE до упаковки. Сценарии и ресурсы входят в билд, сохранения разработчика — нет.",11,Colors.Muted,true);

        Card(s,"security","Безопасность",12,368,w,167);
        Row(s,"filesystem",left,402,span);
        s.Label("policy",new(right,402,span,59),"При ограничении сети или файловой системы C#-плагины запрещены. Lua использует ограниченный API KNE. Шифрование затрудняет извлечение; пароль игроку не требуется.",10,Colors.Muted,true);
        string[] flags=["encrypt","release_debug","reports","plugins","network"];
        for (int i=0;i<flags.Length;i++) Field(s,flags[i],i%2==0 ? left:right,463+i/2*21,span,20);

        void Path(string id,double x,double y,double row)
        {
            s.Label("label/"+id,new(x,y+2,row*.43-4,38),Fields[id].Name,12,wrap:true);
            PathRow(s,id,x+row*.43,y,row*.57);
        }
    }

    private void Metadata(FormSurface s,double width,double bottom)
    {
        double w=width-48, full=w-24, left=36;
        Card(s,"metadata","",24,12,w,bottom-12);
        Row(s,"metadata.name",left,23,full);
        Row(s,"metadata.author",left,50,full);
        Row(s,"metadata.team",left,77,full);
        Row(s,"metadata.version",left,104,full);
        s.Label("description",new(left,177,full*.42,23),"Описание",12);
        Field(s,"game_info.description",left+full*.43,131,full*.57,115);
        s.Label("iconLabel",new(left,253,full*.42,22),"Иконка проекта (.ico / .png)",12);
        PathRow(s,"metadata.icon",left+full*.43,250,full*.57);
        Row(s,"metadata.default_language",left,278,full);
        Field(s,"original",left,306,full);
        string[] technical=["metadata.created_date","metadata.kne_version","entry_points.main_scene","entry_points.init_script",
            "pre_menu_scene","splash_image","menu_script","idle_script","save_script","exit_script","error_script",
            "splash_seconds","idle_seconds"];
        double pitch=(full+6)/4;
        for (int i=0;i<technical.Length;i++)
        {
            double x=left+(i%4)*pitch, y=331+i/4*44, cell=pitch-6;
            if (i>=11) { cell=(cell-6)/2; x=left+3*pitch+(i-11)*(cell+6); y=419; }
            string key=technical[i];
            s.Label("label/"+key,new(x,y,cell,16),s.Fit(Fields[key].Name,cell,11),11);
            if (i>=4 && i<11) PathRow(s,key,x,y+16,cell,true);
            else Field(s,key,x,y+16,cell);
        }
        s.Label("json",new(left,470,full-222,23),"Остальные параметры project.json",12);
        s.CompactButton("external",new(left+full-216,465,216,24),"Открыть во внешнем редакторе");
        Field(s,"additional",left,493,full,bottom-504);
    }
}
