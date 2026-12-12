# Consistência da agenda — publicada e validada localmente

Atualização: 11/12/2026. Complementa `agendamentos-sobreposicao.md`. O mantenedor aprovou os 27 testes adicionais, a implementação e o diff final; publicou o incremento no único commit `be6ee8a`, sincronizado com o remoto conforme saída fornecida. Migration local e GET autenticado 200 conferidos pelas evidências do mantenedor. Ver registro no procedimento operacional; o código não foi reexecutado pelo agente nesta atualização documental.

## Comportamentos propostos

1. **Duração congelada:** novas reservas capturam a duração do serviço no servidor. Alterar o catálogo não encurta nem alonga reservas anteriores. A entrada do cliente não decide essa duração. Valores fora de 1–480 minutos impedem a criação, sem inserir registro. Preço combinado permanece independente e preservado.
2. **Dia de Brasília:** consultas e criação consideram todo o dia local, mesmo quando seus instantes pertencem a duas datas UTC. Persistência continua UTC. Respeitar o fim do expediente local e permitir intervalos adjacentes.
3. **Admissão concorrente:** duas instâncias disputando intervalos sobrepostos do mesmo barbeiro devem produzir uma criação 201 e uma recusa 400, com a mensagem existente. Intervalos adjacentes permitem duas criações. Reconsultar conflitos e gravar com coordenação no banco; uma proteção somente em memória não basta.

Nenhum campo novo de duração será exposto nas respostas HTTP neste recorte. Preservar os campos e códigos atuais; não traduzir conflito esperado em erro SQL público.

## Decisão sobre dados antigos

O mantenedor aprovou usar a duração atual do serviço para preencher reservas antigas **locais e descartáveis de teste**. É uma estimativa inicial, pois a duração histórica nunca foi gravada. Não afirmar recuperação do valor original nem generalizar a autorização para dados de produção.

A especificação propõe `DuracaoAgendadaMinutos` inteiro anulável para compatibilidade dos construtores e registros internos legados. A criação normal pela API deve sempre preenchê-lo. Migração sem default: preencher os registros antigos pelo catálogo e restringir valores preenchidos a 1–480. Duração inválida no legado deve abortar a migração inteira, sem coluna parcial ou entrada no histórico. Null não representa duração zero; qualquer fallback legado deve ser explícito.

## Testes para revisão

| Arquivo em `BarberApp.IntegrationTests/Appointments` | Casos | Evidência esperada |
| --- | ---: | --- |
| `AgendamentoDurationSnapshotTests.cs` | 10 | Captura, adulteração, alteração do catálogo, preço e limites |
| `AgendamentoBrasiliaDayTests.cs` | 12 | GET/POST na virada UTC, adjacência e expediente |
| `AgendamentoConcurrencyPostgresTests.cs` | 3 | Conflitos idênticos/parciais e intervalos adjacentes |
| `AgendamentoDurationMigrationTests.cs` | 2 | Backfill estimado e rollback por duração inválida |

Os 27 testes anteriores de `AgendamentoOverlapTests.cs` e os 27 adicionais aprovados continuam intactos, com hashes conferidos antes/depois. Os testes agora passam até suas asserções finais. Dois casos suplementares separados, escritos após a revisão, cobrem reserva antiga atravessando meia-noite local e ausência de detalhes internos na falha de admissão.

`AgendaPostgresScenario` aceita somente socket local WSL e banco com prefixo `barberapp_test_`. Cada cenário cria um schema exclusivo, aplica migrations nele e remove somente esse schema no descarte. Não usa o banco Windows da aplicação.

O teste concorrente usa dois hosts/contêineres DI independentes, conexões sem pooling e PIDs PostgreSQL diferentes. Uma barreira antes do primeiro INSERT força a disputa: libera quando o segundo chega à escrita ou está bloqueado pelo primeiro no PostgreSQL. Esperas têm limite e requisições são canceladas/finalizadas antes do descarte. Não equivale a dois processos de sistema operacional, teste de crash ou prova de toda intercalação possível.

## Implementação e limites

`AgendamentoService` captura a duração validada no construtor novo da entidade. Os construtores anteriores permanecem compatíveis. As comparações usam o snapshot e, somente quando nulo, o catálogo como fallback legado. GET converte o início do dia local em UTC; o repositório retorna reservas que intersectam os limites UTC desse dia, incluindo legado que começou na véspera. Igualdade nas fronteiras não é sobreposição.

`AgendamentoRepository.AdicionarAsync` adquire `FOR UPDATE` parametrizado da linha do barbeiro em uma transação `ReadCommitted`, reconsulta a ocupação via `AsNoTracking().AnyAsync()` e insere antes do commit. A consulta anterior do service é uma recusa antecipada; a verificação sob lock é a autoridade final. Reutiliza transação externa somente se `ReadCommitted`, sem encerrá-la; o lock permanece até o chamador finalizá-la. O fallback InMemory verifica comportamento, sem prometer atomicidade.

Todos os escritores precisam seguir esse protocolo. SQL externo pode ignorá-lo; o lock serializa também reservas de datas diferentes do mesmo barbeiro. Uma constraint de exclusão seria outro desenho, com escopo e migração próprios. Não há teste de crash nem de dois processos reais.

Falhas `DbException`, `DbUpdateException` e `TimeoutException` na admissão recebem mensagem pública fixa; o conflito esperado mantém a mensagem existente. O controller legado continua respondendo 400 nesse caminho. Isso não é sanitização global dos erros de GET/precheck ou mudança geral da política HTTP de infraestrutura.

Migration `20261211120000_AddDuracaoAgendada`: coluna inteira anulável sem default, estimativa por UPDATE e constraint na mesma transação. Snapshot e Designer atualizados; execução das migrations nos testes confirmou consistência do modelo. A ferramenta CLI EF não estava disponível no WSL: migration/metadados e SQL foram preparados e revisados diretamente. O SQL entregue corresponde às operações da migration, mas não foi aplicado no banco Windows. [Procedimento](../operacao/migracao-duracao-agendada.md); [SQL para revisão](../sql/20261211120000_AddDuracaoAgendada.sql).

Referências técnicas: [locks no PostgreSQL 15](https://www.postgresql.org/docs/15/explicit-locking.html) e [pg_blocking_pids](https://www.postgresql.org/docs/15/functions-info.html). Material de aprendizado: `docs/estudos/21-duracao-calendario-e-concorrencia.html`.

## Gates restantes

Atualização operacional: diff aprovado/publicado em `be6ee8a`; migration aplicada pelo mantenedor com backup e COMMIT, coluna/constraint/histórico conferidos, uma reserva preenchida e nenhum valor inválido. GET autenticado retornou 200 no banco local. Os itens históricos de aplicação pendente abaixo ficam superados por essa evidência; limites de crash, SQL externo e sanitização global permanecem.

Histórico RED em 11/12/2026, WSL e PostgreSQL isolado: **346 casos, 328 aprovados, 18 falhos, zero ignorados**. Nos 27 adicionais, nove passaram e 18 falharam: dez de duração, quatro de calendário, dois de migration e dois de concorrência. Compilaram normalmente; concorrência retornava dois 201, em vez de um 201/um 400.

Após aprovação e implementação, os 55 casos focados passaram e a suíte de 346 também passou. A revisão acrescentou dois testes separados. Inicialmente timeout simulado foi encapsulado pelo provider e não demonstrou exposição; substituímos a simulação no teste suplementar não aprovado por `PostgresException` não transitória. RED: dois falhos por GET livre indevido e mensagem pública com marcador interno fictício. Após correção, 17 casos focados passaram. **GREEN final: 348 aprovados (22 unitários + 326 integração), zero falhas/ignorados. Build sem erros/avisos.**

Formatação final aprovada nos arquivos novos de testes/migration, helper, snapshot, interface e repositório. A verificação dos três arquivos legados alterados ainda acusa whitespace preexistente em AgendamentoService, Agendamento e AppDbContext; não há indicação nas linhas funcionais novas. Não declarar lint global verde. `git diff --check` e inspeção de whitespace dos arquivos novos aprovados.

- Gates de aprovação do diff, commit/push e aplicação local atendidos por evidência do mantenedor. Preservar o backup; não repetir o SQL.
- Conflito por cliente, pagamento/cancelamento concorrente, tratamento global de erros e crash permanecem fora deste recorte.
