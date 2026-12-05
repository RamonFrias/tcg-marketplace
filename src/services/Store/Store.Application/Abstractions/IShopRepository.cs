using Store.Domain.Shops;

namespace Store.Application.Abstractions;

/// <summary>Escrita de lojas (agregado). A leitura para a API fica em <see cref="IShopReadService"/>.</summary>
public interface IShopRepository
{
    Task<bool> SlugExistsAsync(string slug, CancellationToken cancellationToken);

    void Add(Shop shop);
}
