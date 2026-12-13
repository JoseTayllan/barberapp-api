# Autorização do pagamento simulado — GREEN em revisão

Atualização: mantenedor aprovou o diff e publicou `c8c97d8`, sincronizado com o remoto. As referências abaixo a revisão pendente descrevem a fase anterior.

Recorte de 12/12/2026, após publicação de `cec172e`. Mantenedor aprovou a regra e os 13 testes após o RED; correção mínima implementada sem alterar a especificação aprovada. Rota existente: `POST /api/Pagamentos/{agendamentoId}`. Tudo permanece simulado, sem cobrança real ou conta conectada neste recorte. Diff final ainda exige revisão humana.

## Implementação

Somente PagamentosController foi alterado. O POST recebeu `[Authorize(Roles = "Cliente")]`; o atributo de autenticação da classe permanece. Dentro da ação, email ausente/vazio é recusado antes da consulta. Após carregar a reserva, conferir perfil Cliente existente e propriedade tornou-se obrigatório antes de chamar PagamentoService.ProcessarAsync. Não há ramo alternativo que pule essa verificação para outras roles.

Cliente válido mantém 404/mensagem para reserva inexistente. Perfil ausente/email ausente/propriedade incorreta recebem403 controlado. JSON, preços e mock do service permaneceram intactos. Nenhuma transação, pacote, migration, configuração ou log novo foi introduzido. Revisor independente sem bloqueadores e sem risco concreto novo que exigisse ampliar os testes aprovados.

GREEN focado: os mesmos 13 testes aprovados passaram, zero falhas/ignorados. As verificações de zero gateway/pagamentos antes não alcançadas no RED agora foram executadas e passaram. A fixture inicia sem pagamentos: esta prova cobre ausência de criação, sem comprovar preservação de pagamentos prévios em outros cenários.

GREEN completo WSL/PostgreSQL isolado: **455 aprovados (22 unitários + 433 integração), zero falhas/ignorados**. Teste mantém SHA256 `9B8AD43C08DD2DA4BBA9C89C05D0F0BA4D6EC923B2BBD92120EA977BD1E28C7A`. Nenhum teste anterior foi alterado.

Build explícito sem avisos/erros; formatter verify-no-changes do controller e teste aprovado, sem edição automática. Lint global legado continua separado. Verificações no WSL não envolveram banco Windows, credencial real ou conta externa.

## Histórico RED

`PagamentoAuthorizationTests`: 13 executados, sete aprovados/seis falhos, zero ignorados. As quatro roles não permitidas (ausente, desconhecida, Admin, Barbeiro) receberam 200 no lugar de 403. Cliente sem perfil ou sem email recebeu 400 no lugar de 403. Compilação e startup funcionaram, sem aviso novo. Não houve implementação.

Completo WSL/PostgreSQL isolado: **455 casos, 449 aprovados/seis falhos, zero ignorados**; 22 unitários aprovados e integração com 433, 427 aprovados/seis falhos. Todos os 442 anteriores passaram. As seis falhas pertencem somente ao arquivo novo.

Os casos válidos verificavam contrato/preço e envio ao gateway fictício; os casos de terceiro, autenticação e404 alcançaram as asserções de zero pagamentos/chamadas. Nos seis testes RED, a asserção de status falhava primeiro e as verificações posteriores de ausência de efeitos ainda não eram alcançadas. Elas passaram no GREEN focado. O snapshot das reservas no finally foi conferido em todos os casos.

Hash do arquivo para revisão: `9B8AD43C08DD2DA4BBA9C89C05D0F0BA4D6EC923B2BBD92120EA977BD1E28C7A`. Revisor independente sem bloqueadores. A fixture inicia sem pagamentos: não comprova preservação de pagamentos anteriores em outros cenários.

## Regra escolhida

Ao perguntar quem poderia iniciar pagamentos, o mantenedor delegou ao coordenador a escolha da abordagem. Foi escolhido somente Cliente, sempre na própria reserva. A jornada existente descreve o cliente pagando seus agendamentos; não há caso de uso explícito para Admin/Barbeiro iniciar pagamento em nome de terceiros. Dar essa permissão ampliaria acesso sem necessidade demonstrada. Se necessário, um fluxo administrativo deve ser especificado e auditável separadamente.

- Role Cliente e propriedade são verificações complementares. JWT sem role, desconhecida, Admin ou Barbeiro deve receber403, inclusive quando contém email/identificadores conhecidos.
- Cliente de outra reserva recebe403. Cliente sem perfil ou sem claim de email recebe403, sem detalhe interno. Isso substitui explicitamente o400 decorrente de exceção no acesso ao perfil ausente.
- Recusa não cria nem altera pagamentos e não chama IPaymentService. As reservas devem permanecer intactas tanto em sucesso quanto em recusa: aprovação simulada não confirma automaticamente o agendamento.
- Cliente dono mantém200 e campos `id`, `valor`, `status`, `gatewayTransacaoId`, `gateway`. Usar preço combinado quando existe; preservar fallback de preço atual somente no mock legado com snapshot nulo.
- Preservar404/mensagem para reserva inexistente consultada por Cliente válido, 401 sem API key/JWT e403 com API key errada.

## Problema anterior

PagamentosController exige apenas autenticação e só confere propriedade no bloco User.IsInRole("Cliente"). Quem não entra nesse bloco chega ao PagamentoService. O service salva um pagamento antes de chamar o gateway; portanto a falha pode provocar efeitos persistidos, além de resposta indevida. Cliente sem perfil chega a cliente!.Id e a exceção é capturada como400 com mensagem interna.

## Testes e limites

Preparação HTTP usa BarberAppApiFactory, banco InMemory exclusivo e JWTs/chaves fictícios. Um gateway simulado observável captura requisições para conferir zero chamadas nas recusas e valor/email corretos no sucesso. Repositórios e service reais continuam no caminho HTTP. Reservas são relidas em contexto fresco após as chamadas; não há banco Windows, configuração privada ou acesso à conta Mercado Pago.

Essa fixture comprova o comportamento HTTP e os efeitos no store de testes; não certifica SQL, concorrência, transações ou dinheiro real. O bloqueio acontece antes do processamento: não deve ser simulado por um gateway que recusa depois de chamado.

As regras de reserva futura/Pendente/Confirmado foram aprovadas para o futuro Checkout Pro separado. Não são transplantadas silenciosamente para este mock. Novas transições, prazo/reembolso, falha de persistência, pagamento duplicado concorrente, atomicidade de saves, roles combinadas, revogação e divergência entre JWT e usuário persistido ficam fora deste recorte. Testes usam uma role por cenário.

A aprovação dos 13 testes foi atendida antes da implementação. Material de estudo: `docs/estudos/27-pagamento-mock-e-permissoes.html`. Gate atual: revisão humana do diff final e riscos; commit/push somente pelo mantenedor. Tratamento genérico de exceções continua legado e não foi substituído por contrato global de erros neste recorte.
