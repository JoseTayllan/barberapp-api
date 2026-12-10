# Autorização do cancelamento de agendamentos

Correção em revisão em 10/12/2026. Rota existente: `PATCH /api/Agendamentos/{id}/cancelar`, sem body. API key e JWT continuam obrigatórios. Não exige migration.

## Permissões

| Role | Permissão sobre reserva existente |
| --- | --- |
| Admin | Pode cancelar quando o estado permite. |
| Cliente | Precisa de perfil vinculado ao email do JWT e ser o ClienteId da reserva. |
| Barbeiro | Precisa de claim BarbeiroId com GUID válido, igual ao BarbeiroId da reserva. |
| Ausente/desconhecida | Acesso negado com 403. |

O filtro de roles aceita qualquer uma das três roles permitidas. Depois, a verificação de Cliente existente foi mantida, e a verificação de Barbeiro aplica-se quando essa role estiver presente. Não há novo atalho ou prioridade para Admin em tokens com roles combinadas; os testes aprovados cobrem uma role por cenário. A política de combinação de roles permanece fora deste incremento.

## Respostas

| Status | Situação |
| --- | --- |
| 204 sem corpo | Cancelamento autorizado e aceito pela regra de estado. |
| 400 | Regra de estado rejeita cancelamento; por exemplo, reserva Concluída. |
| 401 | API key ausente, ou JWT ausente/inválido com API key válida. |
| 403 | API key inválida, role não permitida ou falta de propriedade/vínculo exigido. |
| 404 | Reserva inexistente, após passar pelas barreiras de autenticação/roles. |

O UUID do profissional não vem do body ou de query para decidir a permissão. A comparação usa o vínculo do JWT validado e o profissional da reserva carregada do banco. `Guid.TryParse` permite recusar vínculos ausentes ou malformados sem lançar exceção de conversão. A chamada que cancela/persiste ocorre somente depois das verificações.

Preço combinado, identificadores e data da reserva permanecem. Nos casos de recusa especificados, estado e metadados também permanecem intactos. A entidade continua responsável pelas transições permitidas. Contratos legados de sucesso, ausência e erro de estado não foram substituídos por um novo formato global de erros.

## Evidência e limites

- RED: 19 casos HTTP, 13 aprovados e 6 falhas por retorno 204 no lugar de 403.
- GREEN: os mesmos 19 aprovados sem alteração; SHA256 `E1189DAB86C53D6CFE606885438D44D5A5AD8644153ABABC2E4C490A6DF06C28`.
- Suíte completa WSL: 291 aprovados, zero falhas/ignorados (22 unitários + 269 integração), com PostgreSQL isolado configurado.

A nova cobertura HTTP usa InMemory exclusivo por cenário. A execução dos outros testes PostgreSQL não comprova concorrência ou transações específicas de cancelamento. Não há política nova de prazo, reembolso, idempotência, combinação de roles ou corrida entre pagamento/cancelamento. Não foi feito cancelamento manual no banco Windows; nenhuma chamada a gateway ou operação com credencial real foi necessária. Commit/push ficam com o mantenedor após revisão final do diff.
