using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using Madcast.App.Services;
using Madcast.App.ViewModels;
using Madcast.App.Views;
using Madcast.Core.Combat;
using Microsoft.Win32;

namespace Madcast.Tests;

public sealed class ThemePreferenceTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private string SettingsFile => Path.Combine(_directory.Path, "settings.json");
    public void Dispose() => _directory.Dispose();

    private sealed class RecordingThemes : IThemeService
    {
        public List<ThemePreference> Applied { get; } = [];
        public void Apply(ThemePreference preference) => Applied.Add(preference);
    }

    [Fact]
    public void Follows_windows_by_default() =>
        Assert.Equal(ThemePreference.System, AppSettings.Load(null, _directory.Path).Theme);

    [Theory]
    [InlineData(ThemePreference.System)]
    [InlineData(ThemePreference.Light)]
    [InlineData(ThemePreference.Dark)]
    public void Is_saved_as_text(ThemePreference preference)
    {
        var settings = AppSettings.Load(null, _directory.Path);
        settings.ChooseTheme(preference);
        settings.Save();
        Assert.Contains($"\"Theme\": \"{preference}\"", File.ReadAllText(SettingsFile));
        Assert.Equal(preference, AppSettings.Load(null, _directory.Path).Theme);
    }

    [Theory]
    [InlineData("\"Sepia\"")]
    [InlineData("\"\"")]
    [InlineData("\"1\"")]
    [InlineData("\"Light,Dark\"")]
    [InlineData("1")]
    [InlineData("true")]
    [InlineData("null")]
    [InlineData("{ \"Name\": \"Dark\" }")]
    [InlineData("[\"Dark\"]")]
    public void Unknown_value_becomes_system_and_keeps_everything_else(string json)
    {
        var settings = AppSettings.Load(null, _directory.Path);
        settings.Nick = "Ana";
        settings.Rooms.Add(new SavedRoom("1", "Primeira", "", DateTimeOffset.Now));
        settings.Save();
        var saved = File.ReadAllText(SettingsFile);
        Assert.Contains("\"Theme\": \"System\"", saved);
        File.WriteAllText(SettingsFile, saved.Replace("\"Theme\": \"System\"", $"\"Theme\": {json}"));

        var loaded = AppSettings.Load(null, _directory.Path);
        Assert.Equal(ThemePreference.System, loaded.Theme);
        Assert.Equal(("Ana", settings.ClientSecret), (loaded.Nick, loaded.ClientSecret));
        Assert.Equal("Primeira", Assert.Single(loaded.Rooms).Name);
        Assert.False(File.Exists(SettingsFile + ".broken"));
    }

    [Fact]
    public void Choosing_applies_and_saves()
    {
        var themes = new RecordingThemes();
        var appearance = new AppearanceViewModel(AppSettings.Load(null, _directory.Path), themes);
        appearance.SelectedIndex = appearance.Options.ToList().IndexOf("Claro");
        // O ComboBox informa -1 ao ser desmontado, e isso não é uma escolha.
        appearance.SelectedIndex = -1;
        Assert.Equal([ThemePreference.Light], themes.Applied);
        Assert.Equal(ThemePreference.Light, AppSettings.Load(null, _directory.Path).Theme);

        appearance.SelectedIndex = appearance.Options.ToList().IndexOf("Escuro");
        Assert.Equal(ThemePreference.Dark, themes.Applied[^1]);
    }

    [Fact]
    public void Failing_to_save_is_reported_and_the_choice_is_kept_for_the_next_save()
    {
        var settings = AppSettings.Load(null, _directory.Path);
        var themes = new RecordingThemes();
        var main = new MainViewModel(settings, new AppFlowTests.FakeDialogs(), new AppearanceViewModel(settings, themes));
        using (new FileStream(SettingsFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            main.Appearance.SelectedIndex = 1;
        Assert.Equal([ThemePreference.Light], themes.Applied);
        Assert.Contains("não consegui salvar", ((HomeViewModel)main.Current).Error);

        settings.Save();
        Assert.Equal(ThemePreference.Light, AppSettings.Load(null, _directory.Path).Theme);
    }

    [Fact]
    public void Another_window_saving_does_not_undo_the_choice()
    {
        var first = AppSettings.Load(null, _directory.Path);
        var second = AppSettings.Load(null, _directory.Path);
        first.ChooseTheme(ThemePreference.Light);
        first.Save();
        second.Nick = "Ana";
        second.Save();
        Assert.Equal(ThemePreference.Light, AppSettings.Load(null, _directory.Path).Theme);

        // Quem escolheu por último é quem vale.
        second.ChooseTheme(ThemePreference.Dark);
        second.Save();
        first.Save();
        Assert.Equal(ThemePreference.Dark, AppSettings.Load(null, _directory.Path).Theme);

        // Escolher o valor que já estava na memória desta janela também é uma escolha.
        second.ChooseTheme(ThemePreference.Light);
        second.Save();
        first.ChooseTheme(ThemePreference.Dark);
        first.Save();
        Assert.Equal(ThemePreference.Dark, AppSettings.Load(null, _directory.Path).Theme);
    }
}

public class PaletteTests
{
    private const double MinimumContrast = 4.5;

    private static Dictionary<string, string> Read(string theme)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        return XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Themes", $"Colors.{theme}.xaml")).Root!.Elements()
            .ToDictionary(e => e.Attribute(x + "Key")!.Value, e => e.Attribute("Color")!.Value);
    }

    [Fact]
    public void Both_have_the_same_keys() => Assert.Equal(Read("Dark").Keys.Order(), Read("Light").Keys.Order());

    [Fact]
    public void High_contrast_has_the_same_keys() => Assert.Equal(Read("Dark").Keys.Order(), Read("HighContrast").Keys.Order());

    public static TheoryData<string, string, string> TextPairs()
    {
        var pairs = new TheoryData<string, string, string>();
        foreach (var theme in new[] { "Dark", "Light" })
        {
            foreach (var text in new[] { "Text", "Muted", "Accent", "Friend", "Foe", "Whisper" })
                foreach (var background in new[] { "Window", "Panel", "Raised", "Current" })
                    pairs.Add(theme, text, background);
            pairs.Add(theme, "OnAccent", "Accent");
            pairs.Add(theme, "OnSelection", "Selection");
            pairs.Add(theme, "OnAccent", "AccentPressed");
            pairs.Add(theme, "Text", "Error");
        }
        return pairs;
    }

    [Theory]
    [MemberData(nameof(TextPairs))]
    public void Text_is_readable(string theme, string text, string background)
    {
        var palette = Read(theme);
        var (first, second) = (Luminance(palette[text + "Brush"]), Luminance(palette[background + "Brush"]));
        var contrast = (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
        Assert.True(contrast >= MinimumContrast, $"{text} sobre {background} ({theme}): {contrast:0.00}:1.");
    }

    /// <summary>O realce precisa aparecer contra o fundo, não só deixar o texto legível.</summary>
    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void Selection_stands_out_from_the_surfaces(string theme)
    {
        var palette = Read(theme);
        var selection = Luminance(palette["SelectionBrush"]);
        foreach (var name in new[] { "Panel", "Raised" })
        {
            var background = Luminance(palette[name + "Brush"]);
            var contrast = (Math.Max(selection, background) + 0.05) / (Math.Min(selection, background) + 0.05);
            Assert.True(contrast >= 2.8, $"Selection sobre {name} ({theme}): {contrast:0.00}:1.");
        }
    }

    /// <summary>A barra não é texto, e a WCAG pede 3:1 para partes gráficas.</summary>
    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void Bars_stand_out_from_their_track(string theme)
    {
        var palette = Read(theme);
        var (bar, track) = (Luminance(palette["BarBrush"]), Luminance(palette["TrackBrush"]));
        var contrast = (Math.Max(bar, track) + 0.05) / (Math.Min(bar, track) + 0.05);
        Assert.True(contrast >= 4, $"BarBrush sobre TrackBrush ({theme}): {contrast:0.00}:1.");
    }

    /// <summary>
    /// O pior fundo que o Mica costuma dar: a tinta dele, a 80%, sobre um papel de parede branco no tema
    /// escuro e preto no claro. É uma estimativa, porque o Windows não publica essa composição.
    /// </summary>
    [Theory]
    [InlineData("Dark", "#202020", "#FFFFFF")]
    [InlineData("Light", "#F3F3F3", "#000000")]
    public void Text_is_readable_over_the_glass(string theme, string tint, string wallpaper)
    {
        var palette = Read(theme);
        var backdrop = Over(palette["BackdropBrush"], Over("#CC" + tint[1..], wallpaper));
        foreach (var background in new[] { backdrop, Over(palette["ChromeBrush"], backdrop) })
        {
            foreach (var text in new[] { "Text", "Muted" })
            {
                var (first, second) = (Luminance(palette[text + "Brush"]), Luminance(background));
                var contrast = (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
                Assert.True(contrast >= MinimumContrast, $"{text} sobre {background} ({theme}): {contrast:0.00}:1.");
            }
        }
    }

    /// <summary>A cor que se vê ao pintar <paramref name="top"/> (#AARRGGBB) sobre uma cor opaca.</summary>
    private static string Over(string top, string bottom)
    {
        static int Channel(string color, int start) => int.Parse(color.AsSpan(start, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var alpha = Channel(top, 1) / 255d;
        return "#" + string.Concat(new[] { 0, 2, 4 }.Select(i =>
            ((int)Math.Round(Channel(top, 3 + i) * alpha + Channel(bottom, 1 + i) * (1 - alpha))).ToString("X2")));
    }

    /// <summary>Luminância relativa, como a WCAG define.</summary>
    private static double Luminance(string color)
    {
        // Com transparência, o contraste dependeria do que está atrás.
        Assert.Matches("^#[0-9A-Fa-f]{6}$", color);
        double Channel(int start)
        {
            var value = int.Parse(color.AsSpan(start, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255d;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
    }
}

/// <summary>Usa o tema Fluent de verdade, porque o destaque depende de como o WPF monta os pincéis dele.</summary>
[Collection(WpfCollection.Name)]
public class ThemeServiceTests
{
    private static ResourceDictionary Resources => Application.Current.Resources;
    private static Color ColorOf(string key) => ((SolidColorBrush)Resources[key]).Color;
    private static Color Parse(string color) => (Color)ColorConverter.ConvertFromString(color);

    internal static void LoadStartupResources()
    {
        Assert.False(SystemParameters.HighContrast, "O WPF ignora os temas claro e escuro com o alto contraste do Windows ligado.");
        Application.Current.Resources = new ResourceDictionary();
        // Um de cada vez, como o App.xaml faz: os estilos do app procuram os do Fluent ao serem carregados, e
        // montados antes só os achariam se outro teste já tivesse deixado o tema no lugar.
        foreach (var address in new[]
        {
            "pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Dark.xaml",
            "pack://application:,,,/Madcast;component/Themes/Colors.Dark.xaml",
            "pack://application:,,,/Madcast;component/Themes/Madcast.xaml",
        })
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(address) });
    }

    private static IEnumerable<Color> AllColors(ResourceDictionary dictionary) =>
        dictionary.Keys.Cast<object>().Select(key => dictionary[key]).SelectMany(value => value switch
        {
            Color color => [color],
            SolidColorBrush brush => [brush.Color],
            GradientBrush brush => brush.GradientStops.Select(stop => stop.Color),
            _ => Enumerable.Empty<Color>(),
        }).Concat(dictionary.MergedDictionaries.SelectMany(AllColors));

    private static void AssertTheme(string window, string accent, string onAccent, string selection, string[] fromTheOtherTheme)
    {
        Assert.Equal(Parse(window), ColorOf("WindowBrush"));
        Assert.Equal(Parse(accent), ColorOf("AccentButtonBackground"));
        Assert.Equal(Parse(accent), ColorOf("AccentButtonBackgroundPointerOver"));
        Assert.Equal(0.9, ((SolidColorBrush)Resources["AccentButtonBackgroundPointerOver"]).Opacity, 0.001);
        Assert.Equal(Parse(accent), ColorOf("ProgressBarForeground"));
        Assert.Equal(Parse(onAccent), ColorOf("AccentButtonForeground"));
        Assert.Equal(Parse(selection), ColorOf("TextControlSelectionHighlightColor"));
        Assert.Contains(((GradientBrush)Resources["TextControlElevationBorderFocusedBrush"]).GradientStops, s => s.Color == Parse(accent));
        Assert.Empty(AllColors(Resources).Intersect(fromTheOtherTheme.Select(Parse)));
        // Trocar tem de substituir, não empilhar: Fluent, paleta, estilos do app e estilos guardados.
        Assert.Equal(4, Resources.MergedDictionaries.Count);
    }

    private static void AssertDark() => AssertTheme("#101218", "#EDB653", "#1A1305", "#B8892F", ["#865800", "#BB861C"]);
    private static void AssertLight() => AssertTheme("#F2F2F5", "#865800", "#FFFFFF", "#BB861C", ["#EDB653", "#B8892F"]);

    private static void AssertPressed(string background, string text)
    {
        Assert.Equal(Parse(background), ColorOf("AccentButtonBackgroundPressed"));
        Assert.Equal(Parse(text), ColorOf("AccentButtonForegroundPressed"));
        Assert.Equal(1, ((SolidColorBrush)Resources["AccentButtonBackgroundPressed"]).Opacity);
    }

    [Fact]
    public void Switching_back_and_forth_leaves_nothing_from_the_previous_theme() => WpfHost.Run(() =>
    {
        LoadStartupResources();
        using var themes = new ThemeService(Application.Current, () => throw new InvalidOperationException("Should not read Windows."));
        themes.Apply(ThemePreference.Dark);
        AssertDark();
        AssertPressed("#D19A38", "#1A1305");
        themes.Apply(ThemePreference.Light);
        AssertLight();
        AssertPressed("#6B4600", "#FFFFFF");
        themes.Apply(ThemePreference.Dark);
        AssertDark();
    });

    [Fact]
    public void System_follows_windows() => WpfHost.Run(() =>
    {
        LoadStartupResources();
        var isLight = true;
        using var themes = new ThemeService(Application.Current, () => isLight);
        themes.Apply(ThemePreference.System);
        AssertLight();
        isLight = false;
        themes.Apply(ThemePreference.System);
        AssertDark();
    });

    [Fact]
    public void High_contrast_keeps_the_text_color_that_windows_pairs_with_the_button() => WpfHost.Run(() =>
    {
        LoadStartupResources();
        var isHighContrast = true;
        using var themes = new ThemeService(Application.Current, isHighContrast: () => isHighContrast);
        themes.Apply(ThemePreference.Dark);
        Assert.NotEqual(Parse("#1A1305"), ColorOf("AccentButtonForeground"));
        Assert.NotEqual(Parse("#1A1305"), ColorOf("CheckBoxCheckGlyphForeground"));

        isHighContrast = false;
        themes.Apply(ThemePreference.Dark);
        AssertDark();
    });

    [Fact]
    public void High_contrast_uses_the_colors_chosen_in_windows() => WpfHost.Run(() =>
    {
        LoadStartupResources();
        using var themes = new ThemeService(Application.Current, isHighContrast: () => true);
        themes.Apply(ThemePreference.Dark);
        Assert.Equal(SystemColors.WindowColor, ColorOf("PanelBrush"));
        Assert.Equal(SystemColors.WindowTextColor, ColorOf("TextBrush"));
        Assert.Equal(SystemColors.WindowTextColor, ColorOf("OutlineBrush"));
        Assert.Equal(SystemColors.HighlightColor, ColorOf("SelectionBrush"));
        Assert.Equal(SystemColors.HighlightTextColor, ColorOf("OnSelectionBrush"));
        // A barra de vida: destaque sobre o fundo, com contorno, e não sobre a cor do texto.
        Assert.Equal((SystemColors.HighlightColor, SystemColors.WindowColor), (ColorOf("BarBrush"), ColorOf("TrackBrush")));
    });

    [Fact]
    public void High_contrast_turned_on_while_open_is_noticed() => WpfHost.Run(() =>
    {
        LoadStartupResources();
        var isHighContrast = false;
        using var themes = new ThemeService(Application.Current, isHighContrast: () => isHighContrast);
        themes.Apply(ThemePreference.Dark);
        AssertDark();

        isHighContrast = true;
        AnnounceHighContrast();
        Assert.NotEqual(Parse("#1A1305"), ColorOf("AccentButtonForeground"));
        isHighContrast = false;
        AnnounceHighContrast();
        AssertDark();
    });

    /// <summary>Faz o que o WPF faz ao receber o aviso do Windows, sem mudar a configuração de quem roda o teste.</summary>
    private static void AnnounceHighContrast()
    {
        const int SetHighContrast = 0x43;
        // O WPF só avisa se o valor já tiver sido lido desde o último aviso.
        _ = SystemParameters.HighContrast;
        typeof(SystemParameters).GetMethod("InvalidateCache", BindingFlags.NonPublic | BindingFlags.Static, [typeof(int)])!
            .Invoke(null, [SetHighContrast]);
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
    }

    private static void AssertGlass(bool isExpected)
    {
        Assert.Equal(isExpected, ColorOf("BackdropBrush").A < 255);
        Assert.Equal(isExpected, ColorOf("ChromeBrush").A < 255);
        if (!isExpected)
            Assert.Equal((ColorOf("WindowBrush"), ColorOf("PanelBrush")), (ColorOf("BackdropBrush"), ColorOf("ChromeBrush")));
    }

    /// <summary>Faz o que o Windows faz quando a pessoa muda uma preferência com o app aberto.</summary>
    private static void AnnouncePreference(ThemeService themes)
    {
        typeof(ThemeService).GetMethod("OnWindowsPreferenceChanged", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(themes, [themes, new UserPreferenceChangedEventArgs(UserPreferenceCategory.General)]);
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
    }

    [Theory]
    [InlineData(ThemePreference.Dark)]
    [InlineData(ThemePreference.Light)]
    public void Glass_gives_way_to_solid_colors(ThemePreference preference) => WpfHost.Run(() =>
    {
        LoadStartupResources();
        var (isAllowed, isHighContrast) = (true, false);
        using var themes = new ThemeService(Application.Current, isHighContrast: () => isHighContrast,
            isTransparencyAllowed: () => isAllowed);
        themes.Apply(preference);
        AssertGlass(true);

        // Transparência desligada ou Windows sem Mica.
        isAllowed = false;
        AnnouncePreference(themes);
        AssertGlass(false);
        isAllowed = true;
        AnnouncePreference(themes);
        AssertGlass(true);

        isHighContrast = true;
        AnnouncePreference(themes);
        AssertGlass(false);
    });

    internal static T? Find<T>(DependencyObject parent, Func<T, bool> matches) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found && matches(found))
                return found;
            if (Find(child, matches) is { } nested)
                return nested;
        }
        return null;
    }

    /// <summary>Monta a tela sem abrir uma janela de verdade, que dependeria da área de trabalho de quem roda.</summary>
    internal static void Lay(FrameworkElement element, double width)
    {
        // Alguns bindings só chegam quando a fila da interface anda.
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        element.Measure(new Size(width, 800));
        element.Arrange(new Rect(0, 0, width, 800));
        element.UpdateLayout();
    }

    [Fact]
    public void Switching_keeps_the_screen_and_what_was_typed() => WpfHost.Run(() =>
    {
        LoadStartupResources();
        using var directory = new TemporaryDirectory();
        var settings = AppSettings.Load(null, directory.Path);
        using var themes = new ThemeService(Application.Current);
        themes.Apply(ThemePreference.Dark);
        var window = new MainWindow(new MainViewModel(settings, new AppFlowTests.FakeDialogs(), new AppearanceViewModel(settings, themes)));
        var content = (FrameworkElement)window.Content;
        Lay(content, 1200);
        var home = Find<HomeView>(content, _ => true);
        Assert.NotNull(home);
        var password = Find<PasswordBox>(home, _ => true)!;
        password.Password = "senha";

        themes.Apply(ThemePreference.Light);
        Lay(content, 1200);
        Assert.Same(home, Find<HomeView>(content, _ => true));
        Assert.Same(password, Find<PasswordBox>(home, _ => true));
        Assert.Equal("senha", password.Password);
        window.Close();
    });

    internal static RoomViewModel OfflineRoom(TemporaryDirectory directory)
    {
        var settings = AppSettings.Load(null, directory.Path);
        var client = new RoomClient(new RoomEndpoint(new Uri("https://127.0.0.1:1"), null),
            new RoomCredentials("Ana", "", settings.ClientSecret, null), settings.AudioCacheDirectory);
        return new RoomViewModel(client, settings, new AppFlowTests.FakeDialogs(), null, "127.0.0.1:7777#ABCD-EFGH-JKMN-PQRS");
    }

    [Fact]
    public void Switching_keeps_the_table_what_was_typed_and_the_column_widths() => WpfHost.Run(() =>
    {
        LoadStartupResources();
        using var directory = new TemporaryDirectory();
        using var themes = new ThemeService(Application.Current);
        themes.Apply(ThemePreference.Dark);
        var view = new RoomView { DataContext = OfflineRoom(directory) };
        Lay(view, 1400);
        var chat = Find<ChatView>(view, _ => true)!;
        var input = Find<TextBox>(chat, box => box.Name == "InputBox")!;
        input.Text = "ainda escrevendo";
        var columns = Find<Grid>(view, grid => grid.ColumnDefinitions.Count == 5)!;
        columns.ColumnDefinitions[0].Width = new GridLength(320);

        themes.Apply(ThemePreference.Light);
        Lay(view, 1400);
        Assert.Same(chat, Find<ChatView>(view, _ => true));
        Assert.Same(input, Find<TextBox>(view, box => box.Name == "InputBox"));
        Assert.Equal("ainda escrevendo", input.Text);
        Assert.Equal(320, columns.ColumnDefinitions[0].ActualWidth);
    });

    [Fact]
    public void Current_turn_and_disposition_are_written_out() => WpfHost.Run(() =>
    {
        LoadStartupResources();
        using var directory = new TemporaryDirectory();
        var room = OfflineRoom(directory);
        room.Combat.Apply(new CombatState
        {
            Round = 1,
            CurrentActorId = "a",
            Actors =
            [
                new CombatActor { Id = "a", Name = "Guardião", Disposition = Disposition.Foe },
                new CombatActor { Id = "b", Name = "Lia", Disposition = Disposition.Friend },
            ],
        });
        var view = new CombatView { DataContext = room.Combat };
        Lay(view, 350);

        Assert.NotNull(Find<TextBlock>(view, t => t.Text == "Hostil" && t.IsVisible()));
        Assert.NotNull(Find<TextBlock>(view, t => t.Text == "Amigável" && t.IsVisible()));
        var marks = new List<TextBlock>();
        Find<TextBlock>(view, t =>
        {
            if (t.Text == "Turno atual" && t.IsVisible())
                marks.Add(t);
            return false;
        });
        Assert.Single(marks);
    });

    /// <summary>
    /// O WPF só avisa que a lista fechou depois da animação, por um temporizador. Conferir antes disso
    /// daria um resultado diferente conforme a velocidade do computador.
    /// </summary>
    private static void OpenAndClose(ComboBox combo)
    {
        var frame = new DispatcherFrame();
        var isClosed = false;
        void OnClosed(object? sender, EventArgs e)
        {
            isClosed = true;
            frame.Continue = false;
        }
        var limit = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        limit.Tick += (_, _) => frame.Continue = false;

        combo.DropDownClosed += OnClosed;
        combo.IsDropDownOpen = true;
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        combo.IsDropDownOpen = false;
        limit.Start();
        // O aviso pode já ter vindo, se a lista nem chegou a abrir.
        if (!isClosed)
            Dispatcher.PushFrame(frame);
        limit.Stop();
        combo.DropDownClosed -= OnClosed;
        Assert.True(isClosed, "A lista não avisou que fechou em 10 segundos.");
    }

    private sealed class FakeFocus : IKeyboardFocus
    {
        public IInputElement? Focused { get; set; }
        public bool CanMove { get; set; } = true;
        public bool IsWithin(UIElement element) => Focused == element;

        public bool MoveTo(IInputElement element)
        {
            if (CanMove)
                Focused = element;
            return CanMove;
        }

        public void Clear() => Focused = null;
    }

    [Fact]
    public void Picker_gives_the_focus_back_only_after_a_click() => WpfHost.Run(() =>
    {
        LoadStartupResources();
        var focus = new FakeFocus();
        var picker = new AppearancePicker(focus);
        // A lista só abre dentro de uma janela do Windows. Esta nunca aparece.
        using var source = new HwndSource(new HwndSourceParameters("Test") { Width = 300, Height = 200, WindowStyle = 0 }) { RootVisual = picker };
        Lay(picker, 300);
        var combo = Find<ComboBox>(picker, _ => true)!;
        var chat = new TextBox();

        void Click()
        {
            combo.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent });
            focus.Focused = combo;
            OpenAndClose(combo);
        }

        focus.Focused = chat;
        Click();
        Assert.Same(chat, focus.Focused);

        // Sem ter para onde voltar, o foco sai do seletor, para uma letra não trocar o tema.
        focus.Focused = null;
        Click();
        Assert.Null(focus.Focused);
        focus.Focused = chat;
        focus.CanMove = false;
        Click();
        Assert.Null(focus.Focused);

        // Quem chegou pelo teclado fica onde está, ou perderia o lugar na tela.
        focus.CanMove = true;
        focus.Focused = combo;
        OpenAndClose(combo);
        Assert.Same(combo, focus.Focused);
    });

    [Fact]
    public void Wheel_over_the_closed_picker_scrolls_the_page_instead() => WpfHost.Run(() =>
    {
        LoadStartupResources();
        var picker = new AppearancePicker(new FakeFocus());
        var page = new StackPanel { Children = { picker } };
        var scrolled = 0;
        page.MouseWheel += (_, e) => scrolled += e.Delta;
        Lay(page, 300);
        var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
        Find<ComboBox>(picker, _ => true)!.RaiseEvent(wheel);
        // Tratado aqui, o evento original não chega ao ComboBox, que trocaria de opção.
        Assert.True(wheel.Handled);
        Assert.Equal(-120, scrolled);
    });

    [Theory]
    [InlineData("A Longa Travessia das Montanhas de Valbruma e Além", "d20")]
    [InlineData("A Longa Travessia das Montanhas de Valbruma e Além", "Fantasia sombria investigativa")]
    [InlineData("A Mina de Valbruma", "Fantasia sombria investigativa")]
    public void Room_name_comes_before_the_system_and_neither_runs_over_the_address(string roomName, string systemName) => WpfHost.Run(() =>
    {
        LoadStartupResources();
        var view = new RoomView
        {
            DataContext = new { Info = new { Name = roomName, System = systemName }, ShareAddress = "127.0.0.1:7777#ABCD-EFGH-JKMN-PQRS", IsMaster = true },
        };
        Lay(view, 964);

        double Right(TextBlock text) => text.TranslatePoint(new Point(text.ActualWidth, 0), view).X;
        var name = Find<TextBlock>(view, t => t.Text == roomName)!;
        var system = Find<TextBlock>(view, t => t.Text == systemName)!;
        var address = Find<TextBlock>(view, t => t.Text == "Endereço:")!;
        // Mais estreito que a coluna, o texto ganha reticências; maior que ela, seria cortado no meio.
        Assert.True(name.ActualWidth is > 120 and < 420, $"Largura do nome: {name.ActualWidth}.");
        Assert.True(system.ActualWidth > 15, $"Largura do sistema: {system.ActualWidth}.");
        Assert.True(Right(name) <= system.TranslatePoint(new Point(), view).X);
        Assert.True(Right(system) <= address.TranslatePoint(new Point(), view).X);
    });
}

/// <summary>Sem janela, <c>IsVisible</c> é sempre falso; isto olha a visibilidade declarada até a raiz.</summary>
internal static class Visible
{
    public static bool IsVisible(this DependencyObject element)
    {
        for (var current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is UIElement { Visibility: not Visibility.Visible })
                return false;
        }
        return true;
    }
}

/// <summary>Lê o XAML como texto para que um valor fora da escala não entre em nenhuma tela.</summary>
public class ScaleTests
{
    private static IEnumerable<(string File, XAttribute Attribute)> Attributes() =>
        Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Xaml"), "*.xaml")
            .SelectMany(file => XDocument.Load(file).Descendants().SelectMany(element => element.Attributes())
                .Select(attribute => (Path.GetFileName(file), attribute)));

    /// <summary>Um <c>Setter</c> guarda o nome em <c>Property</c> e o valor em <c>Value</c>.</summary>
    private static IEnumerable<(string File, string Value)> ValuesOf(params string[] properties) =>
        from item in Attributes()
        let element = item.Attribute.Parent!
        where properties.Contains(item.Attribute.Name.LocalName)
            || (item.Attribute.Name.LocalName == "Value" && properties.Contains((string?)element.Attribute("Property")))
        select (item.File, item.Attribute.Value);

    [Fact]
    public void Font_sizes_follow_the_scale()
    {
        var sizes = ValuesOf("FontSize").ToList();
        Assert.NotEmpty(sizes);
        Assert.DoesNotContain(sizes, s => s.Value is not ("12" or "14" or "15" or "20" or "28"));
    }

    /// <summary>Um botão só com ícone seria lido pelo Narrador como um caractere sem sentido.</summary>
    [Fact]
    public void Icon_buttons_have_a_name()
    {
        var buttons = Attributes()
            .Where(a => a.Attribute.Name.LocalName == "Style" && a.Attribute.Value == "{StaticResource IconButton}")
            .Select(a => a.Attribute.Parent!)
            .ToList();
        Assert.NotEmpty(buttons);
        Assert.DoesNotContain(buttons, b => b.Attribute("ToolTip") is null && b.Attribute("AutomationProperties.Name") is null);
    }

    /// <summary>No alto contraste o fundo da faixa é o da janela, e só o contorno a separa do resto.</summary>
    [Fact]
    public void Error_banners_have_an_outline()
    {
        var banners = Attributes()
            .Where(a => a.Attribute.Name.LocalName == "Background" && a.Attribute.Value == "{DynamicResource ErrorBrush}")
            .Select(a => a.Attribute.Parent!)
            .ToList();
        Assert.NotEmpty(banners);
        Assert.DoesNotContain(banners, b => (string?)b.Attribute("BorderBrush") != "{DynamicResource OutlineBrush}");
    }

    [Fact]
    public void Spacing_is_a_multiple_of_four()
    {
        // A margem de -3 é a folga do retângulo de foco, não um espaço entre elementos.
        var spacing = ValuesOf("Margin", "Padding").Where(s => s.Value != "-3" && !s.Value.StartsWith('{')).ToList();
        Assert.NotEmpty(spacing);
        Assert.DoesNotContain(spacing, s => s.Value.Split(',')
            .Any(part => double.Parse(part, CultureInfo.InvariantCulture) % 4 != 0));
    }
}
