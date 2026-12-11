using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;

using BarberApp.Domain.Entities;
using BarberApp.Domain.Enums;
using BarberApp.Domain.Interfaces;
using BarberApp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace BarberApp.Infrastructure.Repositories
{
    public class AgendamentoRepository : IAgendamentoRepository
    {
        private readonly AppDbContext _context;

        public AgendamentoRepository(AppDbContext context)
        {
            _context = context;
        }

        public async Task<IEnumerable<Agendamento>> ObterPorBarbeiroAsync(Guid barbeiroId) =>
      await _context.Agendamentos
          .Include(a => a.Cliente)
          .Include(a => a.Barbeiro)
          .Include(a => a.Servico)
          .Where(a => a.BarbeiroId == barbeiroId)
          .OrderBy(a => a.DataHora)
          .ToListAsync();

        public async Task<Agendamento?> ObterPorIdAsync(Guid id) =>
            await _context.Agendamentos
                .Include(a => a.Cliente)
                .Include(a => a.Barbeiro)
                .Include(a => a.Servico)
                .FirstOrDefaultAsync(a => a.Id == id);
        public async Task<IEnumerable<Agendamento>> ObterPorBarbeiroEDataAsync(Guid barbeiroId, DateTime data)
        {
            var fusoHorario = TimeZoneInfo.FindSystemTimeZoneById("E. South America Standard Time");
            var diaLocal = TimeZoneInfo.ConvertTimeFromUtc(
                DateTime.SpecifyKind(data, DateTimeKind.Utc), fusoHorario).Date;
            var inicioUtc = TimeZoneInfo.ConvertTimeToUtc(diaLocal, fusoHorario);
            var fimUtc = TimeZoneInfo.ConvertTimeToUtc(diaLocal.AddDays(1), fusoHorario);

            return await _context.Agendamentos
                .Include(a => a.Servico)
                .Where(a => a.BarbeiroId == barbeiroId &&
                            a.DataHora < fimUtc &&
                            a.DataHora.AddMinutes(a.DuracaoAgendadaMinutos ?? a.Servico!.DuracaoMinuto) > inicioUtc)
                .OrderBy(a => a.DataHora)
                .ToListAsync();
        }

        public async Task AdicionarAsync(Agendamento agendamento)
        {
            try
            {
                await AdicionarComVerificacaoAsync(agendamento);
            }
            catch (Exception exception) when (exception is DbException or DbUpdateException or TimeoutException)
            {
                // O controller legado publica Message; detalhes do banco não fazem parte do contrato.
                throw new InvalidOperationException("Não foi possível salvar o agendamento. Tente novamente mais tarde.", exception);
            }
        }

        private async Task AdicionarComVerificacaoAsync(Agendamento agendamento)
        {
            if (!_context.Database.IsNpgsql())
            {
                // InMemory verifica o comportamento, mas não prova atomicidade entre instâncias.
                await AdicionarSeLivreAsync(agendamento);
                return;
            }

            if (_context.Database.CurrentTransaction is { } existente)
            {
                if (existente.GetDbTransaction().IsolationLevel != IsolationLevel.ReadCommitted)
                    throw new InvalidOperationException("A admissão de agendamentos requer uma transação ReadCommitted.");

                await BloquearBarbeiroAsync(agendamento.BarbeiroId);
                await AdicionarSeLivreAsync(agendamento);
                return;
            }

            await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
            await BloquearBarbeiroAsync(agendamento.BarbeiroId);
            await AdicionarSeLivreAsync(agendamento);
            await transaction.CommitAsync();
        }

        private async Task BloquearBarbeiroAsync(Guid barbeiroId)
        {
            // Todas as admissões deste barbeiro compartilham a mesma linha, inclusive entre processos.
            await _context.Barbeiros
                .FromSqlInterpolated($"SELECT * FROM \"Barbeiros\" WHERE \"Id\" = {barbeiroId} FOR UPDATE")
                .AsNoTracking()
                .ToListAsync();
        }

        private async Task AdicionarSeLivreAsync(Agendamento agendamento)
        {
            var duracao = agendamento.DuracaoAgendadaMinutos
                ?? await _context.Servicos.Where(s => s.Id == agendamento.ServicoId)
                    .Select(s => s.DuracaoMinuto).SingleAsync();
            var fim = agendamento.DataHora.AddMinutes(duracao);
            var conflito = await _context.Agendamentos
                .AsNoTracking()
                .Where(a => a.BarbeiroId == agendamento.BarbeiroId &&
                    (a.Status == StatusAgendamento.Pendente || a.Status == StatusAgendamento.Confirmado) &&
                    a.DataHora < fim &&
                    a.DataHora.AddMinutes(a.DuracaoAgendadaMinutos ?? a.Servico!.DuracaoMinuto) > agendamento.DataHora)
                .AnyAsync();

            if (conflito)
                throw new InvalidOperationException("Já existe um agendamento neste horário para este barbeiro.");

            await _context.Agendamentos.AddAsync(agendamento);
            await _context.SaveChangesAsync();
        }

        public async Task AtualizarAsync(Agendamento agendamento)
        {
            _context.Agendamentos.Update(agendamento);
            await _context.SaveChangesAsync();
        }
        public async Task<IEnumerable<Agendamento>> ObterPorClienteAsync(Guid clienteId) =>
        await _context.Agendamentos
           .Include(a => a.Cliente)
           .Include(a => a.Barbeiro)
           .Include(a => a.Servico)
           .Where(a => a.ClienteId == clienteId)
           .OrderBy(a => a.DataHora)
           .ToListAsync();

        public async Task<IEnumerable<Agendamento>> ObterTodosAsync() =>
        await _context.Agendamentos
           .Include(a => a.Cliente)
           .Include(a => a.Barbeiro)
           .Include(a => a.Servico)
           .OrderBy(a => a.DataHora)
           .ToListAsync();
    }
}
