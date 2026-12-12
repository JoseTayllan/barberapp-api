namespace BarberApp.Domain.Interfaces;

public interface ITransacaoCadastroRepository
{
    Task<T> ExecutarAsync<T>(Func<Task<T>> operacao, Func<T, bool> confirmar,
        CancellationToken cancellationToken);
}
