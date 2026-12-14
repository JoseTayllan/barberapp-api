# Roadmap — BarberApp API

[Abrir o painel visual offline](docs/roadmap.html) — visão por etapas, decisões pendentes, histórico e conteúdo integral. O HTML contém uma fotografia datada deste arquivo; precisa ser atualizado junto dele. Os registros antigos mantêm o contexto de sua época, e não representam automaticamente pendências atuais.

## Prioridade de produto — beta local de agenda, 13/12/2026

Plano operacional e análise completa: [BETA.md](BETA.md). A ordem de entrega passa a priorizar demonstração de jornadas, preservando este backlog e o objetivo de aprendizado. Mantenedor manteve aprovação entre RED e implementação; não há beta pronta. P0 aprovado; correção backend implementada e frontend delegado via INTEGRACAO.md.

1. P0: gateway Next com chave privada fora do navegador, retirada do rewrite direto e apresentação de validação conhecida. TestesNode de contrato:9 casos, 2 aprovados/sete falhos, sem servidorNext real;GET/POST/PUT/PATCH cobertos.
2. P0: preparação isolada/reproduzível de dados e papéis, migrations e jornadaAdmin→Barbeiro→Cliente→confirmar→cancelar. Novo testeHTTP/PostgreSQL passou1/1; não fabricar RED de funcionalidade existente.
3. P1: preço combinado na UI, indicadores honestos e pagamento fora do roteiro/simulado identificado. O frontend hoje usa preço atual e inventa Pendente quando a API não devolve status; não apresentar isso como financeiro confiável.
4. Ensaio real: dependências do frontend ausentes; npmci, lint, tipos, build e navegação desktop/mobile ainda precisam ser executados depois do gate. Não prometer beta navegável por haver testes de contrato.

Suíte.NET atual481/481 aprovados (22 unitários +459 integração), zero falhas/ignorados;11 testes de cliente intactos e GREEN após aprovação. Build sem avisos/erros. Contratos frontend continuam9 casos,2 aprovados/7 RED: implementação aprovada, delegada à outra seção via INTEGRACAO.md. Diff final backend em revisão. Não abrir nova varredura de controllers antes da jornada.

Adiar gateway real/reembolso,CRUD amplo, relatórios completos, migração global de erros, refresh/recuperação/email e deploy público. Beta somente local supervisionada/dados fictícios; segurança de produção permanece gate separado. Estudo 30 acompanha o replanejamento.

## Sigilo de erros na criação legada de cliente — GREEN local em revisão, 13/12/2026

- Próximo recorte da Etapa 3 após 550cdac: POST /api/Clientes publica mensagem original de exceção. Proposta:400/envelope mensagem preservados, com texto genérico `Não foi possível cadastrar o cliente.` para falhas inesperadas. Email já cadastrado mantém a mensagem conhecida, distinguida por tipo/resultado e não por comparação de texto.
- Somente testes/documentação; confirmar RED e parar para revisão humana antes de implementar. O POST legado continua público com API key e cria perfil sem Identity/JWT; não confundir com /api/Auth/registro. Sucesso201/DTO/Location, validação 400/erros e barreiras da API key devem permanecer.
- Sigilo em corpo/headers/logs nos cenários Testing/Development, com capturador e controle positivo. Sem alteração dos GETs, autorização, normalização/email, transações globais ou concorrência.500/ProblemDetails segue migração separada.
- Contrato `docs/api/clientes-criacao-erros.md` e estudo 29 acompanham o recorte.
- RED focado: 11 executados, sete aprovados/quatro falhos, nenhum ignorado. Quatro cenários de consulta/inclusão emTesting/Development devolvem mensagem original em vez da genérica. Controle positivo/logger,400/JSON/envelope passaram; loop posterior de sigilo/ausência de novo perfil ainda não alcançado. Revisor sem bloqueadores. Parar para aprovação dos testes antes da implementação.
- Completo WSL/PostgreSQL isolado: 480 casos, 476 aprovados/quatro falhos, zero ignorados; todos os 469 anteriores passaram. Arquivo final preservado; nenhuma implementação ou teste anterior alterado.

Atualização após aprovação do pacote P0: ClienteOperacaoException selada/fábrica fixa distingue duplicidade; controller sanitiza demais falhas.11 testes intactos passaram, inclusive as verificações de corpo/headers/logs antes não alcançadas.481 completos aprovados, build sem avisos/erros. Os registros RED acima preservam a evidência histórica; implementação concluída localmente, diff final pendente. Sem alteração de banco ou frontend.

## Sigilo de erros do pagamento simulado — publicado em 550cdac, 13/12/2026

- Primeiro recorte da Etapa 3 após c8c97d8: falhas inesperadas não devem divulgar exception.Message no corpo ou nos logs. Recusas esperadas, autenticação, propriedade, sucesso e recusa simulada mantêm os contratos atuais.
- Compatibilidade: manter 400 e envelope JSON com mensagem genérica para falhas internas neste primeiro passo. O status legado continua inadequado para falhas internas e permanece dívida explícita; classificação 500/ProblemDetails e versionamento serão recorte separado, sem encerrar a Etapa 3.
- [x] Mantenedor aprovou regra e 14 testes em 13/12 após RED focado 14, seis aprovados/oito falhos; completo 469, 461 aprovados/oito falhos, nenhum ignorado.
- [x] Implementação mínima: tipo com construtor privado e três mensagens conhecidas fixas, service usa esse tipo e controller sanitiza demais falhas. Mensagem aprovada: `Não foi possível processar o pagamento.`. Sem classificação por texto, retry, nova atomicidade/rollback, middleware global ou logs de exceção.
- [x] Testes aprovados preservados; GREEN WSL/PostgreSQL isolado14 focados e 469 completos aprovados (22 unitários + 447 integração), zero falhas/ignorados. Build sem avisos/erros, formatação focada aprovada e revisor sem bloqueadores. Loop de corpo/headers/logs antes não alcançado passou no GREEN.
- [x] Diff aprovado e commit/push realizados pelo mantenedor em `550cdac`, sincronizado com o remoto. Não encerrar classificação500/ProblemDetails, atomicidade ou sigilo de outras rotas/logs de produção. Contrato `docs/api/pagamento-mock-erros.md` e estudo 28 atualizados.

## Autorização do pagamento simulado — publicada em c8c97d8, 12/12/2026

- Após cec172e, análise encontrou verificação de propriedade condicionada à role Cliente; outros JWTs chegavam ao service que grava pagamento e chama o gateway mock. Cliente sem perfil provocava exceção capturada como400.
- Mantenedor delegou a escolha de papéis ao coordenador. Decisão deste recorte: somente Cliente pode iniciar pagamento, sempre da própria reserva. Admin, Barbeiro e roles ausentes/desconhecidas não ganham permissão por conhecer email/ID. Pagamento administrativo exige caso de uso separado.
- [x] Mantenedor aprovou regra e13 testes após RED; arquivo aprovado preservado. Contrato `docs/api/pagamento-mock-autorizacao.md` e estudo27.
- [x] Implementação mínima no controller: POST exige Cliente, email presente, perfil e propriedade antes de ProcessarAsync. Perfil/email ausentes recebem403, substituindo400 interno. JSON, preços, mock e404 preservados.
- Sem dinheiro real, alteração do mock para Checkout Pro, nova regra de prazo/estado, idempotência concorrente ou atomicidade entre saves. Estudo27 e contrato por assunto acompanham os testes.
- Histórico RED: 13 focados, sete aprovados/seis falhos; completo 455,449 aprovados/seis falhos, nenhum ignorado. Quatro acessos200 por role nãoCliente e dois400 por identificação Cliente ausente, todos esperados403. No GREEN, as asserções de ausência de pagamento/gateway antes não alcançadas passaram.
- [x] GREEN WSL/PostgreSQL isolado: 13 focados e 455 completos (22 unitários + 433 integração), todos aprovados, zero falhas/ignorados. Build sem avisos/erros e formatação focada aprovada. Revisor independente sem bloqueadores; nenhum teste alterado. Lint global legado separado.
- [x] Diff aprovado e commit/push realizados pelo mantenedor em `c8c97d8`, sincronizado com o remoto. Testes fictícios não validam conta real, SQL/concorrência, transações ou pagamentos prévios.

## Autorização da leitura de agendamentos — publicada em cec172e, 12/12/2026

- Problema anterior: GET da lista/detalhe não restringiam roles; havia acesso indevido, parsing sem validação e comparação textual de GUID. Reproduzido em 29 testes: 22 aprovados/sete falhos; completo RED 442, 435 aprovados/sete falhos, nenhum ignorado.
- [x] Mantenedor aprovou regras e os 29 testes. Contrato em `docs/api/agendamentos-leitura-autorizacao.md`; estudo offline 26.
- [x] Implementação mínima somente no controller: allowlist Admin/Cliente/Barbeiro, TryParse/Guid.Empty e GUID semântico. Preservados 400 da lista sem vínculo, 403 do detalhe sem vínculo e contratos de autenticação/sucesso/ausência/preços. Horários disponíveis públicos e demais ações intactos.
- [x] Testes aprovados preservados; GREEN 29 focados e 442 completos (22 unitários + 420 integração), zero falhas/ignorados. Build sem avisos/erros, formatação focada aprovada e revisor independente sem bloqueadores. Lint global legado aberto; sem migration ou banco Windows.
- [x] Diff aprovado e commit/push realizados pelo mantenedor em `cec172e`, sincronizado com o remoto. Roles combinadas, perfil inativo, revogação, SQL/concorrência e contrato global de erros não são resolvidos por este recorte.

## Expiração informada no AuthResponse — publicada em 2137725, 12/12/2026

- Perfil consistente publicado pelo mantenedor em `d14e679`, sincronizado com o remoto; gate anterior de 401 aprovados, zero falhas/ignorados. Nenhuma migration da correção.
- [x] Mantenedor aprovou os 12 testes e a regra após RED: completo com 413 casos, 401 aprovados/12 falhos, nenhum ignorado; os 401 anteriores passaram.
- [x] Correção sem alterar os testes aprovados: TokenGerado reúne JWT e ValidTo do payload; registro/login usam o resultado. GerarToken original preservado por delegação. GREEN: 12 focados e 413 completos aprovados, zero falhas/ignorados; build sem avisos/erros e formatação focada aprovada. Revisor sem bloqueadores.
- [x] Diff aprovado e commit/push realizados pelo mantenedor em `2137725`, sincronizado com o remoto. Os três arquivos .lscache locais permanecem fora do commit.
- Igualdade exata em UTC aprovada; duração configurada e estrutura do AuthResponse preservadas. A janela auxiliar do teste considera pequeno ajuste de relógio do host, sem tolerância na igualdade principal.

Contrato em `docs/api/autenticacao-expiracao.md`; estudo offline 25. Política de duração, configuração inválida, refresh, revogação, clock skew da API e relógio virtualizado ficam separados.

## Atualização do perfil — publicada em d14e679, 12/12/2026

- Cadastro consistente publicado pelo mantenedor em `1ae1cb9`, sincronizado com o remoto; gate anterior com 378 aprovados, zero falhas/ignorados. Sem migration desse incremento.
- [x] RED aprovado pelo mantenedor: 23 casos, 13 aprovados/dez falhos; completo então com 401, 391 aprovados/dez falhos. Incluída regra de vínculo ausente.
- [x] Correção validada sem alterar os testes/fixture: transação existente coordena Identity/domínio, vínculo validado antes das mudanças. GREEN final anterior 401 aprovados, zero falhas/ignorados; build e formatação focada aprovados. Diff aprovado e publicado pelo mantenedor em d14e679.
- Regra aprovada: Cliente sem perfil ou Barbeiro com vínculo nulo/inexistente recebe recusa sem mudança parcial nem reparo automático. Vínculo ausente agora retorna 400/erros, usuário inexistente mantém 404; substitui sucesso indevido em BarbeiroId nulo.
- Admin sem perfil permanece caracterização do comportamento legado, sem impor persistência de telefone. Roles combinadas, conflito entre roles JWT/banco, PUTs concorrentes e política de perfil inativo ficam separados.

Implementação/evidências em `docs/api/perfil-atualizacao-consistencia.md`; estudo offline 24 atualizado. Sem migration, alteração de schema ou operação no banco Windows. Reutiliza o limite transacional scoped do cadastro, exige provider relacional e transação própria.

## Consistência do cadastro — publicada em 1ae1cb9, atualização de 12/12/2026

- Disponibilidade publicada pelo mantenedor em `7ce0941`, sincronizada com o remoto; dez testes aprovados preservados e GREEN anterior de 358 casos. Sem migration dessa correção.
- [x] Mantenedor aprovou os 20 testes/regras após RED: 12 aprovados/oito falhos; suíte então com 378 casos, 370 aprovados/oito falhos.
- [x] Implementação validada sem alterar os testes: transação única para usuário/role/perfil, sem desativação compensatória ou apropriação automática de perfil anterior. GREEN completo anterior 378 aprovados, zero falhas/ignorados; build/formatação focada aprovados. Diff aprovado e publicado pelo mantenedor em 1ae1cb9; nenhuma migration nova.
- Regras aprovadas: não deixar barbeiro novo inativo em login recusado; não vincular automaticamente perfil Cliente anterior sem Identity. Preservar registros anteriores e contratos de sucesso/barreiras.
- [~] Investigar `PUT /api/perfil` separadamente: testes do incremento de 12/12 em preparação. O cadastro publicado não encerra esse risco.

Implementação e evidências em `docs/api/cadastro-consistencia.md`; estudo offline 23 em `docs/estudos`. Sem contrato global novo de erro, alteração de schema ou operação no banco Windows. Cadastro exige provider relacional e transação própria; concorrência e commit ambíguo permanecem pendentes. Alinhamento da expiração AuthResponse/TokenService deve ser investigado separadamente.

## Atualização de 11/12/2026 — consistência da agenda publicada e validada localmente

- [x] Especificar duração congelada, dia local completo em UTC e admissão concorrente no PostgreSQL. Mantenedor aprovou os 27 adicionais; preservados junto dos 27 de sobreposição anteriores.
- [x] Definir tratamento dos dados antigos de teste: mantenedor autorizou backfill com duração atual do serviço, explicitamente estimada.
- [x] Implementação validada e diff aprovado: GREEN final anterior com 348 aprovados, zero falhas/ignorados; dois testes suplementares da revisão, build sem avisos/erros e formatação focada aprovada. Lint global legado permanece aberto.
- [x] Mantenedor publicou o único commit `be6ee8a`, reunindo sobreposição e riscos adicionais.
- [x] Migration local aplicada pelo mantenedor com backup custom de 31.890 bytes e catálogo legível (82 entradas); COMMIT/código zero, coluna/constraint/histórico e uma reserva com duração válida conferidos. GET autenticado `/api/agendamentos` retornou 200 no Swagger. Não comprova restauração completa, crash ou concorrência manual.
- [~] Atualização da disponibilidade: dez testes aprovados após RED (nove falhos/um aprovado); implementada consulta pelo próprio ID, preservando filtros de Ativo. GREEN final com 358 aprovados, zero falhas/ignorados; build/formatação focada aprovados. Sem rota pública nova ou migration. Diff final aguarda revisão; estudo 22 atualizado.

Especificação em `docs/api/agendamentos-consistencia.md`; estudo offline em `docs/estudos/21-duracao-calendario-e-concorrencia.html`. Proteção somente em memória não atende à disputa entre instâncias. Pagamentos, conflito por cliente e crash permanecem fora deste recorte.

## Atualização de 29/10/2026 — edição de preço em revisão

- [x] Especificar `PATCH /api/Servicos/{id}/preco`, somente Admin e somente preço, com RED de 17 falhas/5 aprovados em 22 testes.
- [x] Após aprovação humana, implementar sem alterar os 22 testes aprovados. Preservar GET/POST e preços combinados/legados das reservas.
- [x] Verificar PostgreSQL isolado com teste complementar de service/repositório; suíte WSL com 272 aprovados, zero falhas/ignorados; build sem erros/avisos; formatação focada aprovada.
- [x] Revisar diff final e publicar: mantenedor confirmou commit/push `86a3e65`, sincronizado com o remoto em 10/12/2026.
- [ ] Completar o teste autenticado de edição pelo Swagger. Rota nova e rejeição 401 sem API key conferidas; cenário funcional automatizado aprovado. A aba atual não tem credenciais.

Nenhuma migration ou operação no banco Windows. Não há controle de versão para preços concorrentes nem teste da corrida entre edição e criação de reserva. Não encerrar pendências de checkout, revogação remota, pagamentos reais ou frontend por causa deste incremento. Contrato em `docs/api/servicos-preco.md`; estudo 18 atualizado com RED/GREEN, exemplos e exercícios.

Este documento organiza a evolução do backend até um MVP seguro, testado, utilizável pelo frontend e preparado para deploy. Ele deve ser atualizado sempre que prioridade, escopo ou estado de uma etapa mudar.

O roadmap não substitui o `CODEX.md`: o `CODEX.md` define como trabalhamos; este arquivo define o que ainda construiremos.

## Método de trabalho

O projeto tem aprendizado ativo como prioridade. Em cada etapa:

1. Definimos juntos o comportamento e os critérios de aceitação.
2. O agente explica os conceitos e divide o trabalho em seções pequenas.
3. O mantenedor escreve os testes e o código.
4. Os agentes revisam o diff e executam build, testes e lint.
5. Se houver falha, os agentes explicam a causa e orientam; o mantenedor corrige.
6. Antes da conclusão, o mantenedor revisa e aprova o diff e os riscos.

Nenhum agente escreve ou corrige código sem autorização explícita e pontual.

## Legenda

- `[ ]` Não iniciado
- `[~]` Em andamento
- `[x]` Concluído e aprovado
- `[!]` Bloqueado por risco ou decisão

## Estado atual — 26/09/2026

### Execução autônoma autorizada — 03/10/2026

- A autorização de implementação cobre o roadmap, mantendo TDD e materiais de aprendizado por assunto. Não pressupõe aprovação final dos diffs.
- Alvo de entrega: MVP local. Hospedagem ainda indefinida; preparar infraestrutura reproduzível sem publicar.
- Frontend consultado em `C:\Users\joset\www\barberapp-web`, somente para leitura. Jornadas existentes: cliente (cadastro/login/perfil/reservas/pagamento), barbeiro (agenda/expediente) e admin (serviços/profissionais/clientes/agendamentos/indicadores).
- O cliente HTTP atual do frontend não envia `X-API-Key`. A integração precisa preservar a chave em componente servidor, sem expô-la em variável pública ou navegador. Mudanças naquele repositório exigem escopo próprio.
- Pagamento real solicitado; provedor ainda não informado. Manter o mock claramente identificado até especificar e testar a integração escolhida.
- Refresh token, recuperação de senha, confirmação de email e invalidação no servidor ainda precisam de decisão; o alvo local não decide esses recursos automaticamente.
- Primeiro incremento: projeto unitário e invariantes de disponibilidade. RED válido: 14 casos, 10 falhas esperadas e 4 aprovados. Correção escrita depois do RED; build sem avisos/erros. GREEN bloqueado por Smart App Control (`0x800711C7`) ao carregar `BarberApp.Domain.dll`, confirmado nos eventos do Windows mesmo após recompilação fora do sandbox.
- A suíte de integração passou com 45 testes antes da alteração. Após a alteração, as falhas de carregamento não demonstram regressão funcional nem comprovam sucesso.
- Atualização de 03/10/2026: mantenedor executou a solução no próprio terminal e confirmou GREEN com 59 testes aprovados, zero falhas/ignorados. O bloqueio observado pelo agente permanece como limitação daquele ambiente.
- Relatório e estudo em `docs/execucao-roadmap.md` e `docs/estudos/01-disponibilidade-e-tdd.html`.

- A API está dividida em `Domain`, `Application`, `Infrastructure` e `API`.
- PostgreSQL, EF Core, Identity, JWT e Swagger estão integrados.
- A autenticação global por API key está implementada em uma branch de feature.
- A suíte de integração cobre API key, compatibilidade JWT, OpenAPI, configuração segura e bootstrap administrativo.
- A connection string sensível e a senha administrativa fixa foram removidas do estado atual dos arquivos rastreados; rotação dos valores expostos, tratamento do histórico e migração/validação da configuração local continuam pendentes.
- O frontend está parcialmente iniciado e ainda precisa orientar o fechamento do contrato do MVP.

## Etapa 0 — concluir a feature de API key com segurança

**Estado:** `[~] Em andamento`

**Objetivo:** remover segredos do código versionado, compreender integralmente a feature de API key e deixar a branch pronta para revisão e merge.

### Aprendizado

- Pipeline de middlewares do ASP.NET Core.
- Configuração do .NET e precedência das fontes.
- Variáveis de ambiente e Secret Manager.
- Diferença entre API key, JWT, autenticação e autorização.
- Rotação de credenciais expostas.
- Revisão segura de diff e histórico Git.

### Checklist

- `[x]` Testes da API key escritos e executados.
- `[x]` Middleware global implementado.
- `[x]` Contrato OpenAPI atualizado.
- `[x]` Documentação e exemplos atualizados.
- `[~]` Estudar o middleware e sua ligação no `Program.cs`.
- `[x]` Remover a connection string sensível da configuração versionada.
- `[x]` Remover a senha fixa do administrador do código.
- `[x]` Implementar bootstrap administrativo opt-in, fail-fast, idempotente e sem promoção automática.
- `[ ]` Migrar e validar os segredos locais/de deploy em variável de ambiente, Secret Manager ou cofre.
- `[ ]` Rotacionar todas as credenciais já expostas.
- `[ ]` Definir e executar o tratamento apropriado dos segredos no histórico Git.
- `[ ]` Garantir que arquivos locais sensíveis estejam ignorados pelo Git.
- `[ ]` Remover do diff arquivos de cache gerados por ferramentas.
- `[x]` Executar build e toda a suíte descoberta no estado atual.
- `[ ]` Corrigir o baseline e fazer `dotnet format --verify-no-changes` passar.
- Atualização de 24/10/2026 após 30ab1eb: limpeza dedicada somente dos dois trechos de espaços do Program.cs, formatter focado aprovado, build sem avisos/erros e 231 testes WSL aprovados, zero falhas/ignorados. Formatter global ainda acusa whitespace em outros arquivos legados, não alterados; checklist global permanece aberto. Estudo 15 em docs/estudos. Diff da limpeza aguarda revisão humana.
- `[ ]` Fazer varredura final de segredos no diff e nos logs.
- `[ ]` Apresentar diff e riscos para aprovação do mantenedor.
- `[ ]` Adicionar commit corretivo à branch.
- `[ ]` Fazer merge somente após aprovação explícita.

### Critério de conclusão

Nenhum segredo permanece em código/configuração versionada; credenciais expostas foram rotacionadas; testes passam; diff foi revisado e aprovado.

## Etapa 1 — ampliar a estratégia de testes

**Estado:** `[~] Em andamento — projeto unitário e integração PostgreSQL existem; cobertura restante ainda não concluída`

**Objetivo:** cobrir as regras centrais da barbearia, não apenas a infraestrutura de autenticação.

### Escopo

- Criar projeto de testes unitários.
- Testar entidades e transições de estado.
- Testar services com dependências isoladas.
- Testar validators.
- Ampliar integração para registro, login, roles, agenda e pagamentos.
- Adicionar integração com PostgreSQL real para comportamentos de persistência.

### Aprendizado

- xUnit e Arrange–Act–Assert.
- Testes unitários versus integração.
- Fakes, mocks, fixtures e isolamento.
- Testes determinísticos e testes de regressão.

### Critério de conclusão

Regras críticas possuem testes de sucesso, falha e limites; a saída confirma todos os testes descobertos e executados.

## Etapa 2 — corrigir regras e bugs do domínio

**Estado:** `[~] Em andamento — leitura publicada em cec172e; autorização do pagamento simulado em GREEN aguardando revisão do diff`

**Objetivo:** transformar suspeitas observadas na auditoria em testes reproduzíveis e correções pequenas.

Em 10/12/2026, após publicar a edição de preços, foram escritos testes para `PATCH /api/Agendamentos/{id}/cancelar`. RED focado: 19 casos, 13 aprovados e 6 falhas (esperado 403, recebido 204 para barbeiro sem vínculo correto e JWT sem role permitida). Após aprovação humana, correção mínima somente no controller: roles permitidas e GUID do vínculo de Barbeiro comparado com a reserva antes da mutação. Os 19 testes aprovados permaneceram intactos e passaram; suíte completa WSL com PostgreSQL isolado: 291 aprovados, zero falhas/ignorados. As recusas cobertas preservam estado, preço e metadados. Estudo 19: `docs/estudos/19-cancelamento-e-autorizacao.html`; contrato: `docs/api/agendamentos-cancelamento.md`. Próximo gate: revisão do diff final. Não resolve pagamento, reembolso, prazo de cancelamento, política de roles combinadas ou concorrência.

Atualização: cancelamento publicado em `92e3885`. Sobreposição teve RED com 27 casos, 14 falhas/13 aprovados; regras/testes aprovados pelo mantenedor. Correção mínima em AgendamentoService/AgendamentoRepository, mantendo os 27 intactos: duração de cada serviço, filtro de estados ativos na criação e Include do serviço. Consecutivos permitidos, conflitos ativos bloqueados e Cancelado/Concluido ignorados. Complemento PostgreSQL valida consultas e criação no service/repositórios em outra unidade de contexto, com rollback. GREEN WSL: 319 aprovados, zero falhas/ignorados; build sem erros/avisos. Formatter não acusa linhas novas/testes, mas 44 pendências legadas de whitespace do service permanecem. Duração histórica, virada de dia e concorrência são recortes separados. Estudo 20 e contrato `docs/api/agendamentos-sobreposicao.md`. Próximo gate: revisão do diff final, antes do commit/push pelo mantenedor.

### Riscos a investigar com testes

- Escopo de autorização no cancelamento de agendamentos por barbeiro.
- Consulta usada na atualização de disponibilidade.
- Duração usada para detectar sobreposição entre serviços diferentes.
- Uso de horário local em dados persistidos.
- Compatibilidade do identificador de fuso entre Windows e Linux.
- Consistência entre criação de usuário Identity e perfil de domínio.
- Nomes incorretos em entidades/contratos e impacto de compatibilidade.

### Critério de conclusão

Cada bug confirmado possui teste de regressão; correções passam sem alterar contratos de forma acidental.

## Etapa 3 — padronizar o tratamento de erros

**Estado:** `[~] Sigilo do pagamento mock publicado em 550cdac; sigilo do POST/Clientes em preparação; contratos globais/classificação500/ProblemDetails pendentes`

**Objetivo:** substituir `try/catch` repetido e exceptions genéricas por um contrato previsível.

### Escopo

- Exceções específicas de domínio/aplicação.
- Middleware global de erros.
- Respostas `ProblemDetails`.
- Mapeamento consistente para `400`, `401`, `403`, `404`, `409` e `500`.
- Testes do contrato de erro e proteção contra vazamento de detalhes internos.

### Critério de conclusão

Controllers não repetem tratamento genérico; erros esperados têm status e corpo estáveis; falhas internas não expõem stack trace ou segredo.

## Etapa 4 — completar os casos de uso exigidos pelo frontend

**Estado:** `[~] Beta local priorizada; auditoria/testes de jornada iniciados, implementação aguardando aprovação do RED`

**Objetivo:** implementar somente endpoints necessários às telas e jornadas reais.

### Possíveis lacunas a validar com o frontend

- Atualizar/desativar serviço.
- Atualizar/desativar barbeiro.
- Atualizar disponibilidade.
- Atualizar exceção de agenda.
- Concluir agendamento.
- Consultar status de pagamento.
- Paginar e filtrar agendamentos.
- Operações administrativas necessárias.

### Critério de conclusão

Cada tela do MVP possui os contratos necessários, com autorização e testes; nenhum CRUD foi criado sem caso de uso.

## Etapa 5 — garantir consistência e concorrência no banco

**Estado:** `[~] Parcialmente antecipada — admissão concorrente da agenda publicada em be6ee8a; demais operações ainda pendentes`

**Objetivo:** impedir inconsistências quando requisições concorrentes alteram os mesmos dados.

### Escopo

- Transações e limites da unidade de trabalho atual.
- Concorrência em reservas do mesmo horário.
- Índices e constraints de negócio.
- Idempotência em operações sensíveis.
- Migrations revisadas e reproduzíveis.
- Testes de integração com PostgreSQL.

### Critério de conclusão

Duas requisições concorrentes não criam reserva conflitante; migrations funcionam a partir de banco vazio; alterações destrutivas possuem plano seguro.

## Etapa 6 — decidir e completar a autenticação do MVP

**Estado:** `[ ] Não iniciado`

**Objetivo:** implementar somente os recursos de identidade necessários à primeira entrega.

### Decisões

- Refresh token entra no MVP?
- Haverá recuperação de senha?
- Email precisa ser confirmado?
- Tokens precisam de invalidação/logout no servidor?
- Qual política de bloqueio por tentativas será usada?
- Quais ações administrativas precisam de auditoria?

### Critério de conclusão

Fluxos escolhidos estão documentados, testados e não dependem de credenciais fixas ou configuração insegura.

## Etapa 7 — definir o escopo de pagamentos

**Estado:** `[~] Em andamento — Mercado Pago escolhido; conexão OAuth e proteção local implementadas; checkout/webhooks e revogação remota pendentes`

**Objetivo:** completar a integração Mercado Pago escolhida, mantendo pagamentos simulados claramente identificados até validar os gates para pagamentos reais.

### Decisões confirmadas — 03/10/2026

- Uma instalação por barbearia e uma única conta recebedora, pertencente ao dono. Repasse aos barbeiros é responsabilidade dele, fora do BarberApp.
- Provedor escolhido: Mercado Pago, Checkout Pro; conectar a conta pelo painel Admin via OAuth.
- Implementar primeiro em testes, sem cobranças reais. Meios de pagamento dependem da disponibilidade do provedor para a conta/checkout.
- Primeiro incremento de conexão: início OAuth implementado (API key, JWT, role, configuração, URL fixa, state, PKCE, ausência de segredos e no-store). RED no WSL: 14 falhas esperadas e 1 aprovado; GREEN da solução: 74 aprovados. Diff aguarda revisão. Callback, tokens e checkout real ainda não implementados.
- Incremento seguinte: validação do callback escrita após RED (17 falhas, 4 aprovações). Ajuste da representação de security e do teste aprovado pelo mantenedor. GREEN: 95 aprovados, zero falhas/ignorados; build sem avisos/erros. Troca de tokens e conexão real permanecem pendentes; diff aguarda revisão final. Material em `docs/estudos/03-callback-state-e-concorrencia.html`.
- 05/10/2026: especificação HTTP da troca de tokens adicionada, 16 casos (RED: 14 falhas esperadas e 2 aprovados). Não houve implementação. Opt-in de conexão proposto para preservar o contrato atual. Persistência protegida e falha de gravação ainda precisam de testes antes de implementar sucesso. Estudo em `docs/estudos/04-troca-de-tokens-e-falhas.html`.
- Atualização de 05/10/2026 após aprovação: troca de tokens e gravação criptografada implementadas; conexão opt-in e sandbox explícito. Testes de persistência/proteção/invariantes/driver indisponível e migration em PostgreSQL WSL: GREEN com 125 aprovados, zero falhas/ignorados; modelo sem mudanças pendentes. Nenhuma conta real ou cobrança. Migration ainda não aplicada ao banco da aplicação. Pendentes: status para painel, renovação, desconexão/revogação, reconexão concorrente e fluxo Checkout Pro/webhooks. Revisar diff antes de avançar. Estudo em `docs/estudos/05-protecao-de-tokens-e-persistencia.html`.
- Callback, armazenamento protegido, renovação/desconexão, criação do checkout, notificações assinadas e reconciliação serão incrementos separados.
- A política de confirmação/cancelamento de agendamento, prazo de pagamento e reembolso ainda precisa ser definida antes de automatizar essas transições.

### Decisões

- Mock ou gateway real no MVP?
- Qual provedor será usado?
- Webhook será necessário?
- Como garantir idempotência?
- Quando o agendamento muda de estado após o pagamento?
- Como serão tratados reembolso e conciliação?

### Pendência obrigatória — revogação remota, 24/10/2026

- `[!]` Não concluída: confirmar oficialmente o contrato de revogação aplicável ao OAuth Mercado Pago desta instalação. A pesquisa não confirmou endpoint suficiente; isso não prova que ele inexiste. Não copiar o endpoint do Mercado Livre presumindo compatibilidade nem criar mock que certifique um contrato inventado.
- Mantenedor autorizou avançar com Checkout Pro simulado, exigindo resolver a revogação depois. Ela permanece gate antes de pagamentos reais, não uma dívida encerrada pelo DELETE local. Responsável pelo acompanhamento: agente principal com decisão/revisão do mantenedor; não há data ou atendimento de suporte confirmado.
- Critérios para fechar: referência/confirmação oficial aplicável (host, autenticação, escopos, método, resposta e erros), testes RED/revisão/GREEN para resultado confirmado/incerto e persistência, documentação e revisão final. Eventual operação em conta real exige autorização separada. Não abrir ticket/enviar mensagens ao provedor automaticamente.
- Próximo recorte: preparar testes do Checkout Pro sem chamar conta real. Preferences e Orders são alternativas; Orders documenta X-Idempotency-Key, mas sua compatibilidade com OAuth/ambiente da instalação precisa ser validada, não presumida. Escolha técnica e regras de pagamento/estado do agendamento ainda em discussão, sem implementação ou teste novo nesta atualização. Estudo 16 em docs/estudos.

### Regras aprovadas e preço combinado — GREEN, diff em revisão, 24/10/2026

- Mantenedor aprovou: cliente pode pagar somente agendamento próprio futuro, Pendente ou Confirmado; não Cancelado/Concluido. Gerar checkout não altera aprovação do pagamento nem confirma reserva. Preço deve ser o combinado na criação do agendamento, não preço posterior do serviço.
- Histórico: testes iniciais de preço, campo adicional precoAgendado sem mudar significado de precoServico, mudança de cadastro/estado, body adulterado, centavos, preço inválido, mock e null para legado. RED focado 16 casos, 13 falhos/três aprovados; suíte então 247 casos, 234 aprovados/13 falhos. Mantenedor aprovou a especificação e null para legados.
- Implementado depois da aprovação, mantendo os 16 intactos. Novo construtor captura preço positivo na criação, DTO/controller expõem campo adicional; mock usa snapshot quando existe, preservando cálculo anterior somente para legado null. Nenhum checkout ou aprovação de dinheiro real. Frontend ainda não usa o novo campo.
- Novo teste PostgreSQL confirmou RED por coluna ausente antes de implementar; migration 20261024233033_AddPrecoAgendado, designer/snapshot/SQL: nullable numeric(10,2), sem default/backfill, constraint null ou positivo. PostgreSQL isolado confirma schema, INSERT legado sem campo, centavos entre contextos e rejeição de zero/negativo, com rollback dos dados. Não ensaia upgrade de dados históricos ou crash. Caracterização adicional de mock legado sem RED funcional próprio.
- GREEN completo WSL: 249 aprovados (22 unitários + 227 integração), zero falhas/ignorados; build sem avisos/erros, EF sem mudanças pendentes. Formatter acusa trechos legados de AgendamentoService/Agendamento/AppDbContext, preservados. Diff final e SQL precisam revisão; não aplicar ao banco local automaticamente. API recompilada depende da migration; Down perde preço registrado. Estudo 17 e procedimento docs/operacao/migracao-preco-agendado.md. Escolha Preferences/Orders, validade/reconciliação, legados no checkout e revogação remota continuam abertos.

### Critério de conclusão

O fluxo escolhido possui testes, idempotência e transições de estado claras; o mock não é confundido com integração de produção.

### Incremento de desconexão local — GREEN completo, diff em revisão, 24/10/2026

Após 9545462, mantenedor aprovou desconexão somente local e depois seus 17 testes. Implementado DELETE /api/integracoes/mercado-pago/conexao, Admin identificado + API key, 204 idempotente/no-store, remoção sem decifrar, invalidando tentativas OAuth de todos os admins. Renovação/callback/início de autorização em disputa: 409; falha ao excluir: 503 e preservação do estado. Nova autorização posterior permitida. Sem revogação remota, cobrança ou cancelamento de pagamentos.

Histórico RED focado WSL: 17 casos, 15 falhos por 404/rota ausente no OpenAPI e dois aprovados pela API key existente; suíte então com 230 casos, 215 aprovados/15 falhos. Testes aprovados preservados. Caso PostgreSQL adicional confirmou RED 404 antes de implementar; GREEN focado com os 18 aprovados. Teste relacional usa escopos diferentes na mesma transação/rollback, não crash/commit durável. Estudo 14 em docs/estudos.

Implementação sem migration/pacote novo: serviço de desconexão, contrato de remoção, EF SaveChanges, DI e controller; geração do cache trocada após escrita bem-sucedida. Entradas antigas ficam inacessíveis até expirar, não apagadas imediatamente. Início OAuth agora disputa a exclusividade local e pode responder 409 também durante callback/renovação; consumidores devem tratar esse conflito. Coordenação distribuída/atomicidade banco-cache e revogação remota permanecem pendentes.

GREEN completo WSL: 231 aprovados (22 unitários + 209 integração), zero falhas/ignorados, PostgreSQL isolado. Build sem avisos/erros; nove C# do recorte com formatação aprovada. Program.cs mantém duas violações de whitespace legadas confirmadas em HEAD, sem corrigi-las incidentalmente; lint incluindo esse arquivo continua falhando. Testes aprovados preservados; diff final aguarda aprovação. Nenhum banco/chave/backup real alterado, sem commit/push pelo agente.

## Etapa 8 — observabilidade, CI e deploy

**Estado:** `[ ] Não iniciado`

**Objetivo:** tornar a API operável em ambiente de homologação/produção.

### Escopo

- Health checks da API e PostgreSQL.
- Logs estruturados sem dados sensíveis.
- Correlation ID.
- CORS por ambiente.
- Rate limiting.
- HTTPS e reverse proxy.
- Dockerfile e configuração reproduzível.
- Pipeline de CI para build, testes, lint e varredura de segredos.
- Estratégia de migrations, backup e rollback.

### Critério de conclusão

Deploy de homologação é reproduzível, observável e validado; falhas de dependências aparecem nos health checks; CI bloqueia regressões.

## Etapa 9 — documentação e entrega do MVP

**Estado:** `[ ] Não iniciado`

**Objetivo:** fechar contratos, documentação e validação conjunta com o frontend.

### Checklist

- Swagger corresponde à implementação.
- README ensina configuração e execução sem expor segredos.
- `CODEX.md` e este roadmap refletem o projeto real.
- Arquivo `.http` funciona com configuração privada.
- Migrations constroem um banco vazio.
- Frontend valida as jornadas do MVP.
- Build, lint e testes passam no CI.
- Diff final e riscos são aprovados pelo mantenedor.

## Incremento em revisão — status local Mercado Pago (05/10/2026)

O incremento anterior foi revisado pelo mantenedor e enviado no commit `522e535`. Próxima especificação: GET Admin para consultar apenas status e metadados da conta única, sem ler tokens ou consultar o provedor. Estados: NaoConectado, Conectado e Expirado; expiração igual ao instante atual já conta como expirada.

RED no WSL: 16 casos, 13 falhas por rota/contrato inexistentes e três aprovados. Especificação aprovada pelo mantenedor; implementação sem alterar os testes, somente consulta/projeção local e contrato HTTP. GREEN: 141 testes da solução aprovados, zero falhas/ignorados, incluindo PostgreSQL; build sem avisos/erros e lint do recorte aprovado. Sem nova migration, chamadas externas ou pagamentos reais. Diff aguarda revisão final; estudo em `docs/estudos/06-status-local-da-conexao.html`. Renovação/desconexão, gestão de chaves, reconexão concorrente e checkout/webhooks continuam pendentes.

## Incremento em revisão — renovação manual (19/10/2026)

Status local aprovado e registrado em `86cba24`. Testes propostos para POST Admin de renovação: utilizar refresh protegido, rotacionar ambos os tokens, preservar conta/Admin/ambiente e retornar somente metadados após gravação. Bloquear configuração incompatível, conta trocada, credenciais locais inválidas e falhas externas sem vazamento ou retry automático.

RED: 26 falhas esperadas por rota ausente e dois aprovados. Testes aprovados pelo mantenedor; implementação mínima sem alterá-los. GREEN no WSL com PostgreSQL isolado: 169 aprovados (22 unitários + 147 integração), zero falhas/ignorados; build sem avisos/erros e lint do recorte aprovado. Serviço próprio de renovação, leitura protegida separada do status e transporte OAuth compartilhado. Sem migration, credenciais reais ou chamadas ao provedor. Diff final em revisão. Renovação automática, coordenação de operações simultâneas e recuperação após rotação remota sem persistência não estão resolvidas; permanecem gates antes de uso real. Estudo: `docs/estudos/07-renovacao-e-rotacao-de-tokens.html`.

## Incremento em revisão — concorrência local de credenciais (19/10/2026)

Renovação manual aprovada em `9f760ae`. Nove novos casos HTTP propõem primeira operação admitida com exclusividade até gravação/falha e rejeição imediata de concorrentes com 409 MercadoPagoOperacaoEmAndamento, sem segunda chamada externa. Abrange renovação/renovação, callback/callback e ambas as ordens mistas; preserva state do callback rejeitado antes do envio do código e permite consultar status.

RED funcional: oito falhas e um aprovado. Especificação aprovada e implementada sem alterar os testes: coordenador singleton com escopo descartável, consulta de state antes de admissão e consumo depois; proteção até concluir escrita/falha. GREEN no WSL com PostgreSQL isolado: 178 aprovados (22 unitários + 156 integração), zero falhas/ignorados; build sem avisos/erros e lint do recorte aprovado. Sem migration ou chamada real. Diff final em revisão. Escopo: uma instância da API. Coordenação distribuída, efeitos remotos incertos e recuperação de rotação sem persistência continuam pendentes. Estudo: `docs/estudos/08-concorrencia-e-ordem-das-operacoes.html`.

## Incremento em revisão — recuperação durável (20/10/2026)

Concorrência local aprovada em `0d485a8`. Mantenedor aprovou mudar a regra após resultado incerto e revisar testes conflitantes. Proposta: persistir RequerReautorizacao antes de enviar refresh; impedir chamada se o registro falhar; não apresentar credenciais incertas como Conectado; bloquear novas renovações até tokens novos serem salvos ou uma nova autorização ser concluída e persistida.

12 testes HTTP novos, um PostgreSQL novo e dois casos antigos evoluídos. RED: 191 executados, 177 aprovados/14 falhos. Especificação aprovada; implementação sem alterar esses testes. GREEN completo no WSL com PostgreSQL isolado: 191 aprovados, zero falhas/ignorados; build/lint do recorte aprovados e EF sem mudanças pendentes. Marcador persistido e limpeza junto dos novos tokens; migration `20261020213112_AddEstadoRecuperacaoMercadoPago` aplicada só ao banco de testes, com SQL revisado. Banco da aplicação inalterado; rollback exige avaliar perda da proteção. InMemory compartilhado verifica novo host, não crash real ou keyring. Coordenação distribuída e pagamentos completos permanecem pendentes. Diff final em revisão. Estudo: `docs/estudos/09-recuperacao-duravel-e-testes-vivos.html`.

## Definição de pronto do backend MVP

O backend será considerado pronto quando:

- não houver segredo versionado;
- autenticação e autorização estiverem testadas;
- casos de uso exigidos pelo frontend estiverem implementados;
- regras de agenda e pagamentos escolhidos tiverem cobertura;
- erros tiverem formato consistente;
- migrations forem reproduzíveis;
- CI, health checks e deploy de homologação funcionarem;
- documentação estiver atualizada;
- o mantenedor compreender e aprovar o diff final.

## Decisões de produto pendentes

1. Mercado Pago Checkout Pro e conta única do dono já foram escolhidos. Faltam validar contrato técnico, idempotência, notificações, conciliação/reembolso e gates de uso real; o fluxo atual de pagamento continua simulado.
2. Hospedagem ainda indefinida; alvo autorizado é o MVP local, sem deploy automático.
3. Refresh token, recuperação de senha, confirmação de email, logout com invalidação e bloqueio por tentativas ainda precisam de definição.
4. Jornadas do frontend foram consultadas em 03/10; falta fechar contratos e validar integração, incluindo a proteção da API key fora do navegador.
5. Confirmar operações administrativas indispensáveis e regras de pagamento/estado ainda não aprovadas, sem reabrir as regras de preço combinado e elegibilidade já registradas.

As decisões devem ser registradas aqui antes da implementação correspondente.

## Qualificação operacional local — 22/10/2026

Mantenedor confirmou backup, aplicação das duas migrations Mercado Pago no banco local, histórico de oito entradas/schema correto e status autenticado 200 NaoConectado. User Secrets inicializado por ele e API key local salva sem valor literal no histórico. Metadados Windows indicam duas chaves DPAPI e ACL de pasta restrita; não é validação completa de recuperação.

Seis DataProtectionProcessTests novos, com executável auxiliar exclusivo de testes, verificam persistência entre processos, cópia no mesmo contexto e rejeição por chave ausente/aplicação/propósito/ciphertext incompatíveis. Testes passaram de primeira por caracterizarem Data Protection já existente; sem RED artificial nem mudança da implementação da API. GREEN WSL: 197 aprovados (22 unitários + 175 integração), zero falhas/ignorados; lint dos dois novos C# aprovado. Material em docs/estudos/10-chaves-processos-e-limites.html. Diff aguarda revisão.

Ainda pendentes: round-trip com configuração efetiva da API Windows, permissões dos arquivos individuais, procedimento de backup/recuperação das chaves reais e efeito de mudança de identidade/caminho. O probe usa configuração explícita e keyring de teste; WSL não valida DPAPI. Não habilitar produção/conta real nem declarar o gate operacional concluído com esta prova parcial.

## Diagnóstico pelo contêiner da API — GREEN, diff em revisão (22/10/2026)

Mantenedor aprovou o diff do estudo 10. Depois forneceu log de inicialização confirmando diretório padrão do perfil e DPAPI usados pela API. Ainda não houve recuperação real de tokens.

Quatro testes novos especificam modo do auxiliar que inicializa o Program.cs com dependências isoladas, resolve o provider registrado pela API e preserva seu discriminador padrão. Testes em processos separados: mesmo content root recupera; outro root/propósito ou keyring vazio rejeita. Apenas configuração/chaves fictícias, sem implementação nesta fase.

WSL inicial: quatro falhas no modo ausente do auxiliar, antes da etapa criptográfica; não é bug comprovado do provider nem RED funcional da API. Suíte nessa fase: 201 executados, 197 aprovados/quatro falhos, zero ignorados. Após aprovação, implementação somente do auxiliar, sem alterar os quatro testes ou a API: WebApplicationFactory inicia Program.cs com dependências isoladas; provider/discriminador resolvidos de ApiServices. Sem provider efêmero ou SetApplicationName.

GREEN final: 201 aprovados (22 unitários + 179 integração), zero falhas/ignorados, PostgreSQL isolado. Build sem erros/avisos; formatação dos quatro C# aprovada. Cópia do runtime do auxiliar restrita a binários/metadados, sem appsettings, validada em configuração nova dos projetos de testes. Execução no perfil Windows e política de backup continuam gates separados, sem autorização automática para gerar/alterar chaves reais. Não executar o auxiliar contra o perfil real com este contrato. Estudo 11 atualizado; diff final em revisão.

## Perfil Windows — barreiras aprovadas e recuperação local relatada

Incremento anterior aprovado e publicado em 595e35e. Onze novos casos especificaram confirmação, propósito, destino/root, opções readonly e preservação de arquivos antes de adicionar modo de perfil ao auxiliar. Nenhum teste executa Protect/Unprotect com as chaves reais. A aprovação dos testes veio antes da implementação registrada abaixo; procedimento em docs/operacao/prova-keyring-windows.md e estudo 12.

Execução real só após GREEN/revisão, no Windows e mesmo contexto da API, com geração desabilitada também na proteção. Comparar metadados antes/depois, sem copiar/abrir XML. Recusar Linux para criptografia do perfil; inspeção de opções pode ser portável. Plataforma/links/races/recuperação e backup permanecem gates explícitos, não comprovados por falha de modo ausente.

Na fase inicial, especificação executada no WSL: 212 testes, 201 aprovados e 11 novos falhos por modo não suportado, zero ignorados, incluindo PostgreSQL isolado. Naquele momento nenhum teste chegava a inspecionar opções do modo novo; ainda não havia implementação. Não houve criptografia no perfil real.

Após aprovação humana, implementação restrita ao auxiliar e factory: validações antes de iniciar host, mesma configuração readonly para os três modos, sem sobrescrever padrões/discriminador, criação exclusiva do payload, recusa de plataforma não Windows para criptografia. Onze testes intactos passaram; suíte completa WSL: 212 aprovados, zero falhas/ignorados, PostgreSQL isolado. Build sem erros/avisos e formatação dos quatro C# aprovada. Naquela etapa não houve operação nas chaves reais ou mudança da API de produção; revisão do diff e execução Windows ainda eram os próximos gates. Não declarar backup, DPAPI ou recuperação de tokens validados só por esse GREEN.

Atualização posterior a d0bdd68: diff aprovado/publicado e autorizações separadas para inspeção e operação criptográfica. Mantenedor confirmou inspeção com geração false, proteção de texto fictício em destino novo e recuperação em outra chamada com código 0; duas chaves antes/depois e zero diferenças nos metadados observados. Gate de recuperação local desse texto/contexto atendido por evidência do mantenedor. Tentativa preliminar com arquivo já existente, de origem não estabelecida, não conta como prova nova. Registro detalhado no procedimento.

Permanecem abertos: backup/restauração das chaves/identidade DPAPI, crash, mudança de máquina/usuário/root, validade e recuperação de tokens reais, checkout/webhooks e integração remota. Comparação de metadados não é auditoria de identidade bit a bit nem garantia absoluta de imutabilidade. Esta atualização é apenas documental; testes não repetidos e arquivos temporários preservados, sem limpeza ou acesso às chaves pelo agente.

## Backup — opção 1 escolhida, mesma máquina/identidade

Após dbae6f7, mantenedor escolheu recuperação local no mesmo Windows/usuário, sem incluir formatação/troca de computador. Não há mudança arquitetural de DPAPI para outro mecanismo e não há autorização de exportar master keys.

Teste novo de caracterização (sem alterar quatro casos existentes) copia XMLs fictícios para backup, restaura em outra pasta e recupera via provider da API em outro processo, conferindo igualdade de bytes/quantidades e preservação dos originais. GREEN WSL: 213 aprovados (22 unitários + 191 integração), zero falhas/ignorados, PostgreSQL isolado; build sem avisos/erros e formatação aprovada. Sem RED funcional ou implementação nova de produção, sem chaves reais. Rotação/revogação histórica e DPAPI não são certificados por essa fixture.

Gate inicial: revisar diff/procedimento/estudo 13 antes de autorizar cópia real e definir destino fora de Git/temporário com ACL restrita. Keyring compartilhado pode incluir outros projetos; preservar todos os XMLs, inclusive revogações. Restaurar só em pasta isolada, não sobre o original. Verificar lendo o restaurado, não o perfil original. Procedimento em docs/operacao/backup-keyring-mesmo-windows.md.

Atualização de 24/10/2026, após publicação de 932921a: mantenedor autorizou especificamente ACL/cópia e alcance compartilhado, confirmou API parada e forneceu evidências de dois XMLs copiados e restaurados em diretórios privados separados, com integridade local confirmada. api-recuperar apontando o restaurado retornou Recuperado/saída 0, processo 3140 e identidade de contexto igual à anterior. Gate local atendido para texto fictício no mesmo Windows/usuário, não para desastre, mudança de identidade/máquina, tokens reais, crash ou pagamentos. ACL individual dos XMLs e comparação após a recuperação final não foram fornecidas. Nenhum original sobrescrito, configuração alterada ou artefato limpo; suíte anterior de 213 não repetida para documentação.
