# Sigilo de erros na criação de cliente — implementação em revisão

Recorte da Etapa 3 em13/12/2026, após publicação de `550cdac`. Implementação autorizada após RED e aprovação dos 11 testes no pacote P0. Rota existente: `POST /api/Clientes`, legado público com API key, sem exigir JWT.

## RED focado confirmado

11 executados, sete aprovados/quatro falhos, zero ignorados. Nas falhas de consulta/inclusão em Testing e Development, controle positivo do logger,400/application/json/envelope passaram; a igualdade da mensagem genérica falhou na linha52. Duas consultas técnicas publicaram a frase de duplicado; duas inclusões publicaram o diagnóstico fictício. A recusa real de duplicado passou no seu cenário próprio.

O loop posterior de corpo/headers/logs e a verificação de ausência de novo perfil ainda não são alcançados nos quatro RED. São exigências para confirmar no GREEN. O perfil preexistente foi conferido no finally em todas as chamadas. Sete caracterizações passaram, incluindo201 semJWT, Location/GET autenticado, ausência deIdentity, validações e barreiras de API key. Compilação/startup funcionaram, sem novos avisos.

Arquivo final para revisão: `ClienteCreationErrorPrivacyTests.cs`, SHA256 `EFAA1A66C9388F3F6ADB4EE5163305B93EA1EBE8D206971B2DA7AEA1BCDC5337`, confirmado no workspace e no WSL. Revisor independente sem bloqueadores; nenhuma implementação ou teste anterior alterado.

Completo WSL/PostgreSQL isolado: **480 casos, 476 aprovados/quatro falhos, zero ignorados**;22 unitários aprovados e integração 458, 454 aprovados/quatro falhos. Todos os 469 anteriores passaram, incluindo consistência de cadastro/perfil com Identity. As quatro falhas pertencem apenas ao novo arquivo.

Formatação focada do arquivo final aprovada no WSL, sem edição automática. Próximo gate: aprovação humana da regra e dos 11 testes antes da implementação.

## Regra proposta e compatibilidade

Falhas inesperadas na consulta de email ou inclusão do repositório devem manter HTTP 400, application/json e somente o campo `mensagem`, com texto estável `Não foi possível cadastrar o cliente.`. Não publicar mensagem original, causa interna, tipos de exceção, stack trace ou marcadores privados fictícios do teste no corpo, headers ou registros capturados.

Email realmente cadastrado continua400 com `Já existe um cliente com este e-mail.`. Uma falha técnica de consulta pode trazer essa mesma frase, mas deve receber a mensagem genérica. A distinção futura deve usar tipo/resultado explícito, sem comparar Exception.Message.400 de falha interna continua dívida de compatibilidade;500/ProblemDetails exige recorte de migração separado.

Preservar sucesso 201, DTO com id/nome/email/telefone e Location resolvendo para o perfil criado. O POST cria perfil de domínio sem Identity nem JWT: não o converter silenciosamente em /api/Auth/registro. Preservar validações de nome/email/telefone com400/erros,401 sem API key e403 com chave inválida. O GET via Location é verificado com JWT válido, sem ampliar regras de autorização neste recorte; não há novo teste separado para404 de GET.

## Preparação e evidências a coletar

Fixture HTTP com EF InMemory exclusivo, configuração/JWT fictícios, bootstrap desabilitado, Data Protection efêmero e HTTP externo proibido. Decorador de IClienteRepository injeta falhas em consulta/inclusão e delega demais operações ao ClienteRepository real. Testes de falha em Testing/Development; logger capturador registrado depois de ClearProviders, com controle positivo antes das asserções do corpo.

A falha de consulta usa a frase de duplicado em uma exceção técnica com causa fictícia; a falha de inclusão usa diagnóstico fictício. Um cenário separado prepara duplicado real. Clientes preexistentes são comparados em contexto fresco no finally. O defeito pode interromper o teste na mensagem antes das verificações completas de sigilo: não afirmar êxito dessas verificações até o GREEN.

O capturador observa mensagem formatada, estado e Exception.ToString, mas não conteúdo de log scopes (BeginScope retorna null). A prova fica limitada aos canais efetivamente capturados; não generalizar a scopes ou logs de produção. Nos testes de falha, a verificação de ausência de novo perfil também está depois da mensagem e pode não ser alcançada no RED.

Falha de inclusão é injetada antes da gravação; ausência de novo perfil nesse cenário não comprova rollback depois de um SaveChanges real. Não prometer transações/atomicidade, unicidade concorrente de email ou SQL PostgreSQL com InMemory.

## Reutilização e limites

ClienteService.CriarAsync também é usado pelo cadastro autenticado, que já possui prechecagem de perfil e transação própria. Preservar esse fluxo e seus testes aprovados. Atualização de perfil usa outros métodos; não refatorá-los como efeito colateral. A suíte completa deve detectar regressões de contratos/consistência anteriores.

Este recorte não certifica outras rotas, logs de produção, autorização dos GETs de cliente, normalização de email, novo fluxo de cadastro ou configuração privada. Nenhum segredo real, banco Windows ou conta externa envolvido. Material de estudo: `docs/estudos/29-cadastro-legado-e-erros.html`.

## GREEN após aprovação — 13/12/2026

ClienteOperacaoException selada tem construtor privado e fábrica EmailJaCadastrado com mensagem fixa. ClienteService lança esse tipo apenas na duplicidade conhecida; ClientesController captura o tipo e sanitiza todas as demais falhas sem registrar detalhes. Sem comparar texto de exceção, alterar GETs, banco ou cadastro Identity.

11/11 focados e481/481 completos (22 unitários +459 integração), zero falhas/ignorados, no WSL/PostgreSQL isolado. Build sem avisos/erros. Hash aprovado preservado; todas as asserções passaram, inclusive corpo/headers/logs e ausência de novo perfil antes não alcançados. Limites de scopes, falha antes de salvar e concorrência permanecem. Os parágrafos RED anteriores são históricos. Próximo gate: revisão final do diff/riscos; commit e push manuais.
