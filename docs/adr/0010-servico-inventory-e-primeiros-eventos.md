# 0010. Serviço Inventory e os primeiros eventos entre serviços

- **Status:** Aceito
- **Data:** 2026-12-02
- **Serviços afetados:** Inventory (novo), Catalog e Store (passam a publicar eventos), building blocks

## Contexto

Cada loja vende **ofertas** (listings) dos cards do catálogo: condição, idioma, foil, edição, preço e estoque. A oferta
pertence a uma loja do Store e aponta para um card do Catalog, mas um serviço não lê o banco do outro (ADR 0003) e
uma chamada HTTP síncrona a cada cadastro acoplaria a disponibilidade dos três. O ADR 0004 já decidiu o caminho
(Service Bus com Outbox e consumidor idempotente); este é o primeiro serviço que precisa dele.

## Decisão

- **Inventory** guarda o agregado **`Listing`**: loja e card por id, condição (`NM`, `LP`, `MP`, `HP`, `DMG`), idioma
  (sigla de duas letras, de uma lista fechada), foil, edição opcional (texto livre até 50 caracteres; a coleção já
  está no card), preço em `Money` **só em BRL** e maior que zero, e estoque de 0 a 9.999 (nasce com pelo menos 1;
  zero mantém a oferta cadastrada, mas esgotada).
- **Uma oferta por variante na loja:** índice único em loja + card + condição + idioma + foil + edição
  (`NULLS NOT DISTINCT`, para duas ofertas sem edição também colidirem). Repetir a variante devolve **409**; o lojista
  ajusta o estoque da oferta existente.
- **Concorrência otimista** pela coluna de sistema `xmin` do Postgres: duas alterações simultâneas da mesma oferta
  não se sobrescrevem; a segunda recebe **409** e repete depois de ler de novo. *(Revisto no ADR 0011: o token
  passou a ser a revisão da oferta, que também vai no evento `ListingUpdated`.)*
- **Lojas e cards chegam por evento.** O Inventory mantém cópias locais (`known_shops`, `known_cards`) alimentadas por
  `ShopRegistered` (Store) e `CardRegistered` (Catalog). Criar oferta de loja ou card desconhecido devolve **400**,
  com a mensagem de que o cadastro pode ainda não ter chegado (consistência eventual, cerca de 2 segundos no local).
  As consultas juntam a oferta com as cópias e já devolvem nome da loja e do card.
- **Infraestrutura de mensageria compartilhada** em `BuildingBlocks.Messaging`:
  - **Outbox:** o handler chama `IIntegrationEventPublisher.Publish`, que grava em `outbox_messages` no mesmo
    `SaveChanges` do agregado. Uma Function de timer (a cada 5 s) lê até 50 pendentes com `FOR UPDATE SKIP LOCKED`,
    envia ao tópico com `MessageId = EventId` e marca a mensagem. Falha conta tentativa e agenda a próxima com espera
    crescente (2, 4, 8... segundos, até 5 minutos, na coluna `next_attempt_at`); depois de 50 tentativas (cerca de
    4 horas de broker fora) a mensagem para de ser tentada, o dispatcher loga em nível Error e ela fica na tabela
    para análise. Se o host desligar no meio do lote, o que já saiu é gravado antes de parar.
  - **Inbox:** o consumidor confere `inbox_messages` (chave MessageId + consumidor) antes do efeito e grava a marca
    no mesmo `SaveChanges`. Entrega repetida não repete o efeito.
  - **Consumidor:** corpo inválido ou evento recusado pela regra vai direto para a **dead-letter** com o motivo;
    exceção (banco fora, corrida na chave do Inbox) sobe, e o Service Bus entrega de novo.
- **Contratos e tópicos:** `CardRegistered` e `ShopRegistered` em `BuildingBlocks.Contracts`, só com tipos simples
  (o jogo vai como texto). O tópico é o nome do contrato em kebab-case (`card-registered`); a subscription é o nome
  do serviço consumidor (`inventory`). O JSON é camelCase (`IntegrationEventJson`).
- **Backfill:** a migration `AddOutbox` do Catalog e do Store gera, em SQL, um evento para cada card e loja que já
  existia antes do Outbox. Sem isso, bancos locais já populados pelo seed nunca chegariam ao Inventory. O seed
  também passa a publicar pelo Outbox.
- Rotas: `POST /api/inventory/listings`, `GET /api/inventory/listings/{id}`,
  `GET /api/inventory/listings?cardId=&shopId=&condition=&language=&foil=&inStock=&page=&pageSize=` (do mais barato
  para o mais caro), `PUT /api/inventory/listings/{id}/price` e `PUT /api/inventory/listings/{id}/stock`.
- Ficam **fora** desta entrega:
  - reserva de estoque com TTL de 20 minutos: entra com o checkout (Fase 2);
  - eventos do próprio Inventory (oferta criada, preço e estoque alterados): entram com o Search, que é quem consome;
  - dono da oferta (só o lojista da loja altera): entra com o Identity (Fase 2);
  - seed de ofertas: as ofertas são cadastradas pela API.

## Alternativas consideradas

| Alternativa | Por que não |
|---|---|
| Consultar Store e Catalog por HTTP ao criar a oferta | Acopla a disponibilidade dos três serviços e contraria o ADR 0004 |
| Não validar loja e card (guardar só o id) | Ofertas órfãs de loja ou card inexistente, e as consultas não teriam nome para mostrar |
| Publicar direto no Service Bus depois do `SaveChanges` | Se o processo cair entre os dois passos, o evento se perde |
| Converter evento de domínio em evento de integração dentro do `SaveChanges` | Esconde a publicação; com o publisher explícito no handler o teste unitário mostra o que sai do serviço |
| Concorrência por coluna `version` própria | O Postgres já mantém `xmin` em cada linha, sem coluna nem trigger a mais |
| Inbox tratando a corrida de duas entregas como sucesso | Pode descartar o efeito da segunda mensagem; deixar a exceção subir e reentregar é mais simples e correto |
| Preço em qualquer moeda | O marketplace é brasileiro; aceitar outras moedas exigiria conversão no carrinho |

## Consequências

- **Mais fácil:** os serviços ficam desacoplados no tempo; o padrão Outbox/Inbox está pronto para os próximos
  eventos (Search, Cart, Ordering) e é só registrar o tópico e o consumidor.
- **Mais difícil:** consistência eventual (a loja recém-cadastrada leva alguns segundos para poder ter ofertas); mais
  tabelas e uma Function de timer por serviço que publica; ordem entre eventos não é garantida.
- **A fazer:**
  - publicar os eventos do Inventory junto com o Search;
  - reprocessar a dead-letter e as mensagens do Outbox que estouraram as tentativas (hoje só pela tabela);
  - limpar `outbox_messages` e `inbox_messages` antigas (um timer que apaga as processadas há mais de alguns dias);
    por enquanto as tabelas só crescem, o que não pesa no volume local;
  - atualizar `known_shops`/`known_cards` quando existirem eventos de alteração de loja e card. Hoje a última
    entrega vence; com alteração, comparar `OccurredAt` para um evento velho não sobrescrever um novo;
  - só o lojista da loja altera a oferta: entra com o Identity (Fase 2, ADR 0008). Até lá as rotas são abertas.
