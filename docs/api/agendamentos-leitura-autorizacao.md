# Leitura da agenda — GREEN em revisão

Atualização: diff aprovado e publicado pelo mantenedor em `cec172e`, sincronizado com o remoto. O gate de revisão mencionado no registro anterior está atendido.

Recorte de 12/12/2026, após publicação de `2137725`. Mantenedor aprovou as regras e os 29 testes após o RED. Correção mínima implementada sem alterar os testes aprovados. GREEN focado: **29 aprovados, zero falhas/ignorados**. Completo WSL/PostgreSQL isolado: **442 aprovados (22 unitários + 420 integração), zero falhas/ignorados**. Build explícito sem avisos/erros e formatação focada de controller/teste aprovada. Diff final aguarda aprovação humana.

## Implementação

Somente os GETs da lista e do detalhe receberam `[Authorize(Roles = "Admin,Cliente,Barbeiro")]`. A role permite entrar na ação; as verificações existentes de propriedade do Cliente e vínculo do Barbeiro continuam necessárias para limitar quais reservas podem ser lidas.

Na lista, a resposta 400 foi mantida quando BarbeiroId não está presente. Quando está presente, Guid.TryParse e a recusa de Guid.Empty com 403 precedem a consulta. No detalhe, a mesma validação permite comparar o GUID convertido ao BarbeiroId da reserva. Isso aceita representações equivalentes em maiúsculas e evita a exceção do parsing na lista.

O ajuste ficou somente no controller, onde já estavam as decisões HTTP de autorização; não exige novo serviço, migration, pacote ou configuração. Não altera os POST/PATCH, o endpoint público de horários, formato/preços do DTO ou política de combinação de roles. Revisor independente não encontrou bloqueadores ou risco novo que exigisse ampliar os testes neste incremento.

## Histórico RED

Focado: **29 executados, 22 aprovados, sete falhos, zero ignorados**. As quatro combinações sem role/role desconhecida nas duas rotas receberam 200 em vez de 403. Lista com Guid.Empty recebeu 200 em vez de 403; lista com GUID malformado propagou FormatException em Guid.Parse no controller; detalhe com GUID equivalente em maiúsculas recebeu 403 em vez de 200. Esta exceção foi observada no TestServer, sem atribuir um status HTTP 500 que não foi retornado ali.

Suíte completa WSL/PostgreSQL isolado na fase RED: **442 casos, 435 aprovados, sete falhos, zero ignorados** (22 unitários aprovados e 420 integração, 413 aprovados/sete falhos). Todos os 413 casos anteriores passaram; as sete falhas eram dos testes novos.

Compilação e startup funcionaram; o finally da requisição conferiu todas as reservas em contexto fresco inclusive nos casos RED. Os 22 casos novos que passaram preservam comportamentos válidos. O aviso xUnit2031 da primeira compilação foi eliminado pelo overload equivalente de Assert.Single antes da aprovação dos testes, sem alterar a especificação; a execução completa recompilou sem esse aviso. Arquivo aprovado SHA256 `60F78F84D0619C2C019C8317379143EFBCF1E29FF0C954D72D2ABB5CA3C11D0F`. Naquela fase, nenhuma implementação ou teste anterior havia sido alterado.

## Problema observado na análise

Antes da correção, `GET /api/Agendamentos` e `GET /api/Agendamentos/{id}` exigiam autenticação JWT, mas não possuíam allowlist de roles. Na lista, qualquer role que não fosse Admin/Barbeiro caía no fluxo Cliente. No detalhe, um JWT sem role Cliente/Barbeiro passava sem conferir vínculo, podendo receber dados da reserva. Saber um email ou ID não deve substituir autorização.

Na lista de Barbeiro, claim malformada chegava a Guid.Parse. No detalhe, comparação de GUID como texto recusava o mesmo identificador em maiúsculas. O RED confirmou esses comportamentos, sem falha de inicialização.

## Regras aprovadas

- Somente Admin, Cliente e Barbeiro podem usar essas duas leituras. JWT sem role ou com role desconhecida recebe 403, mesmo contendo email e vínculo conhecidos.
- Admin mantém lista completa e acesso ao detalhe. Cliente mantém somente suas reservas. Barbeiro mantém somente reservas vinculadas ao seu identificador.
- GUIDs equivalentes, inclusive maiúsculas, representam o mesmo vínculo. A regra é identidade, não igualdade textual.
- Preservar 400 e a mensagem atual da lista de Barbeiro sem claim. No detalhe, claim ausente continua 403. Não uniformizar esses contratos nesta tarefa.
- Claim presente malformada ou Guid.Empty recebe 403, sem dados da reserva. Para a lista, isso substitui a exceção de parsing ou sucesso com lista vazia; essa mudança foi aprovada junto da especificação.
- Cliente sem perfil mantém 404 na lista e 403 no detalhe de uma reserva existente. Cliente/Barbeiro de terceiros continuam recebendo 403 no detalhe.
- Preservar 401 sem API key/JWT, 403 com API key errada, 404/mensagem no detalhe inexistente consultado pelo Admin e estrutura/valores dos resultados válidos.
- Leituras não modificam as reservas. O endpoint `GET /api/Agendamentos/horarios-disponiveis` continua fora da restrição de roles; API key global continua aplicável.

## Preparação e limites

`AgendamentoReadAuthorizationTests` usa HTTP real no host de testes, repositórios da aplicação e EF InMemory exclusivo por cenário. Três reservas distinguem cliente e barbeiro corretos de terceiros. Tokens são assinados com chave fictícia; não há login com credencial real nem chamada remota. A fixture compara o estado em novo contexto após a leitura, no finally da chamada, inclusive quando ela lança exceção.

O InMemory é adequado para observar o pipeline de autorização e os conjuntos retornados neste recorte. Não comprova SQL, concorrência, constraints ou transações PostgreSQL; esses riscos não serão apresentados como cobertos aqui. Nenhuma migration ou banco local da aplicação envolvido.

Roles combinadas, divergência JWT/roles persistidas, revogação, perfis inativos, enumeração de IDs por usuários já autorizados, contrato global de erros e outras rotas estão fora do recorte. A correção não altera o formato do AgendamentoResponse nem os significados de precoServico/precoAgendado.

O hash aprovado permanece intacto no GREEN. Formatação focada de controller/teste aprovada no WSL, sem correção automática; o lint global mantém pendências legadas fora deste incremento. Nenhuma inspeção visual do estudo HTML foi executada pelo agente. Gate dos testes/regras atendido pelo mantenedor; próximo gate: apresentar diff/riscos e aguardar aprovação humana antes de considerar a mudança pronta. Material de estudo: `docs/estudos/26-leitura-da-agenda-e-autorizacao.html`.
