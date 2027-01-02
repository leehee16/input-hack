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
            ConfigureDomReplyObserver(destination);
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
        public (string Origin, string Message)? ReplySignal { get; set; }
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
            subscription.ReplySignal = null;
        };
        browser.DOMContentLoaded += (_, args) =>
        {
            if (args.NavigationId != subscription.NavigationId)
                return;
            subscription.DocumentReady = true;
            ConfigureDomReplyObserver(destination);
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
            if (subscription.ReplySignal is { } expected && args.WebMessageAsJson == expected.Message &&
                ChatGptReplyObserver.SupportedOrigin(args.Source) == expected.Origin &&
                ChatGptReplyObserver.SupportedOrigin(browser.Source) == expected.Origin)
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

    private void ConfigureDomReplyObserver(Destination destination)
    {
        if (_closed || !_webAlertSubscriptions.TryGetValue(destination, out var subscription) ||
            !subscription.DocumentReady ||
            ChatGptReplyObserver.SupportedOrigin(subscription.Browser.Source) is not { } origin)
            return;

        string? token = destination.UsesWebEventAlerts ? Guid.NewGuid().ToString("N") : null;
        subscription.ReplySignal = token is null
            ? null
            : (origin, JsonSerializer.Serialize("TabWindow.replySettled:" + token));
        try
        {
            subscription.Browser.PostWebMessageAsJson(JsonSerializer.Serialize(new { tabWindowReplyObserver = token }));
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            subscription.ReplySignal = null;
        }
    }

    private void ShowWebEventAttention(Destination destination, WebAlertSubscription subscription)
    {
        if (_closed || !destination.UsesWebEventAlerts || !_state.Destinations.Contains(destination) ||
            !_webViews.TryGetValue(destination, out WebView2? current) || current != subscription.View ||
            (IsViewingDestination(destination) && NativeMethods.GetForegroundWindow() != _secondAppHandle) ||
            (_activity.TryGetValue(destination, out var activity) && activity.HasReply))
            return;

        SetDestinationAttention(destination, true);
    }
}
