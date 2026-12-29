namespace Madcast.Core.Sheets;

public enum LibraryItemKind { Folder, Character, Note }

public sealed record LibraryItem
{
    public required string Id { get; init; }
    public required LibraryItemKind Kind { get; init; }
    public required string Name { get; init; }
    public string? ParentId { get; init; }
    public string? OwnerId { get; init; }

    /// <summary>Quando falso, só o mestre e o dono enxergam o item.</summary>
    public bool IsPublic { get; init; }
    public string? TemplateId { get; init; }
    public IReadOnlyDictionary<string, string> Fields { get; init; } = new Dictionary<string, string>();
}
