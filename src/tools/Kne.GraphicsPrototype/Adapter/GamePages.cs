// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


namespace Kne.GraphicsPrototype.Adapter;

// The host owns the policy and localized text. These views issue intents
// only after the actual surface accepted the page. A denial is always focused
// first, including after recreating a lost surface.
public static class GamePages
{
    public static PageItem[] Confirmation(string title,string message,string yes,string no) =>
    [
        new("box","panel","","",380,270,520,180,16) { PromptPanel=true },
        new("title","text","",title,400,290,480,32,21),
        new("question","text","",message,400,329,480,48,12),
        new("yes","button","yes",yes,740,382,60,36,16),
        new("no","button","no",no,808,382,60,36,16)
    ];

    public static PageItem[] Loading(string title) =>
        [new("loading","text","",title,0,320,1280,80,22)];

    public static PageItem[] Notice(string text) =>
    [
        new("notice-panel","panel","","",360,20,560,54,16),
        new("notice","text","",text,370,23,540,48,18)
    ];

    public static PageItem[] Diagnostics(string status) =>
    [
        new("diagnostics","panel","","",16,16,420,118,16),
        new("status","text","",status,24,24,404,102,16)
    ];

    public static PageItem[] Error(string title,string message,bool canReturn) =>
    [
        new("box","panel","","",32,32,1216,656,16),
        new("title","text","",title,64,56,1152,64,28),
        new("details","history_list","",message,64,136,1152,408,16),
        new("exit","button","exit","Выйти",64,590,130,46,16),
        new("restart","button","restart","Перезапуск",202,590,176,46,16),
        new("return","button","return","Вернуться",386,590,170,46,16,Enabled:canReturn),
        new("report","button","report","Сохранить отчёт в Markdown",564,590,310,46,16),
        new("console","button","console","Консоль",882,590,164,46,16)
    ];
}
