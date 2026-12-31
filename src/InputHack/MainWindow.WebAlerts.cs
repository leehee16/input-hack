using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace InputHack;

public partial class MainWindow
{
    private readonly Dictionary<Destination, WebAlertSubscription> _webAlertSubscriptions = new();

    /// <summary>
    /// 웹 목적지 우클릭 메뉴에 이벤트 기반 알림(제목·DOM 이벤트·사이트 알림) 토글을 붙인다.
    /// 화면 캡처 없이 동작한다.
    /// </summary>
    private void AddWebEventAlertsMenuItem(ContextMenu menu, Destination destination)
    {
        if (!destination.IsWeb)
            return;
        var events = new MenuItem
        {
            Header = "웹 이벤트 알림",
            IsCheckable = true,
            IsChecked = destination.UsesWebEventAlerts,
            ToolTip = "제목의 읽지 않은 개수, 사이트 알림, ChatGPT 답변 완료 감지",
        };
        events.Click += (_, _) =>
        {
            destination.WebEventAlerts = events.IsChecked;
            SetDestinationAttention(destination, false);
            ConfigureWebReplyObserver(destination);
            SaveState();
            RebuildIcons();
        };
        menu.Items.Add(events);
    }

    private sealed class WebAlertSubscription(WebView2 view, CoreWebView2 browser)
    {
        public WebView2 View { get; } = view;
        public CoreWebView2 Browser { get; } = browser;
        public ulong NavigationId { get; set; }
        public bool DocumentReady { get; set; }
        public int? Unread { get; set; }
        public string? ReplyMessage { get; set; }
    }

    private void TrackWebAlerts(Destination destination, WebView2 view, CoreWebView2 browser)
    {
        var subscription = new WebAlertSubscription(view, browser);
        _webAlertSubscriptions[destination] = subscription;

        browser.NavigationStarting += (_, args) =>
        {
            subscription.NavigationId = args.NavigationId;
            subscription.DocumentReady = false;
            subscription.Unread = null;
            subscription.ReplyMessage = null;
        };
        browser.DOMContentLoaded += (_, args) =>
        {
            if (args.NavigationId != subscription.NavigationId)
                return;
            subscription.DocumentReady = true;
            ConfigureWebReplyObserver(destination);
        };
        browser.NavigationCompleted += (_, args) =>
        {
            if (args.NavigationId == subscription.NavigationId && args.IsSuccess)
                subscription.Unread = WebUnreadBadge.Read(browser.DocumentTitle);
        };
        browser.DocumentTitleChanged += (_, _) =>
        {
            if (subscription.Unread is not int previous)
                return;

            int unread = WebUnreadBadge.Read(browser.DocumentTitle);
            subscription.Unread = unread;
            if (unread > previous)
                ShowWebEventAttention(destination, subscription);
        };
        browser.WebMessageReceived += (_, args) =>
        {
            if (subscription.ReplyMessage is string expected && IsChatGptPage(args.Source) &&
                args.WebMessageAsJson == expected)
                ShowWebEventAttention(destination, subscription);
        };

        try
        {
            // Let WebView2 deliver the site's own notification normally.
            browser.NotificationReceived += (_, _) => ShowWebEventAttention(destination, subscription);
        }
        catch (Exception ex) when (ex is COMException or NotImplementedException or NotSupportedException)
        {
            // Older runtimes can still supply title and DOM events.
        }
    }

    private void ConfigureWebReplyObserver(Destination destination)
    {
        if (_closed || !_webAlertSubscriptions.TryGetValue(destination, out var subscription) ||
            !subscription.DocumentReady || !IsChatGptPage(subscription.Browser.Source))
            return;

        string? token = destination.UsesWebEventAlerts ? Guid.NewGuid().ToString("N") : null;
        subscription.ReplyMessage = token is null ? null : JsonSerializer.Serialize("TabWindow.replySettled:" + token);
        try
        {
            subscription.Browser.PostWebMessageAsJson(JsonSerializer.Serialize(new { tabWindowReplyObserver = token }));
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            subscription.ReplyMessage = null;
        }
    }

    private void ShowWebEventAttention(Destination destination, WebAlertSubscription subscription)
    {
        if (_closed || !destination.UsesWebEventAlerts || !_state.Destinations.Contains(destination) ||
            !_webViews.TryGetValue(destination, out WebView2? current) || current != subscription.View ||
            IsViewingDestination(destination) ||
            (_activity.TryGetValue(destination, out var activity) && activity.HasReply))
            return;

        SetDestinationAttention(destination, true);
    }

    private static bool IsChatGptPage(string source) => Uri.TryCreate(source, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.Host is "chatgpt.com" or "chat.openai.com";

    private const string WebReplyObserverScript = """
        (() => {
          if (window.top !== window || location.protocol !== 'https:' || location.port ||
              !['chatgpt.com', 'chat.openai.com'].includes(location.hostname)) return;

          const channel = window.chrome?.webview;
          if (!channel) return;
          const answerSelector = '[data-message-author-role="assistant"]';
          const userSelector = '[data-message-author-role="user"]';
          const streamingSelector = '[data-testid="stop-button"]:not([hidden]):not([disabled])';
          let stop;

          channel.addEventListener('message', ({ data }) => {
            const token = data?.tabWindowReplyObserver;
            if (token !== null && (typeof token !== 'string' || !/^[a-f0-9]{32}$/.test(token))) return;
            stop?.();
            stop = token === null ? undefined : watch(token);
          });

          function watch(token) {
            let path, main, user, reply, text;
            let sawStreaming = false;
            let awaitingReply = false;
            let settleTimer, scanTimer;

            function report() {
              clearTimeout(settleTimer);
              settleTimer = undefined;
              channel.postMessage('TabWindow.replySettled:' + token);
            }

            function isStreaming(container, answer) {
              return Boolean(container?.querySelector(streamingSelector) || answer?.closest('[data-is-streaming="true"], [aria-busy="true"]'));
            }

            function scan() {
              scanTimer = undefined;
              const nextMain = document.querySelector('main');
              const replies = nextMain?.querySelectorAll(answerSelector);
              const users = nextMain?.querySelectorAll(userSelector);
              const nextReply = replies?.[replies.length - 1];
              const nextUser = users?.[users.length - 1];
              const nextText = nextReply?.textContent.trim() ?? '';
              const nextPath = location.pathname;
              const streaming = isStreaming(nextMain, nextReply);
              // A new chat can gain its permanent URL while its first turn is already streaming.
              const newChatUrl = path === '/' && nextPath.startsWith('/c/') && nextUser && nextUser === user;
              const sameConversation = nextMain === main && (nextPath === path || newChatUrl);
              const sameReply = nextReply === reply;
              const afterUser = nextReply && nextUser &&
                (nextUser.compareDocumentPosition(nextReply) & Node.DOCUMENT_POSITION_FOLLOWING);

              if (!sameConversation || !nextReply || streaming || !sameReply) {
                clearTimeout(settleTimer);
                settleTimer = undefined;
              }
              if (!sameConversation) awaitingReply = false;
              else if (nextUser !== user) awaitingReply = Boolean(nextUser && (!nextReply || sameReply));

              if (sameConversation && afterUser && nextText && !streaming) {
                if (sawStreaming) {
                  awaitingReply = false;
                  report();
                } else if (nextText !== text && (sameReply || awaitingReply)) {
                  clearTimeout(settleTimer);
                  const expected = nextReply;
                  settleTimer = setTimeout(() => {
                    settleTimer = undefined;
                    if (expected.isConnected && location.pathname === path &&
                        !isStreaming(main, expected)) {
                      awaitingReply = false;
                      report();
                    }
                  }, 1900);
                }
              }
              path = nextPath;
              main = nextMain;
              user = nextUser;
              reply = nextReply;
              text = nextText;
              sawStreaming = streaming;
            }

            const observer = new MutationObserver(records => {
              if (scanTimer !== undefined) return;
              if (!main?.isConnected || location.pathname !== path || records.some(record => main.contains(record.target)))
                scanTimer = setTimeout(scan, 50);
            });
            observer.observe(document.documentElement, {
              subtree: true, childList: true, characterData: true, attributes: true,
              attributeFilter: ['aria-busy', 'data-is-streaming', 'data-testid', 'hidden', 'disabled'],
            });
            scan();
            return () => {
              observer.disconnect();
              clearTimeout(scanTimer);
              clearTimeout(settleTimer);
            };
          }
        })();
        """;
}
