namespace BarberApp.Application.Services;

public sealed class PagamentoOperacaoException : Exception
{
    private PagamentoOperacaoException(string mensagem) : base(mensagem) { }

    public static PagamentoOperacaoException AgendamentoNaoEncontrado() =>
        new("Agendamento não encontrado.");

    public static PagamentoOperacaoException ServicoNaoEncontrado() =>
        new("Serviço do agendamento não encontrado.");

    public static PagamentoOperacaoException JaProcessado() =>
        new("Pagamento já processado para este agendamento.");
}
