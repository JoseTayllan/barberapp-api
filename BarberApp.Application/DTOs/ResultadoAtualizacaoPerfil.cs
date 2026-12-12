namespace BarberApp.Application.DTOs;

public sealed record ResultadoAtualizacaoPerfil(
    PerfilResponse? Perfil,
    IReadOnlyList<string> Erros,
    bool UsuarioNaoEncontrado = false)
{
    public bool Sucesso => Perfil is not null;
}
