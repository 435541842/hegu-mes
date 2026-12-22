namespace Hegu.MES.Application;

sealed partial class CommandExecution
{
    async Task Development(IOperationRequest? input)
    {
        Require(batch=="" && lot=="" && wo=="" && qty==0,"研发单据不可附带现场库存或工单");
        static string Clean(string? value,int max=80)
        {
            if(string.IsNullOrWhiteSpace(value)||value!=value.Trim()||value.Length>max||value.Any(char.IsControl))
                throw new Rule("请检查必填内容、长度和首尾空格");
            return value;
        }
        var key=Clean(p.Need(input is FoodFactsRequest?"material":"product"));
        note=key+" · "+Clean(p.Need("note"),240);
        var repo=store.Development;
        await Event();logged=true;
        switch(input)
        {
            case FoodFactsRequest f:
                Clean(f.Material);Clean(f.Evidence,140);
                var allergens=f.Allergens??throw new Rule("请明确填写过敏原资料");
                Require(f.Version>=0 && allergens.Length<=40 && allergens.Distinct().Count()==allergens.Length &&
                    (allergens.Length==0?f.ConfirmedNone==true:f.ConfirmedNone!=true),"请去重并明确是否有已知过敏原");
                foreach(var name in allergens)Clean(name,40);
                decimal Value(decimal? value)=>value??throw new Rule("营养数据不可留空");
                var facts=new Nutrition(Value(f.Energy),Value(f.Protein),Value(f.Fat),Value(f.Carbs),Value(f.Sodium));
                facts.Validate();
                await repo.SaveFacts(f,facts);
                response["version"]=f.Version+1;break;
            case DesignRequest r:
                Clean(r.Product);Clean(r.Name);Clean(r.Packaging);Clean(r.Process,400);
                Require(!r.Product.Any(c=>c is '/' or '\\' or ',') && r.Life is >=1 and <=3650 &&
                    r.Parts is {Length:>=1 and <=60} && r.Processing.HasValue,"请核对编码、保质期、加工费及配方明细");
                foreach(var part in r.Parts!)
                {
                    Clean(part?.Material);
                    if(!string.IsNullOrEmpty(part!.Replaces))Clean(part.Replaces);
                }
                var created=await repo.Create(r);
                response["version"]=created.Version;
                response["estimate"]=System.Text.Json.JsonSerializer.SerializeToNode(created.Estimate,
                    new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
                break;
            case DesignActionRequest r:
                Clean(r.Product);
                Require(r.Version>0&&r.Revision>0,"请指定配方版本和当前修订号");
                if(action=="plmTrial")
                {
                    Clean(r.Trial);
                    Require(r.Decision is "通过" or "失败" && r.InputKg is >0 and <=10000000 && r.OutputKg is >=0 and <=10000000 &&
                        (r.Decision!="通过"||r.OutputKg>0) && decimal.Round(r.InputKg.Value,3)==r.InputKg &&
                        decimal.Round(r.OutputKg.Value,3)==r.OutputKg,"请核对试制结果、投入及产出公斤数");
                }
                else Require(r.Trial==null && r.InputKg==null && r.OutputKg==null,"仅试制可登记投入产出");
                if(action=="plmReview")Require(r.Decision is "通过" or "驳回","请选择审批结果");
                if(action is "plmRelease" or "plmRetire")Clean(r.Token);
                response["status"]=await repo.Advance(r,action,actor);
                response["revision"]=r.Revision+1;break;
            default:throw new Rule("研发操作无效");
        }
    }
}
