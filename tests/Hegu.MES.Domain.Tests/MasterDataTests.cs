namespace Hegu.MES.Domain.Tests;

using Hegu.MES.SharedKernel;

public class MasterDataTests
{
    static readonly MasterRecord A=new("物料"," ｍ-01 ","  红豆　 原料  ","粮食","A  1");
    [Fact]
    public void NormalizeAndRetainIdentity()
    {
        var row=A.Standard();
        Assert.Equal("M-01",row.Code);
        Assert.Equal("红豆 原料",row.Name);
        Assert.Equal("A  1",row.Local);
        Assert.Equal(row,row.Standard());
    }
    [Theory]
    [InlineData("2AB")]
    [InlineData("A B")]
    [InlineData("A/5")]
    [InlineData("A\nB")]
    [InlineData("@formula")]
    public void RejectKeys(string code)=>Assert.Throws<Rule>(()=>(A with {Code=code}).Standard());
    [Fact]
    public void RejectAmbiguousBatches()
    {
        Assert.Throws<Rule>(()=>MasterRecord.Batch([A,A with{Code="M-01",Local=""}]));
        Assert.Throws<Rule>(()=>MasterRecord.Batch([A,A with{Code="M-02"}]));
        Assert.Throws<Rule>(()=>MasterRecord.Batch([A with {Version=1,Redirect="M-01",TargetVersion=1}]));
        Assert.Throws<Rule>(()=>MasterRecord.Batch([A with {Version=1,Redirect="M-02"}]));
        Assert.Throws<Rule>(()=>MasterRecord.Batch([A with {Category="  "}]));
        Assert.Throws<Rule>(()=>MasterRecord.Batch([A with {Name="＝非法"}]));
        Assert.Throws<Rule>(()=>MasterRecord.Batch([A with {Kind="现金"}]));
        Assert.Throws<Rule>(()=>MasterRecord.Batch(new MasterRecord[501]));
        Assert.Equal(2,MasterRecord.Batch([A,A with{Kind="产品"}]).Length);
    }
}
