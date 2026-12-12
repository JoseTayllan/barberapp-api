using BarberApp.Domain.Interfaces;
using BarberApp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace BarberApp.Infrastructure.Repositories;

public sealed class TransacaoCadastroRepository(AppDbContext context) : ITransacaoCadastroRepository
{
    public async Task<T> ExecutarAsync<T>(Func<Task<T>> operacao, Func<T, bool> confirmar,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operacao);
        ArgumentNullException.ThrowIfNull(confirmar);

        if (!context.Database.IsRelational())
            throw new InvalidOperationException("O cadastro consistente requer um banco relacional.");

        if (context.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("O cadastro deve iniciar sua própria transação.");

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var confirmado = false;
        try
        {
            var resultado = await operacao();
            if (confirmar(resultado))
            {
                await transaction.CommitAsync(cancellationToken);
                confirmado = true;
            }

            return resultado;
        }
        finally
        {
            // Sem commit, DisposeAsync desfaz todas as gravações da operação.
            // Desanexar impede reutilizar entidades cujo estado não foi confirmado.
            if (!confirmado)
                context.ChangeTracker.Clear();
        }
    }
}
