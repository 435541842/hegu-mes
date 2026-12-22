namespace Hegu.MES.SharedKernel;

public class Rule(string text, int status = 422) : Exception(text) { public int Status { get; } = status; }

public abstract class AggregateRoot<T>(T id) where T : notnull
{
    public T Id { get; } = id;
    private readonly List<IDomainEvent> pending = [];
    public IReadOnlyList<IDomainEvent> Events => pending.AsReadOnly();
    protected void Raise(IDomainEvent change) => pending.Add(change);
}
public interface IDomainEvent { string AggregateId { get; } }
