using BuildingBlocks.Messaging.Outbox;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BuildingBlocks.Tests.Messaging;

public class OutboxBatchTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    private readonly IOutboxTransport _transport = Substitute.For<IOutboxTransport>();

    [Fact]
    public async Task PublishAsync_TodasEnviadas_MarcaCadaUmaComoProcessada()
    {
        OutboxMessage[] messages = [OutboxMessage.From(OutboxMessageTests.NewEvent()), OutboxMessage.From(OutboxMessageTests.NewEvent())];

        var published = await OutboxBatch.PublishAsync(messages, _transport, Now, TestContext.Current.CancellationToken);

        Assert.Equal(2, published);
        Assert.All(messages, message => Assert.Equal(Now, message.ProcessedAt));
        await _transport.Received(2).SendAsync(Arg.Any<OutboxMessage>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PublishAsync_UmaFalha_MarcaAFalhaEContinuaComAsOutras()
    {
        var failing = OutboxMessage.From(OutboxMessageTests.NewEvent());
        var ok = OutboxMessage.From(OutboxMessageTests.NewEvent());
        _transport.SendAsync(failing, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("Service Bus fora"));

        var published = await OutboxBatch.PublishAsync([failing, ok], _transport, Now, TestContext.Current.CancellationToken);

        Assert.Equal(1, published);
        Assert.Null(failing.ProcessedAt);
        Assert.Equal(1, failing.Attempts);
        Assert.Equal("Service Bus fora", failing.LastError);
        Assert.Equal(Now.AddSeconds(2), failing.NextAttemptAt);
        Assert.Equal(Now, ok.ProcessedAt);
    }

    [Fact]
    public async Task PublishAsync_Cancelado_PropagaSemMarcarComoFalha()
    {
        var message = OutboxMessage.From(OutboxMessageTests.NewEvent());
        _transport.SendAsync(message, Arg.Any<CancellationToken>()).ThrowsAsync(new OperationCanceledException());

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            OutboxBatch.PublishAsync([message], _transport, Now, TestContext.Current.CancellationToken));

        Assert.Equal(0, message.Attempts);
    }
}
