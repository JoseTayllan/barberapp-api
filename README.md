# ✂️ BarberApp API

> API REST para sistema de agendamento de barbearia — construída com .NET 10, arquitetura em camadas, API key global e autenticação JWT.

**Foco atual: beta local demonstrável de agenda.** [Plano, diagnóstico, roteiro e limites](BETA.md). A jornada completa do backend passou em testeHTTP/PostgreSQL; gateway/validação estão aprovados e delegados à seção frontend, ainda em RED. Coordenação manual em [INTEGRACAO.md](INTEGRACAO.md). A beta navegável ainda não foi entregue nem ensaiada; preservamos aprovação entre RED e implementação.

[Roadmap visual offline](docs/roadmap.html): etapas, entregas, decisões pendentes e fonte integral em uma página para computador ou celular. Fotografia atualizada junto de [ROADMAP.md](ROADMAP.md).

Leitura da agenda publicada em `cec172e`, após aprovação do diff: 29 focados e 442 completos aprovados, zero falhas/ignorados; build e formatação focada aprovados. [Contrato](docs/api/agendamentos-leitura-autorizacao.md) e [estudo26](docs/estudos/26-leitura-da-agenda-e-autorizacao.html).

Autorização do pagamento simulado publicada em `c8c97d8`, após aprovação do diff: 13 focados e 455 completos aprovados, zero falhas/ignorados; build e formatação focada aprovados. [Contrato](docs/api/pagamento-mock-autorizacao.md) e [estudo 27](docs/estudos/27-pagamento-mock-e-permissoes.html).

Sigilo do pagamento simulado publicado em `550cdac`, após aprovação do diff:14 focados e469 completos aprovados, zero falhas/ignorados; build e formatação focada aprovados. [Contrato](docs/api/pagamento-mock-erros.md) e [estudo 28](docs/estudos/28-erros-inesperados-e-compatibilidade.html).

Correção local do [sigilo na criação legada de cliente](docs/api/clientes-criacao-erros.md) implementada após aprovação dos 11 testes, preservados. Exceção tipada para duplicidade; mensagem fixa para falhas técnicas, mantendo400/envelope e POST legado. GREEN:11 focados e481 completos, zero falhas/ignorados; build sem avisos/erros. [Estudo29](docs/estudos/29-cadastro-legado-e-erros.html). Diff final em revisão;500/ProblemDetails e lint global legado continuam separados.

---

## 🚀 Tecnologias

| Tecnologia | Versão | Uso |
|---|---|---|
| .NET / ASP.NET Core | 10 | Framework principal |
| Entity Framework Core | 10 | ORM |
| PostgreSQL | 15+ | Banco de dados |
| ASP.NET Identity | 10 | Gestão de usuários |
| API key | — | Autenticação global do consumidor |
| JWT Bearer | 10 | Autenticação |
| FluentValidation | latest | Validação de entrada |
| Swashbuckle | 6.9 | Documentação Swagger |

---

## 🏗️ Arquitetura

O projeto segue os princípios de **Clean Architecture**:

```
BarberApp/
├── BarberApp.Domain          → Entidades, interfaces e regras de negócio
│   ├── Entities/             → Barbeiro, Cliente, Servico, Agendamento, Pagamento, DisponibilidadeBarbeiro
│   ├── Enums/                → StatusAgendamento, StatusPagamento, DiaSemana
│   └── Interfaces/           → Contratos dos repositórios e IPaymentService
│
├── BarberApp.Application     → Casos de uso e serviços
│   ├── Services/             → BarbeiroService, AgendamentoService, PagamentoService, TokenService...
│   ├── DTOs/                 → Objetos de transferência de dados
│   └── Validators/           → Validações com FluentValidation
│
├── BarberApp.Infrastructure  → Implementações de infraestrutura
│   ├── Data/                 → AppDbContext, Migrations
│   ├── Repositories/         → Implementações dos repositórios
│   ├── Identity/             → ApplicationUser
│   └── Payment/              → MockPaymentService (plugável)
│
├── BarberApp.API             → Camada de entrada HTTP
│   ├── Controllers/          → Controllers REST
│   ├── Middleware/           → Barreira global de API key
│   ├── OpenApi/              → Requisitos ApiKey/Bearer no Swagger
│   └── Program.cs            → Configuração e injeção de dependência
│
└── BarberApp.IntegrationTests→ Testes de integração (xUnit + WebApplicationFactory)
```

No pipeline HTTP, CORS vem antes do middleware de API key; depois dele são executadas autenticação e autorização JWT. Assim, a API key decide se o consumidor pode alcançar a aplicação, enquanto JWT, roles, claims e regras de propriedade continuam decidindo o que o usuário pode fazer.

---

## 👥 Roles e Permissões

O sistema tem três perfis de usuário:

| Role | Descrição |
|---|---|
| `Admin` | Dono da barbearia — gerencia tudo, cria barbeiros |
| `Barbeiro` | Funcionário — vê seus agendamentos, gerencia sua agenda |
| `Cliente` | Usuário final — agenda, paga e cancela seus próprios agendamentos |

### Como cada role é criada

- **Admin** — criado somente pelo bootstrap administrativo opcional descrito em [Bootstrap inicial do administrador](#bootstrap-inicial-do-administrador)
- **Barbeiro** — criado pelo Admin via `POST /api/barbeiros`
- **Cliente** — criado pelo próprio usuário via `POST /api/auth/registro`

---

## 🔄 Fluxos principais

### Fluxo do Cliente
```
1. POST /api/auth/registro          → cria conta + perfil automaticamente
2. POST /api/auth/login             → obtém token JWT
3. GET  /api/barbeiros              → lista barbeiros disponíveis
4. GET  /api/servicos               → lista serviços e preços
5. GET  /api/agendamentos/horarios-disponiveis?barbeiroId=&servicoId=&data=
                                    → consulta horários livres
6. POST /api/agendamentos           → cria agendamento (sem informar ClienteId)
7. POST /api/pagamentos/{id}        → realiza pagamento
8. GET  /api/agendamentos           → acompanha seus agendamentos
```

### Fluxo do Barbeiro
```
1. POST /api/auth/login             → obtém token JWT
2. POST /api/barbeiros/{id}/disponibilidades
                                    → define sua agenda por dia da semana
3. GET  /api/agendamentos           → vê seus agendamentos do dia
4. GET  /api/perfil                 → visualiza seu perfil
5. PUT  /api/perfil                 → atualiza seus dados
```

### Fluxo do Admin
```
1. POST /api/auth/login             → obtém token JWT
2. POST /api/barbeiros              → cadastra barbeiro com login
3. POST /api/servicos               → cadastra serviços e preços
4. GET  /api/agendamentos           → vê todos os agendamentos
5. PATCH /api/agendamentos/{id}/confirmar → confirma agendamento
```

---

## 🔐 Autenticação

A API usa duas barreiras complementares:

1. **API key global:** identifica a aplicação consumidora. Todos os endpoints da API, inclusive login, registro e rotas chamadas de “públicas” nas tabelas abaixo, exigem `X-API-Key`.
2. **JWT Bearer:** identifica o usuário e suas roles nas rotas protegidas por autenticação/autorização.

A API key válida não autentica um usuário e não substitui JWT. Para um endpoint protegido, envie os dois headers:

```
X-API-Key: {api-key-do-ambiente}
Authorization: Bearer {token}
```

Respostas da barreira de API key:

| Situação | Resposta |
|---|---|
| Header `X-API-Key` ausente | `401 Unauthorized` e `WWW-Authenticate: ApiKey` |
| API key inválida, vazia ou múltipla | `403 Forbidden` |
| API key válida | A requisição segue o fluxo normal, incluindo validação JWT quando aplicável |

Em `Development`, a interface e o documento Swagger (`/swagger` e `/swagger/v1/swagger.json`) permanecem públicos para viabilizar descoberta e testes. O Swagger declara o esquema `ApiKey`: operações públicas pedem somente a API key; operações protegidas pedem API key e Bearer. O preflight CORS também é processado antes da barreira de API key.

### Impacto para consumidores atuais

Consumidores existentes devem passar `X-API-Key` em **todas** as chamadas. URLs, verbos, corpos, respostas de sucesso e regras JWT existentes não mudam; a única adaptação é o novo header. Por exemplo:

```http
# Endpoint público para usuário, mas protegido por API key
GET /api/servicos HTTP/1.1
Host: localhost:5087
X-API-Key: {api-key-do-ambiente}

# Endpoint protegido pelas duas barreiras
GET /api/agendamentos HTTP/1.1
Host: localhost:5087
X-API-Key: {api-key-do-ambiente}
Authorization: Bearer {token-jwt}
```

O token contém os seguintes claims:
```json
{
  "nameid": "user-id",
  "email": "usuario@email.com",
  "unique_name": "Nome Completo",
  "role": "Cliente | Barbeiro | Admin",
  "BarbeiroId": "guid (apenas para role Barbeiro)",
  "exp": 1234567890
}
```

---

## 📡 Endpoints completos

Nas tabelas abaixo, **Público** significa “não exige JWT”; a API key global continua obrigatória.

### 🔑 Autenticação — `/api/auth`

Registro e login devolvem `expiraEm` exatamente igual ao `exp` do JWT, em UTC. TokenService fornece token e validade da mesma emissão, respeitando `JwtSettings:ExpiracaoHoras`; campos e status HTTP preservados. Após aprovação dos 12 testes/RED, correção sem alterá-los: 12 focados e 413 completos aprovados, zero falhas/ignorados, build sem avisos/erros e formatação focada aprovada. Diff final em revisão. [Contrato, RED/GREEN e limites](docs/api/autenticacao-expiracao.md); [estudo offline 25](docs/estudos/25-expiracao-do-jwt-e-resposta.html).

Cadastros de cliente e barbeiro coordenam usuário, role e perfil na mesma transação, confirmada somente em sucesso, publicados pelo mantenedor em `1ae1cb9` após aprovação do diff. Recusas desfazem o novo cadastro sem deixar barbeiro inativo ou assumir perfil Cliente anterior. Os 20 testes/regras passaram sem alteração; gate anterior WSL/PostgreSQL isolado com 378 aprovados, zero falhas/ignorados, build sem avisos/erros e formatação focada aprovada. [Implementação, RED/GREEN e limites](docs/api/cadastro-consistencia.md); [estudo offline 23](docs/estudos/23-cadastro-identity-e-perfil.html). Sem migration nova. Tratamento global de erros, PUT de perfil, concorrência e commit ambíguo não foram resolvidos pelo cadastro. Cadastro exige provider relacional e sua própria transação.

| Método | Rota | Acesso | Descrição | Body |
|---|---|---|---|---|
| `POST` | `/api/auth/registro` | Público | Cria conta + perfil de cliente | `{ nomeCompleto, email, telefone, password }` |
| `POST` | `/api/auth/login` | Público | Retorna token JWT | `{ email, password }` |

**Resposta do login/registro:**
```json
{
  "token": "<TOKEN_JWT_RETORNADO>",
  "nome": "João Silva",
  "email": "joao@email.com",
  "roles": ["Cliente"],
  "expiraEm": "2026-05-01T09:00:00Z"
}
```

---

### 👤 Perfil — `/api/perfil`

O PUT coordena Identity e domínio na mesma transação e valida o vínculo antes de alterar dados, publicado em `d14e679` após aprovação do diff. Os 23 testes/regras passaram sem alteração; gate anterior WSL/PostgreSQL isolado com 401 aprovados, zero falhas/ignorados, build sem avisos/erros e formatação focada aprovada. [Implementação e RED/GREEN](docs/api/perfil-atualizacao-consistencia.md); [estudo offline 24](docs/estudos/24-atualizacao-de-perfil-e-consistencia.html). Vínculo obrigatório ausente retorna 400/erros, sem reparo automático; usuário inexistente mantém 404. Admin conserva o legado: PUT ecoa telefone, GET devolve vazio. Sem migration nova. Roles combinadas, concorrência e contrato global de erros ficam separados.

| Método | Rota | Acesso | Descrição |
|---|---|---|---|
| `GET` | `/api/perfil` | Autenticado | Retorna perfil do usuário logado |
| `PUT` | `/api/perfil` | Autenticado | Atualiza nome e telefone |
| `PATCH` | `/api/perfil/alterar-senha` | Autenticado | Altera a senha |

**Body PUT:**
```json
{ "nomeCompleto": "Nome Atualizado", "telefone": "62999990000" }
```

**Body PATCH alterar-senha:**
```json
{ "senhaAtual": "<SENHA_ATUAL_PRIVADA>", "novaSenha": "<NOVA_SENHA_PRIVADA>" }
```

---

### 💈 Barbeiros — `/api/barbeiros`

| Método | Rota | Acesso | Descrição |
|---|---|---|---|
| `GET` | `/api/barbeiros` | Público | Lista barbeiros ativos |
| `GET` | `/api/barbeiros/{id}` | Público | Busca barbeiro por ID |
| `POST` | `/api/barbeiros` | Admin | Cria barbeiro com login |

**Body POST (Admin cria barbeiro):**
```json
{
  "nomeCompleto": "Carlos Silva",
  "email": "carlos@barbearia.com",
  "telefone": "62999990001",
  "senha": "<SENHA_FORTE_PRIVADA_DO_BARBEIRO>",
  "foto": null
}
```

**Resposta GET lista:**
```json
[
  { "id": "guid", "nome": "Carlos Silva", "telefone": "62999990001", "foto": null }
]
```

---

### 📅 Disponibilidades — `/api/barbeiros/{barbeiroId}/disponibilidades`

| Método | Rota | Acesso | Descrição |
|---|---|---|---|
| `GET` | `/api/barbeiros/{id}/disponibilidades` | Público | Lista agenda do barbeiro |
| `POST` | `/api/barbeiros/{id}/disponibilidades` | Admin / Barbeiro | Define agenda por dia |

O fluxo interno de atualização localiza a disponibilidade pelo próprio ID, incluindo inativas para reativação, publicado em `7ce0941` após aprovação do diff. As consultas operacionais continuam retornando somente ativas. Não foi criada rota HTTP de edição. Os dez testes aprovados passaram sem alteração; gate anterior com 358 aprovados, zero falhas/ignorados, build sem avisos/erros e formatação focada aprovada. Veja o [estudo 22](docs/estudos/22-id-da-disponibilidade-e-consulta.html) para a diferença entre ID da disponibilidade e ID do barbeiro. Cobertura nova usa InMemory; não comprova concorrência ou autorização de uma futura rota.

**Body POST:**
```json
{
  "diaSemana": "Segunda",
  "horarioInicio": "08:00",
  "horarioFim": "18:00"
}
```

**Dias válidos:** `Domingo, Segunda, Terca, Quarta, Quinta, Sexta, Sabado`

**Resposta:**
```json
{
  "id": "guid",
  "diaSemana": "Segunda",
  "horarioInicio": "08:00",
  "horarioFim": "18:00",
  "ativo": true
}
```

---

### ✂️ Serviços — `/api/servicos`

| Método | Rota | Acesso | Descrição |
|---|---|---|---|
| `GET` | `/api/servicos` | Público | Lista serviços ativos |
| `POST` | `/api/servicos` | Admin | Cadastra novo serviço |
| `PATCH` | `/api/servicos/{id}/preco` | Admin | Altera somente o preço, preservando valores combinados das reservas anteriores |

**Body PATCH:** `{ "preco": 50.99 }`. Exige API key válida e JWT de Admin; retorna `200` com `ServicoResponse`, `400` para valor/body inválido e `404` para serviço inexistente. Aceita preço positivo com até duas casas decimais, máximo `99999999.99`, sem arredondar frações de centavo. Nome, descrição, duração e situação ativa não são editados por essa rota. Veja o [contrato e procedimento de validação](docs/api/servicos-preco.md).

**Body POST:**
```json
{
  "nome": "Corte Degradê",
  "preco": 45.00,
  "duracaoMinutos": 45,
  "descricao": "Corte moderno com máquina e tesoura"
}
```

**Resposta GET lista:**
```json
[
  {
    "id": "guid",
    "nome": "Corte Degradê",
    "descricao": "Corte moderno com máquina e tesoura",
    "preco": 45.00,
    "duracaoMinutos": 45
  }
]
```

---

### 👤 Clientes — `/api/clientes`

| Método | Rota | Acesso | Descrição |
|---|---|---|---|
| `GET` | `/api/clientes/meu-perfil` | Autenticado | Retorna perfil do cliente logado |
| `GET` | `/api/clientes/{id}` | Autenticado | Busca cliente por ID |

---

### 🗓️ Agendamentos — `/api/agendamentos`

| Método | Rota | Acesso | Descrição |
|---|---|---|---|
| `GET` | `/api/agendamentos` | Autenticado | Admin vê todos; Barbeiro vê os seus; Cliente vê os seus |
| `GET` | `/api/agendamentos/{id}` | Autenticado | Busca agendamento por ID |
| `GET` | `/api/agendamentos/horarios-disponiveis` | Público | Retorna slots disponíveis |
| `POST` | `/api/agendamentos` | Autenticado | Cria agendamento |
| `PATCH` | `/api/agendamentos/{id}/confirmar` | Admin | Confirma agendamento |
| `PATCH` | `/api/agendamentos/{id}/cancelar` | Admin, Cliente próprio ou Barbeiro vinculado | Cancela agendamento respeitando as regras do estado |

Cancelamento exige API key e JWT válidos. Cliente só pode cancelar sua reserva; Barbeiro precisa de `BarbeiroId` válido no JWT, igual ao da reserva. Falta de role permitida ou vínculo incorreto retorna `403` antes de alterar o agendamento. Sucesso preserva `204` sem corpo e o preço combinado. Veja o [contrato do cancelamento](docs/api/agendamentos-cancelamento.md) e o [estudo 19](docs/estudos/19-cancelamento-e-autorizacao.html).

**Query params — horarios-disponiveis:**
```
GET /api/agendamentos/horarios-disponiveis
  ?barbeiroId=guid
  &servicoId=guid
  &data=10/05/2026
```

**Resposta horarios-disponiveis:**
```json
[
  { "horario": "08:00", "disponivel": true },
  { "horario": "08:45", "disponivel": false },
  { "horario": "09:30", "disponivel": true }
]
```

**Body POST agendamento:**
```json
{
  "barbeiroId": "guid",
  "servicoId": "guid",
  "dataHora": "2026-05-10T10:00:00",
  "observacao": "Primeira visita"
}
```

> ⚠️ `ClienteId` não é necessário — é resolvido automaticamente pelo token JWT.

**Resposta GET lista:**
```json
[
  {
    "id": "guid",
    "nomeCliente": "João Silva",
    "nomeBarbeiro": "Carlos Silva",
    "nomeServico": "Corte Degradê",
    "precoServico": 45.00,
    "dataHora": "2026-05-10T10:00:00Z",
    "status": "Pendente"
  }
]
```

**Status possíveis:** `Pendente → Confirmado → Concluido` / `Cancelado`

---

### Conexão Mercado Pago — início OAuth

`POST /api/integracoes/mercado-pago/autorizacao` exige `X-API-Key` e JWT com role `Admin` e identificador do usuário. Retorna `urlAutorizacao` e `expiraEm`, com `Cache-Control: no-store`. Configuração inválida retorna `503` com título `MercadoPagoNaoConfigurado`.

Configure `MercadoPago__ClientId`, `MercadoPago__ClientSecret` e `MercadoPago__RedirectUri` somente no ambiente/cofre. O redirect deve usar HTTPS, sem credenciais ou fragmento, e corresponder ao cadastro no provedor. Não enviar segredo ao frontend.

Somente o GET do callback recebe retorno sem API key/JWT e valida state temporário de uso único. Recusa válida retorna `AutorizacaoRecusada`. A conexão é opt-in: com `MercadoPago__ConexaoEnabled=true` e `MercadoPago__Sandbox=true`, o servidor pode trocar o código com PKCE e retornar `Conectado` após salvar os tokens criptografados. Desabilitada por padrão, preserva `503 MercadoPagoTrocaTokenPendente`. Não retorna tokens ao navegador.

É necessário revisar/aplicar a migration `20261005172851_AddConexaoMercadoPago` ao ambiente correto e validar a proteção/persistência das chaves Data Protection antes de usar sandbox remoto. A migration foi aplicada somente ao banco isolado de testes do WSL; o banco da aplicação não foi modificado. Não ativar produção: renovação, desconexão/revogação, reconexão concorrente, checkout e notificações continuam pendentes. Nenhuma conta real foi conectada e os pagamentos existentes continuam simulados.

GREEN no WSL com PostgreSQL incluído: 125 testes aprovados (22 unitários + 103 integração), zero falhas/ignorados; build sem avisos/erros. Swagger declara callback com `security: [{}]`. O diff aguarda revisão final. Veja [contrato e riscos](docs/pagamentos-mercado-pago.md), [estudo de proteção](docs/estudos/05-protecao-de-tokens-e-persistencia.html) e [testes no WSL](docs/ambiente-wsl.md).

### 💳 Pagamentos — `/api/pagamentos`

Troca OAuth e persistência protegida foram implementadas após RED, sem alterar as expectativas dos 16 testes de troca. Isso não implementa o checkout ou pagamento real; este endpoint continua utilizando o mock. Veja o [estudo da troca](docs/estudos/04-troca-de-tokens-e-falhas.html).

| Método | Rota | Acesso | Descrição |
|---|---|---|---|
| `POST` | `/api/pagamentos/{agendamentoId}` | Autenticado | Processa pagamento |

**Resposta:**
```json
{
  "id": "guid",
  "valor": 45.00,
  "status": "Aprovado",
  "gatewayTransacaoId": "MOCK-guid",
  "gateway": "Mock"
}
```

**Status possíveis:** `Pendente → Aprovado → Reembolsado` / `Recusado`

---

## 🧠 Regras de negócio

- Registro cria automaticamente perfil de cliente — sem etapa dupla
- `ClienteId` resolvido pelo token JWT — cliente não precisa informá-lo
- Barbeiro não pode agendar no seu próprio dia sem agenda cadastrada
- Sistema valida se horário está dentro do expediente do barbeiro
- Não é possível agendar dois clientes no mesmo horário para o mesmo barbeiro
- Conflito usa a duração do serviço de cada reserva; atendimentos consecutivos são permitidos
- Agendamentos `Cancelado` liberam o horário para novos agendamentos
- Criação e consulta consideram ocupação somente nos estados `Pendente` e `Confirmado`
- Agendamentos só confirmam se estiverem `Pendente`
- Agendamentos só cancelam se não estiverem `Concluido`
- Pagamentos aprovados não podem ser reprocessados
- E-mail único por usuário no sistema

Detalhes da comparação de intervalos em [sobreposição da agenda](docs/api/agendamentos-sobreposicao.md). Duração congelada, dia de Brasília e admissão concorrente por lock transacional foram publicados em `be6ee8a`, com [GREEN e riscos documentados](docs/api/agendamentos-consistencia.md): 348 testes aprovados no gate anterior, zero falhas/ignorados. Os 54 casos aprovados foram preservados; dois testes suplementares protegem legado atravessando o dia e erro interno de admissão. O mantenedor aplicou a [migration com backup e conferência local](docs/operacao/migracao-duracao-agendada.md): uma reserva preenchida, zero durações nulas/inválidas e GET autenticado 200. Backfill é estimativa dos dados antigos de teste; não executar novamente o SQL nesse banco. Novas instalações ainda exigem migração antes do modelo atualizado. [Estudo offline 21](docs/estudos/21-duracao-calendario-e-concorrencia.html).

---

## ⚠️ Códigos de resposta

| Código | Significado |
|---|---|
| `200` | Sucesso |
| `201` | Criado com sucesso |
| `204` | Sucesso sem conteúdo |
| `400` | Dados inválidos — ver campo `erros` ou `mensagem` |
| `401` | API key ausente, ou JWT ausente/inválido em endpoint protegido |
| `403` | API key inválida, ou usuário sem permissão suficiente |
| `404` | Recurso não encontrado |
| `500` | Erro interno do servidor |

**Formato de erro:**
```json
{ "mensagem": "Descrição do erro" }
```
```json
{ "erros": ["Campo X é obrigatório.", "Campo Y inválido."] }
```

---

## 💳 Pagamento

Arquitetura plugável via `IPaymentService`. Atualmente usa `MockPaymentService`. Para integrar gateway real:

```csharp
public class MercadoPagoService : IPaymentService { ... }
public class StripeService : IPaymentService { ... }
```

---

## 📁 Modelo de dados

```
ApplicationUser (Identity)
  ├── Role: Admin
  ├── Role: Barbeiro ──→ Barbeiro (entidade)
  │                         └── DisponibilidadeBarbeiro (por dia da semana)
  └── Role: Cliente  ──→ Cliente (entidade)

Agendamento
  ├── ClienteId ──→ Cliente
  ├── BarbeiroId ──→ Barbeiro
  ├── ServicoId ──→ Servico
  ├── Status: Pendente → Confirmado → Concluido / Cancelado
  └── Pagamento
        └── Status: Pendente → Aprovado → Reembolsado / Recusado
```

---

## ⚙️ Como rodar localmente

### Pré-requisitos
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [PostgreSQL 15+](https://www.postgresql.org/download/)

### 1. Clone o repositório
```bash
git clone https://github.com/SEU_USUARIO/barberapp-api.git
cd barberapp-api
```

### 2. Configure os secrets locais

Use variáveis de ambiente, Secret Manager ou um cofre do ambiente. Os valores abaixo são placeholders deliberadamente não utilizáveis; substitua-os somente no seu ambiente e nunca os versione:

```powershell
$env:ConnectionStrings__DefaultConnection = "<CONNECTION_STRING_PRIVADA>"
$env:JwtSettings__SecretKey = "<JWT_SECRET_PRIVADO_COM_ENTROPIA_ADEQUADA>"
$env:JwtSettings__Issuer = "<ISSUER_DO_AMBIENTE>"
$env:JwtSettings__Audience = "<AUDIENCE_DO_AMBIENTE>"
$env:JwtSettings__ExpiracaoHoras = "<HORAS_DE_EXPIRACAO>"
$env:ApiKey__Value = "<API_KEY_PRIVADA_GERADA_ALEATORIAMENTE>"
```

Na configuração do .NET, `__` representa `:`; por exemplo, `ApiKey__Value` preenche `ApiKey:Value`. A aplicação recusa iniciar se a API key estiver ausente, vazia ou contiver apenas espaços. Nunca coloque credenciais em `appsettings*.json`, documentação, arquivos `.http`, código ou logs.

### Bootstrap inicial do administrador

O bootstrap não é um endpoint. Ele é executado durante a inicialização da aplicação e vem desabilitado quando `BootstrapAdmin:Enabled` está ausente ou é `false`. As roles `Admin`, `Barbeiro` e `Cliente` continuam sendo garantidas independentemente do bootstrap.

Para a criação inicial, configure temporariamente estas variáveis no ambiente seguro de execução:

```powershell
$env:BootstrapAdmin__Enabled = "true"
$env:BootstrapAdmin__NomeCompleto = "<NOME_DO_ADMINISTRADOR_INICIAL>"
$env:BootstrapAdmin__Email = "<EMAIL_PRIVADO_DO_ADMINISTRADOR_INICIAL>"
$env:BootstrapAdmin__Password = "<SENHA_FORTE_GERADA_FORA_DO_REPOSITORIO>"
```

Inicie a aplicação uma vez, confirme por um canal seguro que a conta foi criada com a role `Admin` e então desabilite o bootstrap e remova o segredo do ambiente:

```powershell
$env:BootstrapAdmin__Enabled = "false"
Remove-Item Env:BootstrapAdmin__Password -ErrorAction SilentlyContinue
```

Remova também `BootstrapAdmin__NomeCompleto` e `BootstrapAdmin__Email` quando não forem mais necessários. Em produção, retire esses valores do mecanismo de deploy/cofre, não apenas da sessão local.

O bootstrap usa fail-fast:

- `Enabled` precisa ser booleano; quando for `true`, nome, email e senha precisam estar preenchidos. Campo inválido ou ausente impede a inicialização sem imprimir seu valor.
- Falha ao criar uma role ou rejeição do Identity impede a inicialização e expõe somente códigos de erro, não senha ou descrições potencialmente sensíveis.
- Se o email configurado já pertencer a uma conta sem a role `Admin`, a aplicação falha e **não promove** essa conta automaticamente. A situação deve ser investigada manualmente.
- Se outra instância estiver criando o mesmo admin, a instância perdedora consulta o estado até 10 vezes, com nove esperas de 100 ms (aproximadamente 900 ms). Ela só continua quando a conta concorrente já possui a role `Admin`; nunca atribui a role por conta própria.
- Se a criação do usuário funcionar, mas a associação à role falhar, o bootstrap tenta apagar o usuário como compensação. Se o cleanup retornar falha ou o provedor lançar uma exception, a inicialização falha e o banco pode exigir inspeção e correção manual antes de uma nova tentativa.

Não mantenha o bootstrap habilitado como mecanismo permanente de administração. Criação, recuperação ou promoção posterior de administradores exige um fluxo operacional próprio e auditável.

### 3. Execute as migrations
```bash
dotnet ef database update --project BarberApp.Infrastructure --startup-project BarberApp.API
```

### 4. Rode a API
```bash
dotnet run --project BarberApp.API
```

### 5. Acesse o Swagger
```
http://localhost:5087/swagger
```

No Swagger, use **Authorize** para informar `X-API-Key`; em operações autenticadas, informe também o Bearer token. O Swagger só é publicado no ambiente `Development`.

---

## 🧪 Testes

Há um projeto real de integração, `BarberApp.IntegrationTests`. Ele sobe a API com `WebApplicationFactory`, usa um banco EF Core InMemory isolado e valida autenticação por API key, compatibilidade JWT, casos de borda, contrato Swagger/OpenAPI, ausência de segredos na configuração versionada e o bootstrap administrativo.

```powershell
# Toda a solução; confira no resumo quantos testes foram descobertos e executados.
dotnet test BarberApp.slnx --no-restore

# Saída detalhada
dotnet test BarberApp.slnx --logger "console;verbosity=normal"

# Apenas integração
dotnet test .\BarberApp.IntegrationTests\BarberApp.IntegrationTests.csproj --no-restore
```

`BarberApp.UnitTests` cobre invariantes das entidades; execute ambos os projetos pela solução. O banco InMemory não substitui testes contra PostgreSQL para migrations e comportamentos específicos do provedor.

A consulta local `GET /api/integracoes/mercado-pago/status` está implementada: exige API key + JWT Admin identificado, retorna apenas status, contaId, expiraEm e sandbox, sem tokens. Estados: NaoConectado, Conectado ou Expirado. Não consulta o provedor nem garante validade remota. Após aprovação dos 16 testes, implementação sem alterá-los; suíte completa no WSL com PostgreSQL: 141 aprovados, zero falhas/ignorados. Build e formatação do recorte aprovados; diff revisado pelo mantenedor e registrado em `86cba24`. Veja [contrato](docs/pagamentos-mercado-pago.md) e [estudo](docs/estudos/06-status-local-da-conexao.html).

Renovação manual implementada em `POST /api/integracoes/mercado-pago/renovacao`, exige API key + JWT Admin identificado e conexão OAuth habilitada/configurada. Usa o refresh protegido da conta, valida ambiente/identidade e protege/grava ambos os novos tokens antes de responder somente com metadados. Os 28 testes aprovados foram mantidos sem alteração: GREEN da solução no WSL com PostgreSQL isolado, 169 aprovados, zero falhas/ignorados; build sem avisos/erros e lint do recorte aprovado. Diff em revisão. Sem renovação automática, garantia de recuperação/concorrência ou validação com conta real; pagamentos continuam mock. Contrato, riscos e exercícios em [estudo 07](docs/estudos/07-renovacao-e-rotacao-de-tokens.html).

O desenvolvimento segue TDD para tudo que for criado ou modificado: primeiro um teste falhando pelo motivo correto (RED), depois a implementação mínima (GREEN) e, por fim, refatoração com a suíte sempre verde. Quando houver etapa de revisão humana, os testes devem ser aprovados antes da implementação.

---

### Concorrência de credenciais — implementação em revisão

A renovação manual foi aprovada e registrada em `9f760ae`. Após aprovação dos nove testes de concorrência, implementada exclusividade local entre renovação e callback até terminar a gravação. Concorrente recebe 409 MercadoPagoOperacaoEmAndamento sem chamar o provedor; callback rejeitado antes do envio mantém state válido para nova tentativa manual. Status permanece disponível. GREEN no WSL com PostgreSQL isolado: 178 aprovados, zero falhas/ignorados; build sem avisos/erros e lint do recorte aprovado, sem alterar os testes. Não é proteção entre múltiplas instâncias nem recuperação de falha remota. Sem nova migration, chamadas reais ou pagamentos habilitados. Veja [estudo 08](docs/estudos/08-concorrencia-e-ordem-das-operacoes.html); diff aguarda revisão final.

### Recuperação após renovação incerta — implementação em revisão

O incremento local de concorrência foi aprovado e registrado em `0d485a8`. Após aprovação dos testes, implementada recuperação conservadora: registrar pendência antes de chamar o provedor, mostrar ReautorizacaoNecessaria e bloquear renovação enquanto houver incerteza, inclusive em novo host. Nova autorização concluída e persistida permite recuperar. A sinalização é preventiva e não comprova revogação remota; sucesso da própria renovação também limpa a pendência.

Os testes revisados foram aprovados e não foram alterados durante GREEN. Suíte completa no WSL com PostgreSQL isolado: 191 aprovados, zero falhas/ignorados; build sem avisos/erros, lint do recorte aprovado e modelo EF consistente. Veja [estudo 09](docs/estudos/09-recuperacao-duravel-e-testes-vivos.html). Migration `20261020213112_AddEstadoRecuperacaoMercadoPago` validada apenas no banco de testes: revise [SQL](docs/sql/20261020213112_AddEstadoRecuperacaoMercadoPago.sql), confirme o baseline e planeje backup antes de aplicar ao banco da aplicação. Reversão perde o marcador e pode reativar credenciais incertas; não executar automaticamente. Sem validação de crash real/keyring, coordenação distribuída ou pagamentos reais. Diff aguarda aprovação final.

## 👨‍💻 Autor: José Tyllan Pinto Almeida

Desenvolvido como projeto de portfólio para demonstrar domínio de:

- Clean Architecture em .NET 10
- API REST com boas práticas
- Autenticação e autorização com JWT e roles
- Entity Framework Core com PostgreSQL
- Validações com FluentValidation
- Padrões SOLID e separação de responsabilidades
- Arquitetura extensível para integrações futuras
- Testes automatizados com xUnit, Moq e FluentAssertions

---

*Projeto em desenvolvimento ativo — contribuições e sugestões são bem-vindas.*

## Qualificação local das chaves — 22/10/2026

O mantenedor aplicou as duas migrations Mercado Pago ao banco local com backup prévio e conferiu histórico/schema. Validou API key via User Secrets e JWT Admin: status 200 NaoConectado. A API não está conectada a uma conta real. UserSecretsId é metadado versionável; valores do Secret Manager ficam fora do repositório, sem criptografia própria, e são para desenvolvimento. Não imprimir user-secrets list nem copiar o arquivo de segredos.

Seis novos testes de caracterização verificam Data Protection em processos separados com chaves/texto fictícios isolados. Não modificam a criptografia da API nem tocam nas chaves do usuário. Execute pelo projeto de integração (o executável auxiliar é compilado/copiado automaticamente):

```powershell
dotnet test BarberApp.IntegrationTests/BarberApp.IntegrationTests.csproj --filter FullyQualifiedName~DataProtectionProcessTests
```

No WSL autorizado: seis passaram de primeira; suíte completa com PostgreSQL isolado, 197 aprovados, zero falhas/ignorados. Não houve RED funcional nem implementação de produção. Não confundir com validação do keyring/discriminador real da API ou DPAPI Windows: a prova é do componente com configuração explícita. Cópia bem-sucedida no mesmo contexto não garante recuperação em outra máquina. Veja [estudo 10](docs/estudos/10-chaves-processos-e-limites.html). Diff aguarda revisão humana; sem cobrança ou chamada real.

### Provider resolvido pela API — especificação e GREEN

Após aprovação do capítulo 10, log da API fornecido pelo mantenedor confirmou uso da pasta padrão Windows e DPAPI. Quatro novos ApiDataProtectionProcessTests especificam modos ainda não implementados do auxiliar: resolver o provider no contêiner do Program.cs, recuperar em outro processo com mesmo content root e rejeitar mudança de root/propósito ou keyring vazio. Somente chaves e configuração fictícias. Nenhuma implementação ou endpoint novo.

```powershell
dotnet test BarberApp.IntegrationTests/BarberApp.IntegrationTests.csproj --no-restore --filter FullyQualifiedName~ApiDataProtectionProcessTests
```

Resultado inicial WSL: quatro falhas por modo não suportado, antes de qualquer recuperação. Suíte com PostgreSQL isolado: 201 executados, 197 aprovados/quatro falhos, zero ignorados. Era um contrato pendente do auxiliar, não RED funcional da criptografia da API.

Após aprovação, os mesmos testes passaram sem alteração. ApiProbeFactory inicia o Program.cs via WebApplicationFactory, troca banco por InMemory, configuração por valores fictícios e keyring por diretório temporário. ApiProtectionScenario resolve o provider/discriminador do contêiner, sem SetApplicationName ou provider efêmero. Não há alteração no Program.cs nem endpoint novo. Dependências Mvc.Testing/InMemory do auxiliar usam as versões já existentes (10.0.5).

GREEN: 201 aprovados (22 unitários + 179 integração), zero falhas/ignorados, incluindo PostgreSQL isolado. Build sem erros/avisos e lint do recorte aprovado. Filtro de cópia do auxiliar agora permite só binários/metadados de runtime, sem appsettings; validado com output novo dos projetos de teste. Não remove arquivos antigos. Não executar os modos contra chaves reais: a prova Windows/perfil continua pendente e a geração na proteção não está desabilitada para esse uso manual. Veja [estudo 11](docs/estudos/11-provider-da-api-e-especificacao.html). Diff final aguarda revisão.

### Perfil Windows — GREEN automático e prova local relatada

Após publicação de 595e35e, onze novos testes especificaram primeiro as barreiras do modo perfil-*: confirmação explícita, propósito fixo, destino temporário exclusivo, root existente, não sobrescrever arquivo e não recuperar payload ausente. Inspeção sem operação criptográfica deve comprovar opções do contêiner com geração automática desabilitada e repositório/encryptor sem sobrescritas explícitas. Naquela etapa houve somente testes/documentação; a implementação foi autorizada depois, sem acessar chaves reais.

Revise o [procedimento](docs/operacao/prova-keyring-windows.md) e o [estudo 12](docs/estudos/12-perfil-windows-e-barreiras.html). Não executar os modos antigos apontando para o keyring real; podem gerar chaves. Os testes novos não certificam DPAPI ou recuperação Windows: a execução operacional dependerá de nova revisão mesmo com o modo implementado.

Resultado inicial da especificação no WSL com PostgreSQL isolado: 212 executados, 201 aprovados/11 falhos, zero ignorados; modos ainda desconhecidos, não RED funcional da API. Após aprovação, os onze testes passaram sem alteração. WindowsProfileScenario valida os parâmetros antes de inicializar a API, preserva seleção padrão de keyring/discriminador e desabilita geração automática inclusive na proteção. Usa criação exclusiva do arquivo fictício e rejeita criptografia do perfil fora do Windows.

GREEN automático anterior: 212 aprovados (22 unitários + 190 integração), zero falhas/ignorados; build sem avisos/erros e formatação do recorte aprovada. Naquela fase, inspeção e recusas foram verificadas no WSL, sem Protect/Unprotect do perfil Windows. Metadados sem sobrescrita explícita de encryptor não significam criptografia desabilitada.

Após aprovação/publicação de d0bdd68 e autorizações separadas, o mantenedor executou a prova nativa: inspeção/código 0, texto fictício protegido em destino novo e recuperação em outra chamada com status Recuperado/código 0. Informou duas chaves antes/depois e zero diferenças nos nomes, tamanhos e última escrita UTC. É evidência fornecida pelo mantenedor; o agente não leu suas chaves. Não comprova identidade bit a bit dos XMLs, restauração em outra máquina, crash ou tokens reais. Backup/recuperação da identidade DPAPI e integração de pagamentos continuam pendentes. Nenhuma alteração de código/testes nesta atualização documental, sem repetir a suíte. Detalhes, incidente de destino já existente e limites no [procedimento](docs/operacao/prova-keyring-windows.md) e no [estudo 12](docs/estudos/12-perfil-windows-e-barreiras.html).

### Backup — mesmo Windows/usuário, primeiro com chaves fictícias

Escopo escolhido pelo mantenedor: opção 1, sem garantir recuperação após formatação ou troca de computador. Um novo teste caracteriza cópia origem -> backup -> restaurado e recuperação pelo provider da API com o diretório restaurado explícito. Verifica igualdade de bytes/quantidades somente dos XMLs fictícios; passou desde a primeira execução, sem implementação de produção.

Suíte WSL anterior com PostgreSQL isolado: 213 aprovados, zero falhas/ignorados; build sem avisos/erros e formatação do recorte aprovada. A fixture não prova DPAPI. Incremento aprovado/publicado em 932921a.

Em 24/10/2026, após consentimento específico para o keyring compartilhado e ajuste de ACL, o mantenedor confirmou cópia de dois XMLs e restauração em outra pasta privada, com integridade SHA-256 conferida localmente sem divulgar material. api-recuperar apontado explicitamente para a pasta restaurada retornou Recuperado/código 0, no mesmo contexto Windows/usuário, usando texto fictício. Não usar perfil-recuperar para validar a cópia: ele leria o original. Veja [registro e limites](docs/operacao/backup-keyring-mesmo-windows.md) e [estudo 13](docs/estudos/13-backup-no-mesmo-contexto.html).

Essa prova não cobre perda do perfil/DPAPI, formatação, outro computador, crash ou tokens reais. ACLs verificadas nas pastas, não em cada XML; nenhuma comparação pós-recuperação final foi apresentada. Artefatos preservados, sem alteração da configuração da API. Esta atualização é documental; não repete a suíte anterior.

### Desconexão local — implementação em revisão

DELETE /api/integracoes/mercado-pago/conexao exige API key + JWT Admin identificado, retorna 204/no-store inclusive se já desconectado. Remove credenciais locais e invalida tentativas OAuth anteriores de todos os administradores; não revoga autorização remota. Operações alteradoras/início OAuth em disputa retornam 409; falha de persistência retorna 503 sem apagar o estado anterior. POST autorizacao também pode retornar conflito durante renovação/callback/exclusão.

Especificação aprovada: 17 testes HTTP com InMemory e provedor simulado, preservados durante implementação. RED inicial com 15 falhas por rota/OpenAPI ausente e dois aprovados. Novo caso PostgreSQL HTTP escrito antes da implementação também confirmou RED por 404. GREEN focado: os 18 passaram. Ver [contrato](docs/pagamentos-mercado-pago.md) e [estudo 14](docs/estudos/14-desconexao-local-e-revogacao.html).

A invalidação troca a geração das chaves no cache: states antigos deixam de ser aceitos, mas suas entradas só expiram pelo TTL original de dez minutos. Não é apagamento imediato da memória. Sem migration ou pacote novo. O teste relacional usa escopos distintos na mesma transação revertida; não prova commit durável/crash, atomicidade banco/cache ou coordenação entre processos. Não foram alterados o banco da aplicação, o keyring ou backups reais.

GREEN completo WSL com PostgreSQL isolado: 231 aprovados (22 unitários + 209 integração), zero falhas/ignorados. Build sem avisos/erros. Formatação aprovada nos nove C# do recorte exceto Program.cs, que mantém dois erros de whitespace anteriores à feature, confirmados em HEAD; lint integral não está aprovado. Diff final aguarda revisão humana.

### Limpeza dedicada de formatação — após 30ab1eb

Os dois trechos de espaços do Program.cs foram corrigidos em mudança separada, sem diferença de código ao ignorar whitespace. A checagem focada do formatter falhou antes e passou depois; build sem avisos/erros e 231 testes aprovados no WSL com PostgreSQL isolado, zero falhas/ignorados. Nenhum teste alterado. O lint global ainda falha em outros arquivos legados, preservados fora do escopo. Veja [estudo 15](docs/estudos/15-formatacao-sem-mudar-comportamento.html). Diff desta limpeza aguarda revisão humana; não é implementação de revogação remota.

### Preparação do checkout — preço combinado, implementação em revisão

Regras aprovadas para o checkout futuro: cliente paga apenas reserva própria futura Pendente/Confirmada, sem aprovar pagamento/confirmar reserva só por gerar URL. Neste incremento, preço preservado na criação da reserva com campo adicional precoAgendado; precoServico continua sendo preço atual do cadastro. Legado sem histórico permanece null. Mock de novas reservas usa o combinado, sem alterar campos/status/gateway; legado null conserva cálculo anterior exclusivamente no mock, não uma política aprovada para checkout real.

AgendamentoPriceSnapshotTests: RED inicial com 13 falhas/três aprovados; após aprovação, os mesmos 16 passaram sem alteração. Novo teste PostgreSQL confirmou coluna ausente antes da implementação e passou depois; caracterização adicional protege o mock legado. GREEN completo WSL com PostgreSQL isolado: 249 aprovados (22 unitários + 227 integração), zero falhas/ignorados; build sem avisos/erros e modelo EF consistente. [Estudo 17](docs/estudos/17-preco-combinado-e-contratos.html). Revogação remota permanece gate obrigatório; checkout ainda não implementado.

Migration 20261024233033_AddPrecoAgendado adiciona coluna nullable numeric(10,2), sem default/backfill, e constraint de positividade. Aplicada apenas ao banco isolado dos testes. **Antes de usar a API recompilada no banco local**, revisar/aplicar a migration separadamente: [procedimento e riscos](docs/operacao/migracao-preco-agendado.md), [SQL](docs/sql/20261024233033_AddPrecoAgendado.sql). Não executar Down automaticamente: apaga preços combinados. Frontend não foi modificado e precisará usar precoAgendado para mostrar o valor da reserva.

Lint integral continua pendente em trechos legados de AgendamentoService, Agendamento e AppDbContext; sem correção incidental. Nenhum segredo, banco da aplicação, chave ou backup alterado. Diff final aguarda revisão humana, sem commit/push pelo agente.
