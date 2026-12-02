namespace BuildingBlocks.Application;

/// <summary>
/// A infraestrutura lança esta exceção quando a concorrência otimista detecta que o registro mudou entre a leitura
/// e a gravação (ex.: duas alterações de estoque da mesma oferta ao mesmo tempo). O handler converte em conflito.
/// </summary>
public sealed class ConcurrencyConflictException : Exception
{
    public ConcurrencyConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
