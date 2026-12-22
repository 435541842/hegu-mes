using System.Buffers.Binary;
using System.Globalization;
using System.Net.Sockets;
using System.Text;

internal sealed record CollectorSettings(
    string Machine,string Protocol,string Point,string Host,int Port,string Server,string TokenFile,string Spool,
    int IntervalSeconds=5,int Capacity=20000,byte Slave=1,byte Function=3,int Address=0,int Length=4,
    int? Total=null,int? Rejects=null,int? Running=null,int? Weight=null,int CounterWords=1,
    bool LowWordFirst=false,decimal GramsPerUnit=1,decimal? EnergyPerUnit=null)
{
    public void Validate()
    {
        if(string.IsNullOrWhiteSpace(Machine)||Machine.Length>48||string.IsNullOrWhiteSpace(Point)||Point.Length>120||
           string.IsNullOrWhiteSpace(Host)||Port is <1 or >65535 || string.IsNullOrWhiteSpace(TokenFile) ||
           string.IsNullOrWhiteSpace(Spool) || IntervalSeconds is <1 or >3600 || Capacity is <1 or >200000 ||
           GramsPerUnit<=0 || Protocol is not ("Modbus TCP" or "电子秤 TCP"))
            throw new InvalidDataException("采集配置不完整");
        if(!Uri.TryCreate(Server,UriKind.Absolute,out var uri)||uri.UserInfo!=""||uri.PathAndQuery!="/"||uri.Fragment!=""||
           !(uri.Scheme=="https" || uri.Scheme=="http"&&uri.IsLoopback))
            throw new InvalidDataException("请使用厂内 HTTPS 入口，HTTP 仅限回环模拟");
        if(EnergyPerUnit is decimal scale && (Protocol!="Modbus TCP" || Total==null || Weight!=null ||
            Rejects!=null || Running!=null || scale<=0 || scale>100000 || decimal.Round(scale,6)!=scale))
            throw new InvalidDataException("能源模式仅读取一个累计值，倍率保留六位小数");
        if(Protocol=="电子秤 TCP")return;
        var indices=new HashSet<int>();
        bool Valid(int? offset,int size)=>offset==null || offset>=0 && offset<=Length-size &&
            Enumerable.Range(offset.Value,size).All(indices.Add);
        if(Function is not (3 or 4)||Address is <0 or >65535 || Length is <1 or >125 || Address+Length>65536 ||
           CounterWords is not (1 or 2)|| !Valid(Total,CounterWords)|| !Valid(Rejects,CounterWords)||
           !Valid(Running,1)||!Valid(Weight,1)||indices.Count==0||Rejects!=null&&Total==null)
            throw new InvalidDataException("核对只读功能码、寄存器长度及点位偏移");
    }
}

internal sealed class IndustrialReader(CollectorSettings cfg):IMachineReader
{
    static ushort Word(byte[] bytes,int pos)=>BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(pos,2));
    static void Put(byte[] bytes,int pos,int n)=>BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(pos,2),checked((ushort)n));
    public async Task<Reading> ReadAsync(MachinePoint point,CancellationToken ct)
    {
        using var socket=new TcpClient();
        await socket.ConnectAsync(cfg.Host,cfg.Port,ct);
        using var stream=socket.GetStream();
        if(point.Protocol=="电子秤 TCP")
        {
            // Continuous ASCII stream, one nonnegative decimal per line, no control commands.
            byte[] line=new byte[64];
            for(var i=0;i<line.Length;i++)
            {
                await stream.ReadExactlyAsync(line.AsMemory(i,1),ct);
                if(line[i]!=10)continue;
                if(!decimal.TryParse(Encoding.ASCII.GetString(line,0,i).Trim(),NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,out var value))throw new InvalidDataException();
                return new(Guid.NewGuid(),DateTimeOffset.UtcNow,Grams:value*cfg.GramsPerUnit);
            }
            throw new InvalidDataException();
        }
        byte[] request=new byte[12];
        Put(request,0,Random.Shared.Next(65536));Put(request,4,6);
        request[6]=cfg.Slave;request[7]=cfg.Function;
        Put(request,8,cfg.Address);Put(request,10,cfg.Length);
        await stream.WriteAsync(request,ct);
        byte[] header=new byte[9];
        await stream.ReadExactlyAsync(header,ct);
        if(Word(header,0)!=Word(request,0)||Word(header,2)!=0 || Word(header,4)!=3+cfg.Length*2 ||
           header[6]!=cfg.Slave||header[7]!=cfg.Function||header[8]!=cfg.Length*2)throw new InvalidDataException();
        var values=new byte[cfg.Length*2];
        await stream.ReadExactlyAsync(values,ct);
        long? Counter(int? offset)
        {
            if(offset==null)return null;
            long a=Word(values,offset.Value*2);
            if(cfg.CounterWords==1)return a;
            long b=Word(values,offset.Value*2+2);
            return cfg.LowWordFirst?(b<<16)+a:(a<<16)+b;
        }
        bool? running=cfg.Running==null?null:Word(values,cfg.Running.Value*2) switch
            {0=>false,1=>true,_=>throw new InvalidDataException()};
        decimal? grams=cfg.Weight==null?null:Word(values,cfg.Weight.Value*2)*cfg.GramsPerUnit;
        return new(Guid.NewGuid(),DateTimeOffset.UtcNow,Counter(cfg.Total),Counter(cfg.Rejects),running,grams);
    }
}
