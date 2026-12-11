using System.Text.Json;

namespace ComicRack.Linux.Core;

public static class DataPresetExchange
{
    private sealed record PresetFile(string Format,int Version,List<DataRuleSet> Presets);
    private const string Format="ComicRack.Linux.DataManager";
    public static string EditableJson(DataRuleSet preset)
    {
        preset.Validate();
        // Source is retained as provenance in the saved original, not executed or edited.
        var clone=JsonSerializer.Deserialize<DataRuleSet>(JsonSerializer.Serialize(preset))!;
        clone.LegacySource=null;
        return JsonSerializer.Serialize(clone,new JsonSerializerOptions{WriteIndented=true});
    }
    public static DataRuleSet ParseEdited(string json)
    {
        if(string.IsNullOrWhiteSpace(json)||json.Length>4*1024*1024)throw new InvalidDataException("Invalid or oversized edited profile.");
        var preset=JsonSerializer.Deserialize<DataRuleSet>(json)??throw new InvalidDataException("Empty profile.");
        preset.Validate();preset.Id=Guid.NewGuid();preset.LegacySource=null;
        return preset;
    }
    public static void Export(string path,IEnumerable<DataRuleSet> presets)
    {
        var items=presets.ToList();
        foreach(var preset in items)preset.Validate();
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                JsonSerializer.Serialize(stream,new PresetFile(Format,1,items),new JsonSerializerOptions{WriteIndented=true});
                stream.Flush(true);
            }
            File.Move(temp,path,false);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public static IReadOnlyList<DataRuleSet> Import(string path)
    {
        using var stream=File.OpenRead(path);
        if(stream.Length>16*1024*1024)throw new InvalidDataException("Preset file exceeds size limit.");
        var data=JsonSerializer.Deserialize<PresetFile>(stream)??throw new InvalidDataException("Empty preset file.");
        if(data.Format!=Format||data.Version!=1||data.Presets==null||data.Presets.Count>1000)
            throw new InvalidDataException("Unsupported Data Manager preset file.");
        foreach(var preset in data.Presets){
            if(preset==null||preset.Conditions==null||preset.Actions==null||preset.Conditions.Count>500||preset.Actions.Count>500)
                throw new InvalidDataException("Invalid preset.");
            preset.Validate();
            // Imports are new presets, never overwrite an existing rule by ID.
            preset.Id=Guid.NewGuid();
        }
        return data.Presets;
    }
}
