using System.Text.Json;

namespace ComicRack.Linux.Core;

public static class DataPresetExchange
{
    private sealed record PresetFile(string Format,int Version,List<DataRuleSet> Presets);
    private const string Format="ComicRack.Linux.DataManager";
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
