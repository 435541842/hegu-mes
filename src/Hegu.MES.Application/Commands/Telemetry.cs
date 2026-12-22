namespace Hegu.MES.Application;

sealed partial class CommandExecution
{
    async Task BindDevice(BindRequest r)
    {
        Require(wo=="" && batch=="" && lot=="" && qty==0 && p["revision"]!=null && r.Revision>=0 &&
            r.Enabled!=null && r.TimeoutSeconds is >=5 and <=3600,"请核对设备、配置版本及离线秒数");
        Require(!string.IsNullOrWhiteSpace(r.Machine) && !string.IsNullOrWhiteSpace(r.Point) &&
            r.Protocol is "Modbus TCP" or "PLC" or "OPC UA" or "电子秤 TCP","请先配置设备协议和点位");
        Require(SignalPolicy.Weight(r.Low) && SignalPolicy.Weight(r.High) && !(r.Low>r.High),"请核对重量上下限");
        Require(r.Digest==null || (r.Digest.Length==64 && r.Digest.All(Uri.IsHexDigit)),"请使用生成的采集密钥");
        Require(p.Need("note").Length<=200 && r.Note.Length<=200,"请填写操作说明");
        note=r.Machine+" · 采集配置";
        await Event();logged=true;
        await store.Equipment.Bind(r);
        response["revision"]=r.Revision+1;
    }
}
