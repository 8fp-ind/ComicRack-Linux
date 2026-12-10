namespace ComicRack.Linux.Core;

public static class ReaderLayout
{
    public static int CoverIndex(ComicInfoDocument? info,int count)
    {
        if(count<=0)return 0;
        if(info!=null&&int.TryParse(info.Get("PreferredFrontCover"),out int preferred)&&preferred>=0&&preferred<count)return preferred;
        return info?.GetPages().FirstOrDefault(p=>p.Type=="FrontCover"&&p.Image>=0&&p.Image<count)?.Image??0;
    }
    public static int SpreadSize(int page,int count,bool two,IReadOnlyDictionary<int,PageMetadata> metadata)
    {
        if(!two||page<0||page>=count-1)return 1;
        bool Alone(int i)=>i==0||metadata.TryGetValue(i,out var p)&&(p.DoublePage||p.Type is "FrontCover" or "BackCover");
        return Alone(page)||Alone(page+1)?1:2;
    }
    public static int Previous(int page,int count,bool two,IReadOnlyDictionary<int,PageMetadata> metadata)
    {
        if(page<=0)return 0;
        if(!two)return page-1;
        int previous=0;
        for(int i=0;i<page;){
            previous=i;
            i+=SpreadSize(i,count,true,metadata);
        }
        return previous;
    }
}
