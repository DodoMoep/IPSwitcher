namespace IPSwitcher.Core.Models;

public sealed record ProfileCategory
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Name { get; init; } = string.Empty;
}
