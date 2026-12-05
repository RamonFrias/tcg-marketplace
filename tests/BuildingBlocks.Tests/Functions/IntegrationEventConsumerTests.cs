using Azure.Messaging.ServiceBus;
using BuildingBlocks.Contracts;
using BuildingBlocks.Contracts.Store;
using BuildingBlocks.Functions;
using BuildingBlocks.SharedKernel;
using BuildingBlocks.Tests.Messaging;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace BuildingBlocks.Tests.Functions;

public class IntegrationEventConsumerTests
{
    private readonly ServiceBusMessageActions _actions = Substitute.For<ServiceBusMessageActions>();

    private static ServiceBusReceivedMessage Message(string body) =>
        ServiceBusModelFactory.ServiceBusReceivedMessage(body: BinaryData.FromString(body), messageId: "msg-1");

    private Task Consume(ServiceBusReceivedMessage message, Func<ShopRegistered, CancellationToken, Task<Result>> handle) =>
        IntegrationEventConsumer.HandleAsync(message, _actions, NullLogger.Instance, handle, TestContext.Current.CancellationToken);

    [Fact]
    public async Task HandleAsync_Sucesso_CompletaAMensagemComOEventoLido()
    {
        var integrationEvent = OutboxMessageTests.NewEvent();
        var message = Message(IntegrationEventJson.Serialize(integrationEvent));
        ShopRegistered? received = null;

        await Consume(message, (shopRegistered, _) =>
        {
            received = shopRegistered;
            return Task.FromResult(Result.Success());
        });

        Assert.Equal(integrationEvent, received);
        await _actions.Received(1).CompleteMessageAsync(message, Arg.Any<CancellationToken>());
        await _actions.DidNotReceive().DeadLetterMessageAsync(
            Arg.Any<ServiceBusReceivedMessage>(), Arg.Any<Dictionary<string, object>>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("não é json")]
    [InlineData("{}")]
    public async Task HandleAsync_CorpoInvalido_MandaParaADeadLetterSemChamarOHandler(string body)
    {
        var message = Message(body);
        var called = false;

        await Consume(message, (_, _) =>
        {
            called = true;
            return Task.FromResult(Result.Success());
        });

        Assert.False(called);
        await _actions.Received(1).DeadLetterMessageAsync(
            message, Arg.Any<Dictionary<string, object>>(), "InvalidPayload", Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _actions.DidNotReceive().CompleteMessageAsync(Arg.Any<ServiceBusReceivedMessage>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_RegraRecusa_MandaParaADeadLetterComOCodigoDoErro()
    {
        var message = Message(IntegrationEventJson.Serialize(OutboxMessageTests.NewEvent()));
        var error = Error.Validation("Shop.InvalidSlug", "Slug inválido.");

        await Consume(message, (_, _) => Task.FromResult(Result.Failure(error)));

        await _actions.Received(1).DeadLetterMessageAsync(
            message, Arg.Any<Dictionary<string, object>>(), "Shop.InvalidSlug", "Slug inválido.", Arg.Any<CancellationToken>());
        await _actions.DidNotReceive().CompleteMessageAsync(Arg.Any<ServiceBusReceivedMessage>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_HandlerLancaExcecao_PropagaSemLiquidarAMensagem()
    {
        var message = Message(IntegrationEventJson.Serialize(OutboxMessageTests.NewEvent()));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Consume(message, (_, _) => throw new InvalidOperationException("banco fora")));

        await _actions.DidNotReceive().CompleteMessageAsync(Arg.Any<ServiceBusReceivedMessage>(), Arg.Any<CancellationToken>());
        await _actions.DidNotReceive().DeadLetterMessageAsync(
            Arg.Any<ServiceBusReceivedMessage>(), Arg.Any<Dictionary<string, object>>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }
}
