using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Madcast.App.Services;
using Madcast.Core.Contracts;
using Madcast.Core.Sheets;

namespace Madcast.App.ViewModels;

public sealed partial class LibraryNodeViewModel(LibraryViewModel library, LibraryItem item) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(IsPublic), nameof(CanEdit), nameof(VisibilityAction), nameof(IsHiddenFromPlayers))]
    private LibraryItem _item = item;

    [ObservableProperty] private bool _isExpanded = true;
    [ObservableProperty] private bool _isSelected;

    public ObservableCollection<LibraryNodeViewModel> Children { get; } = [];
    public string Name => Item.Name;
    public bool IsPublic => Item.IsPublic;
    public bool IsHiddenFromPlayers => !Item.IsPublic;
    public bool IsFolder => Item.Kind == LibraryItemKind.Folder;
    public bool CanEdit => library.CanEdit(Item);
    public string VisibilityAction => IsPublic ? "Esconder dos outros" : "Mostrar para todos";

    public string Icon => Item.Kind switch
    {
        LibraryItemKind.Folder => "\uE8B7",
        LibraryItemKind.Character => "\uE77B",
        _ => "\uE7C3",
    };

    [RelayCommand] private void Open() => library.Open(this);
    [RelayCommand] private Task Rename() => library.RenameAsync(this);
    [RelayCommand] private Task ToggleVisibility() => library.ToggleVisibilityAsync(this);
    [RelayCommand] private Task Move() => library.MoveAsync(this);
    [RelayCommand] private Task Delete() => library.DeleteAsync(this);
}

public sealed partial class LibraryViewModel(RoomViewModel room) : ObservableObject
{
    private readonly Dictionary<string, LibraryNodeViewModel> _nodes = [];

    [ObservableProperty] private string _search = "";

    public RoomViewModel Room => room;
    public ObservableCollection<LibraryNodeViewModel> Roots { get; } = [];

    partial void OnSearchChanged(string value) => Rebuild();

    public LibraryItem? Find(string id) => _nodes.GetValueOrDefault(id)?.Item;

    public bool CanEdit(LibraryItem item) => room.IsMaster || item.OwnerId == room.MyId;

    public void Apply(IReadOnlyList<LibraryItem> items)
    {
        foreach (var removed in _nodes.Keys.Except(items.Select(i => i.Id)).ToList())
            _nodes.Remove(removed);
        foreach (var item in items)
        {
            if (_nodes.TryGetValue(item.Id, out var node))
                node.Item = item;
            else
                _nodes[item.Id] = new LibraryNodeViewModel(this, item);
        }
        Rebuild();
    }

    /// <summary>Mantém a cópia local em dia, para uma ficha reaberta mostrar o valor atual.</summary>
    public void ApplyField(SheetFieldChange change)
    {
        if (_nodes.TryGetValue(change.ItemId, out var node))
            node.Item = node.Item with
            {
                Fields = new Dictionary<string, string>(node.Item.Fields) { [change.Key] = change.Value },
            };
    }

    private void Rebuild()
    {
        var search = Search.Trim();
        // Na busca a árvore vira uma lista: o caminho das pastas só atrapalharia.
        var visible = search.Length == 0
            ? _nodes.Values.ToList()
            : _nodes.Values.Where(n => n.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)).ToList();

        foreach (var node in _nodes.Values)
            Fill(node.Children, search.Length == 0 ? visible.Where(n => n.Item.ParentId == node.Item.Id) : []);

        // Um item próprio dentro de pasta escondida aparece na raiz, porque a pasta não chega aqui.
        Fill(Roots, search.Length == 0
            ? visible.Where(n => n.Item.ParentId is null || !_nodes.ContainsKey(n.Item.ParentId))
            : visible);
    }

    private static void Fill(ObservableCollection<LibraryNodeViewModel> target, IEnumerable<LibraryNodeViewModel> nodes) =>
        target.Sync(
            nodes.OrderByDescending(n => n.IsFolder).ThenBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase).ToList(),
            n => n.Item.Id, n => n.Item.Id, n => n, (_, _) => { });

    public void Open(LibraryNodeViewModel node)
    {
        if (node.IsFolder)
            node.IsExpanded = !node.IsExpanded;
        else
            room.OpenSheet(node.Item);
    }

    [RelayCommand]
    private Task CreateCharacter() => CreateAsync(LibraryItemKind.Character, new PromptRequest("Novo personagem")
    {
        TextLabel = "Nome do personagem",
        OptionsLabel = "Modelo de ficha",
        Options = [.. SheetTemplates.ForCharacters.Select(t => new PromptOption(t.Id, t.Name))],
        SelectedOptionId = SheetTemplates.D20.Id,
    });

    [RelayCommand]
    private Task CreateNote() =>
        CreateAsync(LibraryItemKind.Note, new PromptRequest("Nova anotação") { TextLabel = "Título" });

    [RelayCommand]
    private Task CreateFolder() =>
        CreateAsync(LibraryItemKind.Folder, new PromptRequest("Nova pasta") { TextLabel = "Nome da pasta" });

    private async Task CreateAsync(LibraryItemKind kind, PromptRequest request)
    {
        if (room.Dialogs.Prompt(request) is not { } answer)
            return;

        var selected = _nodes.Values.FirstOrDefault(n => n.IsSelected);
        var parentId = selected is null ? null : selected.IsFolder ? selected.Item.Id : selected.Item.ParentId;
        // O pai de um item próprio pode ser uma pasta que este jogador não enxerga.
        if (parentId is not null && !_nodes.ContainsKey(parentId))
            parentId = null;

        await room.TryAsync(client => client.RequestAsync<string>("CreateItem",
            new NewLibraryItem(kind, answer.Text, parentId, answer.OptionId)));
    }

    public async Task RenameAsync(LibraryNodeViewModel node)
    {
        var answer = room.Dialogs.Prompt(new PromptRequest("Renomear") { TextLabel = "Novo nome", Text = node.Name });
        if (answer is not null)
            await room.TryAsync(c => c.SendAsync("RenameItem", node.Item.Id, answer.Text));
    }

    public Task ToggleVisibilityAsync(LibraryNodeViewModel node) =>
        room.TryAsync(c => c.SendAsync("SetItemPublic", node.Item.Id, !node.Item.IsPublic));

    public async Task MoveAsync(LibraryNodeViewModel node)
    {
        var folders = _nodes.Values.Where(n => n.IsFolder && n != node).OrderBy(n => n.Name);
        var answer = room.Dialogs.Prompt(new PromptRequest($"Mover {node.Name}")
        {
            OptionsLabel = "Pasta de destino",
            Options = [new PromptOption(null, "(raiz)"), .. folders.Select(f => new PromptOption(f.Item.Id, f.Name))],
            SelectedOptionId = node.Item.ParentId,
        });
        if (answer is not null)
            await room.TryAsync(c => c.SendAsync("MoveItem", node.Item.Id, answer.OptionId));
    }

    public async Task DeleteAsync(LibraryNodeViewModel node)
    {
        var warning = node.IsFolder ? $"Excluir a pasta {node.Name} e tudo dentro dela?" : $"Excluir {node.Name}?";
        if (room.Dialogs.Confirm(warning + " Não dá para desfazer."))
            await room.TryAsync(c => c.SendAsync("DeleteItem", node.Item.Id));
    }
}
