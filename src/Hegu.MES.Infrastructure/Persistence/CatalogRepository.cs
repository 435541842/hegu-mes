namespace Hegu.MES.Infrastructure;

using System.Text.Json.Nodes;
sealed class CatalogRepository(Db db) : ICatalogRepository
{
    public async Task<int> UpdateMaterialWeight(string code, decimal? kg, decimal? old)
    {
        await db.Get("select code from materials where code=@code for update",new {code});
        if(await db.Exists("""
            select 1 from products where rules ? 'plmVersion' and rules->>'plmStopped'='false' and @code=any(bom)
            union all select 1 from batches where state='生产中' and rules ? 'plmVersion' and @code=any(bom)
            """,new {code}))throw new Rule("物料已用于生效或在制的研发配方，规格变更请新建物料编码",409);
        return await db.Exec("update materials set kg=@kg where code=@code and kind<>'包材' and kg is not distinct from @old::numeric", new { code, kg, old });
    }
    public Task<int> UpdateCaseWeight(string code, decimal? kg, decimal? old) =>
        db.Exec("update products set rules=jsonb_set(rules,'{caseKg}',to_jsonb(@kg::numeric)) where code=@code and not (rules ? 'wipMaterial') and not (rules ? 'plmVersion') and (rules->>'caseKg')::numeric is not distinct from @old::numeric", new { code, kg, old });
    static async Task<int> Insert(Func<Task<int>> write)
    {
        try { return await write(); }
        catch (Npgsql.PostgresException e) when (e.SqlState == "23505") { throw new DuplicateCode(); }
    }
    public Task<int> AddMaterial(string code, string name, int days, string kind, decimal? kg, string unit) =>
        Insert(() => db.Exec("insert into materials(code,name,unit,kind,days,kg) values(@code,@name,@unit,@kind,@days,@kg)", new { code, name, days, kind, kg, unit }));
    public Task<string> CountMaterials(string[] bom) =>
        db.Scalar("select count(*) from materials where code=any(@bom)", new { bom });
    public Task<int> AddProduct(string code, string name, string[] bom, string rules) =>
        Insert(() => db.Exec("insert into products values(@code,@name,@bom,@rules::jsonb)", new { code, name, bom, rules }));
    public Task<int> AllowSupervisor(bool enabled) =>
        db.Exec("update settings set supervisor_enabled=@enabled where id=1", new { enabled });
    public Task<int> ConfigureLine(int line, string cfg) =>
        db.Exec("update lines set config=@cfg::jsonb where id=@line", new { line, cfg });
    public Task<int> UpdateOfflineLimit(int minutes) =>
        db.Exec("update settings set offline_minutes=@minutes", new { minutes });
    public Task<string> MaterialKind(string mat) =>
        db.Scalar("select kind from materials where code=@mat", new { mat });
}
