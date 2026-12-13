# 0014. Serviço Cart e o início do checkout

- **Status:** Aceito
- **Data:** 2026-12-05
- **Serviços afetados:** Cart (novo), Inventory (consumido), Ordering (próximo)

## Contexto

Na Fase 2 o cliente monta um carrinho com ofertas de várias lojas e fecha um pedido dividido por loja. O carrinho
precisa de preço e estoque atuais de cada oferta, que são do Inventory. Pela regra do projeto, um serviço não chama
outro: a integração é por eventos (ADR 0004). O checkout atravessa vários serviços (estoque, pagamento, pedido) e
precisa de compensação, o que pede uma saga (próximo ADR).

## Decisão

- **Um carrinho por cliente**, cujo id é o id do usuário no Identity. Qualquer papel logado pode comprar, inclusive
  lojista e admin. Todas as rotas exigem token, e o carrinho é sempre o do token: não existe id de carrinho na URL.

  | Rota | O que faz |
  |---|---|
  | `GET /api/cart` | itens com preço e estoque atuais, subtotal e frete por loja, total |
  | `PUT /api/cart/items/{listingId}` | `{ quantity }`: põe ou troca a quantidade (1 a 99) |
  | `DELETE /api/cart/items/{listingId}` | tira do carrinho |
  | `POST /api/cart/checkout` | `{ paymentMethod: "card" \| "pix", cardToken? }`: responde **202** com o id do pedido |

- **Cópia local das ofertas.** O Cart assina o `ListingUpdated` (subscription `cart`) e guarda o estado inteiro de
  cada oferta (`CartListing`). A `Revision` faz o papel do Inbox, como no Search (ADR 0011): evento velho ou repetido
  não volta o estado. O carrinho guarda só a oferta e a quantidade; **o preço sempre vem da cópia**, então o cliente
  vê o preço atual e não o do momento em que adicionou.
  - Oferta que o Cart ainda não conhece responde 404 com a dica de tentar de novo, porque a cópia é eventual.
  - Quantidade acima do estoque copiado responde 409. A garantia real vem na reserva do Inventory.
  - Oferta que sumiu ou ficou sem estoque continua no carrinho, marcada `available: false`, e bloqueia o checkout até o
    cliente ajustar.
- **Frete por loja**: cada loja do carrinho vira um subpedido com frete próprio. Até o serviço Shipping existir, o
  frete é **fixo em R$ 15,00 por loja** (`ShippingFees.Default`). O checkout já recebe o frete por função, para a
  tabela do Shipping entrar sem mudar o agregado.
- **Checkout = evento `CheckoutRequested` pelo Outbox**, no mesmo `SaveChanges` que trava o carrinho.
  - O evento leva o id do checkout (que será o id do pedido), o cliente e o e-mail (do token), a forma de pagamento,
    os itens com o preço que o carrinho mostrou, o frete por loja e o total.
  - O Ordering cria o pedido e roda a saga. O Inventory confere preço e estoque na reserva: se o lojista mudou o preço
    no meio, a reserva é recusada e o cliente refaz o checkout com o preço novo.
  - O 202 aponta para `GET /api/ordering/orders/{id}`, que passa a responder quando o Ordering consumir o evento.
- **Trava do carrinho**: com checkout em andamento o carrinho não muda (409) e um segundo checkout também dá 409.
  - **Idempotency-Key**: o checkout aceita o header `Idempotency-Key`. Repetir o POST com a mesma chave enquanto o
    checkout está em andamento devolve **o mesmo checkout** (202, mesmo id), sem publicar de novo. Assim o cliente pode
    repetir com segurança depois de um timeout de rede. Chave diferente, ou sem chave, continua dando 409.
    A chave identifica o pedido: o corpo da repetição não é comparado, e a chave só vale enquanto a trava está viva.
  - Duas requisições do mesmo cliente ao mesmo tempo colidem na revisão do carrinho (concorrência otimista): a
    segunda recebe 409 `Cart.ConcurrentChange` e repete.
  - O pedido confirmado esvazia o carrinho; o cancelado só destrava. Os dois consumidores entram com o Ordering.
  - Se nada responder em **30 min**, a trava vence sozinha, para um pedido perdido não prender o carrinho para sempre.
- **Pagamento simulado** (o Payment entra num PR próprio): `card` exige um `cardToken`, um token falso e **nunca o
  número do cartão**; `pix` não leva token.
- Limites: até 50 ofertas diferentes no carrinho e 99 unidades por oferta. Só reais (BRL).

## Fluxo do checkout (contratos)

```
Cart ──CheckoutRequested──▶ Ordering (cria o pedido e inicia a saga)
Ordering ──StockReservationRequested──▶ Inventory ──StockReserved | StockReservationRejected──▶ Ordering
Ordering ──PaymentRequested──▶ Payment ──PaymentApproved | PaymentFailed──▶ Ordering
Ordering ──OrderConfirmed | OrderCancelled──▶ Inventory (efetiva ou devolve), Cart (esvazia ou destrava),
                                               Shipping (cria envios), Notification (avisa o cliente)
```

Cada contrato nasce no PR do primeiro serviço que o usa (o Payment, por exemplo, traz o `PaymentRequested` que o Ordering vai publicar).

## Alternativas consideradas

| Alternativa | Por que não |
|---|---|
| Cart chamar o Inventory por HTTP para preço e estoque | Acoplamento síncrono entre serviços, que o projeto evita; o carrinho cairia junto com o Inventory |
| Guardar o preço no item ao adicionar | O cliente veria preço velho; a reserva recusaria do mesmo jeito, só que mais tarde |
| Checkout síncrono (Cart → Ordering por HTTP) | O Cart esperaria a saga inteira; o evento pelo Outbox não se perde se o Ordering estiver fora |
| Esvaziar o carrinho já no checkout | Cliente perderia o carrinho se faltasse estoque ou o pagamento falhasse |
| Carrinho anônimo (antes do login) | Fica para o front-end: guardar localmente e enviar depois do login |

## Consequências

- **Mais fácil:** o carrinho funciona com o Inventory fora do ar; o checkout não se perde (Outbox); a tabela de frete
  do Shipping entra sem mudar o agregado.
- **Mais difícil:** preço e estoque do carrinho podem estar alguns segundos atrasados; oferta recém-criada pode dar 404
  por um instante; o pedido só aparece no Ordering depois do evento.
- **A fazer:** destravar ou esvaziar o carrinho pelos eventos do Ordering; frete pela tabela do Shipping; nome do card
  e da loja no carrinho (hoje só os ids; o front-end busca no Catalog e no Store).
