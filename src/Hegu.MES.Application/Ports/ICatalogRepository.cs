namespace Hegu.MES.Application;

using System.Text.Json.Nodes;
public interface ICatalogRepository
{
    Task<int> UpdateMaterialWeight(string code, decimal? kg, decimal? old);
    Task<int> UpdateCaseWeight(string code, decimal? kg, decimal? old);
    Task<int> AddMaterial(string code, string name, int days, string kind, decimal? kg, string unit);
    Task<string> CountMaterials(string[] bom);
    Task<int> AddProduct(string code, string name, string[] bom, string rules);
    Task<int> AllowSupervisor(bool enabled);
    Task<int> ConfigureLine(int line, string cfg);
    Task<int> UpdateOfflineLimit(int minutes);
    Task<string> MaterialKind(string mat);
}
