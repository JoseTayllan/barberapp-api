using BarberApp.Application.DTOs;
using BarberApp.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BarberApp.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ServicosController : ControllerBase
{
    private readonly ServicoService _service;

    public ServicosController(ServicoService service)
    {
        _service = service;
    }

    [HttpGet]
    [AllowAnonymous] // público
    public async Task<IActionResult> Listar()
    {
        var servicos = await _service.ListarAtivosAsync();

        var response = servicos.Select(s => new ServicoResponse(
            s.Id, s.Nome, s.Descricao, s.Preco, s.DuracaoMinuto));

        return Ok(response);
    }

    [HttpPost]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Criar([FromBody] CriarServicoRequest request)
    {
        var servico = await _service.CriarAsync(
            request.Nome, request.Preco, request.DuracaoMinutos, request.Descricao);

        var response = new ServicoResponse(
            servico.Id, servico.Nome, servico.Descricao, servico.Preco, servico.DuracaoMinuto);

        return CreatedAtAction(nameof(Listar), response);
    }

    [HttpPatch("{id:guid}/preco")]
    [Authorize(Roles = "Admin")]
    [ProducesResponseType(typeof(ServicoResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AlterarPreco(Guid id, [FromBody] AlterarPrecoServicoRequest request)
    {
        var servico = await _service.AlterarPrecoAsync(id, request.Preco);
        if (servico is null)
            return NotFound(new { mensagem = "Serviço não encontrado." });

        return Ok(new ServicoResponse(servico.Id, servico.Nome, servico.Descricao,
            servico.Preco, servico.DuracaoMinuto));
    }
}
