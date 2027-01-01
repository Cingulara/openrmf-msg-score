using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Moq;
using NATS.Client.Core;
using NLog;
using openrmf_msg_score;
using Xunit;

namespace tests.Classes
{
    public class NatsMessageTests
    {
        [Fact]
        public async Task ProcessMessages_ContinuesAfterHandlerFailureAndPreservesOrder()
        {
            var messages = Channel.CreateUnbounded<NatsMsg<byte[]>>();
            var subscription = new Mock<INatsSub<byte[]>>();
            subscription.SetupGet(s => s.Msgs).Returns(messages.Reader);
            using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var handled = new List<string>();
            var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var processing = Program.ProcessMessages(subscription.Object, message =>
            {
                var data = Encoding.UTF8.GetString(message.Data);
                handled.Add(data);
                if (data == "first")
                    throw new InvalidOperationException("test failure");
                finished.SetResult();
                return Task.CompletedTask;
            }, shutdown, LogManager.GetCurrentClassLogger());

            await messages.Writer.WriteAsync(Message("first"), TestContext.Current.CancellationToken);
            await messages.Writer.WriteAsync(Message("second"), TestContext.Current.CancellationToken);
            await finished.Task.WaitAsync(shutdown.Token);
            shutdown.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => processing);
            Assert.Equal(new[] { "first", "second" }, handled);
        }

        [Fact]
        public async Task ProcessMessages_StopsOtherSubscriptionsWhenChannelEnds()
        {
            var messages = Channel.CreateUnbounded<NatsMsg<byte[]>>();
            var subscription = new Mock<INatsSub<byte[]>>();
            subscription.SetupGet(s => s.Msgs).Returns(messages.Reader);
            using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            messages.Writer.Complete();

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                Program.ProcessMessages(subscription.Object, _ => Task.CompletedTask, shutdown, LogManager.GetCurrentClassLogger()));
            Assert.True(shutdown.IsCancellationRequested);
        }

        private static NatsMsg<byte[]> Message(string value) =>
            new NatsMsg<byte[]>("test", null, value.Length, null, Encoding.UTF8.GetBytes(value), null, default);
    }
}
