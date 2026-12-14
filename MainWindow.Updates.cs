using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using DynamicIsland.Services;

namespace DynamicIsland;

/// <summary>
/// Automatic updates: a quiet check shortly after start and every 6 hours. A newer release shows a
/// notification on the island; one click downloads the verified installer and updates in place.
/// </summary>
public partial class MainWindow
{
    private Updater.UpdateInfo? _update;
    private bool _updating, _checkingUpdates, _checkedUpdates, _noRelease;
    private readonly CancellationTokenSource _updateLifetime = new();
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromHours(6) };

    internal static bool IsToolRun => Environment.GetCommandLineArgs()
        .Any(a => a is "--snapshot" or "--promo" or "--tiktok" or "--tiktok-screen" or "--tiktok2-screen" or "--review" or "--brand" or "--live-demo" or "--cover");

    private void InitUpdates()
    {
        AutoUpdateSwitch.IsChecked = _settings.AutoUpdateCheck;
        if (AppPackage.IsPackaged) { UpdatesTile.Visibility = Visibility.Collapsed; return; }   // the Store updates it
        RefreshUpdateUi();
        if (App.TestRun || Settings.ReadOnly) return;
        Closed += (_,_) => { _updateTimer.Stop(); _updateLifetime.Cancel(); };
        _updateTimer.Tick += async (_, _) => await CheckForUpdatesAsync(manual: false);
        _updateTimer.Start();
        Dispatcher.InvokeAsync(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(25));   // let the island settle first
            await CheckForUpdatesAsync(manual: false);
        });
    }

    private async Task CheckForUpdatesAsync(bool manual)
    {
        if (App.TestRun || Settings.ReadOnly || _shutDown || _checkingUpdates || _updating ||
            !manual && !_settings.AutoUpdateCheck) return;
        _checkingUpdates=true;
        if (manual) UpdateStatus.Text = D("Проверяю GitHub…","Checking GitHub…");
        try
        {
            var result=await Updater.CheckReleaseAsync(_updateLifetime.Token);
            if(_shutDown) return;
            _checkedUpdates=true;
            _noRelease=result.NoRelease;
            var found=result.Update;
            bool isNew=found!=null && found.Tag!=_update?.Tag;
            _update=found;
            RefreshUpdateUi();
            if(found!=null && (manual || isNew) && (manual || _settings.AutoUpdateCheck))
                ShowToast("", D($"Доступен One {found.Version.ToString(3)}",$"One {found.Version.ToString(3)} is available"),
                    D("Нажми, чтобы посмотреть обновление","Click to review the update"),
                    ShowUpdateOffer, (Brush)FindResource("AccentBlue"), ms:9000, keep:true);
        }
        catch(OperationCanceledException) when(_updateLifetime.IsCancellationRequested) { }
        catch(Exception ex)
        {
            Log.Error("update check",ex);
            if(manual && !_shutDown) UpdateStatus.Text=D("Не удалось проверить GitHub.","Couldn't check GitHub.");
        }
        finally { _checkingUpdates=false; }
    }

    private void ShowUpdateOffer()
    {
        if(_shutDown || _update==null) return;
        OpenTab(TabSettings);
        ShowSettingsPageOf(UpdatesTile);
        Dispatcher.BeginInvoke(() => { if(UpdatesTile.IsVisible) UpdatesTile.BringIntoView(); },DispatcherPriority.Loaded);
    }

    private void RefreshUpdateUi()
    {
        string current=Updater.Display;
        if(_update==null)
        {
            UpdateStatus.Text = !_checkedUpdates
                ? D($"Установлен One {current}.",$"One {current} is installed.")
                : _noRelease
                    ? D($"One {current}. На GitHub пока нет доступного стабильного релиза.",
                        $"One {current}. No stable GitHub release is available yet.")
                    : D($"One {current}. Новых версий нет.",$"One {current}. No newer release.");
            UpdateButton.Visibility=Visibility.Collapsed;
            return;
        }
        string newer=_update.Version.ToString(3);
        UpdateStatus.Text=D($"Доступен One {newer} (установлен {current}).",$"One {newer} is available (installed: {current}).");
        UpdateButton.Content=Updater.CanSelfUpdate && _update.HasVerifiedInstaller
            ? D($"Обновить до {newer}",$"Update to {newer}") : D("Открыть GitHub","Open GitHub");
        UpdateButton.Visibility=Visibility.Visible;
    }

    private async Task StartUpdate()
    {
        if (_update is not { } selected || _updating || App.TestRun || Settings.ReadOnly || _shutDown) return;
        if (!Updater.CanSelfUpdate || !selected.HasVerifiedInstaller)
        {
            SafeShell.OpenUrl(selected.PageUrl);   // portable copy: get the new version from the release page
            return;
        }
        _updating = true;
        UpdateButton.IsEnabled = false;
        string? staged=null;
        bool setupOwnsFile=false;
        var progress = new Progress<double>(p => UpdateStatus.Text = L.F("Скачиваю обновление… {0:0}%", p * 100));
        try
        {
            ShowToast("", L.F("Скачиваю One {0}…", selected.Version.ToString(3)), null);
            staged = await Updater.DownloadAsync(selected, progress, _updateLifetime.Token);
            if (_shutDown) return;
            UpdateStatus.Text = L.T("Устанавливаю…");
            using var setup=Updater.Install(staged);
            setupOwnsFile=true;
            await setup.WaitForExitAsync(_updateLifetime.Token);
            setupOwnsFile=false;
            if(_shutDown) return;
            int code=setup.ExitCode;
            UpdateStatus.Text = Updater.WasInstallCancelled(code)
                ? D("Обновление отменено. Можно попробовать снова.","Update cancelled. You can try again.")
                : code==0
                    ? D("Установщик закончил работу. Если One не открылся заново, запусти его из меню «Пуск».",
                        "Setup finished. If One did not reopen, start it from the Start menu.")
                    : D($"Установка не завершена (код {code}). Можно попробовать снова.",
                        $"Setup did not complete (code {code}). You can try again.");
        }
        catch(OperationCanceledException) when(_updateLifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Log.Write("update: " + ex.Message);
            UpdateStatus.Text = L.T("Не получилось: ") + ex.Message;
        }
        finally
        {
            if(staged!=null && !setupOwnsFile)
                try { System.IO.File.Delete(staged); }
                catch(Exception ex) when(ex is System.IO.IOException or UnauthorizedAccessException) { }
            _updating=false;
            if(!_shutDown) UpdateButton.IsEnabled=true;
        }
    }

    private void UpdateNow_Click(object sender, RoutedEventArgs e) => _ = StartUpdate();

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e) => await CheckForUpdatesAsync(manual: true);

    private void AutoUpdate_Click(object sender, RoutedEventArgs e)
    {
        _settings.AutoUpdateCheck = AutoUpdateSwitch.IsChecked == true;
        _settings.Save();
        if(_settings.AutoUpdateCheck) _=CheckForUpdatesAsync(manual:false);
    }
}
