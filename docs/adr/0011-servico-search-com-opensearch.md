# 0011. Serviço Search com OpenSearch

- **Status:** Aceito
- **Data:** 2026-12-05
- **Serviços afetados:** Search (novo), Inventory (passa a publicar eventos), Catalog (republica os cards)

## Contexto

O comprador procura um card pelo nome e quer saber, já na lista, quanto custa e quem vende. Os dados estão
espalhados: o card no Catalog e as ofertas no Inventory, cada um no seu banco (ADR 0003). Juntar os dois a cada
busca acoplaria os serviços e não daria busca por texto com tolerância a erro. O registro de decisões já previa
**OpenSearch** como motor e **CQRS no Search**: um modelo de leitura próprio, alimentado por eventos.

## Decisão

- **Um resultado por card.** Cada documento é um card com o resumo das ofertas com estoque: menor preço, quantas
  lojas, quantas ofertas, condições e idiomas disponíveis e se há foil. Quem quer ver as ofertas abre o card e usa
  a rota de listagem do Inventory, que já existe. Card sem oferta também aparece (filtro `inStock=true` esconde).
- **Ofertas como campo `nested`** dentro do documento do card. Sem isso, "NM em português até R$ 10" casaria um
  card que tem uma oferta NM em inglês e outra LP em português. Com `nested`, condição, idioma, foil e faixa de preço
  valem para a **mesma** oferta. O `inner_hits` traz a oferta mais barata que casou, e ela vira o "a partir de".
  Ordenar por preço com filtro de oferta usa a mais barata entre as que casam (sort nested com o mesmo filtro).
  Oferta esgotada não entra no documento.
- **Texto:** nome e coleção com analyzer `lowercase + asciifolding` ("pokémon" = "pokemon"), copiados (`copy_to`)
  para um campo só, `searchText`, para que "aprendiz demonstração" case palavras de campos diferentes com
  `operator: and`. Sobre ele: `fuzziness: AUTO` (erro de digitação), prefixo na última palavra (busca enquanto
  digita) e sigla exata da coleção; um `match` no nome com peso 3 só ordena, não filtra. Filtros do card
  (`game`, `set`, `rarity`) são keyword com o mesmo normalizer.
- **Evento `ListingUpdated` com o estado inteiro.** O Inventory publica um evento só, ao criar a oferta e a cada
  alteração de preço ou estoque, com todos os campos e a **revisão** da oferta. O Search guarda a maior revisão que
  viu e ignora evento repetido ou velho. Assim a ordem de chegada deixa de importar e não há Inbox no Search.
  - A revisão nasce em 1 e cresce a cada alteração que muda algo. Ela também passou a ser o **token de concorrência
    otimista** da oferta no Inventory, no lugar da coluna de sistema `xmin` (ADR 0010): o `xmin` é um id de
    transação do Postgres, fora do domínio, e não serve de versão para quem está em outro serviço. Um número só
    para as duas coisas evita duas versões que precisariam concordar.
  - A migration `AddListingRevisionAndOutbox` dá revisão 1 às ofertas existentes e gera um `ListingUpdated` para
    cada uma (mesmo backfill em SQL do ADR 0010).
- **Banco próprio (`searchdb`) como fonte da verdade do modelo de leitura.** Os consumidores gravam as cópias de
  cards e ofertas no Postgres e pedem a reindexação do card numa fila (`reindex_requests`). Um timer a cada 5 s
  trava até 50 pedidos com `FOR UPDATE SKIP LOCKED`, monta os documentos a partir do banco e manda tudo num
  `_bulk`. A trava fica aberta durante o `_bulk`; o lote é pequeno para isso durar pouco.
  - **Falha parcial:** o `_bulk` responde 200 mesmo quando recusa documentos. Os cards recusados (e os de um lote
    inteiro que falhou, com o OpenSearch fora) continuam na fila com `attempts`, `last_error` e
    `next_attempt_at`: espera de 2, 4, 8... segundos, até 5 min. Um pedido novo do card zera as tentativas.
    Um documento ruim não trava a fila e o OpenSearch fora não gera erro a cada 5 s. Por que não escrever no OpenSearch direto no consumidor:
  - o documento depende de **todas** as ofertas do card; dois eventos do mesmo card processados ao mesmo tempo
    escreveriam no índice fora de ordem;
  - gravar no banco e no índice não é atômico; com a fila, o índice é sempre derivado do que foi gravado, e
    reindexar de novo é inofensivo;
  - o índice pode ser apagado e refeito do zero a partir do banco.
  - O pedido é um upsert (`ON CONFLICT DO UPDATE`): se chegar enquanto o reindexador trava aquele card, ele espera e
    entra como pedido novo depois, então nenhuma mudança se perde. O consumidor pede **sempre**, mesmo quando o
    evento era velho: se o processo caiu entre gravar e pedir, a reentrega chega como velha e ainda assim pede.
- **Índice com alias:** a aplicação usa o alias `cards`; o índice físico é `cards-v2` (a v2 trouxe o
  `searchText`). Mudou o mapeamento, sobe a versão. Ao subir em Development, o Search cria o índice da versão
  atual se não existe, move o alias para ele numa chamada só de `_aliases` (tira das versões antigas e põe na
  nova) e, **se o índice está vazio**, pede a reindexação de todos os cards. Olhar "vazio" em vez de "acabei de
  criar" cobre também a subida que caiu entre criar e pedir. O índice antigo não é apagado automaticamente.
- **HTTP puro, sem SDK do OpenSearch:** `HttpClient` com service discovery e resiliência do ServiceDefaults. O corpo
  das chamadas é o JSON da documentação, montado por funções puras testadas (`CardSearchRequest`,
  `CardSearchResponse`).
- **Consumidor novo não recebe o passado.** A subscription `search` só recebe o que for publicado depois de existir.
  A migration `RepublishCardsForSearch` do Catalog gera de novo um `CardRegistered` para cada card existente; o
  Inventory recebe de novo e só atualiza a cópia dele.
- Rota: `GET /api/search/cards?q=&game=&set=&rarity=&condition=&language=&foil=&inStock=&minPrice=&maxPrice=&sort=&page=&pageSize=`,
  com `sort` = `relevance` (padrão), `price`, `-price` ou `name`. Paginação até o resultado 10.000 (janela padrão do
  OpenSearch); depois disso, 400 pedindo para refinar os filtros.

## Alternativas consideradas

| Alternativa | Por que não |
|---|---|
| Um resultado por oferta | O mesmo card repetiria na lista e a paginação misturaria cards; não é como o comprador procura |
| Arrays simples de condições e idiomas no card (sem `nested`) | Filtros combinados casariam ofertas diferentes do mesmo card |
| Eventos por mudança (`ListingCreated`, `ListingPriceChanged`, `ListingStockChanged`) | Com chegada fora de ordem o Search precisaria guardar e reaplicar eventos; o estado inteiro com revisão resolve com uma comparação |
| Consumidor escreve direto no OpenSearch | Escritas do mesmo card fora de ordem e gravação não atômica entre banco e índice |
| Guardar as ofertas só no OpenSearch e atualizar o documento lá | Exigiria ler e regravar com controle de versão do OpenSearch a cada evento; o índice deixaria de ser descartável |
| Manter `xmin` e criar uma revisão à parte | Duas versões da mesma linha que precisariam concordar |
| SDK `OpenSearch.Client` | API fluente extensa que esconde o JSON; para as poucas chamadas do serviço o HTTP é mais claro e sem dependência |
| Busca no Postgres (`ILIKE`, `pg_trgm`) | Sem relevância, sem fuzzy de verdade e misturaria a carga de leitura com o banco transacional |

## Consequências

- **Mais fácil:** a busca não depende do Catalog nem do Inventory estarem no ar; o índice pode ser refeito a qualquer
  momento; o padrão (cópias + fila + timer) serve para outros modelos de leitura.
- **Mais difícil:** consistência eventual em dois saltos (Outbox de 5 s, consumidor, reindexação de 5 s): uma oferta
  nova leva de 5 a 15 s para aparecer na busca no ambiente local. Mais um banco, mais um container e mais uma
  Function de timer.
- **A fazer:**
  - mecanismo genérico de replay para consumidor novo (hoje uma migration de dados por caso);
  - rota administrativa para reindexar tudo (hoje só ao criar o índice);
  - troca de versão do índice sem indisponibilidade: hoje o alias vai para o índice novo ainda vazio e a busca fica
    incompleta por alguns segundos; o certo é reindexar primeiro e mover o alias depois;
  - apagar o índice da versão anterior (hoje à mão);
  - filtro por UF da loja (frete) e por edição, quando o Shipping e o detalhe do card pedirem.
