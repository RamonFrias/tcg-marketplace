using Microsoft.DurableTask;
using Microsoft.DurableTask.Client;
using NSubstitute;
using Ordering.Functions.Messaging;
using Ordering.Functions.Sagas.Checkout;

namespace Ordering.Tests;

/// <summary>Início da saga e repasse das respostas: sem duplicar instância nem falar com saga já terminada.</summary>
public class SagaStarterTests
{
    private readonly DurableTaskClient _client = Substitute.For<DurableTaskClient>("teste");
    private readonly Guid _order = Guid.CreateVersion7();

    private string Instance => CheckoutSaga.InstanceId(_order);

    private void Existing(OrchestrationRuntimeStatus? status) =>
        _client.GetInstanceAsync(Instance, Arg.Any<CancellationToken>())
            .Returns(status is null ? null : new OrchestrationMetadata(CheckoutSaga.Name, Instance) { RuntimeStatus = status.Value });

    [Fact]
    public async Task Start_SemInstancia_CriaComDeduplicacaoEmTodosOsEstados()
    {
        Existing(null);

        await SagaStarter.StartAsync(_client, new CheckoutSagaInput(_order, "tok_ok"), TestContext.Current.CancellationToken);

        await _client.Received(1).ScheduleNewOrchestrationInstanceAsync(
            Arg.Is<TaskName>(name => name.Name == CheckoutSaga.Name),
            Arg.Is<object?>(input => ((CheckoutSagaInput)input!).CardToken == "tok_ok"),
            Arg.Is<StartOrchestrationOptions?>(options => options!.InstanceId == Instance && options.DedupeStatuses!.Count > 0),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Start_InstanciaJaExiste_NaoCriaOutra()
    {
        Existing(OrchestrationRuntimeStatus.Completed);

        await SagaStarter.StartAsync(_client, new CheckoutSagaInput(_order, null), TestContext.Current.CancellationToken);

        await _client.DidNotReceiveWithAnyArgs().ScheduleNewOrchestrationInstanceAsync(default, default, default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Raise_SagaEmAndamento_Repassa()
    {
        Existing(OrchestrationRuntimeStatus.Running);
        var reply = new StockReply(true, DateTimeOffset.UnixEpoch, null, null);

        var result = await SagaStarter.RaiseAsync(_client, _order, CheckoutSaga.StockEvent, reply, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        await _client.Received(1).RaiseEventAsync(Instance, CheckoutSaga.StockEvent, reply, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(OrchestrationRuntimeStatus.Completed)]
    [InlineData(OrchestrationRuntimeStatus.Failed)]
    [InlineData(null)]
    public async Task Raise_SagaTerminadaOuInexistente_DescartaSemFalhar(OrchestrationRuntimeStatus? status)
    {
        Existing(status);

        var result = await SagaStarter.RaiseAsync(_client, _order, CheckoutSaga.PaymentEvent, new object(), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        await _client.DidNotReceiveWithAnyArgs().RaiseEventAsync(default!, default!, default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Raise_SemPedido_Falha() =>
        Assert.True((await SagaStarter.RaiseAsync(_client, Guid.Empty, CheckoutSaga.StockEvent, new object(), TestContext.Current.CancellationToken)).IsFailure);
}
