# 0009. Serviço Store: as lojas do marketplace

- **Status:** Aceito
- **Data:** 2026-11-30
- **Serviços afetados:** Store (e, a seguir, Inventory, que referencia a loja de cada oferta, e Search)

## Contexto

O marketplace tem várias lojas, e cada oferta do Inventory pertence a uma delas. O Inventory precisa de um id de loja
estável para referenciar, e quem navega precisa achar a loja por um endereço legível (`/lojas/toca-do-dragao`).
Na Fase 1 ainda não há login (ADR 0008), então não existe "dono" da loja nem painel do lojista.

## Decisão

- O **Store** guarda a loja: nome, **slug**, cidade, UF, descrição opcional e data de cadastro.
- O agregado se chama **`Shop`**, e não `Store`, porque uma classe com o mesmo nome do namespace raiz do serviço
  (`Store.*`) obriga a qualificar o tipo em todo lugar (erro CS0118).
- **Slug** é value object: de 3 a 60 caracteres, letras minúsculas sem acento, números e hífen só entre palavras.
  Se não for informado, nasce do nome ("Toca do Dragão" → `toca-do-dragao`). Slug informado e inválido é erro;
  ele não é trocado silenciosamente pelo gerado do nome. É único (índice único no banco); repetido devolve **409**.
- **UF** é validada contra as 27 siglas e gravada em maiúsculas.
- Rotas: `POST /api/store/shops`, `GET /api/store/shops/{id}`, `GET /api/store/shops/by-slug/{slug}` e
  `GET /api/store/shops?state=&city=&name=&page=&pageSize=` (máximo 100 por página; cidade é comparação exata sem
  diferenciar maiúsculas; nome é trecho).
- Banco `storedb`, schema `store`, tabela `shops`. Em Development aplica as migrations e carrega um **seed fictício**
  de 8 lojas em 7 UFs.
- Ficam **fora** desta entrega:
  - dono da loja e papel de lojista: entram com o Identity (Fase 2);
  - tabela de frete: é do Shipping (decisão "frete por tabela fixa por loja");
  - avaliação de lojas: extra pós-MVP;
  - suspender ou encerrar loja: entra com o painel admin.

## Alternativas consideradas

| Alternativa | Por que não |
|---|---|
| Agregado chamado `Store` | Colide com o namespace `Store.*`; daria `Store.Domain.Stores.Store` e qualificação em todo uso |
| Só id na URL, sem slug | URL ilegível para quem navega; o slug também ajuda a evitar loja duplicada por engano |
| Slug sempre gerado do nome, sem poder informar | Duas lojas com o mesmo nome em cidades diferentes não teriam como se cadastrar |
| Corrigir sozinho um slug informado inválido | Esconde o erro de quem chamou; a API devolve 400 e explica o formato |
| Rota única `/shops/{idOuSlug}` | Ambígua para o roteamento e para quem lê; `by-slug` deixa a intenção explícita |

## Consequências

- **Mais fácil:** o Inventory referencia a loja por um id estável, e as URLs públicas usam o slug.
- **Mais difícil:** trocar o slug depois quebra links já compartilhados; quando existir edição de loja, vai precisar
  de redirecionamento do slug antigo.
- **A fazer:** publicar `ShopRegistered` como evento de integração junto com o Outbox (PR do Inventory), para o
  Inventory validar a loja das ofertas sem chamada síncrona ao Store.
