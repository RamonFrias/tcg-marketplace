# 0018. Serviço Notification: avisos em tabela e no log

- **Status:** Aceito
- **Data:** 2026-12-13
- **Serviços afetados:** Notification (novo); consome eventos de Ordering, Payment e Shipping

## Contexto

O cliente precisa saber o que aconteceu com o pedido:

- confirmado;
- cancelado, e por quê;
- estornado, quando foi cobrado e cancelado depois (ADR 0016);
- despachado por cada loja, com o rastreio (ADR 0017).

A decisão do projeto é **notificação por log/tabela**: não há provedor de e-mail, SMS ou push. Mesmo assim, o aviso
precisa sair uma vez por acontecimento e o cliente precisa conseguir ler os seus.

## Decisão

- **Só consome eventos.** São quatro, cada um com a subscription `notification`:

  | Evento | Tópico |
  |---|---|
  | `OrderConfirmed` | `order-confirmed` |
  | `OrderCancelled` | `order-cancelled` |
  | `PaymentRefunded` | `payment-refunded` |
  | `ShipmentShipped` | `shipment-shipped` |

  Não publica nada, então não tem Outbox.
- **Um aviso por evento (`CustomerNotification`).**
  - Guarda o cliente, o e-mail (quando o evento traz), o tipo, o pedido, o assunto, o texto em português e o id do
    evento de origem.
  - O Inbox descarta a mensagem repetida, com um consumidor por tipo.
  - O índice único em `source_event_id` é a segunda barreira.
- **Canal simulado.** Depois de gravado, o aviso "sai" por `INotificationChannel`, que hoje escreve uma linha de log
  (visível no dashboard do Aspire) sem o e-mail do cliente. Um provedor de e-mail de verdade entraria só nessa
  interface.
- **Rota** `GET /api/notification/notifications?page=&pageSize=`:
  - o cliente logado vê os seus avisos, do mais novo para o mais antigo;
  - o admin pode passar `customerId` para ver os de outro;
  - quem não é admin e passa `customerId` continua vendo só os seus.
- **Texto truncado, não recusado:** um motivo de cancelamento longo é cortado em 1.000 caracteres. Evento sem cliente,
  pedido ou assunto é contrato quebrado e vai para a dead-letter.

## Alternativas consideradas

- **Só log, sem tabela.** Seria o mais simples, mas o cliente não teria como ler os avisos, e não haveria registro para
  conferir se cada evento gerou um aviso.
- **E-mail pelo Mailpit (SMTP local) no Aspire.** Seria mais realista, mas é mais um container numa máquina com pouca
  memória, sem mudar o desenho: seria só outra implementação do canal.
- **Gravar o aviso e marcar como enviado num segundo passo (outbox do canal).** Garantiria a entrega no canal mesmo se
  o processo caísse. Para um canal que é log, não compensa.

## Consequências

- **Mais fácil:**
  - cada aviso tem a sua origem e é fácil de auditar;
  - trocar o canal não mexe em consumidor nem em regra.
- **Mais difícil:** se o processo cair entre gravar e escrever no log, o aviso fica na tabela e não aparece no log. Com
  um provedor de verdade, seria preciso um envio com retentativa a partir da tabela.
- **A fazer:**
  - provedor de e-mail e preferências do cliente (quais avisos receber);
  - e-mail no `PaymentRefunded`, que hoje chega sem e-mail.
