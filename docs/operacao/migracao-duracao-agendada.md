# Migration da duração combinada — revisão antes de aplicar

## Estado e alcance

Migration `20261211120000_AddDuracaoAgendada`, publicada pelo mantenedor no commit `be6ee8a`, após aprovação do diff e dos testes. GREEN automatizado WSL anterior: 348 aprovados, zero falhas/ignorados; build sem erros/avisos. O mantenedor aplicou o SQL no banco Windows local, por procedimento guiado, e forneceu as evidências abaixo. O agente não acessou credenciais, backup ou banco local para essa operação.

## Validação local relatada — 11/12/2026

- Destino conferido: banco `barberapp`, usuário `postgres`; histórico com as nove migrations anteriores e nenhuma reserva vinculada a duração fora de 1–480.
- Primeira tentativa de backup falhou por senha não fornecida e produziu arquivo vazio. Textos de sucesso emitidos depois dos erros não foram aceitos como evidência. Esse arquivo não foi usado.
- Nova tentativa criou backup custom fora do Git, com 31.890 bytes. `pg_restore --list` leu o catálogo: banco esperado, 82 entradas, ferramentas/servidor PostgreSQL 15.18. Catálogo legível não equivale a restauração completa testada.
- SQL executado com `ON_ERROR_STOP=1`: START TRANSACTION, ALTER TABLE, UPDATE 1, ALTER TABLE, INSERT 0 1, COMMIT; código de saída zero. Uma reserva recebeu a estimativa aprovada; não se recuperou duração histórica desconhecida.
- Conferência posterior confirmou inteiro anulável sem default, constraint de duração, entrada única da migration, uma reserva total, zero sem duração e zero durações inválidas.
- API reiniciada; o mantenedor executou GET autenticado `/api/agendamentos` no Swagger, em Server response, e recebeu 200 com a reserva. Contrato de resposta preservado; duração continua interna. Identificadores, nomes e credenciais não são reproduzidos neste registro.

Evidências são as saídas fornecidas pelo mantenedor. A operação local confirmou aplicação, estrutura, preenchimento e leitura; não repetiu manualmente os testes de concorrência, não comprovou restauração completa/crash nem voltou a executar a suíte automatizada. Preservar o backup válido. As instruções abaixo continuam referência para novas instalações; **não repetir o SQL neste banco já migrado**.

SQL a revisar: [20261211120000_AddDuracaoAgendada.sql](../sql/20261211120000_AddDuracaoAgendada.sql). Baseline esperado: `20261024233033_AddPrecoAgendado`, além de todas as migrations anteriores. Conferir o histórico novamente antes de aplicar; uma execução antiga ou o nome da pasta não comprovam o destino atual.

O mantenedor autorizou preencher os agendamentos antigos **locais e descartáveis de teste** com a duração atual de seus serviços. Esse preenchimento é uma estimativa inicial: a duração original não foi gravada. Não generalizar esta decisão para dados de produção ou afirmar recuperação histórica.

## O que muda

- Adiciona `DuracaoAgendadaMinutos`, inteiro anulável em `Agendamentos`, sem default.
- Preenche os registros existentes com `Servicos.DuracaoMinuto`, pelo vínculo `ServicoId`. Não altera os preços combinados nem o catálogo.
- Adiciona `CK_Agendamentos_DuracaoAgendadaValida`: null ou duração entre 1 e 480 minutos.
- Registra a migration no histórico EF dentro da mesma transação. Duração legada inválida deve fazer a operação inteira falhar e reverter, sem coluna parcial ou histórico aplicado.

A coluna aceita null por compatibilidade com construções internas legadas. A criação normal pela API valida e sempre captura a duração no servidor; o cliente não define o snapshot. Comparações de uma reserva ainda nula usam explicitamente o serviço atual como fallback legado. Esse fallback não recupera a duração original.

O script deve ser revisado como uma operação única. Não executar apenas partes de ALTER/UPDATE/constraint, não ocultar erros e não repetir cegamente um script já aplicado. O UPDATE de estimativa precisa permanecer na mesma transação da alteração de schema e do histórico.

## Antes de aplicar no banco local

1. Revisar o diff completo, o SQL e os riscos. Confirmar que o backfill estimado continua adequado aos dados existentes. A aprovação da implementação não substitui a escolha consciente de operar o banco.
2. Parar a API. ALTER TABLE e a validação da constraint podem adquirir locks; não prometer disponibilidade contínua. Manter a API parada durante a operação e a conferência.
3. Criar backup do banco fora do Git e conferir que seu catálogo é legível, preservando também o contexto de recuperação já validado. Não apagar backups ou chaves durante este procedimento.
4. Conferir banco e usuário com `SELECT current_database(), current_user;` e ler o histórico com identificadores entre aspas:

```sql
SELECT "MigrationId"
FROM public."__EFMigrationsHistory"
ORDER BY "MigrationId";
```

5. Confirmar o host/porta pelo contexto de conexão, sem imprimir senha ou connection string privada. Se baseline ou destino diferirem do esperado, interromper e revisar antes de executar.
6. Aplicar o SQL revisado somente na operação local combinada, com `ON_ERROR_STOP=1`. Conferir código de saída zero e `COMMIT`; não interpretar ausência de saída como sucesso.
7. Conferir coluna, constraint e histórico antes de iniciar a API recompilada. O modelo novo consulta a coluna; rodá-lo contra o schema antigo pode falhar mesmo em um GET.

## Conferência após a aplicação

No `psql`, a inspeção estrutural é:

```sql
\d public."Agendamentos"

SELECT "MigrationId"
FROM public."__EFMigrationsHistory"
WHERE "MigrationId" = '20261211120000_AddDuracaoAgendada';

SELECT COUNT(*) AS "ReservasSemDuracao"
FROM public."Agendamentos"
WHERE "DuracaoAgendadaMinutos" IS NULL;

SELECT COUNT(*) AS "DuracoesInvalidas"
FROM public."Agendamentos"
WHERE "DuracaoAgendadaMinutos" IS NOT NULL
  AND "DuracaoAgendadaMinutos" NOT BETWEEN 1 AND 480;
```

Esperar inteiro anulável sem default, constraint presente e uma entrada no histórico. Imediatamente após o backfill, reservas antigas com serviço vinculado devem estar preenchidas; qualquer null inesperado pede investigação, sem substituição automática por zero. A contagem de durações inválidas deve ser zero. Esses resultados não provam a duração histórica original.

Depois da conferência estrutural, iniciar a API e verificar os fluxos combinados de criação/consulta sem expor credenciais ou dados pessoais. A duração permanece interna: não esperar um campo novo nas respostas HTTP. A migration sozinha não protege concorrência; a API atualizada também precisa executar o protocolo transacional do repositório.

## Rollback e limites

`Down` remove a constraint e a coluna, perdendo as durações congeladas, inclusive as capturadas corretamente após a aplicação. **Nunca executá-lo automaticamente.** Avaliar os dados, o backup, a versão da API e a política de recuperação antes de decidir qualquer reversão. Não desfazer outras migrations como efeito colateral.

O protocolo de admissão bloqueia a linha do barbeiro, reconsulta conflitos e insere numa transação `ReadCommitted`. Todos os escritores precisam participar; SQL externo pode ignorá-lo. O lock também serializa reservas de datas distintas do mesmo barbeiro. Uma transação externa compatível só termina quando seu chamador a encerrar; o repositório não faz commit alheio. InMemory não comprova atomicidade.

Testes isolados, operação no banco local e validação de crash são evidências diferentes. Não declarar recuperação após desastre, pagamento real, conflito por cliente ou disputa entre pagamento e cancelamento resolvidos por esta migration. Material de estudo: [duração, calendário e concorrência](../estudos/21-duracao-calendario-e-concorrencia.html).
