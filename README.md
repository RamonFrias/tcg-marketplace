# tcg-marketplace

Marketplace de cards colecionáveis (Magic, Pokémon, Yu-Gi-Oh!, One Piece, Lorcana): o cliente busca um card, vê as lojas que vendem e as ofertas de cada uma (condição, idioma, foil, preço), monta o carrinho com várias lojas e fecha um pedido dividido por loja.

Projeto de estudo de **microsserviços com Azure Functions**, mensageria e padrões de mercado (DDD, Clean Architecture, TDD, SOLID), rodando local e preparado para o Azure.

## Stack

| Área | Escolha |
|---|---|
| Serviços | C# / .NET 10, Azure Functions (isolated worker) |
| Ambiente local | Aspire 17 (dashboard com logs, métricas e traces) |
| Dados | Postgres, um banco por serviço, EF Core |
| Mensageria | Azure Service Bus (Emulator), Outbox, consumidores idempotentes |
| Busca | OpenSearch |
| Entrada da API | Gateway YARP (`/api/<servico>/...`) |
| Processos longos | Durable Functions (saga do checkout) |
| Testes | xUnit v3 + NSubstitute (Microsoft.Testing.Platform) |
| CI | GitHub Actions |

As decisões e o porquê de cada uma estão em [docs/adr](docs/adr/README.md).

## Fase atual

**Fase 1 · Vitrine** completa: **Catalog**, **Store**, **Inventory** (com os primeiros eventos entre serviços, Outbox e Inbox, ADR 0010), **Search** (busca de cards no OpenSearch, ADR 0011) e a **importação de cards** da Scryfall e da pokemontcg.io (ADR 0012).

**Fase 2 · Compra** em andamento, um PR por serviço. Prontos: **Identity** (cadastro, login com JWT, papéis e dono da loja, ADR 0013), **Cart** (carrinho com a cópia das ofertas e o início do checkout, ADR 0014), **Payment** (gateway simulado de cartão e Pix, ADR 0015), a **reserva de estoque** no Inventory, o **Ordering** com a saga do checkout em Durable Functions (ADR 0016), o **Shipping** (frete fixo por loja e envios, ADR 0017) e o **Notification** (avisos ao cliente em tabela e log, ADR 0018).

| Serviço | Rotas (pelo gateway) |
|---|---|
| Identity | `POST /api/identity/users` (papel `customer` ou `seller`) · `POST /api/identity/tokens` (login) · `GET /api/identity/me` · `GET /api/identity/health` |
| Cart | `GET /api/cart` · `PUT /api/cart/items/{listingId}` (`{ quantity }`) · `DELETE /api/cart/items/{listingId}` · `POST /api/cart/checkout` (`{ paymentMethod, cardToken? }`, com `card` ou `pix`; 202) · `GET /api/cart/health`. Sempre o carrinho do usuário do token |
| Ordering | `GET /api/ordering/orders` (os meus) · `GET /api/ordering/orders/{id}` (só o cliente do pedido ou admin) · `GET /api/ordering/health`. O pedido nasce do `POST /api/cart/checkout`, com o mesmo id |
| Payment | `GET /api/payment/payments/by-order/{orderId}` (só o cliente do pedido ou admin) · `GET /api/payment/health`. A cobrança entra pelo evento `PaymentRequested` da saga |
| Shipping | `GET /api/shipping/shops/{shopId}/rate` · `PUT /api/shipping/shops/{shopId}/rate` (dono ou admin) · `GET /api/shipping/orders/{orderId}/shipments` (cliente do pedido ou admin) · `GET /api/shipping/shops/{shopId}/shipments?status=awaiting_shipment` (dono ou admin) · `POST /api/shipping/shipments/{id}/ship` (dono ou admin) · `GET /api/shipping/health`. Os envios nascem do `OrderConfirmed` |
| Notification | `GET /api/notification/notifications?page=&pageSize=` (os meus; admin pode passar `customerId`) · `GET /api/notification/health`. Os avisos nascem dos eventos do pedido, do estorno e do despacho |
| Catalog | `POST /api/catalog/cards` · `GET /api/catalog/cards/{id}` · `GET /api/catalog/cards?game=&set=&name=&page=&pageSize=` · `POST /api/catalog/admin/imports/{game}/{set}` (Magic pela Scryfall, Pokemon pela pokemontcg.io; 202) · `GET /api/catalog/admin/imports/{id}` · `GET /api/catalog/health` |
| Store | `POST /api/store/shops` · `GET /api/store/shops/{id}` · `GET /api/store/shops/by-slug/{slug}` · `GET /api/store/shops?state=&city=&name=&page=&pageSize=` · `GET /api/store/health` |
| Inventory | `POST /api/inventory/listings` · `GET /api/inventory/listings/{id}` · `GET /api/inventory/listings?cardId=&shopId=&condition=&language=&foil=&inStock=&page=&pageSize=` · `PUT /api/inventory/listings/{id}/price` · `PUT /api/inventory/listings/{id}/stock` · `GET /api/inventory/health`. A reserva de estoque do checkout entra pelos eventos da saga (ADR 0016), sem rota |
| Search | `GET /api/search/cards?q=&game=&set=&rarity=&condition=&language=&foil=&inStock=&minPrice=&maxPrice=&sort=&page=&pageSize=` (`sort`: relevance, price, -price, name) · `GET /api/search/health` |

Leitura é aberta. Escrita exige `Authorization: Bearer <accessToken>` ([ADR 0013](docs/adr/0013-identity-jwt-e-papeis.md)): cadastro de card e importação só admin; loja, lojista; oferta, só o lojista dono da loja (ou admin).

## Como rodar

Pré-requisitos: .NET SDK 10, Azure Functions Core Tools v4 e **Docker** em execução.

```powershell
dotnet run --project src/AppHost/TcgMarketplace.AppHost
```

O terminal mostra o link do dashboard do Aspire. O gateway responde em `/health` (Development).

Máquina com pouca memória? Suba só os serviços de que precisa (sem a opção, sobe tudo):

```powershell
dotnet run --project src/AppHost/TcgMarketplace.AppHost -- --AppHost:Services=identity,catalog,store,inventory
```

O checkout de ponta a ponta precisa de `identity,store,catalog,inventory,cart,payment,ordering` (mais `shipping` e `notification` para os envios e os avisos). O Search fica de fora, e o OpenSearch junto.

**Login como admin:** a senha de `admin@tcg.local` é gerada na primeira subida e aparece no dashboard do Aspire, em **Parameters** (`identity-admin-password`). A chave do JWT (`jwt-signing-key`) também é gerada; as duas ficam no armazenamento de segredos do Aspire na sua máquina, fora do repositório.

```powershell
Invoke-RestMethod -Method Post http://localhost:5100/api/identity/tokens -ContentType application/json -Body '{"email":"admin@tcg.local","password":"<senha>"}'
```

Só os testes, sem Docker:

```powershell
dotnet test tcg-marketplace.slnx
```

## Estrutura

```
src/
  building-blocks/   SharedKernel (Entity, AggregateRoot, Result, Money), Application (commands/queries), Contracts (eventos)
  ServiceDefaults/   OpenTelemetry, health checks, service discovery, resiliência
  AppHost/           Orquestração local (Aspire)
  Gateway/           YARP
  services/          Um microsserviço por pasta, em 4 camadas (a partir da Fase 1)
tests/               Testes unitários
docs/adr/            Decisões de arquitetura
.claude/             Hooks, skills e agents do Claude Code usados no projeto
```

## Como contribuir

Toda mudança entra por PR a partir de uma branch (`feat/...`, `fix/...`, `chore/...`); a `main` é protegida. Commits seguem Conventional Commits em português.
