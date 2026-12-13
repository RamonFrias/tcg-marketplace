# 0017. Serviço Shipping: frete fixo por loja e um envio por loja

- **Status:** Aceito
- **Data:** 2026-12-13
- **Serviços afetados:** Shipping (novo), Cart, Store (origem do `ShopRegistered`), Notification (próximo)

## Contexto

O carrinho cobra frete por loja desde o ADR 0014, com um valor padrão de R$ 15,00 enquanto o Shipping não existia. A
decisão do projeto é **tabela fixa por loja**: um valor por subpedido, qualquer que seja o tamanho. Depois de
confirmado, cada loja despacha a sua parte do pedido, e o cliente precisa saber quando ela saiu.

## Decisão

- **Frete fixo por loja (`ShopShipping`).**
  - A loja chega pelo `ShopRegistered` do Store, com o dono, e começa com o frete padrão de R$ 15,00.
  - O lojista (ou um admin) muda o valor em `PUT /api/shipping/shops/{id}/rate`. O valor vai de R$ 0,00 (grátis) a
    R$ 500,00, em reais, com até dois decimais.
  - Cada mudança aumenta a `Revision` e publica `ShippingRateChanged`.
- **O Cart guarda uma cópia do frete (`CartShopRate`).** A cópia é mantida pelo `ShippingRateChanged` e protegida pela
  revisão, como a cópia das ofertas: evento velho ou repetido não muda nada. O carrinho e o checkout usam a cópia;
  loja sem cópia usa o padrão. O valor fechado no checkout vai no pedido, então mudar o frete depois não muda pedido
  já feito.
- **Um envio por loja do pedido (`Shipment`).**
  - O `OrderConfirmed` cria um envio por subpedido, com o frete pago e o número de unidades.
  - É idempotente pelo Inbox e pelo índice único (pedido, loja).
  - O lojista despacha com o código de rastreio (`POST /api/shipping/shipments/{id}/ship`), uma única vez. Isso publica
    `ShipmentShipped`, que o Notification vai usar para avisar o cliente. Até o Notification existir, o tópico não tem
    subscription e o evento é descartado pelo Service Bus.
  - Envio de outra loja responde 404, como se não existisse.
- **Quem vê:**
  - os envios de um pedido, só o cliente dele ou um admin;
  - os envios de uma loja, só o dono ou um admin;
  - o frete de uma loja é leitura aberta, como o catálogo.

## Alternativas consideradas

- **Cart consulta o Shipping por HTTP a cada carrinho.** Seria sempre o valor atual, mas acoplaria o carrinho à
  disponibilidade do Shipping. A cópia por evento segue o mesmo padrão das ofertas (ADR 0014).
- **Frete por peso, por CEP ou por transportadora.** É mais realista, mas exige endereço, que nenhum serviço tem ainda,
  e uma integração externa. Fica para depois.
- **Envio criado já no checkout.** O pedido ainda pode ser cancelado; criar só no `OrderConfirmed` evita envio de
  pedido que não existe.

## Consequências

- **Mais fácil:**
  - o lojista controla o frete sem mexer no Cart;
  - o carrinho continua funcionando com o Shipping fora do ar, com a última cópia ou o padrão.
- **Mais difícil:** a cópia é eventual. Por alguns segundos depois da mudança, o carrinho pode mostrar o frete antigo.
  O checkout fecha com a cópia vigente naquele instante, que pode ser diferente da que o cliente viu no carrinho.
- **A fazer:**
  - endereço de entrega e frete por CEP;
  - status de entregue (hoje termina em despachado);
  - cancelamento de envio quando o pedido puder ser cancelado depois de confirmado (ADR 0016).
