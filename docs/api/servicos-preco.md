# Alteração do preço de serviço

## Conferência de 10/12/2026

Diff aprovado pelo mantenedor. A pedido dele, o agente executou novamente o recorte `FullyQualifiedName~ServicoPrice`: 23 aprovados, zero falhas/ignorados, com PostgreSQL isolado no WSL. O cenário HTTP cobre reserva anterior a 40, edição para 50.99 por Admin e nova reserva com o preço atualizado, preservando o combinado antigo e o legado nulo. O caso complementar cobre persistência pelo service/repositório no PostgreSQL. A suíte completa de 272 abaixo é evidência de 29/10; não foi repetida nesta conferência.

Build nativo sem erros/avisos. A primeira inicialização no sandbox não alcançou o banco Windows; a execução fora do sandbox iniciou a API com sucesso. No Swagger, a nova rota e seu contrato apareceram e um PATCH sem credenciais, usando identificador fictício, retornou 401 com `WWW-Authenticate: ApiKey`. A aba não continha API key/JWT; edição e reserva autenticadas pelo Swagger continuam pendentes. Nenhum cadastro ou reserva do banco Windows foi editado nesta conferência. O processo da API iniciado pelo agente foi encerrado ao terminar; não houve commit/push.

Implementação verificada em 29/10/2026 e diff posteriormente aprovado. Nenhuma migration é necessária. A API já iniciada precisa ser recompilada/reiniciada para expor a rota nova; o teste manual autenticado posterior à implementação ainda não foi realizado.

## Contrato

`PATCH /api/Servicos/{id}/preco`, com `Content-Type: application/json`, API key válida no header `X-API-Key` e JWT de usuário com role `Admin`.

```json
{ "preco": 50.99 }
```

Somente `preco` pertence ao DTO. Campos extras são ignorados pelo comportamento padrão de desserialização, sem editar outros atributos. O ID identifica um serviço existente; não se cria serviço nessa operação.

| Resultado | Comportamento |
| --- | --- |
| 200 | Resposta com `id`, `nome`, `descricao`, `preco` e `duracaoMinutos`, mantendo o contrato de `ServicoResponse`. |
| 400 | Body ausente/inválido, preço não positivo ou não representável em `numeric(10,2)`. |
| 401 | API key ausente; ou JWT ausente/inválido com API key válida. |
| 403 | API key inválida; ou JWT válido sem role Admin. |
| 404 | Admin autorizado informa serviço inexistente; ID sem formato GUID não corresponde à rota. |

O intervalo técnico é `0.01` a `99999999.99`, com até duas casas decimais significativas. Não há arredondamento de fração de centavo. Esse limite superior decorre do schema atual, não é uma recomendação de preço para o negócio. A validação se aplica à nova entrada HTTP, sem ampliar silenciosamente as regras do POST existente.

## Reservas e compatibilidade

- `precoAgendado` de reservas já criadas permanece com o valor combinado.
- `precoServico` nas respostas de agendamento continua representando o cadastro atual.
- Uma reserva criada depois da edição usa o novo preço do servidor.
- Registros legados sem preço histórico continuam com `precoAgendado: null`.
- Nome, descrição, duração e situação ativa do serviço não são alterados por esse PATCH.
- Não há pagamento ou confirmação de reserva como efeito dessa edição.

Não há ETag/controle de versão nessa operação. Edições simultâneas não têm proteção contra última gravação prevalecer. O isolamento entre edição e criação de reserva concorrentes não foi especificado nem validado neste incremento.

## Evidência e teste manual pendente

Os 22 testes HTTP aprovados permaneceram intactos: RED com 17 falhas de rota inexistente e 5 aprovados, depois 22 aprovados. Um caso PostgreSQL complementar usa service/repositório reais e leitura por outro contexto na mesma transação, valida centavos/limites e preserva preços antigos/nulos; os dados são revertidos. Suíte WSL: 272 aprovados, zero falhas/ignorados. Não comprova commit durável ou comportamento concorrente; a cobertura HTTP usa InMemory.

Após revisão do diff e reinício da API, em ambiente local com dados descartáveis:

1. Consulte e anote o preço do serviço e o `precoAgendado` da reserva de teste existente.
2. Com JWT de Admin e API key, execute o PATCH com preço diferente e confirme `200`.
3. Consulte a reserva original: `precoAgendado` deve permanecer; `precoServico` deve refletir o novo cadastro.
4. Com JWT de Cliente, crie outra reserva em horário livre e confirme que ela usa o preço novo.
5. Registre os resultados sem copiar Curl, headers de autenticação, chaves ou tokens para logs/chat. Toda reserva criada ocupa um horário; não cancele ou remova dados sem combinar a limpeza.

Não alterar o cadastro via SQL para simular o endpoint. Não realizar pagamentos reais. A revisão não presume autorização de commit/push: continuam a cargo do mantenedor.
