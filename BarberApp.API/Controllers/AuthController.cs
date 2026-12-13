using BarberApp.Application.DTOs;
using BarberApp.Application.Services;
using BarberApp.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
namespace BarberApp.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly TokenService _tokenService;
    private readonly ICadastroUsuarioService _cadastroService;

    public AuthController(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        TokenService tokenService,
        ICadastroUsuarioService cadastroService)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _tokenService = tokenService;
        _cadastroService = cadastroService;
    }

    [HttpPost("registro")]
    public async Task<IActionResult> Registro([FromBody] RegistroRequest request, CancellationToken cancellationToken)
    {
        var resultado = await _cadastroService.RegistrarClienteAsync(request, cancellationToken);
        if (resultado.Cadastro is null)
            return BadRequest(new { erros = resultado.Erros });

        return Ok(resultado.Cadastro);
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var user = await _userManager.FindByEmailAsync(request.Email);

        if (user is null)
            return Unauthorized(new { mensagem = "E-mail ou senha inválidos." });

        var resultado = await _signInManager.CheckPasswordSignInAsync(user, request.Password, false);

        if (!resultado.Succeeded)
            return Unauthorized(new { mensagem = "E-mail ou senha inválidos." });

        var roles = await _userManager.GetRolesAsync(user);
        var token = _tokenService.GerarTokenComExpiracao(user.Id, user.Email!, user.NomeCompleto, roles, user.BarbeiroId);

        return Ok(new AuthResponse(token.Token, user.NomeCompleto, user.Email!, roles, token.ExpiraEm));
    }
}
