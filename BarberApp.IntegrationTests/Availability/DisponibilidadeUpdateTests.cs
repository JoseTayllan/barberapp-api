using BarberApp.Application.Services;
using BarberApp.Domain.Entities;
using BarberApp.Domain.Enums;
using BarberApp.Infrastructure.Data;
using BarberApp.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BarberApp.IntegrationTests.Availability;

public sealed class DisponibilidadeUpdateTests
{
    [Fact]
    public async Task Atualizar_DeveLocalizarPeloIdDaDisponibilidade_EPreservarDemaisRegistros()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        var before = await scenario.CapturarAsync();

        await using (var context = scenario.CriarContexto())
        {
            await CriarService(context).Atualizar(scenario.Alvo.Id, "09:00", "17:00", true);
        }

        var after = await scenario.CapturarAsync();
        var target = Assert.Single(after, row => row.Id == scenario.Alvo.Id);
        var original = Assert.Single(before, row => row.Id == target.Id);
        Assert.Equal(TimeSpan.FromHours(9), target.Inicio);
        Assert.Equal(TimeSpan.FromHours(17), target.Fim);
        Assert.True(target.Ativo);
        Assert.Equal(original.BarbeiroId, target.BarbeiroId);
        Assert.Equal(original.Dia, target.Dia);
        Assert.Equal(original.CriadoEm, target.CriadoEm);
        Assert.NotNull(target.AtualizadoEm);
        Assert.Equal(DateTimeKind.Utc, target.AtualizadoEm.Value.Kind);
        Assert.Equal(before.Where(row => row.Id != target.Id), after.Where(row => row.Id != target.Id));
    }

    [Fact]
    public async Task Atualizar_DevePermitirReativarDisponibilidadeInativaPeloSeuId()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync(inativa: true);

        await using (var context = scenario.CriarContexto())
        {
            var service = CriarService(context);
            Assert.DoesNotContain(await service.ListarPorBarbeiroAsync(scenario.Barbeiro.Id),
                row => row.Id == scenario.Alvo.Id);
            await service.Atualizar(scenario.Alvo.Id, "08:00", "18:00", true);
        }

        await using var verification = scenario.CriarContexto();
        var saved = Assert.Single(await CriarService(verification).ListarPorBarbeiroAsync(scenario.Barbeiro.Id),
            row => row.Id == scenario.Alvo.Id);
        Assert.True(saved.Ativo);
        Assert.Equal(DiaSemana.Segunda, saved.DiaSemana);
        Assert.Equal(scenario.Barbeiro.Id, saved.BarbeiroId);
    }

    [Fact]
    public async Task Atualizar_DeveDesativarSomenteAlvo_ESemExcluirRegistro()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        var before = await scenario.CapturarAsync();

        await using (var context = scenario.CriarContexto())
        {
            await CriarService(context).Atualizar(scenario.Alvo.Id, "08:00", "18:00", false);
        }

        var after = await scenario.CapturarAsync();
        Assert.Equal(before.Length, after.Length);
        Assert.False(Assert.Single(after, row => row.Id == scenario.Alvo.Id).Ativo);
        Assert.Equal(before.Where(row => row.Id != scenario.Alvo.Id), after.Where(row => row.Id != scenario.Alvo.Id));
        await using var verification = scenario.CriarContexto();
        var service = CriarService(verification);
        Assert.DoesNotContain(await service.ListarPorBarbeiroAsync(scenario.Barbeiro.Id),
            row => row.Id == scenario.Alvo.Id);
        Assert.Null(await service.ObterPorDiaAsync(scenario.Barbeiro.Id, DiaSemana.Segunda));
    }

    [Fact]
    public async Task Atualizar_DeveRecusarIdInexistenteSemModificarDados()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        var before = await scenario.CapturarAsync();

        await using (var context = scenario.CriarContexto())
        {
            var exception = await Assert.ThrowsAsync<Exception>(() =>
                CriarService(context).Atualizar(Guid.NewGuid(), "09:00", "17:00", true));
            Assert.Equal("Disponibilidade Não encontrada.", exception.Message);
        }

        Assert.Equal(before, await scenario.CapturarAsync());
    }

    [Fact]
    public async Task Atualizar_NaoDeveInterpretarIdDoBarbeiroComoDisponibilidadeDeDomingo()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        var before = await scenario.CapturarAsync();

        await using (var context = scenario.CriarContexto())
        {
            var exception = await Assert.ThrowsAsync<Exception>(() =>
                CriarService(context).Atualizar(scenario.Barbeiro.Id, "10:00", "12:00", false));
            Assert.Equal("Disponibilidade Não encontrada.", exception.Message);
        }

        Assert.Equal(before, await scenario.CapturarAsync());
    }

    [Theory]
    [InlineData("invalido", "18:00", "Horário início inválido.")]
    [InlineData("08:00", "invalido", "Horário fim inválido.")]
    [InlineData("10:00", "09:00", null)]
    [InlineData("-01:00", "12:00", null)]
    [InlineData("08:00", "1.00:01", null)]
    public async Task Atualizar_DeveRecusarHorarioInvalidoSemModificarQualquerRegistro(
        string inicio, string fim, string? mensagem)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        var before = await scenario.CapturarAsync();

        await using (var context = scenario.CriarContexto())
        {
            var service = CriarService(context);
            if (mensagem is not null)
            {
                var exception = await Assert.ThrowsAsync<Exception>(() =>
                    service.Atualizar(scenario.Alvo.Id, inicio, fim, false));
                Assert.Equal(mensagem, exception.Message);
            }
            else
            {
                await Assert.ThrowsAsync<ArgumentException>(() =>
                    service.Atualizar(scenario.Alvo.Id, inicio, fim, false));
            }
        }

        Assert.Equal(before, await scenario.CapturarAsync());
    }

    private static DisponibilidadeService CriarService(AppDbContext context) =>
        new(new DisponibilidadeRepository(context), new BarbeiroRepository(context));

    private sealed record Estado(Guid Id, Guid BarbeiroId, DiaSemana Dia, TimeSpan Inicio,
        TimeSpan Fim, bool Ativo, DateTime CriadoEm, DateTime? AtualizadoEm);

    private sealed class Cenario : IDisposable
    {
        private readonly DbContextOptions<AppDbContext> _options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"availability-update-{Guid.NewGuid():N}").Options;

        public Barbeiro Barbeiro { get; } = new("ONLY-FOR-TESTS-BARBER", "11999990000", null);
        public DisponibilidadeBarbeiro Alvo { get; private set; } = null!;

        public AppDbContext CriarContexto() => new(_options);

        public async Task PrepararAsync(bool inativa = false)
        {
            var other = new Barbeiro("ONLY-FOR-TESTS-OTHER", "11999990001", null);
            Alvo = new DisponibilidadeBarbeiro(Barbeiro.Id, DiaSemana.Segunda,
                TimeSpan.FromHours(8), TimeSpan.FromHours(18));
            if (inativa) Alvo.Atualizar(Alvo.HoraInicio, Alvo.HoraFim, false);
            var sunday = new DisponibilidadeBarbeiro(Barbeiro.Id, DiaSemana.Domingo,
                TimeSpan.FromHours(9), TimeSpan.FromHours(17));
            var anotherBarber = new DisponibilidadeBarbeiro(other.Id, DiaSemana.Segunda,
                TimeSpan.FromHours(7), TimeSpan.FromHours(16));
            await using var context = CriarContexto();
            context.AddRange(Barbeiro, other, Alvo, sunday, anotherBarber);
            await context.SaveChangesAsync();
        }

        public async Task<Estado[]> CapturarAsync()
        {
            await using var context = CriarContexto();
            var rows = await context.DisponibilidadesBarbeiros.AsNoTracking().OrderBy(row => row.Id).ToListAsync();
            return rows.Select(row => new Estado(row.Id, row.BarbeiroId, row.DiaSemana, row.HoraInicio,
                row.HoraFim, row.Ativo, row.CridoEm, row.AtualizadoEm)).ToArray();
        }

        public void Dispose()
        {
            using var context = CriarContexto();
            context.Database.EnsureDeleted();
        }
    }
}
