# Decisões de arquitetura (ADRs)

Formato e regras em [0000](0000-registro-de-decisoes.md). Para registrar uma decisão nova, use a skill `adr`.

As decisões de produto e de stack (as 37 do brainstorm) estão em [decisoes.md](decisoes.md); os ADRs abaixo explicam o porquê das decisões de arquitetura.

| # | Título | Status | Data |
|---|---|---|---|
| [0000](0000-registro-de-decisoes.md) | Registro de decisões de arquitetura | Aceito | 2026-11-26 |
| [0001](0001-microsservicos-com-azure-functions.md) | Microsserviços com Azure Functions em C# | Aceito | 2026-11-26 |
| [0002](0002-aspire-para-o-ambiente-local.md) | Aspire 17 para orquestrar o ambiente local | Aceito | 2026-11-26 |
| [0003](0003-postgres-com-um-banco-por-servico.md) | Postgres com um banco por serviço, via EF Core | Aceito | 2026-11-26 |
| [0004](0004-mensageria-com-service-bus-e-outbox.md) | Mensageria com Service Bus, Outbox e consumidores idempotentes | Aceito | 2026-11-26 |
| [0005](0005-clean-architecture-ddd-e-tdd.md) | Clean Architecture, DDD e TDD em cada serviço | Aceito | 2026-11-26 |
| [0006](0006-fluxo-git-e-ci.md) | Fluxo trunk-based com PR revisado e CI no GitHub Actions | Aceito | 2026-11-26 |
| [0007](0007-servico-catalog.md) | Serviço Catalog: o card canônico | Aceito | 2026-11-26 |
| [0008](0008-fase-1-sem-autenticacao.md) | Fase 1 sem autenticação | Substituído pelo 0013 | 2026-11-26 |
| [0009](0009-servico-store.md) | Serviço Store: as lojas do marketplace | Aceito | 2026-11-30 |
| [0010](0010-servico-inventory-e-primeiros-eventos.md) | Serviço Inventory e os primeiros eventos entre serviços | Aceito | 2026-12-02 |
| [0011](0011-servico-search-com-opensearch.md) | Serviço Search com OpenSearch | Aceito | 2026-12-05 |
| [0012](0012-importacao-de-cards.md) | Importação de cards de fontes externas | Aceito | 2026-12-05 |
| [0013](0013-identity-jwt-e-papeis.md) | Serviço Identity: JWT próprio, papéis e dono do recurso | Aceito | 2026-12-05 |
| [0014](0014-servico-cart-e-checkout.md) | Serviço Cart e o início do checkout | Aceito | 2026-12-05 |
| [0015](0015-servico-payment-simulado.md) | Serviço Payment com gateway simulado | Aceito | 2026-12-13 |
| [0016](0016-saga-do-checkout.md) | Saga do checkout: reserva de estoque, pagamento e confirmação do pedido | Aceito | 2026-12-13 |
| [0017](0017-servico-shipping-frete-fixo.md) | Serviço Shipping: frete fixo por loja e um envio por loja | Aceito | 2026-12-13 |
| [0018](0018-servico-notification-log.md) | Serviço Notification: avisos em tabela e no log | Aceito | 2026-12-13 |
