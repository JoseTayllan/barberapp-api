# Sobreposição de agendamentos

Correção em revisão em 10/12/2026. Aplica-se às rotas existentes `POST /api/Agendamentos` e `GET /api/Agendamentos/horarios-disponiveis`. Não há mudança de DTO, rota, autenticação ou schema.

## Regra

Somente reservas Pendentes/Confirmadas do mesmo barbeiro ocupam a agenda. Cancelado/Concluido são ignorados na criação e na consulta. Cada intervalo termina no início somado à duração do seu próprio serviço. Há conflito quando:

```text
inicioExistente < fimNovo && inicioNovo < fimExistente
```

Um atendimento pode começar exatamente quando outro termina. Um minuto de interseção já é conflito. O repositório inclui o serviço das reservas consultadas; o cálculo não depende de as entidades terem sido carregadas anteriormente no mesmo contexto EF.

| Reserva existente | Solicitação | Resultado |
| --- | --- | --- |
| 10h–12h, serviço de 120 minutos | 10h30–11h, serviço de 30 minutos | Conflito |
| 8h30–9h, serviço de 30 minutos | 10h–12h, serviço de 120 minutos | Livre |
| 10h–12h, serviço de 120 minutos | 12h–12h30, serviço de 30 minutos | Livre |

POST mantém 201/Location quando aceita e 400 com a mensagem existente de conflito quando recusa. Preço combinado é capturado do servidor para a nova reserva. A reserva anterior mantém preço, estado, vínculos, horário e metadados. GET mantém itens com `horario`/`disponivel`, sem JWT obrigatório e com API key válida. As demais regras de expediente, exceção de agenda e autenticação existentes permanecem.

## Verificação

Os 27 testes HTTP aprovados ficaram intactos: RED com 14 falhas e 13 aprovações, depois GREEN com os 27 aprovados. Hash SHA256: `2218732FC7666587A5E1F0E0B9CDACF323581D3BA40858B80B58D156D4AB8727`.

Um teste complementar de caracterização usa service/repositórios reais no PostgreSQL isolado. Outro contexto EF carrega o serviço da reserva, identifica conflito, recusa uma criação sobreposta e aceita uma consecutiva. Uma leitura posterior na mesma transação confere os dois registros e preservação do original. Os dados são revertidos ao final. Não foi fabricado um novo RED para essa verificação.

Suíte WSL: 319 aprovados (22 unitários + 297 integração), zero falhas/ignorados; build sem avisos/erros. Formatter do recorte não apontou problemas nos testes/linhas novas, mas permanece reprovado por 44 pontos de whitespace legados no AgendamentoService, fora das alterações funcionais. Não houve formatação global ou atualização do banco Windows.

## Limites

Atualização de 11/12/2026: o mantenedor aprovou os testes de duração congelada, virada UTC e admissão concorrente. A expansão está implementada, com GREEN de 348 casos, aguardando revisão do diff. Os limites abaixo são históricos da correção simples; o contrato e os limites atuais estão em `agendamentos-consistencia.md`.

- Usa a duração atual do serviço associado; não captura duração histórica. Editar a duração do catálogo no futuro exige decisão e testes próprios.
- As verificações são sequenciais; não há lock, transação de admissão ou constraint que impeça inserções concorrentes.
- Os cenários usam um dia de Brasília em expediente de 8h–18h; o filtro por data UTC existente não foi redesenhado nem validado para virada de dia.
- Não define conflito por cliente ou uma nova jornada para concluir reservas futuras. Estados terminais da fixture testam somente o filtro.
- A cobertura HTTP usa InMemory; PostgreSQL foi exercitado pelo service/repositório dentro da mesma transação. Não comprova commit durável, crash ou fluxo de pagamento.

Nenhum agendamento real foi criado/cancelado para esta validação. Revisão final do diff precede commit/push, feitos pelo mantenedor. Estudo com exemplos e exercícios em `docs/estudos/20-sobreposicao-e-duracao.html`.
