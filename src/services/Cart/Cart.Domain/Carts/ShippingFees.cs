using BuildingBlocks.SharedKernel;

namespace Cart.Domain.Carts;

/// <summary>
/// Frete por loja (um subpedido por loja). Enquanto o carrinho não conhece a tabela de frete da loja, vale o padrão
/// (ADR 0014). A tabela de cada loja chega com o serviço Shipping.
/// </summary>
public static class ShippingFees
{
    public static readonly Money Default = Money.Brl(15m);
}
