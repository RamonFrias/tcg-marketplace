# 0015. Serviço Payment com gateway simulado

- **Status:** Aceito
- **Data:** 2026-12-13
- **Serviços afetados:** Payment (novo), Ordering (próximo)

## Contexto

O checkout precisa cobrar o pedido antes de confirmá-lo. A decisão do projeto é **gateway simulado**, com **cartão e
Pix**: não há integração com operadora nem dado de cartão de verdade. Mesmo simulado, o pagamento precisa se comportar
como um de verdade dentro da saga (ADR 0014): resposta assíncrona, nunca cobrar duas vezes o mesmo pedido e um jeito
previsível de testar a recusa.

## Decisão

- **Entrada só por evento.** A cobrança não tem rota HTTP: o Ordering publica `PaymentRequested` (pedido, cliente,
  valor, forma, token) e o Payment responde `PaymentApproved` (com código de autorização) ou `PaymentFailed` (com o
  código do motivo), pelo Outbox.
- **No máximo uma cobrança por pedido**, garantida por índice único em `order_id`.
  - Mensagem repetida é descartada pelo Inbox.
  - Um segundo pedido de cobrança do mesmo pedido (a saga repetindo depois de um timeout) **não cobra de novo**: o
    Payment publica outra vez o resultado já registrado, para quem pediu receber a resposta.
  - Duas entregas simultâneas: a segunda esbarra no índice e volta para a fila; na reentrega, cai no caso anterior.
- **Regras do gateway simulado** (`SimulatedGateway`):

  | Situação | Resultado |
  |---|---|
  | Pix | aprovado (`PIX-xxxxxxxx`) |
  | cartão com token `tok_recusado` | recusado, `Payment.CardDeclined` |
  | cartão com token `tok_sem_saldo` | recusado, `Payment.InsufficientFunds` |
  | cartão acima de R$ 5.000,00 | recusado, `Payment.LimitExceeded` |
  | cartão sem token | recusado, `Payment.CardTokenRequired` |
  | qualquer outro token | aprovado (`AUTH-xxxxxxxx`) |

- **Pedido inválido vira recusa, não dead-letter.** Valor zero, negativo ou fora de reais e forma desconhecida geram
  pagamento **recusado** com o motivo. Assim a saga recebe resposta e cancela o pedido, em vez de esperar até o timeout.
  O mesmo vale para pedido sem cliente. Só falta de id do pedido vai para a dead-letter, porque sem ele não há a quem
  responder.
- **O resultado é do pedido, não da mensagem.** Um segundo pedido de cobrança com outros dados (valor ou token
  corrigidos) recebe o resultado já gravado. Cada republicação tem `EventId` novo, então a saga trata a resposta pelo
  estado do pedido (só a primeira resposta muda o pedido), não pelo `EventId`.
- **Consulta:** `GET /api/payment/payments/by-order/{orderId}` mostra estado, valor, autorização ou motivo. Só o
  cliente do pedido (ou admin) vê; para os outros a resposta é 404, para não revelar que o pedido existe.
- Nada de número de cartão em lugar nenhum: o "cartão" é só um token opaco, que o Payment nem guarda.

## Alternativas consideradas

| Alternativa | Por que não |
|---|---|
| Sandbox de um gateway real (Stripe, Mercado Pago) | Conta, chaves e rede externa só para estudo; a decisão do projeto já era simular |
| Rota HTTP de cobrança chamada pelo Ordering | Chamada síncrona entre serviços; com evento, a cobrança sobrevive ao Payment fora do ar |
| Recusa aleatória | Teste não reprodutível; o token escolhe o caminho de forma previsível |
| Pedido inválido para a dead-letter | A saga ficaria esperando até o timeout; a recusa explica o motivo na hora |

## Consequências

- **Mais fácil:** testar aprovação e recusa da saga só trocando o token; repetir pedido de cobrança é seguro.
- **Mais difícil:** nada de autorização e captura em duas etapas, estorno ou Pix pendente (o QR code que o cliente paga
  depois). O simulado responde na hora.
- **A fazer:** Pix com confirmação assíncrona. O estorno de pedido cancelado depois de cobrado entrou com a saga (ADR 0016).
