namespace Hegu.MES.Domain;

using System.Globalization;

public sealed record MeasureUnit(string Name, decimal Factor);
public sealed record MeasureBasis(string Material, string StockUnit, decimal PerCase, int Plan,
    decimal Tolerance, int Revision, MeasureUnit[] Units)
{
    // Factors are counts of the same smallest reference unit (mg, µL or individual items).
    public string Stamp => FormattableString.Invariant($"{Material}|{StockUnit}|{PerCase:G29}|{Revision}|{Units[0].Factor:G29}");

    public static readonly IReadOnlyList<string> Pieces = Array.AsReadOnly(new[]{"瓶","支","袋","桶","个","件","片","盒","卷","包","箱"});
    static readonly MeasureUnit[] Mass = [new("kg",1000000),new("g",1000),new("mg",1)];
    static readonly MeasureUnit[] Volume = [new("L",1000000),new("mL",1000)];
    static string Canonical(string unit) => unit switch
    {
        "千克" or "公斤" or "KG"=>"kg", "克"=>"g", "毫克"=>"mg",
        "升" or "l"=>"L", "毫升" or "ml" or "ML"=>"mL", _=>unit
    };

    public static MeasureBasis Create(string material,string stock,decimal kg,decimal rate,int plan,
        decimal tolerance,int revision,string piece="",int count=0)
    {
        if(tolerance is <0 or >=100 || decimal.Round(tolerance,3)!=tolerance)
            throw new Rule("公差百分比须在 0 至 100 之间，不含 100，最多三位小数");
        var baseUnit=Canonical(stock);
        var standard=Mass.Concat(Volume).FirstOrDefault(u=>u.Name==baseUnit);
        MeasureUnit[] units;
        if(piece!="" || count!=0)
        {
            if(standard!=null || !Pieces.Contains(piece) || piece==stock || count is <2 or >1000000)
                throw new Rule("请核对包装与内装计数单位及每包装数量");
            units=[new(stock,count),new(piece,1)];
        }
        else if(standard!=null)
        {
            var mass=Mass.Contains(standard);
            if(mass && kg>0 && kg*1000000!=standard.Factor)throw new Rule("物料净重与质量单位矛盾，请核对档案");
            units=[new(stock,standard.Factor),..(mass?Mass:Volume).Where(u=>u.Name!=stock)];
        }
        else if(kg>0) units=[new(stock,kg*1000000),..Mass];
        else units=[new(stock,1)];
        return new(material,stock,rate,plan,tolerance,revision,units);
    }

    public static decimal Read(string? s)
    {
        if(string.IsNullOrEmpty(s) || s.Length>18 || s[0]=='.' || s[^1]=='.' ||
            s.Any(c=>!char.IsAsciiDigit(c) && c!='.') ||
            !decimal.TryParse(s,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var value) ||
            value>1000000000 || decimal.Round(value,6)!=value)
            throw new Rule("请输入 0 至 10 亿的十进制数，最多六位小数");
        return value;
    }

    public MeasureResult Evaluate(string unit,decimal gross,decimal tare,int cases)
    {
        if(PerCase is <=0 or >10000000 || decimal.Round(PerCase,9)!=PerCase)
            throw new Rule("请核对本批配方快照的每箱标准用量，最多九位小数");
        if(cases<1 || cases>Plan || cases>10000000)throw new Rule("本次对应箱数须为工单计划内的正整数");
        var u=Units.SingleOrDefault(v=>v.Name==unit) ?? throw new Rule("该物料不支持此单位换算");
        if(gross<=tare || tare<0)throw new Rule("毛重必须大于皮重，皮重不能为负");
        if(!Mass.Concat(Volume).Any(x=>x.Name==Canonical(unit)) && (tare!=0 || gross!=decimal.Truncate(gross)))
            throw new Rule("计数单位只接受整数且不能扣皮");
        var net=gross-tare;
        var raw=net*u.Factor;
        var quantity=decimal.Round(raw/Units[0].Factor,3);
        if(quantity is <=0 or >10000000 || quantity*Units[0].Factor!=raw)
            throw new Rule("净量不能精确换算为三位小数的库存量，请调整称量或库存单位");
        var target=PerCase*cases;
        if(target>10000000)throw new Rule("本次目标用量过大，请分次称量");
        var margin=target*Tolerance/100;
        return new(unit,gross,tare,net,quantity,StockUnit,cases,target,margin,quantity-target,
            Math.Abs(quantity-target)<=margin,Tolerance,Revision,Units[0].Factor);
    }
}

public sealed record MeasureResult(string Unit,decimal Gross,decimal Tare,decimal Net,decimal Quantity,
    string StockUnit,int Cases,decimal Target,decimal Margin,decimal Difference,bool Passed,decimal Tolerance,
    int Revision,decimal StockFactor);
