# Consistência do cadastro — GREEN aguardando revisão do diff

Recorte da etapa 2: `POST /api/Auth/registro` (cliente) e `POST /api/Barbeiros` (administrador cadastra barbeiro). O mantenedor aprovou os 20 testes e as duas regras após o RED; a implementação passou sem alterar os testes ou a fixture. Diff final ainda aguarda revisão, antes de commit/push pelo mantenedor.

## Evidência RED — 11/12/2026

Na fase somente testes, antes da implementação: WSL/PostgreSQL isolado com **20 casos, 12 aprovados, oito falhos, zero ignorados**. Suíte completa nessa fase: **378 casos, 370 aprovados, oito falhos, zero ignorados** (22 unitários aprovados; integração 356, com 348 aprovados/oito falhos). Os 358 anteriores passaram. Compilação normal, sem falha de carregamento ou de startup; as falhas injetadas foram atingidas conforme sinais da fixture.

| Grupo | Casos | Resultado no RED |
| --- | ---: | --- |
| Sucesso e login de cliente/barbeiro | 2 | Ambos passam |
| Recusa retornada por AddToRoleAsync | 2 | Ambos falham: estado novo permanece |
| Senha recusada pelo Identity | 2 | Cliente passa; barbeiro deixa registro residual |
| Falha após salvar perfil | 2 | Ambos falham: gravações permanecem |
| Falha antes de salvar Identity | 2 | Cliente passa; barbeiro deixa perfil já gravado |
| Cadastro repetido | 2 | Cliente passa; barbeiro deixa novo registro residual |
| Perfil Cliente anterior sem Identity | 1 | Falha: nova identidade/associação permanecem |
| Barreiras API key/JWT/role | 7 | Todas passam, sem modificar dados |

As oito falhas ocorreram na comparação do estado persistido com o anterior. Naquele RED, as asserções posteriores de ausência de sucesso/token ainda não haviam sido atingidas. Após a implementação, todas essas verificações passaram até o fim. A leitura dos controllers antigos também mostrou que resultados de atribuição de role eram ignorados.

Arquivos para revisão: `BarberApp.IntegrationTests/Identity/RegistrationConsistencyTests.cs` e `BarberApp.IntegrationTests/Infrastructure/RegistrationApiScenario.cs`. Hash SHA256 do teste: `07D6D2BC1A0C3DA7734ECB58CD6F9572F73910987B01056B58E7AB0938D7980C`; fixture: `9F19580C906FDC320BEDA12F2239FFB87F69652DEF99213B73B9290AC12476B5`. Formatação dos dois arquivos verificada. Revisor independente não identificou falso RED; reforçou o descarte da factory/schema em falha de setup, ajustado antes do RED completo final.

## Problema reproduzido antes da correção

No cliente, o Identity gravava o usuário, a associação de role era solicitada e só depois o perfil Cliente era persistido. O resultado de AddToRoleAsync não era conferido. Falhar no perfil deixava um login sem perfil; uma role recusada podia ser ignorada e o fluxo continuar até o token.

No barbeiro, a entidade de domínio era gravada primeiro. Se a criação do login fosse recusada, o controller apenas desativava o registro novo, embora o comentário falasse em deletar. A role também tinha seu resultado ignorado. Desativação não equivalia a desfazer o cadastro.

## Regra aprovada

- Cadastro bem-sucedido deixa usuário, role correta e perfil correspondente persistidos. Cliente conserva 200/AuthResponse; barbeiro conserva 201, Location, campos e vínculo BarbeiroId existentes. Login deve funcionar com o cadastro concluído.
- Se qualquer etapa falhar, não retornar sucesso/token do novo cadastro e não deixar novos usuários, associações de role ou perfis. Preservar os registros que já existiam, conferindo o estado em outro contexto.
- A recusa normal do Identity continua 400. API key e autorização Admin do cadastro de barbeiro preservam seus códigos existentes.
- Falhas de infraestrutura não recebem contrato novo neste recorte. O TestServer pode propagar a exceção atual; os testes capturam esse desfecho para conferir a persistência real, sem tratá-lo como sucesso. O tratamento HTTP global continua tarefa separada.

**Decisão explicitamente aprovada:** a falha de criação do login de barbeiro deve desfazer o registro recém-criado, inclusive impedir sobra inativa. Isso substituiu a compensação de somente desativar. Não remover perfis ou usuários antigos para fazer um cadastro novo passar.

Um perfil Cliente anterior, sem Identity correspondente, não deve ser apropriado automaticamente por novo cadastro com o mesmo e-mail. A especificação exige preservação desse perfil e ausência de nova identidade/token nesse caso. Reparo de legado terá fluxo próprio, se necessário.

## Como a evidência foi obtida

Testes HTTP com Identity/stores e repositórios reais em PostgreSQL isolado WSL. Cada cenário utiliza schema exclusivo do helper existente, restrito a banco de testes e socket local; nenhum teste opera o banco Windows. Identidades, senhas e JWTs são fictícios, sem chamadas remotas.

Falhas controladas: Identity rejeita senha, AddToRoleAsync retorna IdentityResult.Failed, gravação do usuário falha antes do save e gravação do perfil lança erro após um save real. O último caso permite observar que gravações anteriores não podem ficar confirmadas separadamente quando a operação falha. Sinais da fixture comprovam que as falhas foram atingidas, sem quebrar o startup.

Não comparar nem imprimir PasswordHash, tokens ou SecurityStamp em snapshots de falha. A verificação de registros anteriores não deve expor segredos em mensagens de asserção.

## Implementação

Os controllers delegam para `ICadastroUsuarioService`, mantendo rotas, autorização, DTOs de sucesso, Location e códigos 200/201/400. `ResultadoCadastro<T>` carrega o DTO concluído ou erros; não expõe tipos do Identity/EF na Application. Rejeição normal de criação do Identity preserva as descrições existentes; role recusada usa mensagem fixa. Login permanece no fluxo existente.

`CadastroUsuarioService` fica em Infrastructure/Identity, por depender do UserManager. Coordena os services de domínio, confere CreateAsync e AddToRoleAsync e usa o contrato `ITransacaoCadastroRepository`. Não acessa AppDbContext. Cliente anterior é consultado antes de criar nova identidade; encontrá-lo recusa o cadastro sem associá-lo. No barbeiro, não há mais DesativarAsync ou Delete compensatório para cadastro recusado.

`TransacaoCadastroRepository` concentra EF: inicia transação no mesmo AppDbContext scoped que os stores Identity e repositórios usam. Executa a operação e confirma somente se ResultadoCadastro.Sucesso. Sem commit, await using descarta a transação com rollback antes de retornar; o tracker é limpo quando não houve confirmação, para não reutilizar entidades não confirmadas. Limpar tracking não substitui rollback. O token de cliente é preparado dentro da operação, mas não retorna ao controller antes do commit. CancellationToken chega ao início/commit da transação; operações legadas sem esse parâmetro mantêm sua assinatura.

O cadastro exige provider relacional e rejeita transação externa já aberta: não faz commit ou rollback alheio, nem promete atomicidade com InMemory. A composição DI é scoped e não pode trocar os stores/repositórios por outros contextos sem rever a coordenação. Não há retries automáticos ou garantia sobre resultado de commit ambíguo.

## GREEN e revisão — 11/12/2026

- Os 20 aprovados passaram sem alteração; teste e fixture preservam os hashes registrados acima.
- Suíte completa WSL/PostgreSQL isolado: **378 aprovados, zero falhas/ignorados**, sendo 22 unitários e 356 de integração.
- Build: zero erros/avisos. Formatação focada aprovada nos oito arquivos de produção novos/alterados e nos dois de testes; git diff --check aprovado. Lint global legado continua pendente, sem nova execução global.
- Revisor independente não encontrou bloqueadores; nenhum teste adicional foi necessário neste recorte. Preservados os testes anteriores e as barreiras existentes.
- Sem migration, acesso ao banco Windows, leitura de segredos reais, staging, commit ou push. Diff final e material de estudo aguardam revisão humana.

## Fora deste incremento

- `PUT /api/perfil`: também grava Identity antes do domínio e pode deixar nomes divergentes; registrado para investigação posterior.
- Política de roles combinadas, normalização/migração de e-mails, confirmação de e-mail, refresh token e reparo automático do legado.
- Disputa entre dois cadastros simultâneos, crash e falha de commit/conexão ambígua; não generalizar testes de falhas controladas para essas garantias.
- Mudança de contratos públicos, endpoints novos ou migração de schema. Qualquer necessidade descoberta deve ser apresentada antes de implementação.
- A expiração informada no AuthResponse continua no cálculo legado de oito horas; este incremento não alinha esse campo à configuração do TokenService. Revisar essa coerência em recorte próprio, sem alterar silenciosamente o contrato durante esta correção.

Referências: [transações e limites de SaveChanges no EF Core](https://learn.microsoft.com/en-us/ef/core/saving/transactions) e [resultado de UserManager.AddToRoleAsync](https://learn.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.identity.usermanager-1.addtoroleasync?view=aspnetcore-10.0). `await` aguarda a operação; o chamador ainda precisa conferir seu IdentityResult.
