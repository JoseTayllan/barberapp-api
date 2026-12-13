# Expiração do AuthResponse — GREEN em revisão

Recorte de 12/12/2026, após publicação de `d14e679`: manter `AuthResponse.expiraEm` coerente com o JWT em `POST /api/Auth/registro` e `POST /api/Auth/login`. Mantenedor aprovou os 12 testes e a regra após o RED. Implementação concluída, aguardando revisão do diff.

## Implementação e GREEN

TokenService.GerarTokenComExpiracao devolve o record TokenGerado com a string assinada e token.ValidTo. Essa data reflete o exp do próprio payload, inclusive sua precisão. Não há segunda leitura do relógio para a resposta nem parsing da string JWT. O método GerarToken original mantém assinatura e parâmetro opcional, delegando ao novo método para devolver apenas a string.

AuthController.Login e CadastroUsuarioService.RegistrarClienteAsync consomem Token e ExpiraEm dessa mesma emissão. Campos/status HTTP, assinatura, claims, configuração da duração e transação do cadastro preservados. TokenGerado é um resultado entre camadas, não um novo formato JSON da API.

GREEN no WSL com PostgreSQL isolado: 12 testes focados aprovados; solução com 413 aprovados (22 unitários + 391 integração), zero falhas/ignorados. Build sem avisos/erros; formatação dos cinco arquivos C# do recorte aprovada. Lint global continua com pendências legadas fora deste incremento. Revisor independente sem bloqueadores; testes aprovados com o mesmo SHA256 registrado abaixo. Sem migration, alteração no banco Windows ou credenciais reais. Próximo gate: aprovação humana do diff.

## RED confirmado

Focado final: **12 executados, zero aprovados, 12 falhos, zero ignorados**. Completo WSL/PostgreSQL isolado: **413 casos, 401 aprovados, 12 falhos, zero ignorados** (22 unitários aprovados; integração com 391 casos, 379 aprovados/12 falhos). Todos os 401 anteriores continuam passando. Compilação normal, sem falha de startup.

Diagnóstico detalhado do console confirmou os 12 erros na linha 125, `Assert.Equal(observedExpiry, reportedExpiry)`, após assinatura, claims e duração configurada passarem. Uma e doze horas falham pela duração fixa; oito horas falhou nesta execução pela precisão/instante. Não usar a primeira falha auxiliar do relógio como evidência do comportamento da API.

Arquivo aprovado e preservado: `BarberApp.IntegrationTests/Identity/AuthExpirationConsistencyTests.cs`, SHA256 `D547C5339404BFD4E7E0D73D7BB1D4414308CA917E72EE5E0061CB52C0735F49`. No RED, nenhuma implementação ou teste anterior havia sido alterado. A correção começou após aprovação da igualdade exata.

## Problema observado

TokenService calcula a validade com `JwtSettings:ExpiracaoHoras`. AuthController.Login e CadastroUsuarioService.RegistrarClienteAsync calculam separadamente `DateTime.UtcNow.AddHours(8)` para a resposta. Isso pode informar uma expiração diferente do token efetivamente assinado, tanto por duração quanto por precisão/instante.

## Regra aprovada

- `expiraEm` deve representar exatamente, em UTC, o instante de `exp` do JWT devolvido na mesma resposta. Não recalcular outra data com relógio independente ou duração fixa.
- O JWT continua respeitando a duração configurada. O teste usa 1, 8 e 12 horas; não escolhe uma nova duração padrão nem muda a política do ambiente.
- Preservar 200 e campos `token`, `nome`, `email`, `roles`, `expiraEm`, além de assinatura HS256, issuer, audience, subject, role e vínculo BarbeiroId quando presente.
- Registro de Cliente e login das roles únicas Cliente/Barbeiro/Admin devem seguir a mesma regra. Não alterar o DTO de criação administrativa de barbeiro, que não devolve AuthResponse.

**Precisão proposta:** a emissão atual serializa `exp` em segundos inteiros. O teste converte o valor observado para data UTC e exige igualdade exata com `expiraEm`, sem tolerância nessa comparação. Isso é um contrato proposto para a emissão atual do projeto, não uma afirmação de que todo JWT precisa ter NumericDate inteiro; o RFC permite representação não inteira.

## Testes e relógio

`AuthExpirationConsistencyTests` contém 12 casos: três registros de Cliente e nove logins (três roles × três durações). Assinatura e claims são validadas com chave exclusivamente fictícia. Antes de comparar as datas, a validade do JWT é conferida contra a duração escolhida, para detectar se o override ficou preso à hora da factory base.

O teste usa leituras UTC antes/depois da chamada, sem sleeps ou dependência de `iat`, que o emissor atual não acrescenta. A checagem auxiliar da duração ordena esses extremos e admite dois segundos de ajuste do relógio do host. Essa margem não se aplica à igualdade `expiraEm == exp` e não permite esconder diferenças de horas.

Na primeira execução, um caso caiu na janela auxiliar invertida por recuo do relógio, antes de atingir a comparação principal. Essa falha não conta como RED funcional de expiraEm. A janela foi refinada enquanto a especificação ainda não estava aprovada; o código de produção permaneceu intacto. Limite: o teste não virtualiza o relógio nem garante suporte a ajustes arbitrários de horário durante a chamada.

Mesmo com oito horas configuradas, leituras independentes e frações de segundo podem divergir. Uma coincidência rara no segundo exato pode fazer um caso antigo de oito horas passar; não forçamos artificialmente sua falha. Uma e doze horas reproduzem de forma robusta a duração fixa incorreta.

## Ambiente e limites

HTTP com stores Identity e repositórios reais no PostgreSQL WSL, em schema exclusivo do helper existente. Cadastro exige transação relacional; não foi alterada fixture aprovada anterior. Sem banco Windows, chamadas remotas, segredos reais ou logs de token/chave.

ClockSkew zero é usado só na validação auxiliar do teste; a configuração do validador da API não é alterada. Refresh/revogação, escolha de duração, configuração inválida, expiração em chamadas protegidas e relógio virtualizado ficam fora deste incremento. A estrutura do contrato público permanece; a correção pretendida muda o valor temporal incorreto para refletir o token.

Referência: [RFC 7519, NumericDate e claim exp](https://www.rfc-editor.org/rfc/rfc7519). Estudo offline: `docs/estudos/25-expiracao-do-jwt-e-resposta.html`.
