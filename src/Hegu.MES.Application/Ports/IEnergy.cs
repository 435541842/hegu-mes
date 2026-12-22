namespace Hegu.MES.Application;

public interface IEnergy
{
    Task Configure(MeterRequest input,DateOnly start,DateOnly? end,string actor);
    Task Price(EnergyRateRequest input,DateOnly period,string actor);
    Task Read(MeterReadingRequest input,string actor);
}
