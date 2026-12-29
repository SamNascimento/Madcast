using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Madcast.App.Services;
using Madcast.Core.Contracts;
using Madcast.Core.Sheets;

namespace Madcast.App.ViewModels;

public sealed partial class SheetFieldViewModel(SheetViewModel sheet, SheetField definition, string value) : ObservableObject
{
    private string _value = value;

    public string Key => definition.Key;
    public string Label => definition.Label;
    public bool IsLongText => definition.Kind == SheetFieldKind.LongText;
    public bool IsReadOnly => !sheet.CanEdit;
    public bool CanRoll => definition.RollFormula is not null && sheet.CanEdit;
    public bool ShowsModifier => definition.ShowsModifier;
    public string ModifierText => SheetFormula.Modifier(Value).ToString("+0;-0;+0");

    public string Value
    {
        get => _value;
        set
        {
            if (Assign(value))
                sheet.SendField(Key, value);
        }
    }

    /// <summary>Aplica um valor vindo da mesa, sem mandá-lo de volta.</summary>
    public void Receive(string value) => Assign(value);

    public void RefreshPermissions()
    {
        OnPropertyChanged(nameof(IsReadOnly));
        OnPropertyChanged(nameof(CanRoll));
    }

    private bool Assign(string value)
    {
        if (!SetProperty(ref _value, value, nameof(Value)))
            return false;
        OnPropertyChanged(nameof(ModifierText));
        return true;
    }

    [RelayCommand]
    private Task Roll() => sheet.RollAsync(Key);
}

public sealed record SheetSectionViewModel(string Title, IReadOnlyList<SheetFieldViewModel> Fields);

/// <summary>Aba de uma ficha ou anotação aberta.</summary>
public sealed partial class SheetViewModel : ObservableObject
{
    private readonly RoomViewModel _room;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(IsPublic), nameof(OwnerId))]
    private LibraryItem _item;

    public SheetViewModel(RoomViewModel room, LibraryItem item)
    {
        _room = room;
        _item = item;
        var template = SheetTemplates.Find(item.TemplateId) ?? SheetTemplates.Generic;
        TemplateName = template.Name;
        Sections =
        [
            .. template.Sections.Select(section => new SheetSectionViewModel(section.Title,
                [.. section.Fields.Select(f => new SheetFieldViewModel(this, f, item.Fields.GetValueOrDefault(f.Key, "")))])),
        ];
    }

    public string TemplateName { get; }
    public IReadOnlyList<SheetSectionViewModel> Sections { get; }
    public string Title => Item.Name;
    public bool CanEdit => _room.Library.CanEdit(Item);
    public bool IsMaster => _room.IsMaster;

    public IReadOnlyList<PromptOption> Owners =>
    [
        new(null, "(sem dono)"),
        .. _room.Participants.Where(p => !p.Model.IsMaster).Select(p => new PromptOption(p.Model.Id, p.Nick)),
    ];

    // O servidor é quem confirma: a tela só muda quando a biblioteca atualizada chega.
    public bool IsPublic
    {
        get => Item.IsPublic;
        set => _ = SendAndRefresh("SetItemPublic", value);
    }

    public string? OwnerId
    {
        get => Item.OwnerId;
        set
        {
            // O ComboBox avisa também quando a própria tela atualiza a lista.
            if (IsMaster && value != Item.OwnerId)
                _ = SendAndRefresh("SetItemOwner", value);
        }
    }

    public void Update(LibraryItem item)
    {
        var couldEdit = CanEdit;
        Item = item;
        if (couldEdit != CanEdit)
        {
            OnPropertyChanged(nameof(CanEdit));
            foreach (var field in AllFields)
                field.RefreshPermissions();
        }
    }

    public void ReceiveField(SheetFieldChange change) =>
        AllFields.FirstOrDefault(f => f.Key == change.Key)?.Receive(change.Value);

    /// <summary>Usado ao reconectar, quando mudanças de outras pessoas podem ter se perdido.</summary>
    public void ReceiveAllFields()
    {
        foreach (var field in AllFields)
            field.Receive(Item.Fields.GetValueOrDefault(field.Key, ""));
    }

    public void SendField(string key, string value)
    {
        _room.QueueField(new SheetFieldChange(Item.Id, key, value));
    }

    public async Task RollAsync(string key)
    {
        // A rolagem é calculada na mesa, que precisa já conhecer o que acabou de ser digitado.
        await _room.FlushFieldsAsync();
        await _room.TryAsync(c => c.SendAsync("RollSheetField", Item.Id, key));
    }

    [RelayCommand]
    private void Close() => _room.CloseSheet(this);

    private IEnumerable<SheetFieldViewModel> AllFields => Sections.SelectMany(s => s.Fields);

    private async Task SendAndRefresh(string method, object? value)
    {
        await _room.TryAsync(c => c.SendAsync(method, Item.Id, value));
        OnPropertyChanged(nameof(IsPublic));
        OnPropertyChanged(nameof(OwnerId));
    }
}
