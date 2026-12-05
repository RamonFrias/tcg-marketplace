using BuildingBlocks.Application;
using BuildingBlocks.SharedKernel;
using Inventory.Application.Abstractions;
using Inventory.Domain.References;

namespace Inventory.Application.UseCases.References;

/// <summary>Efeito do evento ShopRegistered do Store: o Inventory passa a conhecer a loja.</summary>
public sealed record RegisterKnownShopCommand(
    Guid MessageId,
    Guid ShopId,
    string Slug,
    string Name,
    string City,
    string State,
    Guid? OwnerId = null) : ICommand;

/// <summary>Efeito do evento CardRegistered do Catalog: o Inventory passa a conhecer o card.</summary>
public sealed record RegisterKnownCardCommand(
    Guid MessageId,
    Guid CardId,
    string Game,
    string SetCode,
    string SetName,
    string CollectorNumber,
    string Name) : ICommand;

/// <summary>
/// Consumidor idempotente: mensagem já marcada no Inbox é ignorada; a marca e a referência vão no mesmo SaveChanges.
/// Se duas entregas da mesma mensagem correrem juntas, a segunda esbarra na chave do Inbox e a exceção sobe:
/// o Service Bus entrega de novo e, aí, ela é reconhecida como já processada.
/// </summary>
public sealed class RegisterKnownShopHandler(
    IReferenceRepository references,
    IInbox inbox,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<RegisterKnownShopCommand>
{
    public const string Consumer = "inventory.shop-registered";

    public async Task<Result> Handle(RegisterKnownShopCommand command, CancellationToken cancellationToken)
    {
        if (await inbox.HasProcessedAsync(command.MessageId, Consumer, cancellationToken))
        {
            return Result.Success();
        }

        // Valida pelos critérios da criação mesmo quando a loja já é conhecida, antes de sobrescrever a cópia local.
        var now = clock.GetUtcNow();
        var valid = KnownShop.Create(command.ShopId, command.Slug, command.Name, command.City, command.State, now, command.OwnerId);
        if (valid.IsFailure)
        {
            return Result.Failure(valid.Error);
        }

        var existing = await references.FindShopAsync(command.ShopId, cancellationToken);
        if (existing is null)
        {
            references.AddShop(valid.Value);
        }
        else
        {
            // Última entrega vence: a ordem entre eventos não é garantida. Basta enquanto só existe o "registrado";
            // quando o Store publicar alteração de loja, comparar OccurredAt antes de sobrescrever (ADR 0010).
            existing.Update(command.Slug, command.Name, command.City, command.State, now, command.OwnerId);
        }

        inbox.MarkProcessed(command.MessageId, Consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>Consumidor idempotente do CardRegistered, com as mesmas regras do <see cref="RegisterKnownShopHandler"/>.</summary>
public sealed class RegisterKnownCardHandler(
    IReferenceRepository references,
    IInbox inbox,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<RegisterKnownCardCommand>
{
    public const string Consumer = "inventory.card-registered";

    public async Task<Result> Handle(RegisterKnownCardCommand command, CancellationToken cancellationToken)
    {
        if (await inbox.HasProcessedAsync(command.MessageId, Consumer, cancellationToken))
        {
            return Result.Success();
        }

        var now = clock.GetUtcNow();
        var valid = KnownCard.Create(
            command.CardId,
            command.Game,
            command.SetCode,
            command.SetName,
            command.CollectorNumber,
            command.Name,
            now);
        if (valid.IsFailure)
        {
            return Result.Failure(valid.Error);
        }

        var existing = await references.FindCardAsync(command.CardId, cancellationToken);
        if (existing is null)
        {
            references.AddCard(valid.Value);
        }
        else
        {
            // Última entrega vence, como no RegisterKnownShopHandler.
            existing.Update(command.Game, command.SetCode, command.SetName, command.CollectorNumber, command.Name, now);
        }

        inbox.MarkProcessed(command.MessageId, Consumer);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
