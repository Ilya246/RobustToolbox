using System;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Lidgren.Network;
// Mono Start
using System.Collections.Concurrent;
using Prometheus;
using Robust.Shared.Network.Messages;
// Mono End

namespace Robust.Shared.Network;

public sealed partial class NetManager
{
    // Encryption is relatively expensive, so we want to not do it on the main thread.
    // We can't *just* thread pool everything though, because most messages still require strict ordering guarantees.
    // For this reason, we create an "encryption channel" per player and use that to do encryption of ordered messages.

    private void SetupEncryptionChannel(NetChannel netChannel)
    {
        if (!_config.GetCVar(CVars.NetEncryptionThread))
            return;

        // We create the encryption channel even if the channel isn't encrypted.
        // This is to ensure consistency of behavior between local testing and production scenarios.

        var channel = Channel.CreateBounded<EncryptChannelItem>(
            new BoundedChannelOptions(_config.GetCVar(CVars.NetEncryptionThreadChannelSize))
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true,
                SingleWriter = false,
                AllowSynchronousContinuations = false
            });

        netChannel.EncryptionChannel = channel.Writer;
        netChannel.EncryptionChannelTask = Task.Run(async () =>
        {
            await EncryptionThread(channel.Reader, netChannel);
        });
    }

    private async Task EncryptionThread(ChannelReader<EncryptChannelItem> itemChannel, NetChannel netChannel)
    {
        await foreach (var item in itemChannel.ReadAllAsync())
        {
            try
            {
                CoreEncryptSendMessage(netChannel, item);
            }
            catch (Exception e)
            {
                _logger.Error($"Error while encrypting message for send on channel {netChannel}: {e}");
            }
        }
    }

    private void CoreSendMessage(
        NetChannel channel,
        NetMessage message)
    {
        if (!channel.IsConnected)
        {
            _logger.Error(
                $"Tried to send message \"{message}\" to disconnected channel {channel}\n{Environment.StackTrace}");
            return;
        }

        var packet = BuildMessage(message, channel);
        // Mono Start
        if (message is MsgState state)
            state.CheckSendWindow(packet.LengthBytes, channel.CurrentMtu, channel.Encryption != null, channel.Connection);
        // Mono End
        var method = message.DeliveryMethod;
        var seqChannel = message.SequenceChannel;

        LogSend(message, method, packet);

        var item = new EncryptChannelItem
        {
            Message = packet,
            Method = method,
            SequenceChannel = seqChannel,
            Owner = this,
            RobustMessage = message,
        };

        // If the message is ordered, we have to send it to the encryption channel.
        if (method is NetDeliveryMethod.ReliableOrdered
            or NetDeliveryMethod.ReliableSequenced
            or NetDeliveryMethod.UnreliableSequenced)
        {
            if (channel.EncryptionChannel is { } encryptionChannel)
            {
                var task = encryptionChannel.WriteAsync(item);
                if (!task.IsCompletedSuccessfully)
                    task.AsTask().Wait();
            }
            else
            {
                CoreEncryptSendMessage(channel, item);
            }
        }
        else
        {
            if (Environment.CurrentManagedThreadId == _mainThreadId && message is not MsgState { ForceSendReliably: true }) // Mono
            {
                ThreadPool.UnsafeQueueUserWorkItem(
                    static state => CoreEncryptSendMessage(state.channel, state.item),
                    new
                    {
                        channel, item
                    },
                    preferLocal: true);
            }
            else
            {
                CoreEncryptSendMessage(channel, item);
            }
        }
    }

    // Mono Start
    internal struct StateDropCounter
    {
        private long _nextNotice;
        private int _dropped;

        public int Record(long now)
        {
            Interlocked.Increment(ref _dropped);
            var next = Volatile.Read(ref _nextNotice);
            if (now < next || Interlocked.CompareExchange(ref _nextNotice, now + 10_000, next) != next)
                return 0;

            return Interlocked.Exchange(ref _dropped, 0);
        }
    }

    private volatile bool _measureSends;

    private void OnSendMetricsChanged(bool enabled) => _measureSends = enabled;

    private static class SendMetrics
    {
        private static Histogram _bytes = Metrics.CreateHistogram("robust_net_server_message_bytes",
            "Server message bytes accepted by Lidgren, including encryption, before fragmentation and resends.",
            new HistogramConfiguration
            {
                LabelNames = new[] { "message" },
                Buckets = Histogram.ExponentialBuckets(16, 2, 13),
            });

        private static ConcurrentDictionary<string, Histogram.Child> _messages = new();

        public static void Observe(NetMessage message, int length)
        {
            _messages.GetOrAdd(message.GetType().Name, static name => _bytes.WithLabels(name)).Observe(length);
        }
    }
    // Mono End

    private static void CoreEncryptSendMessage(NetChannel channel, EncryptChannelItem item)
    {
        channel.Encryption?.Encrypt(item.Message);

        var length = item.Owner._measureSends ? item.Message.LengthBytes : -1; // Mono
        var result = channel.Connection.Peer.SendMessage(item.Message, channel.Connection, item.Method, item.SequenceChannel);
        // Mono Start
        if (item.RobustMessage is MsgState sentState)
            sentState.Accepted = result is NetSendResult.Sent or NetSendResult.Queued;

        if (result == NetSendResult.Dropped && item.Method == NetDeliveryMethod.Unreliable && item.RobustMessage is MsgState state)
        {
            var count = channel.StateDrops.Record(Environment.TickCount64);
            if (count == 0)
                return;

            channel.Connection.GetSendQueueInfo(item.Method, item.SequenceChannel, out var window, out var free);
            item.Owner._logger.Warning($"Lidgren MsgState drops on one connection: {count}. Last state: {state.MsgSize}B, MTU: {channel.CurrentMtu}B, free slots: {free}/{window}.");
            return;
        }
        // Mono End
        if (result is not (NetSendResult.Sent or NetSendResult.Queued))
        {
            // Logging stack trace here won't be useful as it'll likely be thread pooled on production scenarios.
            item.Owner._logger.Warning(
                $"Failed to send message {item.RobustMessage} to {channel} via Lidgren: {result}");
        }
        // Mono Start
        else if (length >= 0)
        {
            SendMetrics.Observe(item.RobustMessage, length);
        }
        // Mono End
    }

    private struct EncryptChannelItem
    {
        public required NetOutgoingMessage Message;
        public required NetDeliveryMethod Method;
        public required int SequenceChannel;
        public required NetMessage RobustMessage;
        public required NetManager Owner;
    }
}
