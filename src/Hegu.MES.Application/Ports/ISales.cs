namespace Hegu.MES.Application;

public interface ISales
{
    Task Customer(CustomerRequest request,string actor);
    Task Price(SellingPriceRequest request,DateOnly valid,string actor);
    Task Contract(string code,SellRequest request,DateOnly due,string actor);
    Task<string> LinkShipment(string id,string batch,string customer,int units,string sale,string exchange);
    Task<string> Return(CustomerReturnRequest request,string code,string actor);
    Task Collect(CollectionRequest request,DateOnly booked,string actor);
}
