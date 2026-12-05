using BuildingBlocks.Application;
using BuildingBlocks.Contracts;
using Microsoft.EntityFrameworkCore;

namespace BuildingBlocks.Messaging.Outbox;

/// <summary>Põe o evento no Outbox do DbContext do serviço; ele só vai ao banco no SaveChanges do caso de uso.</summary>
internal sealed class EfOutboxPublisher<TContext>(TContext db) : IIntegrationEventPublisher
    where TContext : DbContext
{
    public void Publish(IIntegrationEvent integrationEvent) =>
        db.Set<OutboxMessage>().Add(OutboxMessage.From(integrationEvent));
}
