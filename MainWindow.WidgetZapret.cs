using System.Windows;
using System.Windows.Controls;
using DynamicIsland.Services;
using DynamicIsland.Views;

namespace DynamicIsland;

public partial class MainWindow
{
    private static string ZWidgetDescription() => Loc.Lang == "ru"
        ? "Статус и запуск выбранного профиля" : "Status and control of the selected profile";

    private Action ZapretWidget(Grid body)
    {
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
        var title = W("Zapret", 13, FontWeights.SemiBold);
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
            if (_widgetsEditing || _zapretBusy || _zapretUpdateBusy || Window.GetWindow(body) is not DesktopWidgetWindow) return;
            RefreshZapretInstallation();
            if (_zapret == null) { ZapretChooseFolder_Click(toggle, e); return; }
            if (_zapretState is ZapretState.On or ZapretState.Unknown) ZapretStop_Click(toggle, e);
            else if (_zapretState == ZapretState.Off && _zapretLaunch == null) ZapretStart_Click(toggle, e);
        };

        long lastRefresh = 0;
        return () =>
        {
            bool desktop = Window.GetWindow(body) is DesktopWidgetWindow;
            if (desktop && !_widgetsEditing && body.IsVisible && Environment.TickCount64 - lastRefresh > 2000)
            {
                lastRefresh = Environment.TickCount64;
                if (!StringComparer.OrdinalIgnoreCase.Equals(_zapret?.Root, Settings.Current.ZapretFolder))
                    RefreshZapretInstallation();
                else RefreshZapretStatus();
            }
            status.Text = _zapret == null ? ZText("Папка не выбрана", "No folder selected") : ZapretStatus.Text;
            var failure = ZapretNote.Text;
            status.ToolTip = string.IsNullOrEmpty(failure) ? null : failure;
            toggle.Content = _zapret == null ? ZText("Выбрать папку", "Choose folder")
                : _zapretState is ZapretState.On or ZapretState.Unknown ? ZText("Завершить", "Stop") : ZText("Включить", "Start");
            toggle.IsEnabled = desktop && !_widgetsEditing && !_zapretBusy && !_zapretUpdateBusy && _zapretState != ZapretState.Other
                && (_zapretState != ZapretState.Off || _zapretLaunch == null);
        };
    }
}
