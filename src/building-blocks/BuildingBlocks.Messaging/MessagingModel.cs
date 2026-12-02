using BuildingBlocks.Messaging.Inbox;
using BuildingBlocks.Messaging.Outbox;
using Microsoft.EntityFrameworkCore;

namespace BuildingBlocks.Messaging;

/// <summary>Mapeia as tabelas de mensageria no schema do serviço. Chame no OnModelCreating do DbContext.</summary>
public static class MessagingModel
{
    /// <summary>Tabela outbox_messages, para o serviço que publica eventos.</summary>
    public static ModelBuilder ApplyOutbox(this ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<OutboxMessage>(builder =>
        {
            builder.ToTable("outbox_messages");
            builder.HasKey(message => message.Id);
            builder.Property(message => message.Id).ValueGeneratedNever();
            builder.Property(message => message.Type).HasMaxLength(OutboxMessage.MaxTypeLength);
            builder.Property(message => message.Topic).HasMaxLength(OutboxMessage.MaxTypeLength);
            builder.Property(message => message.Payload).HasColumnType("jsonb");
            builder.Property(message => message.LastError).HasMaxLength(OutboxMessage.MaxErrorLength);

            // Índice parcial: o dispatcher só procura as pendentes, que são poucas perto do histórico.
            builder.HasIndex(message => message.OccurredAt).HasFilter("processed_at IS NULL");
        });

        return modelBuilder;
    }

    /// <summary>Tabela inbox_messages, para o serviço que consome eventos.</summary>
    public static ModelBuilder ApplyInbox(this ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<InboxMessage>(builder =>
        {
            builder.ToTable("inbox_messages");
            builder.HasKey(message => new { message.MessageId, message.Consumer });
            builder.Property(message => message.Consumer).HasMaxLength(InboxMessage.MaxConsumerLength);
        });

        return modelBuilder;
    }
}
