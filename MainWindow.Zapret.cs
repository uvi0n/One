using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DynamicIsland.Services;

namespace DynamicIsland;

public partial class MainWindow
{
    private ZapretInstallation? _zapret;
    private Process? _zapretLaunch;
    private DispatcherTimer? _zapretTimer;
    private ZapretState _zapretState;
    private bool _zapretBusy, _zapretLoading, _zapretMoving;

    private string ZText(string ru, string en) => Loc.Lang == "ru" ? ru : en;

    private void SystemNetworkTools_VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_zapretMoving || !IsLoaded) return;
        _zapretTimer?.Stop();
        _tgwsTimer?.Stop();
        if (!SystemNetworkTools.IsVisible) return;
        RefreshZapretInstallation();
        StartZapretTimer();
        TgIsVisibleChanged(sender, e);
    }

    private void SystemNetworkTools_Loaded(object sender, RoutedEventArgs e)
    {
        if (_zapretMoving) return;
        TgLoaded(sender, e);
        if (!SystemNetworkTools.IsVisible) return;
        RefreshZapretInstallation();
        StartZapretTimer();
    }

    internal static (Visibility Card, Visibility Connect) ToolLayout(bool hidden, bool installed)
        => hidden ? (Visibility.Collapsed, Visibility.Collapsed) :
            installed ? (Visibility.Visible, Visibility.Collapsed) : (Visibility.Collapsed, Visibility.Visible);

    private void StartZapretTimer()
    {
        if (Settings.Current.ZapretCardHidden) return;
        if (_zapretTimer == null)
        {
            _zapretTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
            _zapretTimer.Tick += (_, _) => RefreshZapretStatus();
            Closed += (_, _) => { _zapretTimer.Stop(); _zapretLaunch?.Dispose(); };
        }
        _zapretTimer.Start();
    }

    private void RefreshZapretInstallation()
    {
        var settings = Settings.Current;
        // Only a folder explicitly selected by the user can launch scripts.
        _zapret = ZapretIntegration.Inspect(settings.ZapretFolder);
        ApplyZapretAppearance();

        _zapretLoading = true;
        try
        {
            ZapretTile.Visibility = Visibility.Visible;
            ZapretUpdateButton.Visibility = _zapret == null ? Visibility.Collapsed : Visibility.Visible;
            if (_zapret == null) ZapretUpdateStatus.Visibility = Visibility.Collapsed;
            ZapretProfileRow.Visibility = ZapretActions.Visibility = _zapret == null ? Visibility.Collapsed : Visibility.Visible;
            if (_zapret == null) ZapretStatus.Text = ZText("Папка не выбрана", "No folder selected");
            ZapretProfile.ItemsSource = _zapret?.Profiles;
            ZapretProfile.SelectedItem = _zapret?.Profiles.FirstOrDefault(x =>
                x.Equals(settings.ZapretProfile, StringComparison.OrdinalIgnoreCase)) ?? _zapret?.Profiles.FirstOrDefault();
            ZapretTile.ToolTip = _zapret?.Root;
        }
        finally { _zapretLoading = false; }

        RefreshZapretStatus();
    }

    private void ApplyZapretAppearance()
    {
        if (_zapretMoving) return;
        var settings = Settings.Current;
        _zapretMoving = true;
        try
        {
            var layout = ToolLayout(settings.ZapretCardHidden, _zapret != null);
            ZapretSection.Visibility = layout.Card;
            ZapretConnect.Visibility = layout.Connect;
            ZapretBody.Visibility = settings.ZapretCardCollapsed ? Visibility.Collapsed : Visibility.Visible;
            ZapretFold.Content = settings.ZapretCardCollapsed ? ZText("Развернуть", "Expand") : ZText("Свернуть", "Collapse");
            if (SystemContent.Children.Contains(SystemNetworkTools) && SystemContent.Children.Contains(ZapretControlAnchor))
            {
                int card = SystemContent.Children.IndexOf(SystemNetworkTools), anchor = SystemContent.Children.IndexOf(ZapretControlAnchor);
                if (settings.ZapretAboveControl ? card != anchor - 1 : card != anchor + 1)
                {
                    SystemContent.Children.Remove(SystemNetworkTools);
                    SystemContent.Children.Insert(SystemContent.Children.IndexOf(ZapretControlAnchor) + (settings.ZapretAboveControl ? 0 : 1), SystemNetworkTools);
                }
            }
        }
        finally { _zapretMoving = false; }
    }

    private void ZapretFold_Click(object sender, RoutedEventArgs e)
    {
        Settings.Current.ZapretCardCollapsed = !Settings.Current.ZapretCardCollapsed;
        Settings.Current.Save();
        ApplyZapretAppearance();
    }

    private void ZapretVisibilitySwitch_Loaded(object sender, RoutedEventArgs e)
        => ZapretVisibilitySwitch.IsChecked = !Settings.Current.ZapretCardHidden;

    private void ZapretVisibilitySwitch_VisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is CheckBox toggle && toggle.IsLoaded && toggle.IsVisible)
            toggle.IsChecked = !Settings.Current.ZapretCardHidden;
    }

    private void ZapretVisibilitySwitch_Click(object sender, RoutedEventArgs e)
    {
        Settings.Current.ZapretCardHidden = ZapretVisibilitySwitch.IsChecked != true;
        Settings.Current.Save();
        ApplyZapretAppearance();
        if (Settings.Current.ZapretCardHidden) _zapretTimer?.Stop();
        else if (SystemPage.IsVisible)
        {
            RefreshZapretInstallation();
            StartZapretTimer();
        }
    }

    internal static ZapretInstallation? FindZapret(string parent)
    {
        if (string.IsNullOrEmpty(parent)) return null;
        try
        {
            return Directory.EnumerateDirectories(parent, "zapret-discord-youtube*", SearchOption.TopDirectoryOnly)
                .OrderByDescending(Directory.GetLastWriteTimeUtc)
                .Select(ZapretIntegration.Inspect).FirstOrDefault(x => x != null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private void RefreshZapretStatus()
    {
        ZapretConnect.IsEnabled = ZapretChangeFolder.IsEnabled = !_zapretUpdateBusy && !_zapretBusy;
        if (_zapret == null) return;
        if (_zapretLaunch?.HasExited == true) { _zapretLaunch.Dispose(); _zapretLaunch = null; }
        _zapretState = ZapretIntegration.Status(_zapret);
        bool starting = _zapretState == ZapretState.Off && (_zapretBusy || _zapretLaunch != null);
        ZapretStatus.Text = _zapretState switch
        {
            ZapretState.On => ZText("Включён", "On"),
            ZapretState.Other => ZText("Включён из другой папки", "On from another folder"),
            ZapretState.Unknown => ZText("Запущен, папка не подтверждена", "Running; folder not verified"),
            _ => starting ? ZText("Запускается…", "Starting…") : ZText("Выключен", "Off")
        };
        bool running = _zapretState is ZapretState.On or ZapretState.Unknown;
        ZapretPowerCaption.Text = running ? ZText("Выкл.", "Stop") : ZText("Вкл.", "Start");
        ZapretPower.Tag = running ? "active" : "inactive";
        ZapretPower.ToolTip = running ? ZText("Завершить Zapret", "Stop Zapret") : ZText("Включить Zapret", "Start Zapret");
        System.Windows.Automation.AutomationProperties.SetName(ZapretPower, (string)ZapretPower.ToolTip);
        ZapretPower.IsEnabled = !_zapretUpdateBusy && !_zapretBusy &&
            (running || (_zapretState == ZapretState.Off && !starting && ZapretProfile.SelectedItem != null));
        ZapretService.IsEnabled = ZapretProfile.IsEnabled = !_zapretUpdateBusy && !_zapretBusy;
    }

    private void ZapretChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_zapretUpdateBusy || _zapretBusy) return;
        var picker = new Microsoft.Win32.OpenFolderDialog { Title = ZText("Папка Zapret", "Zapret folder") };
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (Directory.Exists(desktop)) picker.InitialDirectory = desktop;
        if (picker.ShowDialog(this) != true) return;
        var candidate = ZapretIntegration.Inspect(picker.FolderName);
        if (candidate == null)
        {
            MessageBox.Show(this, ZText("В папке должны быть service.bat, профили general и папка bin с Zapret 2.", "Choose a Zapret 2 folder with service.bat, general profiles and bin."), "Zapret");
            return;
        }

        Settings.Current.ZapretFolder = candidate.Root;
        Settings.Current.Save();
        ZapretNote.Text = "";
        RefreshZapretInstallation();
    }

    private void ZapretProfile_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_zapretUpdateBusy || _zapretLoading || _zapret == null || ZapretProfile.SelectedItem is not string profile) return;
        Settings.Current.ZapretFolder = _zapret.Root;
        Settings.Current.ZapretProfile = profile;
        Settings.Current.Save();
        ZapretNote.Text = _zapretState == ZapretState.Off ? "" :
            ZText("Новый профиль применится при следующем запуске.", "New profile applies the next time Zapret starts.");
        RefreshZapretStatus();
    }

    private void ZapretPower_Click(object sender, RoutedEventArgs e)
    {
        if (_zapret == null || _zapretUpdateBusy || _zapretBusy) return;
        RefreshZapretStatus();
        if (_zapretState is ZapretState.On or ZapretState.Unknown) ZapretStop_Click(sender, e);
        else if (_zapretState == ZapretState.Off) ZapretStart_Click(sender, e);
    }

    private async void ZapretStart_Click(object sender, RoutedEventArgs e)
    {
        if (_zapret == null || ZapretProfile.SelectedItem is not string profile || _zapretBusy || _zapretUpdateBusy) return;
        RefreshZapretStatus();
        if (_zapretState != ZapretState.Off || _zapretLaunch != null) return;
        var installation = _zapret;
        _zapretBusy = true;
        ZapretNote.Text = "";
        RefreshZapretStatus();
        try
        {
            _zapretLaunch = ZapretIntegration.Launch(installation, profile);
            for (int i = 0; i < 12 && _zapretState == ZapretState.Off; i++)
            {
                await Task.Delay(500);
                RefreshZapretStatus();
            }
            if (_zapretState == ZapretState.Off)
                ZapretNote.Text = ZText("Запуск пока не подтверждён. Проверь окно Zapret.", "Start not confirmed. Check the Zapret window.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { }
        catch (Exception ex) { ZapretNote.Text = ZText("Не удалось запустить Zapret. ", "Couldn't start Zapret. ") + ex.Message; }
        finally { _zapretBusy = false; RefreshZapretStatus(); }
    }

    private async void ZapretStop_Click(object sender, RoutedEventArgs e)
    {
        if (_zapret == null || _zapretBusy || _zapretUpdateBusy) return;
        RefreshZapretStatus();
        if (_zapretState is not (ZapretState.On or ZapretState.Unknown)) return;
        var installation = _zapret;
        _zapretBusy = true;
        ZapretNote.Text = ZText("Останавливаем…", "Stopping…");
        RefreshZapretStatus();
        try
        {
            using var helper = ZapretIntegration.RequestStop(installation);
            if (helper != null) await helper.WaitForExitAsync();
            for (int i = 0; i < 6 && ZapretIntegration.Status(installation) is ZapretState.On or ZapretState.Unknown; i++) await Task.Delay(350);
            ZapretNote.Text = ZapretIntegration.Status(installation) is ZapretState.On or ZapretState.Unknown
                ? ZText("Остановка не подтверждена. Проверь папку и состояние в настройках Zapret.", "Stop not confirmed. Check the folder and Zapret settings.") : "";
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { ZapretNote.Text = ""; }
        catch (Exception ex) { ZapretNote.Text = ZText("Не удалось остановить Zapret. ", "Couldn't stop Zapret. ") + ex.Message; }
        finally { _zapretBusy = false; RefreshZapretStatus(); }
    }

    private void ZapretService_Click(object sender, RoutedEventArgs e)
    {
        if (_zapret == null || _zapretUpdateBusy || _zapretBusy) return;
        try { using var menu = ZapretIntegration.Launch(_zapret, "service.bat"); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { }
        catch (Exception ex) { ZapretNote.Text = ZText("Не удалось открыть настройки Zapret. ", "Couldn't open Zapret settings. ") + ex.Message; }
    }
}
