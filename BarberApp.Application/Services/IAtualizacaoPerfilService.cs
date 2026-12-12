using BarberApp.Application.DTOs;

namespace BarberApp.Application.Services;

public interface IAtualizacaoPerfilService
{
    Task<ResultadoAtualizacaoPerfil> AtualizarAsync(
        string usuarioId,
        bool cliente,
        bool barbeiro,
        AtualizarPerfilRequest request,
        CancellationToken cancellationToken);
}
