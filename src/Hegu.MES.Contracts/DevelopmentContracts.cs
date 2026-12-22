namespace Hegu.MES.Contracts;

public record FoodFactsRequest(string Id,string Device,string Material,int Version,
    decimal? Energy,decimal? Protein,decimal? Fat,decimal? Carbs,decimal? Sodium,string[] Allergens,
    bool? ConfirmedNone,string Evidence,string Note):IOperationRequest;
public record DesignPart(string Material,decimal Rate,string? Replaces=null);
public record DesignRequest(string Id,string Device,string Product,string Name,string Packaging,int Packs,
    decimal Grams,int Life,string Process,decimal? Processing,DesignPart[] Parts,string Note):IOperationRequest;
public record DesignActionRequest(string Id,string Device,string Product,int Version,int Revision,string Note,
    string? Decision=null,string? Trial=null,decimal? InputKg=null,decimal? OutputKg=null,string? Token=null):IOperationRequest;
