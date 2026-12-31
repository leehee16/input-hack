using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace InputHack;

public partial class MainWindow
{
    private readonly List<Destination> _runningDestinations = new();
    private readonly HashSet<Destination> _webEditorDestinations = new();
    private DirectKeyboardHook? _directKeyHook;

    /// <summary>
    /// 숫자·Tab 강제 키(저수준 키보드 훅)를 켜거나 끈다. 켜지 않으면 훅을 아예 설치하지 않는다.
    /// 원하는 상태가 됐으면 true, 훅을 설치하지 못해 꺼진 채로 남았으면 false를 돌려준다.
    /// </summary>
    private async Task<bool> UpdateDirectKeysModeAsync(bool enabled)
    {
        if (enabled && _directKeyHook is null)
        {
            DirectKeyboardHook? hook = null;
            hook = new DirectKeyboardHook(target =>
            {
                _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(async () =>
                {
                    if (!_closed && ReferenceEquals(_directKeyHook, hook) && _state.DirectKeysEnabled &&
                        _state.Destinations.Contains(target))
                        await ActivateFromShortcutAsync(target);
                }));
            });
            _directKeyHook = hook;
            PublishDirectKeyTargets();
            bool registered = await hook.StartAsync();
            if (_closed || !ReferenceEquals(_directKeyHook, hook))
                return false;

            if (!registered)
                RemoveDirectKeyHook();
        }
        else if (!enabled)
        {
            RemoveDirectKeyHook();
        }

        _state.DirectKeysEnabled = enabled && _directKeyHook is not null;
        UpdateDirectKeysButton();
        RefreshRunningStates();
        return _state.DirectKeysEnabled == enabled;
    }

    /// <summary>상단 버튼은 토글이 아니라 현재 상태 표시다. 누르면 단축키 설정 창이 열린다(ShortcutSettings_Click).</summary>
    private void UpdateDirectKeysButton()
    {
        DirectKeysButton.Content = _state.DirectKeysEnabled ? "숫자 · Tab 켜짐" : "숫자 · Tab 꺼짐";
        ApplyToggleColors(DirectKeysButton, _state.DirectKeysEnabled);
        DirectKeysButton.ToolTip = "숫자 · Tab 강제 키 상태 — 눌러서 단축키 설정 열기";
    }

    private void RemoveDirectKeyHook()
    {
        _directKeyHook?.Dispose();
        _directKeyHook = null;
    }

    private void PublishDirectKeyTargets()
    {
        _directKeyHook?.Publish(new DirectKeyboardHook.Snapshot(
            _hotkeyWindow, _activeAppHandle,
            _runningDestinations.Take(10).ToArray(),
            _runningDestinations.Where(destination => destination.InTabGroup).ToArray(),
            _requestedDestination ?? _active,
            Keyboard.FocusedElement is TextBoxBase or PasswordBox ||
                (_active is not null && _webEditorDestinations.Contains(_active))));
    }

    private void TrackWebEditorFocus(Destination destination, WebView2 view, CoreWebView2 browser)
    {
        // Null identifies the top-level document. Each frame clears only its own focus state.
        var focusedEditors = new HashSet<CoreWebView2Frame?>();

        void SetFocus(CoreWebView2Frame? frame, bool focused)
        {
            if (_closed || !_webViews.TryGetValue(destination, out WebView2? current) || current != view)
                return;
            if (focused ? focusedEditors.Add(frame) : focusedEditors.Remove(frame))
                UpdateWebEditorFocus(destination, focusedEditors.Count > 0);
        }

        void ReadMessage(CoreWebView2Frame? frame, CoreWebView2WebMessageReceivedEventArgs e)
        {
            switch (e.WebMessageAsJson)
            {
                case "\"InputHack.editorFocus:1\"":
                    SetFocus(frame, true);
                    break;
                case "\"InputHack.editorFocus:0\"":
                    SetFocus(frame, false);
                    break;
            }
        }

        void TrackFrame(CoreWebView2Frame frame)
        {
            frame.WebMessageReceived += (_, e) => ReadMessage(frame, e);
            frame.ContentLoading += (_, _) => SetFocus(frame, false);
            frame.Destroyed += (_, _) => SetFocus(frame, false);
            frame.FrameCreated += (_, e) => TrackFrame(e.Frame);
        }

        browser.WebMessageReceived += (_, e) => ReadMessage(null, e);
        browser.ContentLoading += (_, _) =>
        {
            if (_closed || !_webViews.TryGetValue(destination, out WebView2? current) || current != view)
                return;
            focusedEditors.Clear();
            UpdateWebEditorFocus(destination, false);
        };
        browser.FrameCreated += (_, e) => TrackFrame(e.Frame);
    }

    private void UpdateWebEditorFocus(Destination destination, bool focused)
    {
        bool changed = focused ? _webEditorDestinations.Add(destination) : _webEditorDestinations.Remove(destination);
        if (changed && destination == _active)
            PublishDirectKeyTargets();
    }

    private bool IsTabSequenceActive(long now) => _directKeyHook?.IsTabSequenceActive(now) == true;

    private void ResetTabSequence() => _directKeyHook?.ResetTabSequence();
}
