# Integração BarberApp — backend ↔ frontend

Revisão compartilhada: **INT-001 / 13/12/2026**. Este arquivo existe na raiz dos dois repositórios. A cópia inicial tem conteúdo idêntico; **não há sincronização automática de arquivos nem de conversas**.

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

**Origem:** coordenação backend → frontend. **Decisão do mantenedor:** gateway, validação e correção dos 11 testes de cliente aprovados para implementação, sem alterar testes. Frontend será executado em conversa separada. Aprovação do diff final continua pendente.

### API-001 — sigilo de POST /api/Clientes

**Responsável:** seção backend. **Estado:** respondido; GREEN confirmado, diff aguardando revisão final.

Preservar POST legado público com API key, sem exigir JWT:201/DTO/Location;400/erros de validação;400/mensagem de duplicidade conhecida. Falhas inesperadas retornam400 com `{"mensagem":"Não foi possível cadastrar o cliente."}`; distinguir duplicidade por tipo, nunca pelo texto da exceção. Não alterar GETs, Identity, banco ou contratos de autenticação.

Teste aprovado: `BarberApp.IntegrationTests/Customers/ClienteCreationErrorPrivacyTests.cs`, SHA256 `EFAA1A66C9388F3F6ADB4EE5163305B93EA1EBE8D206971B2DA7AEA1BCDC5337`. RED:11 casos,7 aprovados/4 falhos. GREEN WSL:11/11 focados e481/481 completos (22 unitários +459 integração), zero falhas/ignorados. Build sem avisos/erros. Implementação: ClienteOperacaoException com mensagem fixa, lançamento na duplicidade e capturas tipada/genérica no controller. Testes aprovados intactos; sem migration. Frontend não precisa mudar contrato para esta correção.

### WEB-001 — gateway privado e mensagens de validação

**Responsável:** seção frontend. **Estado:** aprovado, aguardando execução nessa seção. Não reescrever os testes aprovados.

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

### Limites e próximas entregas

Beta local supervisionada de agenda, uma instalação por barbearia. Pagamento real fora deste pacote. Banco exclusivo de demonstração, preço combinado na UI, rótulos honestos de pagamento/indicadores e ensaio dos três papéis ainda precisam ser entregues. Não limpar o banco existente nem publicar/deployar automaticamente. Consulte `BETA.md` e `ROADMAP.md` do backend para backlog e concessões.

### Mensagem para levar à seção frontend

> Leia CODEX.md e INTEGRACAO.md nos dois projetos. Implemente WEB-001: gateway privado e validação, já aprovados após RED, sem alterar tests/beta/web-contract.test.mjs do backend. Preserve o gate para novos testes/escopo. Registre resultados, diff e riscos em WEB-001; avise quais cópias foram sincronizadas. Não implemente funcionalidades P1 nem faça commit/push. A correção API-001 fica com a seção backend.

### Retorno ao backend

Após revisão do frontend, trazer: revisão deste documento, arquivos/contrato alterados,9 resultados Node, lint/tipos/build, smoke real e pendências. A seção backend confere compatibilidade e registra validação; nenhuma aprovação de uma seção substitui revisão do diff pelo mantenedor.
