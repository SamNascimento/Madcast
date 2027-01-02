namespace Madfire.App.Services;

public sealed record PromptOption(string? Id, string Name);

public sealed record PromptRequest(string Title)
{
    /// <summary>Nulo esconde o campo de texto.</summary>
    public string? TextLabel { get; init; }
    public string Text { get; init; } = "";
    public string? NumberLabel { get; init; }
    public int Number { get; init; } = 1;
    public string OptionsLabel { get; init; } = "";
    public IReadOnlyList<PromptOption> Options { get; init; } = [];
    public string? SelectedOptionId { get; init; }
}

public sealed record PromptResult(string Text, int Number, string? OptionId);

/// <summary>Janelas de pergunta, isoladas para os view models não dependerem delas.</summary>
public interface IDialogs
{
    PromptResult? Prompt(PromptRequest request);
    bool Confirm(string message);
    IReadOnlyList<string> PickAudioFiles();
    void ShowAbout();
}
