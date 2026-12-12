using BarberApp.Application.DTOs;
using BarberApp.Application.Services;
using BarberApp.Domain.Interfaces;
using Microsoft.AspNetCore.Identity;

namespace BarberApp.Infrastructure.Identity;

public sealed class CadastroUsuarioService(
    UserManager<ApplicationUser> userManager,
    ClienteService clienteService,
    BarbeiroService barbeiroService,
    TokenService tokenService,
    ITransacaoCadastroRepository transacoes) : ICadastroUsuarioService
{
    public Task<ResultadoCadastro<AuthResponse>> RegistrarClienteAsync(
        RegistroRequest request, CancellationToken cancellationToken) =>
        transacoes.ExecutarAsync<ResultadoCadastro<AuthResponse>>(async () =>
        {
            var existente = await clienteService.ObterPorEmailAsync(request.Email);
            if (existente is not null)
                return new ResultadoCadastro<AuthResponse>(null, ["Já existe um cliente com este e-mail."]);

            var user = new ApplicationUser
            {
                NomeCompleto = request.NomeCompleto,
                Email = request.Email,
                UserName = request.Email
            };

            var resultado = await userManager.CreateAsync(user, request.Password);
            if (!resultado.Succeeded)
                return new ResultadoCadastro<AuthResponse>(null,
                    resultado.Errors.Select(error => error.Description).ToArray());

            var role = await userManager.AddToRoleAsync(user, "Cliente");
            if (!role.Succeeded)
                return new ResultadoCadastro<AuthResponse>(null,
                    ["Não foi possível atribuir o perfil de acesso."]);

            await clienteService.CriarAsync(request.NomeCompleto, request.Email, request.Telefone);
            var roles = await userManager.GetRolesAsync(user);
            var token = tokenService.GerarToken(user.Id, user.Email!, user.NomeCompleto, roles, user.BarbeiroId);
            var cadastro = new AuthResponse(token, user.NomeCompleto, user.Email!, roles,
                DateTime.UtcNow.AddHours(8));

            // A resposta só sai da unidade de trabalho depois do commit.
            return new ResultadoCadastro<AuthResponse>(cadastro, Array.Empty<string>());
        }, resultado => resultado.Sucesso, cancellationToken);

    public Task<ResultadoCadastro<BarberiroComLoginRespnse>> RegistrarBarbeiroAsync(
        CriarBarbeiroComLoginRequest request, CancellationToken cancellationToken) =>
        transacoes.ExecutarAsync<ResultadoCadastro<BarberiroComLoginRespnse>>(async () =>
        {
            var barbeiro = await barbeiroService.CriarAsync(request.NomeCompleto, request.Telefone, request.Foto);
            var user = new ApplicationUser
            {
                UserName = request.Email,
                Email = request.Email,
                NomeCompleto = request.NomeCompleto,
                BarbeiroId = barbeiro.Id
            };

            var resultado = await userManager.CreateAsync(user, request.Senha);
            if (!resultado.Succeeded)
                return new ResultadoCadastro<BarberiroComLoginRespnse>(null,
                    resultado.Errors.Select(error => error.Description).ToArray());

            var role = await userManager.AddToRoleAsync(user, "Barbeiro");
            if (!role.Succeeded)
                return new ResultadoCadastro<BarberiroComLoginRespnse>(null,
                    ["Não foi possível atribuir o perfil de acesso."]);

            var cadastro = new BarberiroComLoginRespnse(barbeiro.Id, user.Id, barbeiro.Nome,
                user.Email!, barbeiro.Telefone);
            return new ResultadoCadastro<BarberiroComLoginRespnse>(cadastro, Array.Empty<string>());
        }, resultado => resultado.Sucesso, cancellationToken);
}
