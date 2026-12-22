namespace Hegu.MES.Application;

public interface IIntermediateStock
{
    Task<(string Unit, decimal Kg, bool Circular)> Output(string material, string[] bom);
    Task Stage(string operation, string batch, string lot, string material, decimal units, string zone);
    Task<(string Lot, int Checks)> LockStaged(string batch);
    Task<bool> Internal(string lot);
    Task<bool> Pending(string lot);
}
