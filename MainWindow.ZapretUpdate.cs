using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using DynamicIsland.Services;

namespace DynamicIsland;

public partial class MainWindow
{
    private bool _zapretUpdateBusy;

    private void ShowZapretUpdateStatus(string text)
    {
        ZapretUpdateStatus.Text = text;
        ZapretUpdateStatus.Visibility = Visibility.Visible;
    }

    private async void ZapretUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_zapret == null || _zapretBusy || _zapretUpdateBusy) return;
        var installation = _zapret;
        _zapretUpdateBusy = true;
        ZapretUpdateButton.IsEnabled = false;
        RefreshZapretStatus();
        using var cancel = new CancellationTokenSource();
        void CancelOnClose(object? _, EventArgs __) => cancel.Cancel();
        Closed += CancelOnClose;
        try
        {
            var installed = await Task.Run(() => ZapretUpdater.InstalledVersion(installation.Root), cancel.Token);
            if (installed == null)
            {
                ShowZapretUpdateStatus(ZText("Не удалось определить версию из service.bat. Папку не меняю.",
                    "Couldn't read the installed version from service.bat. No files were changed."));
                return;
            }
            ShowZapretUpdateStatus(ZText("Проверяю официальный релиз Flowseal…", "Checking the official Flowseal release…"));
            var release = await ZapretUpdater.CheckAsync(cancel.Token);
            if (release.Version <= installed)
            {
                ShowZapretUpdateStatus(release.Version == installed
                    ? ZText($"Установлена актуальная версия: {installed}.", $"Up to date: {installed}.")
                    : ZText($"Установлена {installed}, официальный стабильный релиз {release.Version}. Понижение не требуется.",
                        $"Installed: {installed}; current stable: {release.Version}. No downgrade."));
                return;
            }

            ShowZapretUpdateStatus(ZText($"Доступно обновление: {installed} → {release.Version}.", $"Update available: {installed} → {release.Version}."));
            if (_zapretLaunch is { HasExited: false } || ZapretIntegration.Status(installation) != ZapretState.Off)
            {
                ShowZapretUpdateStatus(ZText($"Доступна {release.Version}. Сначала заверши Zapret и закрой окно его настроек, затем проверь снова.",
                    $"{release.Version} is available. Stop Zapret and close its settings, then check again."));
                return;
            }
            ZapretUpdater.EnsureDedicatedRoot(installation.Root);
            if (MessageBox.Show(this,
                ZText($"Обновить Zapret {installed} → {release.Version}? One скачает официальный ZIP Flowseal, сверит SHA‑256 и заменит файлы в той же папке. Твои списки сохранятся, старая папка останется рядом для отката. Zapret сам не запустится.",
                    $"Update Zapret {installed} → {release.Version}? One will verify the official Flowseal ZIP and replace the files in the same folder. Your lists and a rollback copy will be kept. Zapret won't start automatically."),
                "Zapret", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            ShowZapretUpdateStatus(ZText("Скачиваю и проверяю официальный ZIP…", "Downloading and verifying the official ZIP…"));
            string backup = await ZapretUpdater.ApplyAsync(installation, installed, release, cancel.Token);
            RefreshZapretInstallation();
            if (ZapretProfile.SelectedItem is string profile && profile != Settings.Current.ZapretProfile)
            {
                Settings.Current.ZapretProfile = profile;
                Settings.Current.Save();
            }
            ShowZapretUpdateStatus(ZText($"Обновлено до {release.Version}. Копия для отката: {Path.GetFileName(backup)}.",
                $"Updated to {release.Version}. Rollback copy: {Path.GetFileName(backup)}."));
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (OperationCanceledException)
        {
            ShowZapretUpdateStatus(ZText("GitHub не ответил вовремя. Повтори проверку позже.", "GitHub timed out. Try again later."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or InvalidOperationException or JsonException or KeyNotFoundException or ArgumentException)
        {
            ShowZapretUpdateStatus(ZText("Обновление не применено. ", "Update wasn't applied. ") + ex.Message);
        }
        finally
        {
            Closed -= CancelOnClose;
            _zapretUpdateBusy = false;
            ZapretUpdateButton.IsEnabled = true;
            RefreshZapretStatus();
        }
    }
}
