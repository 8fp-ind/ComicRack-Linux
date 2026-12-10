namespace ComicRack.Linux.Core;

/// <summary>Original case-insensitive ValuesStore encoding. Custom values stay in the library.</summary>
public static class CustomMetadata
{
    public const string Field="CustomValuesStore";
    public static Dictionary<string,string> Parse(string? store)
    {
        var values=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        if(string.IsNullOrEmpty(store))return values;
        if(store.Length>1024*1024)throw new ArgumentException("Custom metadata exceeds size limit.");
        foreach(string entry in store.Split(',',StringSplitOptions.RemoveEmptyEntries)){
            var pair=entry.Split('=');
            if(pair.Length!=2)throw new ArgumentException("Invalid custom metadata entry.");
            string Decode(string x)=>x.Replace("&#61;","=").Replace("&#44;",",");
            string key=Decode(pair[0]),value=Decode(pair[1]);
            if(string.IsNullOrEmpty(key)||key.Length>256||value.Length>65536||!values.TryAdd(key,value)||values.Count>1000)
                throw new ArgumentException("Invalid, duplicate or oversized custom metadata entry.");
        }
        return values;
    }
    public static string? Get(string? store,string key)=>Parse(store).GetValueOrDefault(key);
    public static string Encode(IReadOnlyDictionary<string,string> values)
    {
        string Escape(string x)=>x.Replace("=","&#61;").Replace(",","&#44;");
        string result=string.Concat(values.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>","+Escape(p.Key)+"="+Escape(p.Value)));
        _=Parse(result);return result;
    }
    public static string Set(string? store,string key,string? value)
    {
        if(string.IsNullOrEmpty(key))return store??"";
        var values=Parse(store);
        if(string.IsNullOrEmpty(value))values.Remove(key);
        else{
            if(key.Contains("&#61;")||key.Contains("&#44;")||value.Contains("&#61;")||value.Contains("&#44;"))
                throw new ArgumentException("Literal legacy escape tokens cannot roundtrip.");
            values[key]=value;
        }
        return Encode(values);
    }
}
