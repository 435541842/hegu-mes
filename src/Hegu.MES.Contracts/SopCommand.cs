namespace Hegu.MES.Contracts;

public sealed record SopCommand(Guid Id,int Line,string Action,long Doc=0,int Revision=0,
    string Station="",string Product="",string Process="",string Title="",string[]? Steps=null,
    bool Qualification=false,bool FirstPiece=false,bool Withdraw=false,string Mime="",string Media="",
    string Batch="",string Device="",string Subject="",int Step=0,string Note="",long CopyMedia=0);
