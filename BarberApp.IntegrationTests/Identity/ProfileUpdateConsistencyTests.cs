using System.Net;
using System.Text.Json;
using BarberApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BarberApp.IntegrationTests.Identity;

public sealed class ProfileUpdateConsistencyTests
{
    [PostgresTheory]
    [InlineData("Cliente")]
    [InlineData("Barbeiro")]
    public async Task Atualizar_DevePersistirIdentityEDominioPreservandoContratoEVinculos(string role)
    {
        await using var scenario = await ProfileUpdateApiScenario.CriarAsync(role);
        await AssertSuccessAsync(scenario, forgedMetadata: false);
    }

    [PostgresTheory]
    [InlineData("Cliente")]
    [InlineData("Barbeiro")]
    public async Task Atualizar_DevePreservarDados_QuandoIdentityRetornarFalha(string role)
    {
        await using var scenario = await ProfileUpdateApiScenario.CriarAsync(role, ProfileUpdateFailure.UpdateRejected);
        var before = await scenario.CaptureAsync();
        scenario.ArmFailure();

        using var result = await scenario.UpdateAsync();

        Assert.True(scenario.FailureTriggered, "A recusa deve vir de UserManager.UpdateAsync do alvo.");
        Assert.Null(result.Failure);
        Assert.NotNull(result.Response);
        Assert.Equal(HttpStatusCode.BadRequest, result.Response.StatusCode);
        using var json = JsonDocument.Parse(await result.Response.Content.ReadAsStringAsync());
        Assert.NotEmpty(json.RootElement.GetProperty("erros").EnumerateArray());
        Assert.Equal(before, await scenario.CaptureAsync());
    }

    [PostgresTheory]
    [InlineData("Cliente", "BeforeIdentityWrite")]
    [InlineData("Barbeiro", "BeforeIdentityWrite")]
    [InlineData("Cliente", "AfterIdentityWrite")]
    [InlineData("Barbeiro", "AfterIdentityWrite")]
    [InlineData("Cliente", "BeforeDomainWrite")]
    [InlineData("Barbeiro", "BeforeDomainWrite")]
    [InlineData("Cliente", "AfterDomainWrite")]
    [InlineData("Barbeiro", "AfterDomainWrite")]
    public async Task Atualizar_DevePreservarEstadoAnterior_QuandoGravacaoFalhar(string role, string failure)
    {
        await using var scenario = await ProfileUpdateApiScenario.CriarAsync(role, Enum.Parse<ProfileUpdateFailure>(failure));
        var before = await scenario.CaptureAsync();
        scenario.ArmFailure();

        using var result = await scenario.UpdateAsync();

        Assert.True(scenario.FailureTriggered, "A falha deve ser acionada na etapa de gravação pretendida.");
        Assert.Equal(before, await scenario.CaptureAsync());
        AssertNoSuccess(result);
    }

    [PostgresTheory]
    [InlineData("Cliente")]
    [InlineData("BarbeiroSemVinculo")]
    [InlineData("BarbeiroInexistente")]
    public async Task Atualizar_NaoDeveGravarIdentityOuCriarPerfil_QuandoVinculoObrigatorioEstiverAusente(string missing)
    {
        await using var scenario = await ProfileUpdateApiScenario.CriarAsync(missing == "Cliente" ? "Cliente" : "Barbeiro");
        await scenario.PrepararAusenciaAsync(missing);
        var before = await scenario.CaptureAsync();

        using var result = await scenario.UpdateAsync();

        Assert.Equal(before, await scenario.CaptureAsync());
        AssertNoSuccess(result);
    }

    [PostgresTheory]
    [InlineData(null, true, false, 401)]
    [InlineData("ONLY-FOR-TESTS-WRONG-API-KEY", true, false, 403)]
    [InlineData(BarberAppApiFactory.ApiKey, false, false, 401)]
    [InlineData(BarberAppApiFactory.ApiKey, true, true, 404)]
    public async Task Atualizar_DevePreservarBarreirasEUsuarioInexistente_SemModificarDados(
        string? apiKey, bool jwt, bool unknownUser, int expectedStatus)
    {
        await using var scenario = await ProfileUpdateApiScenario.CriarAsync("Cliente");
        var before = await scenario.CaptureAsync();

        using var result = await scenario.UpdateAsync(apiKey, jwt, unknownUser);

        Assert.Null(result.Failure);
        Assert.NotNull(result.Response);
        Assert.Equal((HttpStatusCode)expectedStatus, result.Response.StatusCode);
        Assert.Equal(before, await scenario.CaptureAsync());
    }

    [PostgresFact]
    public async Task Atualizar_Barbeiro_NaoDeveDeixarIdentityAlterado_QuandoTelefoneExcederLimitePersistido()
    {
        await using var scenario = await ProfileUpdateApiScenario.CriarAsync("Barbeiro");
        var before = await scenario.CaptureAsync();

        using var result = await scenario.UpdateAsync(phone: new string('1', 21));

        Assert.Equal(before, await scenario.CaptureAsync());
        AssertNoSuccess(result);
    }

    [PostgresTheory]
    [InlineData("Cliente")]
    [InlineData("Barbeiro")]
    public async Task Atualizar_DeveIgnorarCamposExtrasEClaimsDeVinculo_EUsarIdentidadeCarregadaDoBanco(string role)
    {
        await using var scenario = await ProfileUpdateApiScenario.CriarAsync(role);
        await AssertSuccessAsync(scenario, forgedMetadata: true);
    }

    [PostgresFact]
    public async Task Atualizar_AdminSemPerfil_DevePreservarComportamentoAtualSemCriarPerfilDeDominio()
    {
        await using var scenario = await ProfileUpdateApiScenario.CriarAsync("Admin");
        var beforeOthers = await scenario.CaptureAsync(onlyOthers: true);

        using var result = await scenario.UpdateAsync();

        Assert.Null(result.Failure);
        Assert.NotNull(result.Response);
        Assert.Equal(HttpStatusCode.OK, result.Response.StatusCode);
        using var put = JsonDocument.Parse(await result.Response.Content.ReadAsStringAsync());
        AssertProfile(put.RootElement, scenario, scenario.NewPhone);
        await using var context = scenario.CriarContexto();
        var saved = await context.Users.AsNoTracking().SingleAsync(user => user.Id == scenario.UserId);
        Assert.Equal(scenario.NewName, saved.NomeCompleto);
        Assert.Null(saved.BarbeiroId);
        Assert.False(await context.Clientes.AnyAsync(client => client.Email == scenario.Email));
        using var get = await scenario.GetAsync();
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var fetched = JsonDocument.Parse(await get.Content.ReadAsStringAsync());
        // Caracterização: Admin não tem telefone de domínio; o PUT ecoa a entrada e GET devolve vazio.
        AssertProfile(fetched.RootElement, scenario, string.Empty);
        Assert.Equal(beforeOthers, await scenario.CaptureAsync(onlyOthers: true));
    }

    private static async Task AssertSuccessAsync(ProfileUpdateApiScenario scenario, bool forgedMetadata)
    {
        var beforeOthers = await scenario.CaptureAsync(onlyOthers: true);
        await using var beforeContext = scenario.CriarContexto();
        var beforeClient = scenario.ClienteId.HasValue
            ? await beforeContext.Clientes.AsNoTracking().SingleAsync(client => client.Id == scenario.ClienteId)
            : null;
        var beforeBarber = scenario.BarbeiroId.HasValue
            ? await beforeContext.Barbeiros.AsNoTracking().SingleAsync(barber => barber.Id == scenario.BarbeiroId)
            : null;

        using var result = await scenario.UpdateAsync(forgedMetadata: forgedMetadata);

        Assert.Null(result.Failure);
        Assert.NotNull(result.Response);
        Assert.Equal(HttpStatusCode.OK, result.Response.StatusCode);
        using var put = JsonDocument.Parse(await result.Response.Content.ReadAsStringAsync());
        AssertProfile(put.RootElement, scenario, scenario.NewPhone);
        await using var context = scenario.CriarContexto();
        var user = await context.Users.AsNoTracking().SingleAsync(user => user.Id == scenario.UserId);
        Assert.Equal(scenario.NewName, user.NomeCompleto);
        Assert.Equal(scenario.Email, user.Email);
        Assert.Equal(scenario.Email, user.UserName);
        Assert.Equal(scenario.BarbeiroId, user.BarbeiroId);
        var roles = await (from assignment in context.UserRoles
                           join role in context.Roles on assignment.RoleId equals role.Id
                           where assignment.UserId == user.Id
                           select role.Name).ToListAsync();
        Assert.Equal(new[] { scenario.Role }, roles);
        if (beforeClient is not null)
        {
            var saved = await context.Clientes.AsNoTracking().SingleAsync(client => client.Id == beforeClient.Id);
            Assert.Equal(scenario.NewName, saved.Nome);
            Assert.Equal(scenario.NewPhone, saved.Telefone);
            Assert.Equal(beforeClient.Email, saved.Email);
            Assert.Equal(beforeClient.CridoEm, saved.CridoEm);
            Assert.NotNull(saved.AtualizadoEm);
            Assert.Equal(DateTimeKind.Utc, saved.AtualizadoEm.Value.Kind);
        }
        else
        {
            Assert.NotNull(beforeBarber);
            var saved = await context.Barbeiros.AsNoTracking().SingleAsync(barber => barber.Id == beforeBarber.Id);
            Assert.Equal(scenario.NewName, saved.Nome);
            Assert.Equal(scenario.NewPhone, saved.Telefone);
            Assert.Equal(beforeBarber.Foto, saved.Foto);
            Assert.Equal(beforeBarber.Ativo, saved.Ativo);
            Assert.Equal(beforeBarber.CridoEm, saved.CridoEm);
            Assert.NotNull(saved.AtualizadoEm);
            Assert.Equal(DateTimeKind.Utc, saved.AtualizadoEm.Value.Kind);
        }
        using var get = await scenario.GetAsync(forgedMetadata);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var fetched = JsonDocument.Parse(await get.Content.ReadAsStringAsync());
        AssertProfile(fetched.RootElement, scenario, scenario.NewPhone);
        using var login = await scenario.LoginAsync();
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var logged = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        Assert.Equal(scenario.NewName, logged.RootElement.GetProperty("nome").GetString());
        Assert.Equal(scenario.Email, logged.RootElement.GetProperty("email").GetString());
        Assert.Equal(new[] { scenario.Role }, logged.RootElement.GetProperty("roles").EnumerateArray()
            .Select(role => role.GetString()).ToArray());
        Assert.Equal(beforeOthers, await scenario.CaptureAsync(onlyOthers: true));
    }

    private static void AssertProfile(JsonElement body, ProfileUpdateApiScenario scenario, string phone)
    {
        Assert.Equal(new[] { "email", "id", "nomeCompleto", "roles", "telefone" },
            body.EnumerateObject().Select(property => property.Name).OrderBy(name => name).ToArray());
        Assert.Equal(scenario.UserId, body.GetProperty("id").GetString());
        Assert.Equal(scenario.Email, body.GetProperty("email").GetString());
        Assert.Equal(scenario.NewName, body.GetProperty("nomeCompleto").GetString());
        Assert.Equal(phone, body.GetProperty("telefone").GetString());
        Assert.Equal(new[] { scenario.Role }, body.GetProperty("roles").EnumerateArray()
            .Select(role => role.GetString()).ToArray());
    }

    private static void AssertNoSuccess(ProfileUpdateApiScenario.SendResult result)
    {
        if (result.Response is null) Assert.NotNull(result.Failure);
        else Assert.False(result.Response.IsSuccessStatusCode, "Atualização incompleta não pode retornar sucesso.");
    }

    private sealed class PostgresTheoryAttribute : TheoryAttribute
    {
        public PostgresTheoryAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("BARBERAPP_TEST_POSTGRES")))
                Skip = "Defina BARBERAPP_TEST_POSTGRES para PostgreSQL isolado; nunca use o banco real.";
        }
    }

    private sealed class PostgresFactAttribute : FactAttribute
    {
        public PostgresFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("BARBERAPP_TEST_POSTGRES")))
                Skip = "Defina BARBERAPP_TEST_POSTGRES para PostgreSQL isolado; nunca use o banco real.";
        }
    }
}
