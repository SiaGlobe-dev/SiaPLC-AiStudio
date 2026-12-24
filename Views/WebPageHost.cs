/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace SiaPLC.AiStudio.Views;

/// <summary>
/// WebView2-страница студии: HTML/CSS/JS вместо отрисовки в Avalonia.
/// Создаётся лениво — при первом Reload (открыли вкладку), а не при старте,
/// чтобы не держать три WebView2-процесса в памяти без нужды.
/// </summary>
internal sealed class WebPageHost
{
    private readonly Grid _host;
    private readonly string _userDataName;
    private readonly Func<string> _urlFactory;
    private readonly string _logName;
    private WebView2Panel? _web;
    private TextBlock? _errorText;
    private bool _failed;

    public WebPageHost(Grid host, string userDataName, string logName, Func<string> urlFactory)
    {
        _host = host;
        _userDataName = userDataName;
        _logName = logName;
        _urlFactory = urlFactory;
    }

    /// <summary>Показать/перечитать страницу. Повторный вызов с тем же адресом — Reload.</summary>
    public void Reload()
    {
        try
        {
            var url = _urlFactory();
            if (string.IsNullOrWhiteSpace(url))
            {
                ShowError("Проект не открыт: выберите проект в студии.");
                return;
            }

            EnsureWeb();
            if (_web is null)
            {
                return;
            }

            if (string.Equals(_web.Source, url, StringComparison.OrdinalIgnoreCase))
            {
                Program.Log("web-страница " + _logName + ": reload " + url);
                _web.Reload();
                return;
            }

            Program.Log("web-страница " + _logName + ": " + url);
            _web.Source = url;
        }
        catch (Exception exception)
        {
            Program.Log("web-страница " + _logName + ": ОШИБКА " + exception);
            ShowError(exception.Message);
        }
    }

    private void EnsureWeb()
    {
        if (_web is not null)
        {
            return;
        }

        var web = new WebView2Panel
        {
            UserDataName = _userDataName,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        web.Ready += (_, _) =>
        {
            Program.Log("web-страница " + _logName + ": готова");
        };
        web.Failed += (_, message) =>
        {
            Program.Log("web-страница " + _logName + ": сбой — " + message);
            ShowError(message);
        };

        _web = web;
        _host.Children.Add(web);
    }

    private void ShowError(string message)
    {
        if (_failed && _errorText is not null)
        {
            _errorText.Text = "Страница не открылась: " + message;
            return;
        }

        _failed = true;
        _errorText = new TextBlock
        {
            Text = "Страница не открылась: " + message,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Avalonia.Thickness(18),
            Opacity = 0.75
        };
        _host.Children.Add(_errorText);
    }
}
