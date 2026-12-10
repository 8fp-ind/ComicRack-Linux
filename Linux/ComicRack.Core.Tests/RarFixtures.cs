using System.Text;

internal static class RarFixtures
{
    private static uint Crc(byte[] data)
    {
        uint crc=0xffffffff;
        foreach(byte b in data){
            crc^=b;
            for(int i=0;i<8;i++)crc=(crc&1)!=0?(crc>>1)^0xedb88320u:crc>>1;
        }
        return ~crc;
    }
    public static void WriteRar4(string path,params (string Name,byte[] Data)[] entries)
    {
        using var stream=File.Create(path);
        using var output=new BinaryWriter(stream);
        output.Write(new byte[]{0x52,0x61,0x72,0x21,0x1a,0x07,0x00});
        void Header(byte type,ushort flags,Action<BinaryWriter> payload)
        {
            using var memory=new MemoryStream();
            using(var writer=new BinaryWriter(memory,Encoding.UTF8,true)){
                writer.Write(type);writer.Write(flags);writer.Write((ushort)0);payload(writer);
                long length=memory.Length;memory.Position=3;writer.Write(checked((ushort)(length+2)));
            }
            byte[] bytes=memory.ToArray();output.Write((ushort)(Crc(bytes)&0xffff));output.Write(bytes);
        }
        Header(0x73,0,w=>{w.Write((ushort)0);w.Write(0u);});
        foreach(var entry in entries){
            byte[] name=Encoding.UTF8.GetBytes(entry.Name);
            Header(0x74,0x8000,w=>{
                w.Write((uint)entry.Data.Length);w.Write((uint)entry.Data.Length);
                w.Write((byte)3);w.Write(Crc(entry.Data));w.Write(0u);
                w.Write((byte)20);w.Write((byte)0x30);w.Write((ushort)name.Length);w.Write(0x81a4u);w.Write(name);
            });
            output.Write(entry.Data);
        }
        Header(0x7b,0,_=>{});
    }
    private static void VInt(BinaryWriter writer,ulong value)
    {
        while(value>=128){writer.Write((byte)((value&127)|128));value>>=7;}
        writer.Write((byte)value);
    }
    public static void WriteRar5(string path,params (string Name,byte[] Data)[] entries)
    {
        using var output=new BinaryWriter(File.Create(path));
        output.Write(new byte[]{0x52,0x61,0x72,0x21,0x1a,0x07,0x01,0x00});
        void Header(ulong type,ulong flags,byte[]? data,Action<BinaryWriter> payload)
        {
            using var body=new MemoryStream();
            using(var writer=new BinaryWriter(body,Encoding.UTF8,true)){
                VInt(writer,type);VInt(writer,flags);
                if((flags&2)!=0)VInt(writer,(ulong)data!.Length);
                payload(writer);
            }
            using var full=new MemoryStream();
            using(var writer=new BinaryWriter(full,Encoding.UTF8,true)){
                VInt(writer,(ulong)body.Length);writer.Write(body.ToArray());
            }
            byte[] bytes=full.ToArray();output.Write(Crc(bytes));output.Write(bytes);
            if(data!=null)output.Write(data);
        }
        Header(1,0,null,w=>VInt(w,0));
        foreach(var entry in entries){
            byte[] name=Encoding.UTF8.GetBytes(entry.Name);
            Header(2,2,entry.Data,w=>{
                VInt(w,4); // File CRC32 present.
                VInt(w,(ulong)entry.Data.Length);VInt(w,0x81a4);
                w.Write(Crc(entry.Data));VInt(w,0); // Stored compression, version zero.
                VInt(w,1);VInt(w,(ulong)name.Length);w.Write(name);
            });
        }
        Header(5,0,null,w=>VInt(w,0));
    }
}
