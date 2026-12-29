using System;
using System.Net.Http;
using TwitchLib.Api;
using TwitchLib.Api.Core.HttpCallHandlers;
using TwitchLib.Api.Core.Internal;
using TwitchLib.Api.Core.Interfaces;
using TwitchLib.Client;
using TwitchLib.Client.Enums;
using TwitchLib.Communication.Interfaces;
using TwitchLib.EventSub.Websockets;

namespace BannerlordTwitch
{
    internal static class TwitchApiFactory
    {
        internal static TwitchClient CreateChatClient(IClient transport)
            => (TwitchClient)Activator.CreateInstance(typeof(TwitchClient), new object[] { transport, ClientProtocol.WebSocket, null });

        internal static EventSubWebsocketClient CreateEventSubClient()
            => (EventSubWebsocketClient)Activator.CreateInstance(typeof(EventSubWebsocketClient), new object[] { null });

        internal static HttpMessageHandler CreateHttpClientHandler()
            => (HttpMessageHandler)Activator.CreateInstance(typeof(TwitchHttpClientHandler), new object[] { null });

        internal static IHttpCallHandler CreateDefaultHttpClient(object logger)
            => (IHttpCallHandler)Activator.CreateInstance(typeof(TwitchHttpClient), new[] { logger });

        internal static TwitchAPI Create(IHttpCallHandler http)
        {
            if (http == null) throw new ArgumentNullException(nameof(http));
            // TwitchLib's constructor references logging abstractions v5, while BLT builds
            // against v9 and TAOM may resolve logging to v2. A direct new() binds a different
            // ILoggerFactory identity and fails before entering the constructor. We supply
            // no custom logger; bind against the constructor's actual runtime types instead.
            return (TwitchAPI)Activator.CreateInstance(typeof(TwitchAPI), new object[] { null, null, null, http });
        }
    }
}
