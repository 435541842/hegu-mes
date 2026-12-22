using Hegu.MES.SharedKernel;
namespace Hegu.MES.Domain.Tests;

public class FinanceTests
{
    [Fact]
    public void RefundAndCreditRemainPossibleAfterNetPayableDrops()
    {
        var ledger=new AccountsPayable(true,true,50,60,80);
        ledger.Validate("退款",10);
        ledger.Validate("红字",30);
        Assert.Throws<Rule>(()=>ledger.Validate("付款",1));
        Assert.Throws<Rule>(()=>ledger.Validate("发票",1));
        Assert.Throws<Rule>(()=>ledger.Validate("退款",61));
        Assert.Throws<Rule>(()=>ledger.Validate("红字",81));
    }

    [Fact]
    public void ReconciliationAndPostingPrecedePayment()
    {
        var ledger=new AccountsPayable(true,false,50,0,0);
        ledger.Validate("确认",0);
        Assert.Throws<Rule>(()=>(ledger with {Matched=false}).Validate("确认",0));
        Assert.Throws<Rule>(()=>ledger.Validate("付款",10));
        Assert.Throws<Rule>(()=>(ledger with {Current=true}).Validate("付款",1.001m));
    }

    [Fact]
    public void RemainderReturnsAtBatchCostAfterPriceChange()
    {
        var b=new CostBook();
        b.Stock("R").Add(10,100);
        b.Consume("A","R",5);
        b.Stock("R").Add(5,100);
        Assert.Equal(15m,b.Stock("R").Price);
        b.Consume("A","R",-1);
        Assert.Equal(40m,b.ProcessAmount("A",0));
        Assert.Equal(160m,b.Stock("R").Amount);
        b.Stock("W").Add(2,b.ProcessAmount("A",6));
        b.Consume("B","W",1);
        Assert.Equal(26m,b.ProcessAmount("B",3));
    }

    [Fact]
    public void MissingPricesPropagateUntilDepletion()
    {
        var book=new CostBook();
        var pool=book.Stock("R");
        pool.Add(1,null);
        pool.Add(1,4);
        book.Consume("A","R",2);
        Assert.Null(book.ProcessAmount("A",7));
        pool.Add(2,10);
        Assert.Equal(5m,pool.Price);
    }
}
