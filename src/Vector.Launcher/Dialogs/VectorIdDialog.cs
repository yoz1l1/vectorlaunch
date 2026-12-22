using System.Net.Mail;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Vector.Launcher.Dialogs;

public sealed class VectorIdDialog : Window
{
    private readonly TextBox _emailBox;
    private readonly PasswordBox _passwordBox;
    private readonly TextBox _nicknameBox;
    private readonly StackPanel _nicknamePanel;
    private readonly TextBlock _modeDescription;
    private readonly TextBlock _submitText;
    private bool _isRegistration;

    public string Email => _emailBox.Text.Trim();
    public string Password => _passwordBox.Password;
    public string Nickname => _nicknameBox.Text.Trim();
    public bool IsRegistration => _isRegistration;

    public VectorIdDialog(string suggestedNickname)
    {
        Title = "Vector ID";
        Width = 500;
        Height = 535;
        MinWidth = 460;
        MinHeight = 500;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brush("#151515");
        Foreground = Brush("#F0F0F0");
        FontFamily = new FontFamily("Segoe UI");
        ShowInTaskbar = false;

        _emailBox = CreateTextBox();
        _emailBox.MaxLength = 254;
        _emailBox.ToolTip = "Электронная почта";
        _passwordBox = new PasswordBox
        {
            Height = 44,
            Padding = new Thickness(12, 9, 12, 9),
            Background = Brush("#202020"),
            Foreground = Brush("#F2F2F2"),
            BorderBrush = Brush("#4A4A4A"),
            BorderThickness = new Thickness(1),
            FontSize = 14,
            CaretBrush = Brushes.White
        };
        _nicknameBox = CreateTextBox();
        _nicknameBox.Text = suggestedNickname;
        _nicknameBox.MaxLength = 25;
        _nicknameBox.ToolTip = "3–25 символов: латинские буквы, цифры и подчёркивание";

        _modeDescription = new TextBlock
        {
            Text = "Войди, чтобы публиковать свои сборки и скачивать публичные.",
            FontSize = 12,
            Foreground = Brush("#AAAAAA"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 22)
        };
        _submitText = new TextBlock
        {
            Text = "Войти",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White
        };

        var root = new StackPanel { Margin = new Thickness(28, 24, 28, 24) };
        root.Children.Add(new TextBlock
        {
            Text = "VECTOR ID",
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            Margin = new Thickness(0, 0, 0, 8)
        });
        root.Children.Add(_modeDescription);
        root.Children.Add(Label("EMAIL"));
        root.Children.Add(_emailBox);
        root.Children.Add(Label("ПАРОЛЬ"));
        root.Children.Add(_passwordBox);
        _nicknamePanel = new StackPanel { Visibility = Visibility.Collapsed };
        _nicknamePanel.Children.Add(Label("НИКНЕЙМ VECTOR ID"));
        _nicknamePanel.Children.Add(_nicknameBox);
        _nicknamePanel.Children.Add(new TextBlock
        {
            Text = "Это публичное имя автора. Оно будет зафиксировано на момент публикации сборки.",
            FontSize = 11,
            Foreground = Brush("#929292"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 7, 0, 0)
        });
        root.Children.Add(_nicknamePanel);

        var modeButton = new Button
        {
            Content = "Создать новый Vector ID",
            Height = 40,
            Background = Brushes.Transparent,
            Foreground = Brush("#C7C7C7"),
            BorderBrush = Brush("#555555"),
            BorderThickness = new Thickness(1),
            FontSize = 12,
            Margin = new Thickness(0, 18, 0, 12),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        modeButton.Click += (_, _) => ToggleMode();
        root.Children.Add(modeButton);

        var buttons = new Grid();
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var cancel = MakeButton("Отмена", "#252525", "#777777");
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(0, 0, 6, 0);
        var submit = MakeButton("Продолжить", "#454545", "#A0A0A0");
        submit.IsDefault = true;
        submit.Margin = new Thickness(6, 0, 0, 0);
        submit.Click += (_, _) => Confirm();
        Grid.SetColumn(submit, 1);
        buttons.Children.Add(cancel);
        buttons.Children.Add(submit);
        root.Children.Add(buttons);

        root.Children.Add(new TextBlock
        {
            Text = "Vector ID не связан с Microsoft и не запрашивает данные игрового аккаунта.",
            FontSize = 10,
            Foreground = Brush("#777777"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(1, 16, 0, 0)
        });

        Content = new Border
        {
            Background = Brush("#151515"),
            BorderBrush = Brush("#555555"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Child = root
        };

        Loaded += (_, _) => _emailBox.Focus();
    }

    private void ToggleMode()
    {
        _isRegistration = !_isRegistration;
        _nicknamePanel.Visibility = _isRegistration ? Visibility.Visible : Visibility.Collapsed;
        _modeDescription.Text = _isRegistration
            ? "Создай отдельный Vector ID. После регистрации может потребоваться подтверждение email."
            : "Войди, чтобы публиковать свои сборки и скачивать публичные.";
        _submitText.Text = _isRegistration ? "Создать аккаунт" : "Войти";
        if (Content is Border border && border.Child is StackPanel stack)
        {
            var submitButton = stack.Children.OfType<Grid>().LastOrDefault()?.Children
                .OfType<Button>().LastOrDefault();
            if (submitButton is not null)
                submitButton.Content = _isRegistration ? "Создать аккаунт" : "Войти";
            var modeButton = stack.Children.OfType<Button>().FirstOrDefault();
            if (modeButton is not null)
                modeButton.Content = _isRegistration ? "У меня уже есть Vector ID" : "Создать новый Vector ID";
        }
    }

    private void Confirm()
    {
        if (!MailAddress.TryCreate(Email, out _))
        {
            MessageBox.Show(this, "Проверь адрес электронной почты.", "Vector ID",
                MessageBoxButton.OK, MessageBoxImage.Information);
            _emailBox.Focus();
            return;
        }

        if (Password.Length < 8)
        {
            MessageBox.Show(this, "Пароль должен содержать не менее 8 символов.", "Vector ID",
                MessageBoxButton.OK, MessageBoxImage.Information);
            _passwordBox.Focus();
            return;
        }

        if (_isRegistration &&
            (Nickname.Length is < 3 or > 25 ||
             Nickname.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_')))
        {
            MessageBox.Show(this, "Ник должен содержать 3–25 символов: латинские буквы, цифры и подчёркивание.",
                "Vector ID", MessageBoxButton.OK, MessageBoxImage.Information);
            _nicknameBox.Focus();
            return;
        }

        DialogResult = true;
    }

    private static TextBox CreateTextBox() => new()
    {
        Height = 44,
        Padding = new Thickness(12, 9, 12, 9),
        Background = Brush("#202020"),
        Foreground = Brush("#F2F2F2"),
        BorderBrush = Brush("#4A4A4A"),
        BorderThickness = new Thickness(1),
        FontSize = 14,
        CaretBrush = Brushes.White
    };

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        FontSize = 10,
        FontWeight = FontWeights.SemiBold,
        Foreground = Brush("#AFAFAF"),
        Margin = new Thickness(1, 15, 0, 7)
    };

    private static Button MakeButton(string text, string background, string border) => new()
    {
        Content = text,
        Height = 43,
        Background = Brush(background),
        Foreground = Brushes.White,
        BorderBrush = Brush(border),
        BorderThickness = new Thickness(1),
        FontSize = 12,
        FontWeight = FontWeights.SemiBold,
        Cursor = System.Windows.Input.Cursors.Hand
    };

    private static SolidColorBrush Brush(string value)
        => new((Color)ColorConverter.ConvertFromString(value));
}