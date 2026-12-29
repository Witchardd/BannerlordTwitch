using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TwitchLib.EventSub.Websockets.Core.EventArgs.Channel;
using TwitchLib.EventSub.Websockets.Core.EventArgs;
using TwitchLib.EventSub.Websockets;
using Microsoft.Extensions.Hosting;
using TwitchLib.EventSub.Core.SubscriptionTypes.Channel;
using BannerlordTwitch.Util;

namespace BannerlordTwitch.Twitch
{
    public class TwitchEventSubSocket : IHostedService
    {
        public delegate void ChannelPointsRewardEvent(object e, ChannelPointsCustomRewardRedemption args);
        public delegate void SubWebSocketConnectedEvent(object e, WebsocketConnectedArgs args);
        public delegate void SubWebSocketReconnectedEvent(object e, EventArgs args);
        private readonly ILogger<TwitchEventSubSocket> _logger;
        private readonly EventSubWebsocketClient _eventSubWebsocketClient;
        private volatile bool _isStopping;
        private volatile bool _isStarted;
        private CancellationTokenSource _lifetime;
        private int _reconnecting;
        private Task _reconnectTask = Task.CompletedTask;

        public SubWebSocketConnectedEvent OnEventSubServiceConnected;
        public SubWebSocketReconnectedEvent OnEventSubServiceReconnected;
        public ChannelPointsRewardEvent OnChannelPointsRewardsRedeemed;

        public string SessionId { 
            get{
                return _eventSubWebsocketClient?.SessionId;
            } 
        }

        public TwitchEventSubSocket(ILogger<TwitchEventSubSocket> logger = null)
        {
            _logger = logger;
            _eventSubWebsocketClient = TwitchApiFactory.CreateEventSubClient();

            _eventSubWebsocketClient.WebsocketConnected += OnWebsocketConnected;
            _eventSubWebsocketClient.WebsocketDisconnected += OnWebsocketDisconnected;
            _eventSubWebsocketClient.WebsocketReconnected += OnWebsocketReconnected;
            _eventSubWebsocketClient.ErrorOccurred += OnErrorOccurred;

            _eventSubWebsocketClient.ChannelPointsCustomRewardRedemptionAdd += async (object e, ChannelPointsCustomRewardRedemptionArgs args) =>
            {
                OnChannelPointsRewardsRedeemed?.Invoke(e, args.Notification.Payload.Event);
            };

            _eventSubWebsocketClient.ChannelFollow += OnChannelFollow;
        }

        public async Task StartAsync(CancellationToken cancellationToken)
        {
            if (_isStarted) return;
            cancellationToken.ThrowIfCancellationRequested();
            await _reconnectTask.ConfigureAwait(false);
            _lifetime?.Dispose();
            _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _isStopping = false;
            _isStarted = true;
            try
            {
                // Start the library on a worker too: its internal awaits must not capture
                // the game's synchronization context during a long campaign/scene load.
                bool connected = await Task.Run(() => _eventSubWebsocketClient.ConnectAsync(), _lifetime.Token).ConfigureAwait(false);
                if (_isStopping || _lifetime.IsCancellationRequested)
                {
                    if (connected) await _eventSubWebsocketClient.DisconnectAsync().ConfigureAwait(false);
                    return;
                }
                if (!connected) QueueReconnect();
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
            catch (Exception ex)
            {
                ReportConnectionError("Initial connection", ex);
                QueueReconnect();
            }
        }

        public async Task StopAsync(CancellationToken cancellationToken)
        {
            if (!_isStarted)
            {
                return;
            }

            _isStopping = true;
            _lifetime?.Cancel();
            try
            {
                await _eventSubWebsocketClient.DisconnectAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (IsIgnorableShutdownException(ex))
            {
                Log.Info($"[EventSub] Ignoring shutdown error: {ex.Message}");
            }
            finally
            {
                _isStarted = false;
            }
        }

        private Task OnErrorOccurred(object sender, ErrorOccuredArgs e)
        {
            if (!_isStopping) ReportConnectionError("WebSocket", e.Exception);
            return Task.CompletedTask;
        }

        private static void ReportConnectionError(string operation, Exception error)
        {
            // Keep the complete chain/stack in the file; the overlay gets the actual root cause.
            Log.Trace($"[EventSub] {operation} exception details: {error}");
            Log.Error($"[EventSub] {operation}: {error?.GetBaseException().Message ?? "unknown error"}");
        }

        private async Task OnChannelFollow(object sender, ChannelFollowArgs e)
        {
            var eventData = e.Notification.Payload.Event;
        }

        private async Task OnWebsocketConnected(object sender, WebsocketConnectedArgs e)
        {
            if (_isStopping) return;
            Log.Info(e.IsRequestedReconnect ? "[EventSub] Twitch session migrated." : "[EventSub] Twitch session connected.");
            if (!e.IsRequestedReconnect)
            {
                // Guard against NullReferenceException if nobody subscribed
                OnEventSubServiceConnected?.Invoke(sender, e);
            }
        }

        private Task OnWebsocketDisconnected(object sender, EventArgs e)
        {
            QueueReconnect();
            // The library can finish tearing down its old socket before we retry.
            return Task.CompletedTask;
        }

        private void QueueReconnect()
        {
            if (_isStopping || !_isStarted || _lifetime?.IsCancellationRequested == true ||
                Interlocked.CompareExchange(ref _reconnecting, 1, 0) != 0) return;
            var token = _lifetime?.Token ?? CancellationToken.None;
            _reconnectTask = Task.Run(() => ReconnectUntilReady(token));
        }

        private async Task ReconnectUntilReady(CancellationToken token)
        {
            try
            {
                Log.LogFeedSystem("EventSub disconnected, reconnecting…");
                while (!_isStopping && !token.IsCancellationRequested)
                {
                    try
                    {
                        bool connected = await _eventSubWebsocketClient.ReconnectAsync().ConfigureAwait(false);
                        if (_isStopping || token.IsCancellationRequested)
                        {
                            // A connect already in flight cannot take a cancellation token.
                            // Close it if it completes after BLT was stopped.
                            if (connected) await _eventSubWebsocketClient.DisconnectAsync().ConfigureAwait(false);
                            return;
                        }
                        if (connected) return;
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
                    catch (Exception ex)
                    {
                        if (_isStopping || token.IsCancellationRequested) return;
                        ReportConnectionError("Reconnect", ex);
                    }
                    Log.Info("[EventSub] Reconnect failed; retrying in 5 seconds.");
                    await WaitToRetry(token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            finally { Interlocked.Exchange(ref _reconnecting, 0); }
        }

        private static Task WaitToRetry(CancellationToken token) => Task.Delay(5000, token);

        private async Task OnWebsocketReconnected(object sender, EventArgs e)
        {
            if (!_isStopping)
            {
                Log.Info("[EventSub] WebSocket reconnected.");
                OnEventSubServiceReconnected?.Invoke(sender, e);
            }
        }

        private static bool IsIgnorableShutdownException(Exception ex)
        {
            var message = ex?.Message;
            if (string.IsNullOrWhiteSpace(message))
            {
                return false;
            }

            return message.IndexOf("successfully authenticated context", StringComparison.OrdinalIgnoreCase) >= 0
                   || message.IndexOf("WebSocket is not connected", StringComparison.OrdinalIgnoreCase) >= 0
                   || message.IndexOf("The operation was canceled", StringComparison.OrdinalIgnoreCase) >= 0
                   || message.IndexOf("connection has been closed", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
