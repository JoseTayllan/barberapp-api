using BarberApp.Application.DTOs;

namespace BarberApp.Application.Services;

public interface ICadastroUsuarioService
{
    Task<ResultadoCadastro<AuthResponse>> RegistrarClienteAsync(
        RegistroRequest request, CancellationToken cancellationToken);

    Task<ResultadoCadastro<BarberiroComLoginRespnse>> RegistrarBarbeiroAsync(
        CriarBarbeiroComLoginRequest request, CancellationToken cancellationToken);
}
