using System.Diagnostics;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace InputHack;

public partial class MainWindow
{
    private const string ChatGptResponseMessage = "inputhack:chatgpt-response";
    private const string ChatGptResponseScript = """
        (() => {
          if (window !== top || !['chatgpt.com', 'chat.openai.com'].includes(location.hostname)) return;

          const assistant = '[data-message-author-role="assistant"]';
          const stop = 'button[data-testid="stop-button"], button[aria-label="Stop generating"], button[aria-label="응답 중지"]';
          const send = 'button[data-testid="send-button"], button[data-testid="composer-submit-button"]';
          const known = new Set();
          let route = location.pathname;
          let wasBusy = false;
          let armedUntil = 0;
          let reported = false;
          let pending = false;

          const arm = () => {
            armedUntil = performance.now() + 120000;
            reported = false;
          };

          const observe = (initial = false) => {
            pending = false;
            const busy = Boolean(document.querySelector(stop));
            if (route !== location.pathname) {
              const startingNewChat = route === '/' && location.pathname.startsWith('/c/') &&
                performance.now() < armedUntil;
              route = location.pathname;
              known.clear();
              if (!startingNewChat) {
                armedUntil = 0;
                reported = false;
                wasBusy = busy;
              }
            }
            if (busy && !wasBusy) arm();
            wasBusy = busy;
            const users = document.querySelectorAll('[data-message-author-role="user"]');
            const latestUser = users[users.length - 1];

            for (const message of document.querySelectorAll(assistant)) {
              const body = message.querySelector('.markdown, [data-message-content]');
              if (!body || (!body.textContent?.trim() && !body.querySelector('img, video, canvas'))) continue;

              const key = message.getAttribute('data-message-id') || message;
              if (known.has(key)) continue;
              known.add(key);
              const followsLatestUser = latestUser &&
                (latestUser.compareDocumentPosition(message) & Node.DOCUMENT_POSITION_FOLLOWING);
              if (!initial && !reported && followsLatestUser && (busy || performance.now() < armedUntil)) {
                reported = true;
                window.chrome.webview.postMessage('inputhack:chatgpt-response');
              }
            }
          };

          const start = () => {
            observe(true);
            document.addEventListener('click', event => {
              const button = event.target.closest?.(send);
              if (button && !button.matches(stop) && !button.disabled) arm();
            }, true);
            document.addEventListener('keydown', event => {
              if (event.key === 'Enter' && !event.shiftKey && !event.isComposing &&
                  event.target.closest?.('#prompt-textarea')) arm();
            }, true);
            new MutationObserver(() => {
              if (pending) return;
              pending = true;
              queueMicrotask(observe);
            }).observe(document.body, { childList: true, subtree: true, characterData: true,
              attributes: true, attributeFilter: ['aria-label', 'data-testid'] });
          };

          if (document.readyState === 'loading')
            document.addEventListener('DOMContentLoaded', start, { once: true });
          else
            start();
        })();
        """;

    private sealed class DestinationActivity
    {
        public long LastViewed { get; set; } = Stopwatch.GetTimestamp();
        public bool HasReply { get; set; }
    }

    private readonly Dictionary<Destination, DestinationActivity> _activity = new();

    private bool IsViewingDestination(Destination destination)
    {
        if (WindowState == WindowState.Minimized)
            return false;
        IntPtr foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero)
            return false;
        if (_nativeTiles.TryGetValue(destination, out var tile) && foreground == tile.Handle)
            return true;
        if (foreground == OwnHandle)
        {
            Destination? focused = _focusedWebTile;
            if (focused is not null && _webViews.TryGetValue(focused, out var browser) &&
                browser.IsVisible && browser.IsKeyboardFocusWithin)
                return focused == destination;
            return _active == destination;
        }
        return _active == destination && !destination.IsWeb && foreground == _activeAppHandle;
    }

    private bool UpdateDestinationActivity(Destination destination, bool running, bool viewing, long now)
    {
        var label = _activityLabels[destination];
        if (!running)
        {
            _activity.Remove(destination);
            label.Visibility = Visibility.Hidden;
            return false;
        }

        if (!_activity.TryGetValue(destination, out DestinationActivity? activity))
        {
            activity = new DestinationActivity { LastViewed = now };
            _activity.Add(destination, activity);
        }

        if (viewing)
        {
            activity.LastViewed = now;
            activity.HasReply = false;
        }

        TimeSpan elapsed = viewing ? TimeSpan.FromTicks(destination.ViewedTimeTicks)
            : Stopwatch.GetElapsedTime(activity.LastViewed, now);
        label.Text = FormatSidebarDuration(elapsed);
        label.ToolTip = viewing ? "누적 사용 시간" : "마지막으로 본 뒤 지난 시간";
        label.Visibility = Visibility.Visible;
        return activity.HasReply;
    }

    private static string FormatSidebarDuration(TimeSpan elapsed)
    {
        if (elapsed.TotalMinutes < 1)
            return "1분 미만";
        if (elapsed.TotalDays >= 1)
            return $"{elapsed.Days}일 {elapsed.Hours}시간";
        return elapsed.TotalHours >= 1
            ? $"{elapsed.Hours}시간 {elapsed.Minutes}분"
            : $"{elapsed.Minutes}분";
    }

    private void HandleResponseMessage(Destination destination, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (e.WebMessageAsJson != $"\"{ChatGptResponseMessage}\"" ||
            !Uri.TryCreate(e.Source, UriKind.Absolute, out var source) || source.Scheme != Uri.UriSchemeHttps ||
            (source.Host != "chatgpt.com" && source.Host != "chat.openai.com") ||
            !_activity.TryGetValue(destination, out DestinationActivity? activity) ||
            IsViewingDestination(destination))
            return;

        activity.HasReply = true;
        foreach (var button in IconStack.Children.OfType<System.Windows.Controls.Button>())
        {
            if (button.Tag == destination)
            {
                SetDestinationStatus(button, running: true, attention: true);
                break;
            }
        }
    }
}
