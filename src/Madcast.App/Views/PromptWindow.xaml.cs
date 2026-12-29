using System.Windows;
using System.Windows.Automation;
using Madcast.App.Services;

namespace Madcast.App.Views;

public partial class PromptWindow : Window
{
    private readonly PromptRequest _request;

    public PromptWindow(PromptRequest request)
    {
        InitializeComponent();
        DarkTitleBar.Apply(this);
        _request = request;
        Title = request.Title;

        TextLabel.Text = request.TextLabel;
        AnswerInput.Text = request.Text;
        TextPanel.Visibility = VisibleIf(request.TextLabel is not null);
        AutomationProperties.SetName(AnswerInput, request.TextLabel ?? "");

        NumberLabel.Text = request.NumberLabel;
        NumberInput.Text = request.Number.ToString();
        NumberPanel.Visibility = VisibleIf(request.NumberLabel is not null);
        AutomationProperties.SetName(NumberInput, request.NumberLabel ?? "");

        OptionsLabel.Text = request.OptionsLabel;
        OptionsInput.ItemsSource = request.Options;
        OptionsInput.SelectedItem = request.Options.FirstOrDefault(o => o.Id == request.SelectedOptionId) ?? request.Options.FirstOrDefault();
        OptionsPanel.Visibility = VisibleIf(request.Options.Count > 0);
        AutomationProperties.SetName(OptionsInput, request.OptionsLabel);

        Loaded += (_, _) =>
        {
            AnswerInput.Focus();
            AnswerInput.SelectAll();
        };
    }

    public PromptResult? Result { get; private set; }

    private static Visibility VisibleIf(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        var text = AnswerInput.Text.Trim();
        var number = 0;
        if (_request.TextLabel is not null && text.Length == 0)
            ShowError($"Preencha: {_request.TextLabel.ToLowerInvariant()}.");
        else if (_request.NumberLabel is not null && (!int.TryParse(NumberInput.Text, out number) || number < 1))
            ShowError($"{_request.NumberLabel}: use um número a partir de 1.");
        else
        {
            Result = new PromptResult(text, number, (OptionsInput.SelectedItem as PromptOption)?.Id);
            DialogResult = true;
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
