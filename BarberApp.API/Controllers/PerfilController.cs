using BarberApp.Application.DTOs;
using BarberApp.Application.Services;
using BarberApp.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace BarberApp.API.Controllers;

[ApiController]
[Route("api/perfil")]
[Authorize]
public class PerfilController : ControllerBase
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ClienteService _clienteService;
    private readonly BarbeiroService _barbeiroService;
    private readonly IAtualizacaoPerfilService _atualizacaoPerfilService;

    public PerfilController(
        UserManager<ApplicationUser> userManager,
        ClienteService clienteService,
        BarbeiroService barbeiroService,
        IAtualizacaoPerfilService atualizacaoPerfilService)
    {
        _userManager = userManager;
        _clienteService = clienteService;
        _barbeiroService = barbeiroService;
        _atualizacaoPerfilService = atualizacaoPerfilService;
    }

    [HttpGet]
    public async Task<IActionResult> ObterPerfil()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var user = await _userManager.FindByIdAsync(userId);

        if (user is null)
            return NotFound(new { mensagem = "Usuário não encontrado." });

        var roles = await _userManager.GetRolesAsync(user);

        // Busca telefone dependendo da role
        var telefone = "";
        if (User.IsInRole("Cliente"))
        {
            var cliente = await _clienteService.ObterPorEmailAsync(user.Email!);
            telefone = cliente?.Telefone ?? "";
        }
        else if (User.IsInRole("Barbeiro") && user.BarbeiroId.HasValue)
        {
            var barbeiro = await _barbeiroService.ObterPorIdAsync(user.BarbeiroId.Value);
            telefone = barbeiro?.Telefone ?? "";
        }

        return Ok(new PerfilResponse(
            user.Id,
            user.NomeCompleto,
            user.Email!,
            telefone,
            roles));
    }

    [HttpPut]
    public async Task<IActionResult> AtualizarPerfil([FromBody] AtualizarPerfilRequest request,
        CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var resultado = await _atualizacaoPerfilService.AtualizarAsync(userId,
            User.IsInRole("Cliente"), User.IsInRole("Barbeiro"), request, cancellationToken);

        if (resultado.UsuarioNaoEncontrado)
            return NotFound(new { mensagem = "Usuário não encontrado." });

        if (resultado.Perfil is null)
            return BadRequest(new { erros = resultado.Erros });

        return Ok(resultado.Perfil);
    }

    [HttpPatch("alterar-senha")]
    public async Task<IActionResult> AlterarSenha([FromBody] AlterarSenhaRequest request)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var user = await _userManager.FindByIdAsync(userId);

        if (user is null)
            return NotFound(new { mensagem = "Usuário não encontrado." });

        var resultado = await _userManager.ChangePasswordAsync(
            user, request.SenhaAtual, request.NovaSenha);

        if (!resultado.Succeeded)
            return BadRequest(new { erros = resultado.Errors.Select(e => e.Description) });

        return Ok(new { mensagem = "Senha alterada com sucesso." });
    }
}
