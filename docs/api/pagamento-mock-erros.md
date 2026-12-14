# Sigilo de erros do pagamento simulado — GREEN em revisão

Atualização: diff aprovado e publicado pelo mantenedor em `550cdac`, sincronizado com o remoto. Os gates de revisão final mencionados no registro anterior foram atendidos.

Primeiro recorte da Etapa 3 especificado em 12/12/2026, após publicação de `c8c97d8`. Em 13/12/2026 o mantenedor aprovou a regra e os 14 testes. Correção mínima implementada com o arquivo aprovado intacto; diff final ainda exige revisão humana. Rota existente: `POST /api/Pagamentos/{agendamentoId}`. Gateway, credenciais e diagnósticos da fixture são fictícios; sem conta externa ou cobrança real.

## Implementação e GREEN — 13/12/2026

Criado PagamentoOperacaoException na Application: classe selada, construtor privado e três fábricas com as mensagens fixas de agendamento inexistente, serviço inexistente e pagamento já processado. PagamentoService usa esse tipo somente para essas recusas já conhecidas, preservando os textos anteriores.

PagamentosController captura esse tipo primeiro e mantém400/envelope mensagem. A captura geral posterior não usa a mensagem nem registra a exceção original: devolve somente `Não foi possível processar o pagamento.`. Uma falha técnica com a mesma frase do duplicado continua desconhecida, pois a distinção usa tipo. Sem middleware global, pacote, DI, migration, nova regra de estado/prazo ou alteração de gravações/preços/mock.

Os mesmos 14 testes passaram, zero falhas/ignorados. As verificações de corpo/headers/logs que antes não eram alcançadas no RED agora foram executadas e passaram, com controle positivo do capturador ativo. Isso valida os cenários simulados; não certifica logs de produção ou outras rotas. Revisor independente sem bloqueadores ou risco concreto novo que exigisse ampliar a matriz.

Completo WSL/PostgreSQL isolado: **469 aprovados (22 unitários + 447 integração), zero falhas/ignorados**. Build explícito sem avisos/erros; formatter verify-no-changes dos três arquivos de produção e do teste aprovado. Lint global legado continua separado. Teste aprovado preserva SHA256 `37AD6299AD8211A6685C2F79AE7BB6383F4AF67AEC4C669911543243F7F5DA97`; nenhum teste anterior alterado.

## Histórico RED — 12/12/2026

14 executados, seis aprovados/oito falhos, zero ignorados. Os oito faults (gateway/consulta/inclusão/atualização, em Testing e Development) passaram por controle positivo de logs, status 400, application/json e envelope mensagem; falharam somente na igualdade da mensagem esperada. Em seis respostas apareceu o marcador fictício do diagnóstico original; em duas consultas técnicas apareceu a mesma frase de negócio usada em pagamento duplicado. O duplicado real mantém seu teste próprio aprovado.

O loop posterior que exige ausência de marcadores/tipos/stack em corpo, headers e logs não era alcançado nesses oito RED. Seu êxito foi confirmado no GREEN focado, sem confundir controle ativo com prova de ausência. Os snapshots de reservas no finally e os seis contratos de caracterização passaram. Compilação/startup funcionaram, sem novos avisos.

Completo WSL/PostgreSQL isolado: **469 casos, 461 aprovados/oito falhos, zero ignorados** (22 unitários aprovados; integração 447, 439 aprovados/oito falhos). Todos os 455 anteriores passaram. Arquivo final executado no WSL mantém SHA256 `37AD6299AD8211A6685C2F79AE7BB6383F4AF67AEC4C669911543243F7F5DA97`, confirmado também no workspace. Nenhuma implementação ou teste anterior alterado.

Formatação focada do arquivo final aprovada no WSL na fase RED, sem edição automática. Aprovação humana dos 14 testes e da mensagem genérica foi atendida antes da implementação.

## Regra aprovada e compatibilidade

Uma falha inesperada do gateway ou da consulta/inclusão/atualização do repositório não deve divulgar dados internos. Neste primeiro passo, a resposta permanece HTTP 400, `application/json`, com apenas `mensagem` e o texto estável `Não foi possível processar o pagamento.`. Nenhuma mensagem original de exceção, inner exception, stack trace, tipo interno ou marcador privado da fixture deve aparecer no corpo, nos headers ou nos registros capturados.

400 é uma limitação do contrato legado para falhas internas, não a classificação final desejada. Mudar para 500/ProblemDetails exige avaliar compatibilidade e versionamento em recorte próprio. Não declarar tratamento global de erros concluído. Foi consultado o código do cliente HTTP do frontend, somente leitura: usa Accept application/json, extrai mensagem/title e preserva o status na exceção de aplicação. Isso orienta a preservação do envelope; não equivale a validação ponta a ponta.

Recusas de negócio conhecidas mantêm o contrato atual. Em particular, pagamento já aprovado continua 400 com a mensagem atual, sem novo pagamento ou nova chamada ao gateway. Resultado esperado do gateway com Sucesso=false continua 200/Recusado; isso não é uma exceção inesperada. Sucesso 200,404 de reserva inexistente,403 de terceiro e401 sem JWT também são caracterizados.

A implementação distingue recusa conhecida por tipo explícito, sem comparar exception.Message para decidir o status nem permitir mensagem arbitrária no novo tipo. Não substituir essa distinção por busca de texto em uma exceção genérica.

## Preparação dos testes

Matriz proposta: falha no gateway e em três operações de IPagamentoRepository, em Testing e Development; seis caracterizações dos contratos existentes. EF InMemory exclusivo por cenário, JWT/configuração fictícios, bootstrap desabilitado, gateway observável e HTTP externo proibido. Decorador de repositório usa implementação real nos demais métodos; lançar DbUpdateException no teste não comprova uma falha real do PostgreSQL.

O capturador de ILoggerProvider deve ser registrado explicitamente depois de ClearProviders da factory. Um registro de controle positivo comprova que ele está ativo antes de avaliar ausência de marcadores. A captura examina mensagens, estado e exceção em memória; ausência de logging não deve ser vendida como prova de sigilo. Não imprimir tokens, cabeçalhos de credenciais ou dados privados.

As reservas são relidas em contexto fresco após chamadas. Não exigir rollback nem zero pagamentos nas falhas inesperadas: o serviço atual pode salvar Pendente antes de chegar ao gateway ou falhar na atualização posterior. Atomicidade, resultado remoto incerto, idempotência e concorrência ficam separados. A mensagem genérica não orienta retentativa automática.

## Limites e próximo gate

Testes limitados ao caminho HTTP do pagamento simulado; não certificam outras rotas, logs de produção, SQL, observabilidade completa, crash, reembolso ou dinheiro real. O comportamento deve ser seguro também em Development, sem exigir mudança de ambiente para esconder detalhes.

Próximo gate: revisar diff/riscos com o mantenedor. Aprovação dos testes não presume aprovação final, commit ou push. Nenhuma conta real, configuração sensível, banco Windows ou cache alterado. Material offline: `docs/estudos/28-erros-inesperados-e-compatibilidade.html`.
