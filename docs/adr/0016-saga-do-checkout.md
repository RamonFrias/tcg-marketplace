# 0016. Saga do checkout: reserva de estoque, pagamento e confirmação do pedido

- **Status:** Aceito
- **Data:** 2026-12-13
- **Serviços afetados:** Inventory (reserva), Ordering (novo, orquestrador), Payment, Cart, Shipping, Notification

## Contexto

O ADR 0014 definiu o fluxo do checkout: o Cart publica `CheckoutRequested`, e o Ordering conduz o resto. Um pedido
atravessa três serviços com bancos próprios (Inventory, Payment, Ordering), então não há transação única. O pedido
precisa terminar em um de dois estados, **confirmado** ou **cancelado**, sem vender estoque que não existe, sem cobrar
duas vezes e sem prender estoque para sempre se algum passo sumir.

Decisões do projeto que valem aqui: reserva com tempo de vida de **20 minutos**, saga orquestrada com **Durable
Functions** e o Inventory conferindo preço e estoque na reserva.

## Decisão

### Fluxo (orquestração no Ordering)

1. `CheckoutRequested` cria o pedido (`Pending`) com subpedidos por loja e inicia a orquestração. O id da
   instância vem do pedido, então uma repetição não abre outra.
2. Publica `StockReservationRequested` e espera `StockReserved` ou `StockReservationRejected` por até **2 minutos**.
3. Publica `PaymentRequested` e espera `PaymentApproved` ou `PaymentFailed` por até **5 minutos**.
4. Aprovado: pedido `Confirmed` e `OrderConfirmed`. Qualquer recusa ou timeout: pedido `Cancelled` e `OrderCancelled`
   com o código do motivo (`Inventory.*`, `Payment.*` ou `Ordering.*`).
5. **Compensação do pagamento.** O Payment também assina `OrderCancelled`. Há dois casos:
   - a cobrança foi aprovada e mesmo assim o pedido terminou cancelado (a aprovação chegou depois do prazo, ou a
     confirmação falhou): o Payment estorna e publica `PaymentRefunded`;
   - o cancelamento chegou antes do pedido de cobrança: o Payment registra um pagamento recusado
     (`Payment.OrderCancelled`), e a cobrança atrasada não acontece.

   A reserva de estoque é compensada do mesmo jeito pelo Inventory (abaixo).

Os prazos somam 7 minutos, bem abaixo dos 20 da reserva: o pedido é confirmado antes de a reserva vencer.

Detalhes do orquestrador (`Ordering.Functions/Sagas/Checkout`):

- O id do pedido é o id do checkout do Cart, e o da instância é `checkout-{pedido}`.
- O consumidor do `CheckoutRequested` inicia a saga fora do Inbox. Se a orquestração não subiu na primeira entrega, a
  reentrega inicia a que faltou.
- As respostas de Inventory e Payment chegam por consumidores do Ordering, que as repassam à instância como eventos
  externos (`StockReply`, `PaymentReply`). Resposta para uma saga que já terminou é descartada.
- Falha técnica numa activity tenta de novo (4 vezes, com espera crescente). Esgotadas as tentativas, o pedido é
  cancelado com `Ordering.SagaFailed`.
- A instância é criada com deduplicação em todos os estados: uma segunda criação com o mesmo id falha, em vez de
  substituir a instância.
- O token do cartão não fica na tabela do pedido, mas passa por dois lugares:
  - o histórico do Durable no Azurite (entrada da saga e da activity de cobrança);
  - o Outbox do Ordering, no `PaymentRequested`.

  É um token simulado (ADR 0015). Com um gateway de verdade, seria um token de uso único e o Outbox processado teria
  limpeza.

### Reserva no Inventory (este passo)

- **Uma reserva por pedido**, com o id do pedido como chave primária.
- **Tudo ou nada.** O Inventory confere todas as ofertas antes de tirar qualquer unidade:
  - a oferta existe (senão `Inventory.ListingNotFound`);
  - o preço é o que o cliente viu no carrinho (senão `Inventory.PriceChanged`);
  - há quantidade disponível (senão `Inventory.InsufficientStock`);
  - pedido sem itens, com quantidade inválida, oferta repetida ou mais de 100 ofertas: `Inventory.InvalidReservation`.
  A recusa diz quais ofertas causaram o problema.
- **Reservar tira do disponível.** A oferta publica `ListingUpdated` com a quantidade nova, então Cart e Search mostram
  só o que sobra para os outros clientes. Devolver põe de volta (com o teto de estoque da oferta).
  - O estoque que o lojista edita é o **disponível**, sem as unidades reservadas. Exemplo: o físico é 5, há 3
    reservadas e ele grava 5. Se o pedido for cancelado, as 3 voltam e a oferta fica com 8. A regra está no domínio.
    Uma coluna própria de "reservado" resolve isso, se virar problema.
- **Fim da reserva:**
  - `OrderConfirmed` efetiva a reserva (a saída é definitiva);
  - `OrderCancelled` devolve o estoque;
  - um timer a cada minuto devolve as reservas ativas com mais de 20 minutos.
- **Corridas:**
  - Cancelamento antes da reserva (a saga desistiu por timeout e o pedido de reserva chegou depois): o Inventory
    registra a reserva como recusada (`Inventory.OrderCancelled`). O pedido atrasado recebe recusa e não tira estoque.
  - Confirmação sem reserva ativa (inexistente, recusada ou devolvida) não deveria acontecer (os prazos acima
    garantem). Se acontecer, a mensagem
    vai para a dead-letter para aparecer no dashboard, porque o estoque pode ter ido para outro cliente.
  - O timer e o cancelamento fechando a mesma reserva colidem na revisão dela (concorrência otimista). O consumidor
    devolve a mensagem para a fila; o timer tenta de novo no minuto seguinte.
  - Reserva e lojista mudando a mesma oferta ao mesmo tempo colidem na revisão da oferta; o consumidor reentrega e relê.

### Idempotência

- Todo consumidor usa o Inbox (mensagem repetida não faz nada).
- Além disso, **a resposta é do pedido, não da mensagem**. Um segundo pedido de reserva ou de cobrança do mesmo pedido
  recebe outra vez o resultado já gravado, com `EventId` novo. A recusa repetida traz o mesmo motivo, mas sem a lista das
  ofertas culpadas, que só a primeira resposta leva. Uma reserva ativa que já passou do prazo responde como devolvida.
  Por isso a saga trata cada resposta pelo estado do
  pedido: só a primeira resposta de cada passo muda o pedido; as outras são ignoradas.

## Alternativas consideradas

| Alternativa | Por que não |
|---|---|
| Coreografia (cada serviço reage ao anterior, sem orquestrador) | O fluxo com timeouts e compensação fica espalhado; com orquestrador o estado do pedido é visível num lugar só |
| Reservar oferta por oferta (aceitar parcial) | Pedido pela metade obriga o cliente a decidir de novo; tudo ou nada é mais simples para os dois lados |
| Reserva sem prazo, só com compensação | Se a saga morrer (bug, mensagem na dead-letter), o estoque fica preso para sempre |
| Separar "disponível" e "reservado" em duas colunas na oferta | Mais um número para todo consumidor entender; o disponível já é o que importa para quem compra, e a reserva guarda o resto |
| Timer por reserva (Durable Timer no Inventory) | Mais um orquestrador só para vencer reserva; uma varredura por minuto resolve |

## Consequências

- **Mais fácil:** o estoque nunca fica negativo; o pedido sempre termina; repetir qualquer mensagem é seguro.
- **Detalhe de mapeamento:** no Ordering, `Money` é owned (`OwnsOne`), e não complex property como nos outros serviços.
  O EF 10 não aceita complex property dentro de tipo owned (as linhas e o frete do pedido).
- **Mais difícil:** o disponível cai durante o checkout e volta se o pedido for cancelado, então o carrinho de outro
  cliente pode mostrar "sem estoque" por alguns minutos.
- **A fazer:**
  - cancelamento depois de confirmado (estorno e devolução de estoque);
  - alertas na dead-letter;
  - limpeza das reservas fechadas (hoje fica uma linha por pedido, para sempre);
  - endereço de entrega: nenhum serviço tem endereço hoje, então `OrderConfirmed` não leva. O Shipping cria o envio por
    pedido e loja, e o endereço entra numa versão nova do contrato (`OrderConfirmedV2`).
