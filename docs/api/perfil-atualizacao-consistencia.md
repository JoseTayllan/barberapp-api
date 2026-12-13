# Atualização de perfil — GREEN aguardando revisão do diff

Atualização de 12/12/2026: mantenedor aprovou o diff e publicou `d14e679`, sincronizado com o remoto. As referências históricas abaixo a revisão/commit pendentes estão atendidas; não houve migration da correção. O recorte seguinte é a expiração informada no AuthResponse.

Recorte de 12/12/2026, após publicação do cadastro consistente em `1ae1cb9`: `PUT /api/perfil` para usuário autenticado com role única Cliente ou Barbeiro. O mantenedor aprovou os 23 testes e a regra para vínculos ausentes após o RED. Implementação validada sem alterar teste/fixture; diff final aguarda revisão antes do commit/push pelo mantenedor.

## RED e arquivos para revisão

Histórico anterior à implementação, WSL/PostgreSQL isolado: **23 executados, 13 aprovados, dez falhos, zero ignorados**. Completo nessa fase: **401 casos, 391 aprovados, dez falhos, zero ignorados** (22 unitários aprovados; integração com 379 casos, 369 aprovados/dez falhos). Os 378 anteriores passaram. Compilação normal; sinais da fixture confirmaram as etapas esperadas. Os REDs falharam na comparação do estado persistido: o nome novo permanecia no Identity. Asserções posteriores ainda não haviam sido atingidas; agora passaram até o fim no GREEN.

| Grupo | Casos | Resultado no RED |
| --- | ---: | --- |
| Sucesso Cliente/Barbeiro, GET e login | 2 | Passam |
| IdentityResult recusado | 2 | Passam |
| Falha antes de salvar Identity | 2 | Passam |
| Falha após salvar Identity | 2 | Falham |
| Falha antes de salvar domínio | 2 | Falham |
| Falha após salvar domínio | 2 | Falham |
| Cliente ausente/BarbeiroId nulo ou inexistente | 3 | Falham |
| API key/JWT/usuário inexistente | 4 | Passam |
| Campos extras e claims de vínculo forjados | 2 | Passam |
| Caracterização de Admin sem domínio | 1 | Passa |
| Telefone de barbeiro que excede limite persistido | 1 | Falha |

Teste: `BarberApp.IntegrationTests/Identity/ProfileUpdateConsistencyTests.cs` (SHA256 `2DB599E94C124AB637942F9F2F8082E6CA81F8F86A417C4642AB44AD7FB456FB`). Fixture: `BarberApp.IntegrationTests/Infrastructure/ProfileUpdateApiScenario.cs` (SHA256 `3C213399D3BD0031B4BE02455FD1A1F4A53BA5B5E7DB832CD45F2CC3221DF53A`). Hashes preservados antes/depois da implementação. Revisor independente não encontrou falso RED de setup nem bloqueador na correção.

## Problema reproduzido antes da correção

PerfilController alterava NomeCompleto e executava UserManager.UpdateAsync antes de chamar ClienteService.AtualizarAsync ou BarbeiroService.AtualizarNomeAsync, sem transação abrangendo a operação. Falha no perfil deixava o nome do Identity atualizado e o domínio antigo; falha depois da gravação final deixava alterações apesar da operação recusada.

Quando Cliente não existia ou BarbeiroId apontava para registro inexistente, o erro era lançado depois da atualização do Identity. Se BarbeiroId era nulo, o controller pulava a atualização do domínio e podia responder 200 com os novos valores.

## Regras aprovadas

- Sucesso preserva 200 e os campos de PerfilResponse: id, nomeCompleto, email, telefone e roles. Nome/telefone do domínio e nome do Identity devem refletir a edição. Um GET posterior com o mesmo token lê os dados atuais; o login continua funcionando.
- Recusa retornada por UserManager.UpdateAsync preserva o estado anterior e o contrato 400/erros já existente.
- Falha antes ou depois de salvar Identity ou perfil deve preservar os dados anteriores de ambos, sem resposta de sucesso. Perfis, vínculos, roles, e-mails e registros de outros usuários não devem ser modificados como efeito colateral.
- Falha real de persistência também não pode deixar só o nome atualizado: telefone de barbeiro que não cabe no varchar(20) deve ser recusado sem edição parcial. Não obriga uma validação nova nem exige um SQLState específico; rejeição antecipada válida pode satisfazer a mesma regra.

O caso do telefone usa 21 dígitos sem falha injetada. Demonstra a edição parcial nesse cenário; não verifica o SQLState da exceção e, sozinho, não prova um código específico como 22001.
- A seleção do alvo usa NameIdentifier autenticado, e-mail e BarbeiroId do usuário carregado do banco. Campos extras do body ou claims adicionais de e-mail/BarbeiroId não podem redirecionar a edição.
- API key, JWT e o 404 para usuário inexistente mantêm suas barreiras atuais.

**Decisão explicitamente aprovada:** Cliente sem perfil, ou Barbeiro com BarbeiroId nulo/inexistente, tem a edição recusada sem alterar o Identity nem criar/adotar perfil automaticamente. Isso substitui o 200 indevido no caso de vínculo nulo. Na implementação, vínculos ausentes retornam 400/erros, com mensagem fixa; usuário inexistente mantém 404/mensagem. Não é mudança global do contrato de erro de infraestrutura.

## Admin sem perfil de domínio

Há caracterização do comportamento existente: Admin pode atualizar seu nome no Identity, com 200; não passa a ter perfil Cliente/Barbeiro. O PUT hoje ecoa o telefone da requisição, mas não o persiste em perfil; o GET retorna telefone vazio. Preservar essa diferença nesta correção não significa considerá-la uma política de produto ideal. Persistência de telefone de Admin exige decisão própria.

## Evidência e limites

GREEN final WSL/PostgreSQL isolado: **401 aprovados (22 unitários + 379 integração), zero falhas/ignorados**. Focado: os 23 aprovados passaram sem alteração. Build com zero erros/avisos. Formatação verificada no controller, Program, três C# novos e nos dois aprovados de teste/fixture, saída zero; git diff --check aprovado. Lint global legado continua pendente, sem nova auditoria global.

## Implementação e divisão de camadas

`PerfilController` delega o PUT para `IAtualizacaoPerfilService`, passando NameIdentifier e flags derivadas de User.IsInRole. Não usa campos extras do body para autorização. ResultadoAtualizacaoPerfil contém PerfilResponse ou erros/indicação de usuário ausente; não expõe Identity, EF ou status HTTP na Application. O controller preserva 200/PerfilResponse, 404 do usuário e 400/erros. GET e PATCH de senha não foram alterados; login também permanece no fluxo existente.

`AtualizacaoPerfilService` em Infrastructure/Identity carrega o usuário, confere previamente o perfil Cliente ou vínculo de Barbeiro, verifica UpdateAsync e chama os services existentes para alterar nome/telefone. Usa e-mail/BarbeiroId do usuário persistido; flags devem vir de claims autenticadas, nunca do body. Mantida a precedência legada Cliente sobre Barbeiro, sem declarar política nova de roles combinadas.

O service reutiliza `ITransacaoCadastroRepository`, sem criar outro mecanismo nem acessar AppDbContext. O limite transacional scoped já publicado envolve leitura, Identity, domínio e construção do resultado; confirma somente resultado.Sucesso. Recusa ou exceção desfaz alterações não confirmadas no descarte e limpa tracking. Desanexar tracking não substitui rollback. O DTO só chega ao controller após o commit; nenhum reparo automático de perfil ou gravação compensatória.

O mecanismo exige banco relacional e transação própria, recusando provider não relacional ou transação externa. Stores/repositórios devem compartilhar o mesmo contexto scoped. CancellationToken é propagado até o início/commit; operações legadas mantêm suas assinaturas. Isso não garante recuperação de commit ambíguo ou controle de concorrência de toda a edição.

Nenhuma migration, dependência nova, alteração de schema, leitura de segredo real ou operação no banco Windows. Revisor independente não encontrou bloqueadores ou justificativa para testes adicionais. Diff final aguarda revisão humana; sem staging, commit ou push pelo agente.

Testes HTTP com PostgreSQL WSL em schema exclusivo por cenário, Identity/stores/repositórios reais e dados fictícios. Verificação em contexto novo, independente do pedido, incluindo metadados e registros anteriores de outros usuários. Sem hashes, senha, token ou SecurityStamp em snapshots de asserção.

As falhas simuladas são armadas após inicialização/seed e identificam a entidade-alvo, sem depender da ordem ou contagem de SaveChanges. Sinais da fixture confirmam que a etapa pretendida foi atingida. Erro antes da inicialização não conta como RED funcional.

Não será escolhido novo contrato HTTP global para falhas de infraestrutura. Uma exceção propagada pelo TestServer pode ser capturada para conferir o banco; se houver resposta, ela não pode indicar sucesso. Não generalizar essa captura para uma política adequada de erro em produção.

Fora deste recorte: roles combinadas ou roles do JWT divergentes do banco, mudança/normalização de e-mail, criação/reparo automático de perfis, política para perfil inativo, alterações simultâneas, crash, commit ambíguo, expiração de tokens e mudanças no PATCH de senha. Nenhuma migration ou operação no banco Windows nesta fase.
