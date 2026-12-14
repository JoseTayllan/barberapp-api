namespace BarberApp.Application.Services;

public sealed class ClienteOperacaoException : Exception
{
    private ClienteOperacaoException(string mensagem) : base(mensagem) { }

    public static ClienteOperacaoException EmailJaCadastrado() =>
        new("Já existe um cliente com este e-mail.");
}
