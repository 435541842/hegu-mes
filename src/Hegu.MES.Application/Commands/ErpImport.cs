namespace Hegu.MES.Application;

using System.Text.Json.Nodes;

// Mapping profiles for an upstream gateway. The caller cannot supply an MES identity or operation.
public static class ErpImport
{
    public static string External(string adapter,string key)=>(adapter,key) switch
    {
        ("金蝶网关","code")=>"FNumber",("金蝶网关","name")=>"FName",
        ("金蝶网关","product" or "material")=>"FMaterialId",("金蝶网关","supplier")=>"FSupplierId",
        ("金蝶网关","customer")=>"FCustId",("金蝶网关","qty")=>"FQty",
        ("金蝶网关","day")=>"FDate",("金蝶网关","due")=>"FDeliveryDate",
        ("用友网关","code" or "product" or "material")=>"cInvCode",("用友网关","name")=>"cInvName",
        ("用友网关","supplier")=>"cVenName",("用友网关","customer")=>"cCusName",
        ("用友网关","qty")=>"iQuantity",("用友网关","day")=>"dDate",("用友网关","due")=>"dDueDate",
        _=>key
    };

    public static JsonObject Normalize(string adapter,ErpSubmission request)
    {
        if(request.Data is null || request.Data.Count>16) throw new Rule("缺少单据或字段过多");
        var row=new JsonObject();
        foreach(var key in ErpPolicy.Command(request.Topic).Fields.Split(' '))
        {
            var external=External(adapter,key);
            if(!request.Data.TryGetPropertyValue(external,out var value))continue;
            if(value is not JsonValue || value.ToString().Length>260 || value.ToString().Any(char.IsControl))
                throw new Rule("字段格式不正确 "+external);
            var valid=key switch {
                "kg" or "qty" or "price" or "credit" or "days" or "revision" or "line" or "version" =>
                    value.GetValueKind()==System.Text.Json.JsonValueKind.Number,
                "enabled"=>value.GetValueKind() is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False,
                _=>value.GetValueKind()==System.Text.Json.JsonValueKind.String && value.ToString().Trim().Length>0
            };
            if(!valid)throw new Rule("字段类型错误 "+external);
            row[key]=value.DeepClone();
        }
        if(row.Count!=request.Data.Count)throw new Rule("存在未映射字段，请核对网关类型和字段名称");
        if(request.Topic=="material" && (row.Str("kind") is not ("主料" or "辅料" or "包材" or "调味料" or "原料")
            || row.Int("days") is <1 or >36500 || row.Need("code").Length>60))throw new Rule("请核对物料类别、编号和保质期");
        if(request.Topic is "vendor" or "customer" && !row.ContainsKey("revision"))throw new Rule("请指定档案版本");
        if(request.Topic=="work" && (row.Int("line")<1 || row.Num("qty")<=0))throw new Rule("请核对产线与计划数量");
        return row;
    }

    public static async Task<JsonObject> Execute(ICommandSession session,ICommandInputs inputs,string client,
        string reference,string topic,JsonObject data)
    {
        var (action,role,_)=ErpPolicy.Command(topic);
        var actor=new Staff("erp:"+client,role,"ERP · "+client,"integration",false);
        var body=(JsonObject)data.DeepClone();
        body["id"]=Guid.NewGuid().ToString();
        body["device"]="ERP-"+client;
        body["note"]="ERP "+client+" · "+reference;
        var result=await new CommandExecution(session,actor,inputs).Run(action,body);
        result["reference"]=reference;
        result["topic"]=topic;
        if(topic is "material" or "vendor" or "customer")
            result["key"]=data.Str(topic=="material"?"code":topic=="customer"?"customer":"supplier");
        return result;
    }
}
