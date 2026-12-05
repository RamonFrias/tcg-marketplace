namespace BuildingBlocks.Application;

/// <summary>
/// Quem pede a operação, já autenticado pela borda (id do usuário e se é admin). Vai nos commands que dependem de
/// dono do recurso; a borda preenche a partir do token, e o corpo da requisição nunca define (JsonIgnore no command).
/// </summary>
public sealed record Actor(Guid UserId, bool IsAdmin)
{
    /// <summary>Pode mexer num recurso deste dono? Admin pode tudo; recurso sem dono, só admin.</summary>
    public bool CanManage(Guid? ownerId) => IsAdmin || (ownerId is { } owner && owner != Guid.Empty && owner == UserId);
}
