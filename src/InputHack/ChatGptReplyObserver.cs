using System.Text.Json;

namespace InputHack;

// ChatGPT's conversation DOM supplies the streaming signal for the reply observer.
internal static class ChatGptReplyObserver
{
    private static readonly string[] Hosts = ["chatgpt.com", "chat.openai.com"];

    internal static string? SupportedOrigin(string source) =>
        Uri.TryCreate(source, UriKind.Absolute, out Uri? uri) &&
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && Hosts.Contains(uri.Host)
            ? uri.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped)
            : null;

    internal static readonly string Script = $$"""
        (() => {
          if (window.top !== window || location.protocol !== 'https:' || location.port ||
              !{{JsonSerializer.Serialize(Hosts)}}.includes(location.hostname)) return;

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
