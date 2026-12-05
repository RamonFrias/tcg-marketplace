using BuildingBlocks.Contracts;

namespace BuildingBlocks.Application;

/// <summary>
/// Publica um evento de integração pelo Outbox: a mensagem é gravada junto com o agregado, no mesmo
/// <see cref="IUnitOfWork.SaveChangesAsync"/>, e um dispatcher a envia ao Service Bus depois.
/// Se o caso de uso não salvar, nada é publicado.
/// </summary>
public interface IIntegrationEventPublisher
{
    void Publish(IIntegrationEvent integrationEvent);
}

/// <summary>
/// Registro das mensagens já tratadas por um consumidor (Inbox). O consumidor confere antes de aplicar o efeito
/// e marca a mensagem na mesma transação do efeito, então uma entrega repetida não repete o efeito.
/// </summary>
public interface IInbox
{
    Task<bool> HasProcessedAsync(Guid messageId, string consumer, CancellationToken cancellationToken);

    void MarkProcessed(Guid messageId, string consumer);
}
