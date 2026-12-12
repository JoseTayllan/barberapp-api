using BarberApp.Application.DTOs;
using BarberApp.Application.Services;
using BarberApp.Domain.Interfaces;
using Microsoft.AspNetCore.Identity;

namespace BarberApp.Infrastructure.Identity;

public sealed class AtualizacaoPerfilService(
    UserManager<ApplicationUser> userManager,
    ClienteService clienteService,
    BarbeiroService barbeiroService,
    ITransacaoCadastroRepository transacoes) : IAtualizacaoPerfilService
{
    public Task<ResultadoAtualizacaoPerfil> AtualizarAsync(
        string usuarioId,
        bool cliente,
        bool barbeiro,
        AtualizarPerfilRequest request,
        CancellationToken cancellationToken) =>
        transacoes.ExecutarAsync(async () =>
        {
            var user = await userManager.FindByIdAsync(usuarioId);
            if (user is null)
                return new ResultadoAtualizacaoPerfil(null, Array.Empty<string>(), UsuarioNaoEncontrado: true);

            // As flags vêm das claims autenticadas; os vínculos vêm do usuário persistido.
            // Preserva a precedência existente de Cliente sobre Barbeiro.
            if (cliente)
            {
                var perfil = await clienteService.ObterPorEmailAsync(user.Email!);
                if (perfil is null)
                    return new ResultadoAtualizacaoPerfil(null, ["Perfil de cliente não encontrado."]);
            }
            else if (barbeiro)
            {
                if (!user.BarbeiroId.HasValue ||
                    await barbeiroService.ObterPorIdAsync(user.BarbeiroId.Value) is null)
                    return new ResultadoAtualizacaoPerfil(null, ["Perfil de barbeiro não encontrado."]);
            }

            user.NomeCompleto = request.NomeCompleto;
            var resultado = await userManager.UpdateAsync(user);
            if (!resultado.Succeeded)
                return new ResultadoAtualizacaoPerfil(null,
                    resultado.Errors.Select(error => error.Description).ToArray());

            if (cliente)
            {
                await clienteService.AtualizarAsync(user.Email!, request.NomeCompleto, request.Telefone);
            }
            else if (barbeiro)
            {
                await barbeiroService.AtualizarNomeAsync(user.BarbeiroId!.Value,
                    request.NomeCompleto, request.Telefone);
            }

            var roles = await userManager.GetRolesAsync(user);
            // Admin sem domínio conserva o eco do telefone, sem criar perfil automaticamente.
            var perfilAtualizado = new PerfilResponse(user.Id, user.NomeCompleto,
                user.Email!, request.Telefone, roles);
            return new ResultadoAtualizacaoPerfil(perfilAtualizado, Array.Empty<string>());
        }, resultado => resultado.Sucesso, cancellationToken);
}
