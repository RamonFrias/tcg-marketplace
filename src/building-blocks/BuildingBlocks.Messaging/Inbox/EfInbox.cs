using BuildingBlocks.Application;
using Microsoft.EntityFrameworkCore;

namespace BuildingBlocks.Messaging.Inbox;

/// <summary>
/// Inbox no DbContext do serviço. A marca entra no mesmo SaveChanges do efeito; duas entregas simultâneas da mesma
/// mensagem esbarram na chave primária, e o handler trata a <see cref="DuplicateKeyException"/> como já processada.
/// </summary>
internal sealed class EfInbox<TContext>(TContext db, TimeProvider clock) : IInbox
    where TContext : DbContext
{
    public Task<bool> HasProcessedAsync(Guid messageId, string consumer, CancellationToken cancellationToken) =>
        db.Set<InboxMessage>().AnyAsync(m => m.MessageId == messageId && m.Consumer == consumer, cancellationToken);

    public void MarkProcessed(Guid messageId, string consumer) =>
        db.Set<InboxMessage>().Add(new InboxMessage(messageId, consumer, clock.GetUtcNow()));
}
