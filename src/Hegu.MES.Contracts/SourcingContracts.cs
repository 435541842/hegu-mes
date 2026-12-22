namespace Hegu.MES.Contracts;

public sealed record VendorRequest(string Id, string Device, string Supplier, string Contact, string Phone, string Certificate,
    string Valid, bool? Enabled, int Revision, string Note) : IOperationRequest;
public sealed record InquiryRequest(string Id, string Device, string Material, decimal Qty, string Zone, string Due, string Note) : IOperationRequest;
public sealed record QuoteRequest(string Id, string Device, string Inquiry, string Supplier, decimal Price,
    string Delivery, string Valid, string Note) : IOperationRequest;
public sealed record IncomingRequest(string Id, string Device, string Lot, string Verdict, string Report, string Note) : IOperationRequest;
public sealed record BillRequest(string Id, string Device, string Po, string Snapshot, long Previous, decimal Claimed, string Reference, string Note) : IOperationRequest;
