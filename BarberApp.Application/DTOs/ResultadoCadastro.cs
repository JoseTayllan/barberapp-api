namespace BarberApp.Application.DTOs;

public sealed record ResultadoCadastro<T>(T? Cadastro, IReadOnlyList<string> Erros) where T : class
{
    public bool Sucesso => Cadastro is not null;
}
