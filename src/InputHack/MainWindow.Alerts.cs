using System.Windows;
using System.Windows.Controls;

namespace InputHack;

public partial class MainWindow
{
    /// <summary>목적지 우클릭 메뉴에 알림 영역(ROI) 항목을 붙인다.</summary>
    private void AddAlertMenuItems(ContextMenu menu, Destination destination)
    {
        WatchRegion? region = destination.AlertRegion;
        bool webEvents = destination.UsesWebEventAlerts;
        if (destination.IsWeb)
        {
            var events = new MenuItem
            {
                Header = "웹 이벤트 알림",
                IsCheckable = true,
                IsChecked = webEvents,
                ToolTip = "제목의 읽지 않은 개수, 사이트 알림, ChatGPT 답변 완료 감지",
            };
            events.Click += (_, _) =>
            {
                destination.WebEventAlerts = events.IsChecked;
                RemoveAlertSampler(destination);
                SetDestinationAttention(destination, false);
                ConfigureWebReplyObserver(destination);
                SaveState();
                RebuildIcons();
            };
            menu.Items.Add(events);
        }

        var designate = new MenuItem
        {
            Header = region is null ? "알림 영역 지정…" : "알림 영역 변경…",
            IsEnabled = !webEvents,
        };
        designate.Click += async (_, _) => await ChooseAlertRegionAsync(destination);

        var clear = new MenuItem { Header = "알림 영역 해제", IsEnabled = !webEvents && region is not null };
        clear.Click += (_, _) => ClearAlertRegion(destination);

        var toggle = new MenuItem
        {
            Header = region is { Enabled: true } ? "알림 끄기" : "알림 켜기",
            IsEnabled = !webEvents && region is not null,
        };
        toggle.Click += (_, _) => ToggleAlertEnabled(destination);

        var modes = new MenuItem { Header = "알림 방식", IsEnabled = !webEvents && region is not null };
        var settled = new MenuItem
        {
            Header = "움직임이 멈추면 알림 (Settled)",
            IsCheckable = true,
            IsChecked = region is null || region.Mode == AlertMode.Settled,
        };
        settled.Click += (_, _) => SetAlertMode(destination, AlertMode.Settled);
        var changed = new MenuItem
        {
            Header = "변화가 생기면 알림 (Changed)",
            IsCheckable = true,
            IsChecked = region is { Mode: AlertMode.Changed },
        };
        changed.Click += (_, _) => SetAlertMode(destination, AlertMode.Changed);
        modes.Items.Add(settled);
        modes.Items.Add(changed);

        AlertSensitivity current = region?.Sensitivity ?? AlertSensitivityPresets.Default;
        var sensitivities = new MenuItem { Header = "알림 감도", IsEnabled = !webEvents && region is not null };
        foreach (AlertSensitivity sensitivity in new[]
                 { AlertSensitivity.High, AlertSensitivity.Normal, AlertSensitivity.Low })
        {
            AlertSensitivityPreset preset = AlertSensitivityPresets.Get(sensitivity);
            var option = new MenuItem
            {
                Header = preset.MenuHeader,
                IsCheckable = true,
                IsChecked = current == sensitivity,
            };
            option.Click += (_, _) => SetAlertSensitivity(destination, sensitivity);
            sensitivities.Items.Add(option);
        }

        menu.Items.Add(designate);
        menu.Items.Add(clear);
        menu.Items.Add(toggle);
        menu.Items.Add(modes);
        menu.Items.Add(sensitivities);
    }

    /// <summary>
    /// 목적지를 액자에 표시한 뒤 그 위에 오버레이를 띄워 드래그로 알림 영역을 지정받는다.
    /// 결과는 0~1 정규화 영역으로 목적지에 저장하고 destinations.json에 바로 쓴다.
    /// </summary>
    private async Task ChooseAlertRegionAsync(Destination destination)
    {
        if (_closed || !_state.Destinations.Contains(destination))
            return;
        if (WindowState == WindowState.Minimized)
            return;

        // 오버레이가 액자 영역에 맞춰 덮으려면 목적지가 액자에 표시된 상태여야 한다.
        await ActivateAsync(destination);
        if (_closed || _active != destination || WindowState == WindowState.Minimized ||
            PresentationSource.FromVisual(FrameGrid) is null)
            return;

        Rect bounds = GetPhysicalTileBounds(destination);
        if (bounds.Width < 2 || bounds.Height < 2)
            return;

        var dialog = new RegionSelectWindow(destination.DisplayName, destination.AlertRegion, bounds);
        if (destination.IsWeb)
            dialog.Owner = this;
        else if (!TryGetDisplayedActiveApp(out _))
            return;

        // 앱 선택 창에 액자를 소유자로 지정하면 오버레이를 활성화할 때 액자도 앞으로 올라올 수 있다.
        // ShowDialog는 소유자 없이도 액자를 비활성화한다. 위치와 최상단 순서는 오버레이가 직접 정한다.
        bool accepted;
        _transparentModalOverlay = !destination.IsWeb;
        try
        {
            accepted = dialog.ShowDialog() == true;
        }
        finally
        {
            _transparentModalOverlay = false;
            if (!_closed && !destination.IsWeb && TryGetDisplayedActiveApp(out IntPtr active))
                WindowFinder.KeepActiveAppInFront(active, OwnHandle);
        }
        if (!accepted || _closed || !_state.Destinations.Contains(destination))
            return;

        if (dialog.RegionRemoved)
            destination.AlertRegion = null;
        else if (dialog.Region is { } region)
            destination.AlertRegion = region;
        else
            return;

        // 영역이 바뀌면 이전 프레임 기준을 버리고 판정기를 새로 시작한다.
        RemoveAlertSampler(destination);
        if (destination.AlertRegion is not { Enabled: true })
            SetDestinationAttention(destination, false);
        SaveState();
        RebuildIcons();
    }

    private void ClearAlertRegion(Destination destination)
    {
        if (destination.AlertRegion is null)
            return;
        destination.AlertRegion = null;
        RemoveAlertSampler(destination);
        SetDestinationAttention(destination, false);
        SaveState();
        RebuildIcons();
    }

    private void ToggleAlertEnabled(Destination destination)
    {
        if (destination.AlertRegion is not { } region)
            return;
        region.Enabled = !region.Enabled;
        RemoveAlertSampler(destination);
        if (!region.Enabled)
            SetDestinationAttention(destination, false);
        SaveState();
        RebuildIcons();
    }

    private void SetAlertMode(Destination destination, AlertMode mode)
    {
        if (destination.AlertRegion is not { } region)
            return;
        region.Mode = mode;
        // 알림 방식이 바뀌면 새 옵션(Mode)으로 판정기를 다시 만든다.
        RemoveAlertSampler(destination);
        SaveState();
        RebuildIcons();
    }

    private void SetAlertSensitivity(Destination destination, AlertSensitivity sensitivity)
    {
        if (destination.AlertRegion is not { } region)
            return;
        region.Sensitivity = AlertSensitivityPresets.Normalize(sensitivity);
        // 감도가 바뀌면 임계치·허용치·연속 횟수가 달라지므로 판정기·트래커를 새로 시작한다.
        RemoveAlertSampler(destination);
        SaveState();
        RebuildIcons();
    }
}
