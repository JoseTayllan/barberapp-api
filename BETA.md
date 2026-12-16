# Beta local do BarberApp

Atualização:13/12/2026. Alvo: apresentação supervisionada, com API real e dados fictícios. **Estado: P0 aprovado; backend corrigido, gateway/validação delegados à conversa frontend**, conforme escolha explícita do mantenedor. Este documento não declara a beta pronta nem substitui CODEX/ROADMAP.

## Resultado da análise

O backend já oferece o núcleo do produto: cadastro/login/perfil, catálogo, cadastro administrativo de serviços/profissionais, expediente, consulta de horários, reserva com preço/duração congelados, consulta por role, confirmação e cancelamento. A jornada HTTP integrada em PostgreSQL isolado passou: Admin cria catálogo/profissional → Barbeiro define expediente → Cliente registra/reserva → Admin confirma → Barbeiro consulta → Cliente cancela → horário volta a ficar livre.

As três telas do frontend existem e chamam a API. Não é necessário construir novamente o produto nem completar todos os CRUDs para apresentá-lo. O bloqueador principal é a integração: o rewrite atual não injeta API key e o cliente também não a envia. Não desligar a barreira nem colocar a chave em NEXT_PUBLIC.

| Prioridade | Impedimento real | Entrega mínima | Aceitação |
| --- | --- | --- | --- |
| P0 | Frontend sem API key no encaminhamento | Gateway no servidor Next, origem fixa de ambiente e chave privada; JWT preservado | Catálogo/login funcionam sem chave no navegador; configuração ausente falha controladamente; retirar rewrite alternativo |
| P0 | Mensagens de validação se perdem | Cliente HTTP apresentar o array erros, preservando mensagem/status/204 | Formulário informa o erro conhecido ao usuário |
| P0 | Configuração e dados não reproduzíveis para apresentar | Banco exclusivo de demonstração, migrations, contas fictícias por papel e expediente futuro | Jornada completa repetível sem tocar no banco atual |
| P1 | UI ignora precoAgendado | Exibir snapshot, fallback somente para legado | Valores da reserva não mudam após alteração do catálogo |
| P1 | Pagamento aprovado reaparece Pendente | Retirar pagamento do roteiro e marcar indisponível/simulado nesta beta | Não inventar estado financeiro nem prometer cobrança real |
| P1 | Indicadores e clientes são projeções incompletas | Ocultar/rotular indicadores e resumo derivado de reservas | Não chamar valor das reservas de dinheiro recebido nem resumo de cadastro completo |
| P1 | Sigilo do cadastro legado (resolvido localmente) | Resolver apenas saneamento de POST/Clientes já especificado, após aprovação dos 11 testes | Suíte obrigatória verde sem excluir ou enfraquecer testes |

DTOs de duração e expediente já estão alinhados. Não gastar este ciclo renomeando esses campos ou reestruturando arquitetura. Horário enviado na criação é local de Brasília sem Z; API responde/persiste UTC.

## Plano por jornada, com pontos de revisão

1. **Integração utilizável.** Aprovar RED de gateway/validação, implementar e confirmar GREEN. Instalar dependências do frontend pelo lock, executar lint/tipos/build e smoke HTTP real do Next. Os testes de contrato atuais não substituem essa etapa.
2. **Demonstração honesta.** Testar e ajustar preço de reserva, avisos/bloqueio de pagamento e indicadores essenciais. Preparar dados fictícios em banco exclusivo; nunca limpar ou popular automaticamente o barberapp existente. Alteração de frontend exige atualizar seu CODEX/README e diff próprio.
3. **Ensaio de apresentação.** Executar a jornada abaixo no navegador, em desktop/mobile; registrar evidências, falhas e limitações. Repetir apenas as verificações afetadas após correções e uma suíte completa antes da aprovação final.

Mantenedor manteve aprovação entre RED e implementação. Pacote P0 aprovado após RED; implementação backend entregue para revisão, frontend segue em seção separada via INTEGRACAO.md. A beta completa ainda não foi entregue. Agrupar testes por capacidade/jornada evita uma fila de correções de controllers sem impacto visível. O prompt de estudo permanece, com material por assunto. Commit/push continuam manuais.

## Testes executáveis do primeiro pacote

### Jornada de backend

`BarberApp.IntegrationTests/Beta/BetaAgendaJourneyTests.cs` executa HTTP real sobre PostgreSQL de testes, com schema protegido/exclusivo. Somente o Admin fictício inicial é preparado diretamente pelo UserManager; demais contas/ações usam endpoints. Confere papéis/vínculos, IDs, preço40.99, duração30, conversão UTC e liberação de horário. Passou de primeira: caracteriza funcionalidade existente, sem fabricar RED.

### Contratos frontend/gateway

```powershell
# Na raiz barberapp-api. Node 24 usado na verificação.
node --test --test-concurrency=1 tests/beta/web-contract.test.mjs
```

Leitura do frontend em pasta irmã; opcional BARBERAPP_WEB_ROOT aponta outro checkout. Sem npm install nem edição do frontend. A suíte usa Node nativo, stripTypeScriptTypes e um upstream fictício em porta dinâmica127.0.0.1; não usa5087, credenciais reais ou conta externa.

Quando existe handler em src/app/backend/[...path]/route.ts, a suíte chama suas funções Web Request/Response e exige remoção dos rewrites alternativos. Hoje executa a configuração de rewrite existente com endereço substituído pelo upstream do teste. Isso representa o encaminhamento legado em adaptador controlado, **não executa o servidor Next**. Não comprova precedência de rotas, bundle cliente, React, cache ou navegação.

RED final:9 casos, 2 aprovados/7 falhos. Encaminhamento atual deGET/POST/PUT/PATCH recebe401 onde se espera200 com chave privada; ausência de chave do servidor recebe401 em vez de503 antes do upstream; namespace inválido recebe401 em vez de404 sem encaminhar; validação produz mensagem genérica em vez do array erros. Preservação de403/mensagem e204 passaram. Verificações posteriores ao primeiro status precisam ser alcançadas no GREEN.

O teste de configuração ausente cobre chave, não todas as formas de URL inválida. Restrição de namespace cobre prefixo simples; revisão da implementação deve cobrir normalização para não escapar da origem/namespace. Redirects, timeout, limites de corpo e logs do proxy não estão certificados por estes nove testes. Antes de apresentar, executar Next real; build/tipos/lint ainda não rodados porque node_modules não está instalado. stripTypeScriptTypes emite aviso experimental no Node 24 e é somente infraestrutura de testes, não dependência de produção.

Resultados da verificação: jornada isolada1/1 aprovada; suíte .NET ampliada 481 casos, 477 aprovados/quatro falhos, nenhum ignorado (22 unitários aprovados, integração 459/455 aprovados/quatro falhos). Os quatro RED são exatamente os testes anteriores de criação legada de cliente; a nova jornada passou e não os ocultou. Node 9 casos, 2 aprovados/sete falhos, nenhum ignorado. Não somar esses números como se fossem uma única execução de navegador.

Fontes para revisão: BetaAgendaJourneyTests SHA256 final `781F8040DF7ADA906BF3FBC36D89FB7571D61AE139DA4786FE5F4A44B7D3EABB` (apenas quebras de linha de objetos anônimos ajustadas após execução, sem mudar valores/assertions; formatter final aprovado); web-contract.test.mjs SHA256 `DA1A60E6214B6ACBB725D70D8B893B82B196029BEF10E642786DE4FEAD606025`. A suíteNode foi repetida após incluir a verificação de rewrites alternativos sugerida pelo revisor e os quatro métodos usados pela jornada, sem mudar produção. Na fase RED o frontend foi apenas lido. Após aprovação, somente CODEX/INTEGRACAO foram atualizados; aplicação intacta, sem npmci, build ou lint nesse repositório.

### Correção backend dos testes anteriores

Os11 testes de criação legada de cliente foram aprovados com P0 e passaram sem alteração. GREEN atual .NET:481/481 (22 unitários +459 integração), zero falhas/ignorados; build sem avisos/erros. API-001 respondido em INTEGRACAO.md, diff final pendente. WEB-001 aprovado e delegado à seção frontend;9 contratos ainda têm7 RED. Resultados RED acima são históricos. Não ampliar para outra varredura de endpoints.

## Como iniciar e demonstrar — procedimento alvo

### Atalho local de desenvolvimento no Windows

Inicie cada projeto na sua própria pasta, em terminais separados e com o mesmo usuário Windows.

```powershell
# Terminal 1, na raiz de barberapp-api
dotnet run --project .\BarberApp.API\BarberApp.API.csproj

# Terminal 2, na raiz de barberapp-web
.\scripts\Start-BarberAppWeb.ps1
```

O `dotnet run` sem `--launch-profile` usa o perfil padrão de `launchSettings.json`, atualmente `http`. O script espera a API em `http://127.0.0.1:5087` e usa o checkout irmão `..\barberapp-api` para localizar o projeto da API. Se ele estiver em outra pasta, passe o caminho do .csproj com `-ApiProject`.

Para copiar a chave ao Swagger, execute `.\scripts\Start-BarberAppWeb.ps1 -CopyApiKey` na raiz do frontend. O valor vai para a área de transferência. Depois de colar, use `Set-Clipboard -Value ' '` para substituir o conteúdo por um espaço, inclusive no Windows PowerShell.

Para testar a configuração manual do Next, rode este bloco na pasta `barberapp-web`. Ele interrompe o fluxo se a cópia falhar.

```powershell
& {
    $ErrorActionPreference = 'Stop'
    .\scripts\Start-BarberAppWeb.ps1 -CopyApiKey
    $env:BARBERAPP_API_KEY = Get-Clipboard -Raw
    Set-Clipboard -Value ' '
    if ([string]::IsNullOrWhiteSpace($env:BARBERAPP_API_KEY)) {
        throw 'A chave não foi carregada.'
    }
    $env:BARBERAPP_API_BASE_URL = 'http://127.0.0.1:5087'
    $env:NEXT_PUBLIC_API_BASE_URL = '/backend'
    npm run dev
}
```

**Ainda depende de GREEN e ensaio, não foi executado como produto nesta etapa.** Não há beta navegável pronta para apresentar neste pacote de testes.

1. Criar um banco exclusivo, por exemplo barberapp_beta_demo, com credenciais privadas e migrations do repositório. Planejar reset somente desse banco e mediante autorização; preservar o banco barberapp. Não reutilizar dados de clientes reais.
2. Configurar API key, assinatura JWT, connection string e bootstrap Admin via ambiente/User Secrets. Bootstrap só para o Admin fictício inicial e desabilitado depois. Não registrar senha ou token na documentação/logs.
3. Configurar no servidor Next BARBERAPP_API_BASE_URL=http://127.0.0.1:5087 e BARBERAPP_API_KEY com a mesma chave privada da API. No navegador, NEXT_PUBLIC_API_BASE_URL=/backend. Nunca publicar a chave em NEXT_PUBLIC.
4. Após implementar/testar o gateway, iniciar a API na raiz backend:

```powershell
dotnet run --project .\BarberApp.API\BarberApp.API.csproj
```

5. No frontend, com variáveis privadas configuradas fora de Git:

```powershell
cd C:\Users\joset\www\barberapp-web
npm ci
npm run lint
npx tsc --noEmit
npm run build
npm run start -- --hostname 127.0.0.1
```

Abrir localhost:3000 somente após as verificações. Esses comandos são o procedimento de entrega; não afirmar execução enquanto não forem rodados. Nenhuma porta pública, deploy ou exposição externa autorizada nesta beta. NEXT_PUBLIC_DATA_MODE=mock sozinho não funciona como demonstração offline: os componentes continuam chamando fetch.

## Roteiro de apresentação

1. Explicar: uma instalação por barbearia, organização da agenda para dono/profissional/cliente; beta local, dados fictícios.
2. Admin entra e cria dois serviços e um profissional.
3. Barbeiro entra, configura expediente no dia escolhido e vê sua agenda vazia.
4. Cliente registra conta, consulta serviços/profissionais e escolhe um horário futuro disponível.
5. Cliente reserva; Admin vê a reserva e confirma; Barbeiro vê o mesmo atendimento.
6. Cliente consulta a reserva e cancela; o horário volta a ficar disponível. Mostrar consistência entre os três papéis.
7. Encerrar com limites explícitos, incluindo pagamento fora desta apresentação. Não fazer cobrança real nem apresentar mock como integração Mercado Pago concluída.

## Concessões e impacto

- **Beta local supervisionada**, não operação autônoma de clientes reais. Segurança de produção continua gate separado.
- **Sem pagamento no roteiro principal.** Evita estado financeiro inventado e conta real; integração Mercado Pago continua objetivo futuro.
- **Sem dashboards financeiros completos, CRUD amplo ou cadastro administrativo completo de clientes.** O resumo atual deriva de reservas e agrupa por nome; não vendê-lo como base de clientes confiável.
- **Sem migração global de erros, refresh/recuperação, email de confirmação, reembolso, conclusão de atendimento ou deploy público neste ciclo.** São pendências reais registradas, sem promessa de prontidão.
- **400 legado para falhas internas nos recortes já aprovados.** Não é classificação ideal;500/ProblemDetails requer compatibilidade/versionamento posterior.

## Antes de produção

Fechar autorização/privacidade de todas as rotas (inclusive GET de cliente), proteção contra abuso/rate limiting, política de sessão/JWT e credenciais já expostas/histórico; evitar JWT em armazenamento acessível a scripts conforme modelo de sessão escolhido. Completar concorrência/idempotência/transações em pagamentos, logs seguros/observabilidade, CI/lint global, migrations de banco vazio e restauração/backup no ambiente alvo. Confirmar gateway real, revogação remota, notificações assinadas e reconciliação antes de dinheiro real. Validar hospedagem/HTTPS/configuração, proteção de dados e testes de usuário antes de liberar acesso a clientes reais.
