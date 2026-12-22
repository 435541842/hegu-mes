namespace Hegu.MES.Domain.Tests;

using Hegu.MES.SharedKernel;

public class ExtensionTests
{
    static readonly ExtensionForm Form=new("首检记录","首检","质量",10,2,"QA","每日",4,"无",["qc"],false,
        [new("qty","数量","数字",true,0,100),new("remark","说明","文本"),new("day","日期","日期"),
         new("grade","等级","单选",Options:["A","B"])],
        [new("qty","大于","50","必填","remark","请说明数量"),new("grade","等于","B","阻止",null,"需复验")]);

    [Theory]
    [InlineData("qty","51")]
    [InlineData("qty","-1")]
    [InlineData("qty","1e1")]
    [InlineData("qty","1.0000001")]
    [InlineData("qty","")]
    [InlineData("day","2026-02-29")]
    [InlineData("grade","B")]
    [InlineData("grade","C")]
    [InlineData("extra","100")]
    public void RejectsInvalidValues(string field,string value)
    {
        Form.Validate();
        var input=new Dictionary<string,string>{{"qty","1"}};
        input[field]=value;
        Assert.Throws<Rule>(()=>Form.Evaluate(input));
    }

    [Fact]
    public void LimitsAndWhitespace()
    {
        var data=Form.Evaluate(new(){{"qty","100"},{"remark"," 复核 "},{"grade","A"}});
        Assert.Equal("复核",data["remark"]);
        Assert.Throws<Rule>(()=>(Form with { Fields=[Form.Fields[0],Form.Fields[0]] }).Validate());
        Assert.Throws<Rule>(()=>(Form with { Roles=["admin"] }).Validate());
        Assert.Throws<Rule>(()=>(Form with { Prefix="QA<script>" }).Validate());
        Assert.Throws<Rule>(()=>(Form with { Rules=[new("grade","大于","A","阻止",null,"无效")] }).Validate());
    }

    [Fact]
    public void FactoryClockAndSerial()
    {
        var t=new DateTimeOffset(2026,12,31,16,0,0,TimeSpan.Zero);
        Assert.Equal("QA-20270101-0007",Form.Serial(Form.Period(t),7));
        Assert.Equal("202612",(Form with {Cycle="每月"}).Period(t.AddMinutes(-1)));
        Assert.Equal("QA-10000",Form.Serial("",10000));
    }
}
