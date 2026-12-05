# 0013. Serviço Identity: JWT próprio, papéis e dono do recurso

- **Status:** Aceito
- **Data:** 2026-12-05
- **Serviços afetados:** Identity (novo), Catalog, Store, Inventory, AppHost, Gateway

## Contexto

A Fase 1 rodou sem login (ADR 0008). A Fase 2 traz carrinho e pedido, que são do cliente, e qualquer pessoa podia
cadastrar card, criar loja ou mudar o preço da oferta de outra loja. É preciso saber **quem** chama cada rota de
escrita e o que essa pessoa pode fazer. A decisão de produto já estava tomada: **JWT próprio** num serviço Identity,
com os papéis cliente, lojista e admin.

## Decisão

- **Serviço Identity** com as 4 camadas, banco `identitydb` (schema `identity`) e as rotas:
  - `POST /api/identity/users`: cadastro com e-mail, nome, senha e papel. O autoatendimento só aceita `customer`
    (padrão) e `seller`. **Admin nunca se cadastra**: existe um admin de desenvolvimento semeado.
  - `POST /api/identity/tokens`: login, devolve `accessToken` e a validade.
  - `GET /api/identity/me`: o usuário do token.
- **Senha** com PBKDF2-SHA256, 600 mil iterações (recomendação atual da OWASP), sal aleatório de 16 bytes, no formato
  `pbkdf2-sha256$iteracoes$sal$hash`. As iterações ficam no hash, então dá para subir o custo depois sem invalidar
  as senhas antigas. Comparação em tempo constante.
  - E-mail inexistente e senha errada devolvem o **mesmo 401**. O login sem usuário ainda calcula um hash falso,
    para o tempo de resposta não revelar quais e-mails têm conta.
  - A regra mínima de senha é de 8 caracteres, com letras e números.
  - **Sem limite de tentativas nem bloqueio de conta nesta versão** (aceito para estudo local): o hash caro torna
    cada tentativa lenta, mas não impede força bruta contra um e-mail conhecido. Antes de qualquer ambiente público
    entra rate limit no gateway ou bloqueio progressivo.
  - E-mail normalizado (minúsculo, sem espaços) e único no banco.
- **Token JWT HS256** assinado pelo Identity, com issuer `tcg-marketplace-identity`, audience `tcg-marketplace`,
  validade de 60 min e claims `sub` (id do usuário), `email`, `name`, `role` e `jti`. **Sem refresh token**: vencido o
  token, o cliente faz login de novo.
- **Chave simétrica compartilhada.** O Identity assina e cada Function App valida com a mesma chave, sem chamar o
  Identity. A chave é um parâmetro do Aspire (`jwt-signing-key`) **gerado na primeira subida** (64 caracteres) e
  guardado no armazenamento de segredos do Aspire na máquina (`~/.aspire/secrets/<UserSecretsId>`), nunca no
  repositório. O AppHost a entrega como `Jwt__SigningKey`. A senha do admin (`identity-admin-password`) segue o mesmo
  caminho e aparece no dashboard do Aspire, nos parâmetros. O seed só cria o admin se ele não existe: trocar o
  parâmetro depois não muda a senha gravada.
- **Validação na borda de cada serviço** (`BuildingBlocks.Functions/Security`):
  - um middleware do Functions valida o `Authorization: Bearer` e preenche `HttpContext.User`. Token inválido ou
    vencido equivale a não ter token. O middleware não recusa nada sozinho;
  - cada rota de escrita chama `HttpAuth.Authorize(request, papeis)`: **401** sem token válido, **403** com papel
    errado. **Admin passa em qualquer papel.** Rotas de leitura continuam abertas (vitrine pública).
- **Quem pode o quê:**

  | Rota | Papel |
  |---|---|
  | `POST /api/catalog/cards`, importações do Catalog | admin |
  | `POST /api/store/shops` | seller |
  | `POST /api/inventory/listings`, `PUT .../price`, `PUT .../stock` | seller **dono da loja** (ou admin) |
  | `GET /api/identity/me` | qualquer usuário logado |

- **Dono do recurso.** A loja guarda o `OwnerId`, que vem **do token** e nunca do corpo da requisição. O contrato
  `ShopRegistered` ganhou `OwnerId` opcional no fim (mudança compatível: consumidor antigo ignora, evento antigo chega
  sem dono). O Inventory guarda o dono no `KnownShop` e confere antes de criar ou mudar oferta.
  - A regra fica no Application, não na borda: o command leva um `Actor` (id e se é admin), preenchido pela Function
    com o usuário do token, e o handler pergunta `actor.CanManage(dono)`. Assim a regra tem teste unitário e vale
    para qualquer borda futura.
  - Recurso sem dono (lojas criadas na Fase 1) só pode ser alterado pelo admin. O Store não republica as lojas
    antigas e ainda não há rota para atribuir dono: com dado real, isso exigiria um evento novo (`ShopOwnerAssigned`).
- **AppHost com seleção de serviços.** Com o Identity são cinco Function Apps, e a stack inteira já não cabe em
  máquina de 8 GB. `AppHost:Services=identity,catalog,store,inventory` (argumento `--AppHost:Services=...` ou variável
  `AppHost__Services`) sobe só os Function Apps listados. Sem a configuração sobe tudo.

## Alternativas consideradas

| Alternativa | Por que não |
|---|---|
| RS256 com chave pública publicada pelo Identity (JWKS) | É o caminho para produção: só o Identity tem a chave privada. Exige endpoint de chaves e rotação; para estudo local, o HS256 com chave gerada pelo Aspire basta. Fica como evolução. |
| Entra ID / Azure AD B2C / Keycloak | Tira do projeto exatamente o que se quer estudar (emissão e validação do token); Keycloak seria mais um container pesado |
| ASP.NET Core Identity | Traz UI, tabelas e conceitos (claims stores, lockout, 2FA) que o MVP não usa; o hash PBKDF2 próprio é pequeno e testado |
| Gateway validando o token | Centraliza, mas o serviço ficaria confiando em quem chama; com a validação no serviço, o Function App protege a si mesmo mesmo se chamado direto |
| Checar dono na Function (borda) | Regra de negócio fora do Application e sem teste unitário |

## Consequências

- **Mais fácil:** cada serviço sabe quem chama sem depender do Identity em tempo de execução; regra de dono testada
  no Application; os próximos serviços (Cart, Ordering) só chamam `HttpAuth.Authorize`.
- **Mais difícil:** quem tem a chave HS256 pode emitir token; trocar a chave derruba todas as sessões; sem refresh
  token o login vence a cada hora; o papel vai no token, então mudar o papel de alguém só vale no próximo login.
- **A fazer:** limite de tentativas de login, refresh token, RS256 com JWKS antes de qualquer ambiente público, troca
  de papel por um admin e atribuição de dono às lojas antigas.
