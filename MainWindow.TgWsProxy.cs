using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DynamicIsland.Services;
using DynamicIsland.Views;

namespace DynamicIsland;

public partial class MainWindow
{
    private TgWsProxyInstallation? _tgws;
    private TgWsProxyState _tgwsState;
    private DispatcherTimer? _tgwsTimer;
    private bool _tgwsBusy, _tgwsLoaded;
    private long _tgwsRefreshed;

    private string TgText(string ru, string en) => Loc.Lang == "ru" ? ru : en;
    private static string TgWidgetDescription() => Loc.Lang == "ru" ? "Статус и запуск прокси для Telegram" : "Telegram proxy status and control";

    private void TgLoaded(object sender, RoutedEventArgs e)
    {
        _tgwsLoaded = true;
        TgVisibilitySwitch.IsChecked = !Settings.Current.TgWsProxyHidden;
        UpdateTgVisibility();
    }

    private void TgIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!_tgwsLoaded) return;
        _tgwsTimer?.Stop();
        if (!SystemNetworkTools.IsVisible || Settings.Current.TgWsProxyHidden) return;
        RefreshTg(discover:true);
        if (_tgwsTimer == null)
        {
            _tgwsTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
            _tgwsTimer.Tick += (_, _) => RefreshTg();
            Closed += (_, _) => _tgwsTimer.Stop();
        }
        _tgwsTimer.Start();
    }

    private void TgVisibility_Click(object sender, RoutedEventArgs e)
    {
        Settings.Current.TgWsProxyHidden = TgVisibilitySwitch.IsChecked != true;
        Settings.Current.Save();
        UpdateTgVisibility();
    }

    private void UpdateTgVisibility()
    {
        ApplyTgLayout();
        TgIsVisibleChanged(SystemNetworkTools, default);
    }

    private void ApplyTgLayout()
    {
        var layout = ToolLayout(Settings.Current.TgWsProxyHidden, _tgws != null);
        TgSection.Visibility = layout.Card;
        TgInstallConnect.Visibility = layout.Connect;
    }

    private string TgStateLabel() => _tgws == null ? TgText("Не подключён", "Not connected") : _tgwsState switch
    {
        TgWsProxyState.Running => TgText("Запущен", "Running"),
        TgWsProxyState.Starting => TgText("Открывается или завершает работу", "Starting or stopping"),
        TgWsProxyState.DifferentInstallation => TgText("Запущена другая копия", "Another copy is running"),
        _ => TgText("Выключен", "Off")
    };

    private void RefreshTg(bool discover = false)
    {
        _tgwsRefreshed = Environment.TickCount64;
        if (discover || _tgws == null || !File.Exists(_tgws.Executable))
            _tgws = TgWsProxyIntegration.Find(Settings.Current.TgWsProxyPath);
        ApplyTgLayout();
        _tgwsState = _tgws == null ? TgWsProxyState.Stopped : TgWsProxyIntegration.Status(_tgws);
        TgStatus.Text = TgStateLabel();
        TgVersion.Text = _tgws?.Version is { } v ? "v" + v : "";
        TgControls.Visibility = _tgws == null ? Visibility.Collapsed : Visibility.Visible;
        TgConnect.Content = _tgws == null ? TgText("Подключить программу", "Connect app") : TgText("Сменить файл", "Change executable");
        TgConnect.IsEnabled = TgInstallConnect.IsEnabled = !_tgwsBusy;
        bool runningNow = _tgwsState == TgWsProxyState.Running;
        TgPrimaryCaption.Text = runningNow ? TgText("Выкл.", "Stop") : TgText("Вкл.", "Start");
        TgPrimary.Tag = runningNow ? "active" : "inactive";
        TgPrimary.ToolTip = runningNow ? TgText("Выключить прокси", "Stop proxy") : TgText("Включить прокси", "Start proxy");
        System.Windows.Automation.AutomationProperties.SetName(TgPrimary, (string)TgPrimary.ToolTip);
        TgAutoStart.Visibility = TgControls.Visibility;
        TgPrimary.IsEnabled = !_tgwsBusy && _tgwsState is TgWsProxyState.Stopped or TgWsProxyState.Running;
        TgMenu.IsEnabled = !_tgwsBusy && _tgwsState == TgWsProxyState.Running;
        TgUpdate.IsEnabled = !_tgwsBusy;
        TgAutoStart.IsEnabled = !_tgwsBusy;
        if (_tgws != null) TgAutoStart.IsChecked = TgWsProxyIntegration.AutoStart(_tgws);
    }

    private void TgChoose_Click(object sender, RoutedEventArgs e)
    {
        if (_tgwsBusy) return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = TgText("Выбрать установленный TG WS Proxy", "Choose installed TG WS Proxy"),
            Filter = "TG WS Proxy|TgWsProxy_windows.exe",
            FileName = TgWsProxyIntegration.ExecutableName,
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true) return;
        var install = TgWsProxyIntegration.Inspect(dialog.FileName);
        if (install == null)
        {
            MessageBox.Show(this, TgText("Выбери обычный локальный TgWsProxy_windows.exe.",
                "Choose a regular local TgWsProxy_windows.exe."), "TG WS Proxy");
            return;
        }
        Settings.Current.TgWsProxyPath = install.Executable;
        Settings.Current.Save();
        TgNote.Text = "";
        RefreshTg(discover:true);
    }

    private async void TgToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_tgwsBusy) return;
        RefreshTg(discover:true);
        if (_tgws == null) { TgChoose_Click(sender,e); return; }
        if (_tgwsState is not (TgWsProxyState.Running or TgWsProxyState.Stopped)) return;
        var installation = _tgws;
        bool stopping = _tgwsState == TgWsProxyState.Running;
        _tgwsBusy = true;
        RefreshTg();
        TgNote.Text = stopping ? TgText("Выключаю…", "Stopping…") : TgText("Запускаю…", "Starting…");
        try
        {
            if (stopping)
            {
                if (!TgWsProxyIntegration.RequestStop(installation))
                {
                    TgNote.Text = TgText("Не удалось передать команду. Выбери «Выйти» в родном меню прокси в трее.",
                        "Couldn't close the tray app. Select Exit from its own tray menu.");
                    return;
                }
            }
            else TgWsProxyIntegration.Start(installation);
            for (int i = 0; i < 16; i++)
            {
                await Task.Delay(350);
                RefreshTg();
                if (stopping ? _tgwsState == TgWsProxyState.Stopped : _tgwsState == TgWsProxyState.Running)
                {
                    TgNote.Text = "";
                    return;
                }
            }
            TgNote.Text = stopping ? TgText("Остановка пока не подтверждена.", "Stop not confirmed.") :
                TgText("Прокси пока не появился в трее. Проверь его окно.", "Proxy has not appeared in the tray. Check its window.");
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        { TgNote.Text = ex.Message; }
        finally { _tgwsBusy = false; RefreshTg(); }
    }

    private async void TgMenu_Click(object sender, RoutedEventArgs e)
    {
        if (_tgwsBusy || _tgws == null) return;
        var installation = _tgws;
        _tgwsBusy = true;
        RefreshTg();
        using var cancel = new CancellationTokenSource();
        void CancelOnClose(object? _, EventArgs __) => cancel.Cancel();
        Closed += CancelOnClose;
        try
        {
            bool opened = await TgWsProxyIntegration.OpenNativeSettingsAsync(installation, cancel.Token);
            TgNote.Text = opened ? "" : TgText("Не удалось открыть настройки автоматически. Выбери «Настройки» в меню значка TG WS Proxy рядом с часами.",
                "Couldn't open settings automatically. Select Settings from the TG WS Proxy notification-area icon.");
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        finally
        {
            Closed -= CancelOnClose;
            _tgwsBusy = false;
            RefreshTg();
        }
    }

    private void TgAutoStart_Click(object sender, RoutedEventArgs e)
    {
        if (_tgwsBusy || _tgws == null) return;
        try
        {
            TgWsProxyIntegration.SetAutoStart(_tgws, TgAutoStart.IsChecked == true);
            TgNote.Text = "";
        }
        catch (Exception ex) when (ex is IOException or Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        { TgNote.Text = ex.Message; }
        finally { RefreshTg(); }
    }

    private async void TgUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_tgwsBusy || _tgws == null) return;
        _tgwsBusy = true;
        RefreshTg();
        var installed = _tgws;
        TgNote.Text = TgText("Проверяю стабильный релиз Flowseal…", "Checking the stable Flowseal release…");
        using var cancel = new CancellationTokenSource();
        void CancelOnClose(object? _, EventArgs __) => cancel.Cancel();
        Closed += CancelOnClose;
        try
        {
            var latest = await TgWsProxyIntegration.LatestVersionAsync(cancel.Token);
            var current = installed.Version;
            if (current == null)
            {
                TgNote.Text = TgText($"Последний стабильный релиз: {latest}. Установленную версию смотри в меню прокси.",
                    $"Latest stable: {latest}. See the installed version in the proxy menu.");
                return;
            }
            if (latest <= current)
            {
                TgNote.Text = latest == current
                    ? TgText($"Установлена актуальная версия: {current}.", $"Up to date: {current}.")
                    : TgText($"Установлена {current}, стабильный релиз {latest}.", $"Installed: {current}; stable: {latest}.");
                return;
            }
            TgNote.Text = TgText($"Доступна {latest}. Обновление выполняет сам TG WS Proxy.",
                $"{latest} is available. The proxy app handles the update.");
            if (MessageBox.Show(this, TgText($"Есть TG WS Proxy {latest}. Открыть меню прокси для обновления?",
                    $"TG WS Proxy {latest} is available. Open its menu to update?"),
                    "TG WS Proxy", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                if (!TgWsProxyIntegration.ShowMenu(installed)) TgReleases_Click(sender, e);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or OperationCanceledException or KeyNotFoundException)
        { TgNote.Text = TgText("Не удалось проверить версию. Можно открыть релизы вручную.", "Couldn't check the version. You can open Releases manually."); }
        finally
        {
            Closed -= CancelOnClose;
            _tgwsBusy = false;
            RefreshTg(discover:true);
        }
    }

    private void TgReleases_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            using var opened = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(TgWsProxyIntegration.Releases)
                { UseShellExecute = true });
        }
        catch (Win32Exception ex) { TgNote.Text = ex.Message; }
    }

    private Action TgWsProxyWidget(Grid body)
    {
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
        var title = W("TG WS Proxy", 13, FontWeights.SemiBold);
        var status = W("", 10);
        status.TextWrapping = TextWrapping.Wrap;
        var toggle = new Button { MinHeight = 24, Margin = new Thickness(0, 5, 0, 0) };
        toggle.SetResourceReference(StyleProperty, "ToolChip");
        stack.Children.Add(title);
        stack.Children.Add(status);
        stack.Children.Add(toggle);
        body.Children.Add(stack);
        toggle.Click += (_, e) =>
        {
            e.Handled = true;
            if (!_widgetsEditing && !_tgwsBusy && Window.GetWindow(body) is DesktopWidgetWindow) TgToggle_Click(toggle, e);
        };
        return () =>
        {
            bool desktop = Window.GetWindow(body) is DesktopWidgetWindow;
            if (desktop && !_widgetsEditing && body.IsVisible && Environment.TickCount64 - _tgwsRefreshed >= 2000) RefreshTg();
            status.Text = desktop ? TgStateLabel() : TgText("Управление прокси", "Proxy control");
            toggle.Content = _tgws == null && desktop ? TgText("Подключить", "Connect")
                : _tgwsState == TgWsProxyState.Running ? TgText("Выключить", "Stop") : TgText("Включить", "Start");
            toggle.IsEnabled = desktop && !_widgetsEditing && !_tgwsBusy && _tgwsState is TgWsProxyState.Stopped or TgWsProxyState.Running;
        };
    }
}
