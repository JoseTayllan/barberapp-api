# Integração BarberApp — backend ↔ frontend

Revisão **INT-003 / 16/12/2026**. Cópia backend incorpora a pendência local do frontend e sua resposta. O aceite local e a confirmação do mantenedor estão registrados nas duas cópias.

## Como as duas seções trabalham

- Backend: `C:\Users\joset\www\barberapp-api`. Frontend: `C:\Users\joset\www\barberapp-web`.
- Antes de trabalhar, ler o CODEX local e este documento. Cada seção altera código somente do seu projeto; solicitações ao outro projeto são registradas aqui e encaminhadas pelo mantenedor.
- Ao abrir ou responder um pedido, conferir a revisão das duas cópias, quando acessíveis. Preservar entradas novas da outra seção e reconciliar por ID; nunca substituir uma cópia mais recente por uma antiga. Atualizar as duas cópias somente com permissão de escrita. Se não houver acesso, entregar o texto ao mantenedor para sincronização e indicar qual cópia está pendente.
- O mantenedor leva a mensagem de encaminhamento à outra conversa. Um registro aqui não envia mensagens, não aprova novo escopo e não executa trabalho na outra seção.
- Preservar o aprendizado ativo e a aprovação entre RED e implementação. Testes aprovados permanecem intactos; apresentar diff e riscos antes da aprovação final. Commit e push são do mantenedor.
- Nunca registrar chaves, JWTs, senhas, arquivos de ambiente ou dados reais. Exemplos e testes usam valores fictícios. Alteração de contrato público exige avaliação de compatibilidade/versionamento e atualização da documentação da API.

## Formato de pedido e resposta

Usar ID estável, por exemplo `WEB-002` ou `API-002`, com data, origem → destino, estado, objetivo, contrato afetado (método, rota, DTO, status), critérios de aceitação, evidências e decisão pendente. Estados: **proposto → RED em revisão → aprovado → em execução → respondido → validado**. Se bloqueado, declarar a causa.

Responder na mesma entrada, sem apagar o histórico: arquivos alterados, comandos/resultados, riscos, revisão/commit quando houver e mensagem para o mantenedor levar à outra seção. Uma execução de contrato não substitui smoke real, build ou teste de interface.

## INT-001 — pacote P0 da beta local

**Origem:** coordenação backend → frontend. **Decisão do mantenedor:** gateway, validação e correção dos 11 testes de cliente aprovados para implementação, sem alterar testes. Frontend executado em conversa separada. Diff backend aprovado e publicado; diff de implementação frontend continua aguardando revisão do mantenedor.

### API-001 — sigilo de POST /api/Clientes

**Responsável:** seção backend. **Estado:** validado pelo mantenedor; diff aprovado e publicado em2354b3e, sincronizado com origin/feat/api-key-authentication.

Preservar POST legado público com API key, sem exigir JWT:201/DTO/Location;400/erros de validação;400/mensagem de duplicidade conhecida. Falhas inesperadas retornam400 com `{"mensagem":"Não foi possível cadastrar o cliente."}`; distinguir duplicidade por tipo, nunca pelo texto da exceção. Não alterar GETs, Identity, banco ou contratos de autenticação.

Teste aprovado: `BarberApp.IntegrationTests/Customers/ClienteCreationErrorPrivacyTests.cs`, SHA256 `EFAA1A66C9388F3F6ADB4EE5163305B93EA1EBE8D206971B2DA7AEA1BCDC5337`. RED:11 casos,7 aprovados/4 falhos. GREEN WSL:11/11 focados e481/481 completos (22 unitários +459 integração), zero falhas/ignorados. Build sem avisos/erros. Implementação: ClienteOperacaoException com mensagem fixa, lançamento na duplicidade e capturas tipada/genérica no controller. Testes aprovados intactos; sem migration. Frontend não precisa mudar contrato para esta correção.

### WEB-001 — gateway privado e mensagens de validação

**Responsável:** seção frontend. **Estado:** respondido em 13/12/2026, aguardando revisão do diff pelo mantenedor.

Contrato de configuração:

| Local | Nome | Uso |
| --- | --- | --- |
| Servidor Next | `BARBERAPP_API_BASE_URL` | Origem fixa da API, desenvolvimento `http://127.0.0.1:5087` |
| Servidor Next | `BARBERAPP_API_KEY` | Chave privada configurada fora do Git; mesma chave da API |
| Navegador | `NEXT_PUBLIC_API_BASE_URL` | `/backend` |

Implementar handler servidor em `src/app/backend/[...path]/route.ts`, removendo rewrite que possa contorná-lo. GET/POST/PUT/PATCH sob `/backend/api/...` encaminham à API com chave privada, preservando Bearer, corpo e query. Não expor chave no cliente, resposta, logs ou variável NEXT_PUBLIC. Ausência da chave privada retorna503 antes de chamar upstream; namespace fora de `/api` retorna404 sem encaminhamento. Revisar normalização de URL/caminho, origem fixa e redirects para evitar escape ou envio da chave a outro destino.

No cliente HTTP existente, apresentar mensagens conhecidas de `erros: string[]`, preservando `mensagem`, status e resposta204/null. Não mudar DTOs de duração/expediente ou autorização da API para acomodar o frontend.

Especificação executável preservada **no backend**: `tests/beta/web-contract.test.mjs`, SHA256 `DA1A60E6214B6ACBB725D70D8B893B82B196029BEF10E642786DE4FEAD606025`.

```powershell
# Na raiz barberapp-api; o teste lê a pasta irmã barberapp-web.
node --test --test-concurrency=1 tests/beta/web-contract.test.mjs
```

Se o checkout não for irmão, configurar `BARBERAPP_WEB_ROOT` com seu caminho. Não copiar/editar uma variante divergente do teste. RED confirmado:9 casos,2 aprovados/7 falhos;401 em vez de200/503/404 e validação genérica.403/mensagem e204 já passam. O teste chama handlers Web Request/Response com upstream fictício; não sobe Next nem comprova bundle, React, cache, navegação ou todas as formas de URL inválida.

Após GREEN: instalar dependências pelo lock, executar `npm run lint`, `npx tsc --noEmit`, `npm run build` e smoke com Next/API reais e dados fictícios. Reportar separadamente os resultados; não declarar beta pronta só pelo contrato. Antes de incluir testes adicionais que mudem escopo, apresentar novo RED para aprovação.

#### Resposta do frontend em 13/12/2026

- O diff cria `src/app/backend/[...path]/route.ts`, retira o rewrite de `next.config.ts` e adiciona as variáveis privadas a `.env.example`. O gateway usa origem fixa, valida os segmentos, injeta a chave no upstream, limita os cabeçalhos encaminhados e desabilita cache. Redirecionamentos e falhas de comunicação resultam em 502. Configuração ausente ou inválida resulta em 503.
- `src/lib/barberapp-api.ts` preserva `mensagem`, usa `erros` de validação antes de `title` e mantém o status HTTP, inclusive quando o erro não tem JSON válido. 204 continua retornando `null`. `CODEX.md` e `README.md` descrevem a configuração. DTOs e autorização da API foram preservados.
- `node --test --test-concurrency=1 tests/beta/web-contract.test.mjs` passou com 9/9, sem falhas ou pulos. SHA256 preservado conforme acima.
- `npm ci` pelo lock concluiu após reinstalação em série. `npm run lint`, `npx tsc --noEmit` e `npm run build` passaram. O build declarou `/backend/[...path]` como rota dinâmica. `git diff --check` passou.
- Smoke HTTP com Next de produção e API .NET em loopback, migrations em PostgreSQL descartável no WSL e dados fictícios. `GET /` retornou 200. A busca nos chunks JavaScript do navegador não encontrou a chave fictícia nem o nome da variável privada. Catálogo retornou 401 direto sem chave e 200 via gateway, com `no-store` e sem cabeçalho da chave. Namespace externo retornou 404. Cadastro inválido retornou 400 com `erros`. Cadastro fictício foi aceito e o perfil retornou 401 sem Bearer e 200 com Bearer.
- Riscos e limites. A API precisa responder na origem final, pois um redirect HTTP → HTTPS resulta em 502. O gateway confia no corpo produzido pela API e a autorização de cada operação continua no backend. O corpo de entrada é lido em memória, sem limite explícito nesta camada. O audit do lock atual reportou 19 alertas (1 baixo, 8 moderados, 8 altos, 2 críticos). Atualizar dependências fica fora de WEB-001. Interação no navegador, responsividade e ensaio dos três papéis seguem pendentes.
- Retorno à seção backend. Reconciliar esta resposta por ID na cópia backend e revisar os resultados e o diff. Um agente executou o trabalho, com duas rodadas verdes do contrato Node e uma reinstalação para recuperar módulos incompletos. Nenhum commit ou push.

#### Conferência da seção backend — INT-002, 13/12/2026

- Resposta WEB-001 acima incorporada da cópia frontend, sem apagar evidências anteriores. Aplicação frontend somente lida nesta conferência; nenhuma implementação/teste alterado. Backend já publicado em2354b3e e documentação inicial frontend em1788c34. A implementação WEB-001 está sem commit.
- Executado aqui: node --test --test-reporter=tap --test-concurrency=1 tests/beta/web-contract.test.mjs,9 aprovados/0 falhos/0 ignorados. SHA256 aprovado DA1A60E6214B6ACBB725D70D8B893B82B196029BEF10E642786DE4FEAD606025 preservado. git diff --check frontend aprovado. Sem repetir suíte.NET: backend não mudou desde o GREEN481.
- Revisão de route.ts, next.config.ts e cliente HTTP sem bloqueadores para o contrato P0 aprovado: origem fixa, namespace validado, chave somente no servidor, Bearer preservado, redirects recusados, timeout de15s e respostas sem cache. Lint/tipos/build e smoke real são evidências relatadas pela seção frontend, não reexecutadas nesta conferência.
- Limite adicional: gateway encaminha somente Content-Type na resposta, além de seu Cache-Control. Descarta Location dos201 da API. Os consumidores atuais do módulo HTTP leem DTOs e não usam Location; preservação desse cabeçalho exige decisão/teste próprio antes de ampliar o contrato do gateway. Não afirmar transparência de todos os headers nem correção desse limite.
- Permanecem: corpo de entrada sem limite explícito, auditoria de dependências relatada pelo frontend (19 alertas, inclusive2 críticos, não reexecutada aqui), ensaio visual/responsividade/três papéis, banco de demonstração e UI honesta. Beta não declarada pronta para produção/apresentação completa.
- Próxima ação: mantenedor revisa diff frontend; aprovação desta conferência técnica não substitui sua aprovação. Depois sincronizar esta INT-002 na seção frontend, reconciliando por ID antes de gravar. Novas correções seguem testes → RED → aprovação → implementação. Nenhum commit/push pelo agente.
- Esforço desta conferência: um agente, uma execução dos9 contratos, revisão direcionada e reconciliação documental. Sem loops de implementação ou custo monetário medido; reduzir uso evitando repetir build/suíte.NET sem alteração correspondente.

#### Pendência local — INT-003, 16/12/2026

**Frontend → backend.** Validação local bloqueada. O mantenedor obteve HTTP 403 em `GET /backend/api/Servicos` com o Next ativo. O teste direto em `GET http://127.0.0.1:5087/api/Servicos`, usando a chave carregada pela configuração do Next, também retornou 403. `ApiKey__Value` foi reportada como ausente no terminal conferido. Isso não identifica por si só a fonte usada pelo processo da API. O smoke isolado anterior permanece válido para o ambiente em que foi executado.

**Pedido à seção backend.** Identificar a instância que atende na porta 5087 e o ambiente/perfil usado para iniciá-la. Verificar qual fonte efetivamente fornece `ApiKey:Value` ao processo e se a chave local já foi gerada, provisionada e está disponível para esse perfil ou usuário. Se vier de User Secrets ou de outra fonte privada, orientar o mantenedor a alinhar `BARBERAPP_API_KEY` no Next. Registrar apenas a fonte, presença e resultados HTTP, sem listar, copiar ou publicar o valor e sem gerar ou rotacionar chaves por conta própria.

**Aceite.** Após alinhar a configuração, confirmar HTTP 200 no catálogo direto com a chave do Next e pelo gateway. Depois, retomar o login. O texto de agendamento exibido no login é um problema separado no frontend, que usa a mesma mensagem para qualquer 403. A investigação de configuração não altera esse tratamento nem os testes aprovados.

**Resposta do backend em 16/12/2026.** Nenhum processo escutava na porta 5087 durante a conferência. As tentativas diretas em IPv4 e IPv6 receberam conexão recusada, sem resposta HTTP (`000` no curl). O 403 relatado pelo frontend fica como evidência anterior. Ambos os perfis `http` e `https` configuram `Development` e incluem a porta 5087. O perfil e a fonte efetiva da instância anterior não puderam ser confirmados.

**Fonte e presença local.** `ApiKey:Value` está presente no User Secrets do projeto API para o usuário Windows desta sessão. `ApiKey__Value` está ausente nos escopos de processo conferido, usuário e máquina. O User Secrets é a fonte esperada ao iniciar como esse usuário com o perfil `http` em Development, se não houver sobrescrita.

**Aceite confirmado em 16/12/2026.** Após o mantenedor iniciar a API e o Next com a mesma chave:

- API direta: `GET http://127.0.0.1:5087/api/Servicos` retornou **HTTP 200**. Fonte da chave do teste: User Secrets da API, presente e lida em memória.
- Gateway: `GET http://127.0.0.1:3000/backend/api/Servicos` retornou **HTTP 200**. A chamada ao Next foi feita sem cabeçalho de API key.
- A cópia frontend pode incorporar este aceite por ID. A validação do login segue em aberto.

**Confirmação do mantenedor.** A chave usada era a que já estava salva e os dois projetos estão rodando como esperado. O script está na raiz do frontend em `scripts/Start-BarberAppWeb.ps1`, com modo automático para iniciar o Next e `-CopyApiKey` para o teste manual. O backend é iniciado separadamente na sua própria pasta. O resultado HTTP 200 direto e pelo gateway fica registrado acima.

### Limites e próximas entregas

Beta local supervisionada de agenda, uma instalação por barbearia. Pagamento real fora deste pacote. Banco exclusivo de demonstração, preço combinado na UI, rótulos honestos de pagamento/indicadores e ensaio dos três papéis ainda precisam ser entregues. Não limpar o banco existente nem publicar/deployar automaticamente. Consulte `BETA.md` e `ROADMAP.md` do backend para backlog e concessões.

### Mensagem para levar à seção frontend

> Leia CODEX.md e INTEGRACAO.md nos dois projetos. Implemente WEB-001: gateway privado e validação, já aprovados após RED, sem alterar tests/beta/web-contract.test.mjs do backend. Preserve o gate para novos testes/escopo. Registre resultados, diff e riscos em WEB-001; avise quais cópias foram sincronizadas. Não implemente funcionalidades P1 nem faça commit/push. A correção API-001 fica com a seção backend.

### Retorno ao backend

Após revisão do frontend, trazer: revisão deste documento, arquivos/contrato alterados,9 resultados Node, lint/tipos/build, smoke real e pendências. A seção backend confere compatibilidade e registra validação; nenhuma aprovação de uma seção substitui revisão do diff pelo mantenedor.
