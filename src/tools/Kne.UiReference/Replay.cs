// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#:property PublishAot=false
using System.Security.Cryptography;
using System.Text.Json.Nodes;

// No UI dependencies. Run on a checked-in reference alone or supply a
// second capture to find the earliest state, action or image mismatch.
if (args.Length is < 1 or > 2) throw new ArgumentException("Replay.cs -- reference [candidate]");
var reference = Path.GetFullPath(args[0]);
var candidate = args.Length == 2 ? Path.GetFullPath(args[1]) : reference;
var order = "menu dialogue pause settings slots history confirm choice locked tick selected edit background escape submit inline preview-static preview-live rename move remove undo replace list filter double".Split(' ');
static string Difference(JsonNode? left, JsonNode? right, string path)
{
    if (left is JsonObject a && right is JsonObject b)
        foreach (var key in a.Select(p => p.Key).Union(b.Select(p => p.Key)))
        {
            if (!a.ContainsKey(key) || !b.ContainsKey(key)) return $"{path}.{key}: missing key";
            if (!JsonNode.DeepEquals(a[key], b[key])) return Difference(a[key], b[key], path + "." + key);
        }
    if (left is JsonArray l && right is JsonArray r)
    {
        if (l.Count != r.Count) return $"{path}: expected {l.Count} entries, got {r.Count}";
        for (int i = 0; i < l.Count; i++)
            if (!JsonNode.DeepEquals(l[i], r[i])) return Difference(l[i], r[i], $"{path}[{i}]");
    }
    return $"{path}: expected '{left}', got '{right}'";
}

foreach (int width in new[] {1280,640})
{
    JsonNode[] Load(string root) => File.ReadLines(Path.Combine(root,width.ToString(),"events.jsonl"))
        .Select(s=>JsonNode.Parse(s)!).ToArray();
    var expected = Load(reference);
    var actual = Load(candidate);
    Replay(expected);
    Replay(actual);
    for (int i=0;i<order.Length;i++)
    {
        if (!JsonNode.DeepEquals(expected[i],actual[i]))
            throw new InvalidDataException(Difference(expected[i], actual[i], $"{width}/{i+1} {order[i]}"));
        var name = $"{i+1:D2}-{order[i]}.png";
        string Hash(string root) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root,width.ToString(),name))));
        if (Hash(reference)!=Hash(candidate)) throw new InvalidDataException($"{width}/{name}: image differs");
    }

    void Reject(Action<List<JsonNode>> corrupt)
    {
        var changed = expected.Select(row=>row.DeepClone()).ToList();
        corrupt(changed);
        try { Replay(changed); }
        catch (InvalidDataException) { return; }
        throw new InvalidDataException("Undetected mutation");
    }
    Reject(rows=>rows.RemoveAt(7));
    Reject(rows=>rows[10]["calls"]!.AsArray().Add("choose/3"));
    Reject(rows=>rows[10]["publication"]=1L);
    Reject(rows=>rows[8]["controls"]![0]!["rect"]![0]=9999);
    Reject(rows=>rows[12]["controls"]![0]!["selection"]![1]=0);
    Reject(rows=>rows[12]["controls"]![0]!["font"]="Other");
    Console.WriteLine($"{width}: {actual.Length} checkpoints, 6 negative checks passed");

    void Replay(IReadOnlyList<JsonNode> rows)
    {
        // The source publishes a new story only on explicit transitions.
        // Menu overlays and background ticks have no independent choice.
        long publication = 0, clock = 0;
        JsonNode? locked = null, draft = null, moved = null;
        string? focus = null;
        for(int i=0;i<order.Length;i++)
        {
            string key=order[i];
            void Check(bool test,string field)
            {
                if (!test) throw new InvalidDataException($"{width}/{i+1} {key}: {field}");
            }
            Check(i<rows.Count,"missing step");
            var row=rows[i];
            Check(row["id"]!.GetValue<int>()==i+1 && row["action"]!.ToString()==key,"event");
            Check(row["image"]!.ToString()==$"{i+1:D2}-{key}.png","image");
            clock+=key switch { "tick"=>2000, "background"=>100, _=>0 };
            Check(row["logicalMs"]!.GetValue<long>()==clock,"clock");
            var calls=row["calls"]!.AsArray().Select(c=>c!.ToString()).ToArray();
            string[] requested=key switch
            {
                "tick" or "background"=>["tick"], "selected"=>["choose/3"], "submit"=>["submit"], _=>[]
            };
            Check(calls.SequenceEqual(requested),"command sequence");
            publication=key switch
            {
                "dialogue"=>1, "choice"=>2, "selected"=>4, "edit"=>5, "submit"=>6, "inline"=>7, _=>publication
            };
            if (i<16) Check((row["publication"]?.GetValue<long>()??0)==publication,"publication");
            var controls=row["controls"]!.AsArray();
            Check(controls.Count>0,"empty control set");
            var owner = i switch { <16=>"player", 16 or 17=>key, <22=>"choices", 22=>"many", _=>"sample" };
            Check(row["generation"]?.ToString()==owner,"generation");
            foreach (var control in controls)
            {
                var rect = control!["rect"]!.AsArray();
                Check(rect.Count==4 && (double)rect[2]!>0 && (double)rect[3]!>0, "control dimensions");
            }
            var c=controls[0]!;
            var state=row["state"];
            switch(key)
            {
                case "menu": Check(row["focus"]!.ToString()=="StartButton","menu focus");break;
                case "pause": Check(row["focus"]!.ToString()=="ResumeButton","pause focus");break;
                case "history": Check((int)state! == 2 && row["focus"]!.ToString()=="HistoryBackButton","history");break;
                case "confirm": Check(row["focus"]!.ToString()=="ConfirmationNo","default answer");break;
                case "selected": Check((int)state! == 3 && c["text"]!.ToString()=="Выбор принят","choice result");break;
                case "submit": Check(state!.ToString()=="Enter" && c["text"]!.ToString()=="Ответ принят","submit result");break;
                case "choice":
                    locked=controls[1];
                    Check(controls[0]!["text"]!.ToString()=="" && !(bool)locked!["enabled"]!
                        && (bool)controls[2]!["enabled"]!,"answer state");
                    break;
                case "locked": Check(JsonNode.DeepEquals(c,locked),"disabled answer changed"); break;
                case "tick": Check(c["text"]!.ToString()=="8.0 с","timer");break;
                case "edit":
                    draft=c; focus=row["focus"]!.ToString();
                    Check(c["text"]!.ToString()=="Мира" && (int)c["selection"]![0]! == 1
                        && (int)c["selection"]![1]! == 2 && focus.Length>0,"draft");
                    break;
                case "background":
                case "escape":
                    Check(JsonNode.DeepEquals(c,draft) && row["focus"]!.ToString()==focus,"input focus or selection");
                    break;
                case "preview-static": Check(!(bool)c["enabled"]! && (int)state! == 0,"static preview");break;
                case "preview-live": Check(c["text"]!.ToString()=="Черновик" && (bool)c["enabled"]!,"second preview");break;
                case "rename": Check(state!["port"]!.ToString()=="К морю","live edit");break;
                case "move":
                    moved=state;
                    Check(state!["options"]![0]!["Target"]!.ToString()=="dialogue" &&
                        state["port"]!.ToString()=="К морю","wire");
                    break;
                case "remove": Check(state!["options"]!.AsArray().Count==2,"port deletion"); break;
                case "undo": Check(JsonNode.DeepEquals(state,moved),"undo");break;
                case "replace": Check((int)state!["nodes"]! == 1000,"graph");break;
                case "list":
                case "double":
                    Check((int)state!["count"]! == (key=="list"?10000:20000) &&
                        state["selected"]!.ToString()=="Sample 01234" && (int)state["realized"]!>0,"list selection");break;
                case "filter": Check((int)state!["count"]! > 0 && state["selected"]!.ToString().Contains("012"),"filter");break;
            }
        }
        if (rows.Count!=order.Length) throw new InvalidDataException("Unexpected final step");
    }
}

// UIA is collected by a separate process. Keep these records separate
// from the timing series, especially the graph-size experiment.
var inspect = Path.Combine(reference, "inspection");
if (Directory.Exists(inspect))
{
    var second = Path.Combine(candidate, "inspection");
    VerifyInspection(inspect, second);
}

static void VerifyInspection(string first, string second)
{
    JsonNode Graph(string root) => JsonNode.Parse(File.ReadAllText(Path.Combine(root,"graph.json")))!;
    var counts=Graph(first);
    if (!JsonNode.DeepEquals(counts,Graph(second)) || counts.AsArray().Count!=2 ||
        (int)counts[0]!["nodes"]! != 500 || (int)counts[1]!["nodes"]! != 1000)
        throw new InvalidDataException("Graph sizes");
    string[] actions=["start","two","five","mask","password"];
    foreach (var width in new[] {"1280","640"})
    {
        JsonNode[] Load(string root) => File.ReadLines(Path.Combine(root,width,"events.jsonl"))
            .Select(s=>JsonNode.Parse(s)!).ToArray();
        var rows=Load(first);
        var actual=Load(second);
        if (rows.Length!=actions.Length || actual.Length!=actions.Length)
            throw new InvalidDataException("Player inspection count");
        for (int i=0;i<actions.Length;i++)
        {
            var row=rows[i];
            string id=$"{width}/{i+1} {actions[i]}";
            if (!JsonNode.DeepEquals(row,actual[i])) throw new InvalidDataException(Difference(row,actual[i],id));
            var image=$"{i+1:D2}-{actions[i]}.png";
            if ((int)row["id"]! != i+1 || row["action"]!.ToString()!=actions[i] || row["image"]!.ToString()!=image ||
                row["calls"]!.AsArray().Count!=0 || (int)row["publication"]! != i)
                throw new InvalidDataException($"{id}: event");
            byte[] Bytes(string root) => File.ReadAllBytes(Path.Combine(root,width,image));
            if (!Bytes(first).SequenceEqual(Bytes(second))) throw new InvalidDataException($"{id}: image");
            var c=row["controls"]!.AsArray();
            if (i==1 && c.Count!=2 || i==2 && (c.Count!=5 || (bool)c[1]!["enabled"]! || c[4]!["text"]!.ToString()!=""))
                throw new InvalidDataException($"{id}: options");
            if (i is 0 or 3 or 4)
            {
                var client=row["state"]!.AsArray();
                if (client.Count!=(i==0 ? 1 : 3)) throw new InvalidDataException($"{id}: client");
                for (int k=0;k<client.Count;k++)
                {
                    var peer=client[k]!;
                    if (!(bool)peer["found"]! || peer["key"]!.ToString()!=c[k]!["key"]!.ToString() ||
                        (bool)peer["enabled"]! != (bool)c[k]!["enabled"]! ||
                        peer["name"]!.ToString()!=c[k]!["name"]!.ToString())
                        throw new InvalidDataException($"{id}: UIA control {k}");
                }
                if (i==3 && (client[0]!["value"]!.ToString()!="123-456" || (int)c[0]!["selection"]![1]! != 2))
                    throw new InvalidDataException($"{id}: mask or selection");
                if (i==4 && (!(bool)client[0]!["password"]! || client[0]!["value"]!=null || c[0]!["text"]!.ToString()!=""))
                    throw new InvalidDataException($"{id}: password");
            }
        }
        Console.WriteLine($"{width}: {actions.Length} inspection checkpoints passed");
    }
}
