# 0012. Importação de cards de fontes externas

- **Status:** Aceito
- **Data:** 2026-12-05
- **Serviços afetados:** Catalog

## Contexto

A decisão de produto é **seed fake + importação opcional**. O seed cobre os cinco jogos com poucos cards; para ter
coleções reais de Magic e Pokémon existem APIs públicas e gratuitas: **Scryfall** e **pokemontcg.io**. Uma coleção
tem de dezenas a centenas de cards, em várias páginas, e a fonte pode estar lenta ou limitar requisições: importar
dentro da requisição HTTP estouraria o tempo limite e perderia o progresso se a conexão caísse.

## Decisão

- **Pedido e execução separados.** `POST /api/catalog/admin/imports/{game}/{set}` grava um pedido (agregado
  `CardImport`, estado `Pending`) e responde **202** com o endereço para acompanhar
  (`GET /api/catalog/admin/imports/{id}`: estado, contadores, erro e horários).
- **Tabela como fila e um timer**, o mesmo padrão da reindexação do Search (ADR 0011), em vez de uma fila do
  Storage: um timer a cada 10 s pega o próximo pedido com um `UPDATE ... WHERE id = (SELECT ... FOR UPDATE SKIP
  LOCKED) RETURNING id`, atômico, e roda até não sobrar pedido. Não precisa de pacote nem de recurso novo, e o
  estado fica junto do pedido.
  - Cada importação roda num escopo de DI próprio (DbContext novo): o lote descartado de uma falha não vaza para a
    importação seguinte.
  - A execução renova um sinal de vida (`heartbeat_at`) a cada lote gravado. Sem sinal há mais de 15 min = o
    processo caiu, e o pedido é retomado do começo (o que já tinha entrado aparece como ignorado).
  - **No máximo um pedido ativo por coleção** (índice único parcial em jogo + coleção para `Pending` e
    `Running`): pedir de novo uma coleção que já está na fila devolve o pedido existente, sem chamar a fonte duas
    vezes.
- **Só cadastra o que é novo.** O card canônico é único por jogo + coleção + número (ADR 0007). Card que já existe
  conta como **ignorado** e não muda; card sem os dados mínimos (nome, número, raridade) conta como **inválido**.
  A coleção gravada é sempre a pedida, para que a reimportação encontre o que já existe. Reimportar é seguro.
- Cada card novo publica `CardRegistered` pelo **Outbox**, no mesmo `SaveChanges`, como o cadastro manual: Inventory
  e Search recebem os cards importados sem mudança nenhuma.
- **Lotes de 100 cards por `SaveChanges`.** Se a fonte falhar no meio, o que já entrou fica (a próxima importação
  pula) e o pedido termina `Failed` com o motivo. O contador de importados só soma o lote depois de gravado. A falha é gravada com `ExecuteUpdate`, fora do rastreamento do EF,
  para não levar junto o lote que pode ter causado a falha.
- **Fontes atrás de `ICardSource`** (uma por jogo), com `HttpClient` tipado e a resiliência padrão do ServiceDefaults
  (repete 429 e 5xx com espera crescente). O JSON é convertido por funções puras testadas com respostas gravadas
  (`ScryfallParser`, `PokemonTcgParser`).

| Fonte | Termos de uso que o código respeita |
|---|---|
| Scryfall | `User-Agent` e `Accept` obrigatórios; 100 ms entre páginas (pedem de 50 a 100 ms); imagens usadas sem alteração, como URL (decisão do projeto); dados sem cobrança de acesso |
| pokemontcg.io | Chave opcional no header `X-Api-Key`, lida de `Catalog:PokemonTcgApiKey` (user-secrets ou variável de ambiente), nunca no repositório; sem chave o limite é menor |

- Normalização: raridade da Scryfall com a primeira letra maiúscula (`mythic` → `Mythic`); card de duas faces usa o
  nome completo e a imagem da primeira face; número continua texto (`300★`). Card da pokemontcg.io sem raridade
  (alguns promos) fica `Promo`.
- Yu-Gi-Oh!, One Piece e Lorcana continuam só com o seed: pedir importação deles responde 400.
- **Rotas abertas por enquanto** (Fase 1 sem login, ADR 0008). Com o Identity, passam a exigir o papel `admin`.

## Alternativas consideradas

| Alternativa | Por que não |
|---|---|
| Importar na própria requisição | Coleção grande estoura o tempo limite; o progresso se perde se a conexão cair |
| Fila do Azure Storage com gatilho de fila | Mais um recurso e um pacote; o estado do pedido ainda precisaria de uma tabela para o GET |
| Atualizar cards existentes (upsert completo) | Exigiria um evento `CardUpdated` e consumidores novos no Inventory e no Search; nenhum caso de uso pede isso agora |
| SDKs das fontes | Duas chamadas simples por fonte; o HTTP direto é mais claro e sem dependência |

## Consequências

- **Mais fácil:** popular o catálogo com coleções reais em segundos; o mesmo padrão de fila em tabela serve para
  outros trabalhos longos.
- **Mais difícil:** um timer a mais no Catalog; a correção de um card na fonte não chega ao catálogo.
- **A fazer:**
  - proteger as rotas com o papel `admin` (Identity);
  - atualizar cards existentes, quando houver um evento de alteração de card;
  - fontes para Yu-Gi-Oh! (YGOPRODeck), One Piece e Lorcana, se fizer falta.
