namespace Hegu.MES.Application;

public sealed record ScaleSample(string Machine,Guid Id,DateTimeOffset Observed,decimal Grams);

public interface IWeighingRepository : IAllocationRepository
{
    Task<MeasureBasis> Basis(string batch,string lot,string device);
    Task<ScaleSample> Sample(string batch,string machine,Guid id);
    Task RecordMeasure(string operation,string material,MeasureResult result,ScaleSample? sample);
}

public sealed class WeighMaterial(IWeighingRepository stock)
{
    public async Task<(MeasureResult Result,ScaleSample? Sample)> Preview(MeasureBasis basis,string batch,WeighingInput reading)
    {
        if(reading.Stamp!=basis.Stamp)throw new Rule("计量档案已变化，请重新读取本批配方",409);
        var gross=MeasureBasis.Read(reading.Gross);
        ScaleSample? sample=null;
        if(reading.Machine!="" || reading.Sample!=null)
        {
            if(string.IsNullOrWhiteSpace(reading.Machine) || reading.Machine.Length>48 || reading.Unit!="g" ||
                reading.Sample is not Guid key || key==Guid.Empty)throw new Rule("请选择有效的克重采样");
            sample=await stock.Sample(batch,reading.Machine,key);
            if(sample.Grams!=gross)throw new Rule("毛重与电子秤采样不一致",409);
        }
        return (basis.Evaluate(reading.Unit,gross,MeasureBasis.Read(reading.Tare),reading.Cases),sample);
    }

    public async Task<(decimal Remaining,MeasureResult Result)> Execute(string id,string batch,string lot,string device,
        decimal expected,WeighingInput reading)
    {
        var basis=await stock.Basis(batch,lot,device);
        var allocation=await stock.LockAllocation(batch,lot,device);
        if(await stock.Blocked(allocation.Id))throw new Rule("已冻结的授权需要主管核账");
        var (result,sample)=await Preview(basis,batch,reading);
        if(!result.Passed)throw new Rule("本次称量超出配方公差，请重新称量");
        if(result.Quantity!=expected)throw new Rule("提交量与净量换算不符",409);
        allocation.Withdraw(result.Quantity);
        await stock.RecordMeasure(id,basis.Material,result,sample);
        await stock.Save(allocation);
        return (allocation.Quantity,result);
    }
}
