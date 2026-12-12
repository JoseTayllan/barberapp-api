using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using BarberApp.Domain.Entities;
using BarberApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BarberApp.IntegrationTests.Identity;

public sealed class RegistrationConsistencyTests
{
    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cadastro_DevePreservarContratoCriarPerfilRoleEVinculo_EPermitirLogin(bool barber)
    {
        await using var scenario = await RegistrationApiScenario.CriarAsync(barber);
        using var result = await scenario.RegisterAsync();
        Assert.Null(result.Failure);
        Assert.NotNull(result.Response);
        Assert.Equal(barber ? HttpStatusCode.Created : HttpStatusCode.OK, result.Response.StatusCode);
        using var body = JsonDocument.Parse(await result.Response.Content.ReadAsStringAsync());
        await using var context = scenario.CriarContexto();
        var user = Assert.Single(await context.Users.AsNoTracking().Where(user => user.Email == scenario.Email).ToListAsync());
        Assert.Equal(scenario.Name, user.NomeCompleto);
        Assert.Equal(scenario.Email, user.UserName);
        var roles = await (from assignment in context.UserRoles
                           join role in context.Roles on assignment.RoleId equals role.Id
                           where assignment.UserId == user.Id
                           select role.Name).ToListAsync();
        Assert.Equal(new[] { scenario.Role }, roles);
        if (barber)
        {
            Assert.Equal(new[] { "barbeiroId", "email", "nome", "telefone", "userId" }, Fields(body.RootElement));
            var profile = Assert.Single(await context.Barbeiros.AsNoTracking().ToListAsync());
            Assert.True(profile.Ativo);
            Assert.Equal(profile.Id, user.BarbeiroId);
            Assert.Equal(profile.Id, body.RootElement.GetProperty("barbeiroId").GetGuid());
            Assert.Equal(user.Id, body.RootElement.GetProperty("userId").GetString());
            Assert.Equal(scenario.Name, profile.Nome);
            Assert.Equal(scenario.Phone, profile.Telefone);
            Assert.NotNull(result.Response.Headers.Location);
            using var getRequest = new HttpRequestMessage(HttpMethod.Get, result.Response.Headers.Location);
            getRequest.Headers.Add("X-API-Key", BarberAppApiFactory.ApiKey);
            using var get = await scenario.Client.SendAsync(getRequest);
            Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        }
        else
        {
            Assert.Equal(new[] { "email", "expiraEm", "nome", "roles", "token" }, Fields(body.RootElement));
            AssertAuth(body.RootElement, scenario, user.Id);
            Assert.Null(user.BarbeiroId);
            var profile = Assert.Single(await context.Clientes.AsNoTracking().Where(client => client.Email == scenario.Email).ToListAsync());
            Assert.Equal(scenario.Name, profile.Nome);
            Assert.Equal(scenario.Phone, profile.Telefone);
        }
        using var login = await scenario.LoginAsync();
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var loginBody = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        AssertAuth(loginBody.RootElement, scenario, user.Id);
        var token = new JwtSecurityTokenHandler().ReadJwtToken(loginBody.RootElement.GetProperty("token").GetString());
        if (barber) Assert.Equal(user.BarbeiroId!.Value.ToString(), Assert.Single(token.Claims, claim => claim.Type == "BarbeiroId").Value);
        else Assert.DoesNotContain(token.Claims, claim => claim.Type == "BarbeiroId");
    }

    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cadastro_NaoDeveDeixarCadastrosParciais_QuandoAtribuicaoDeRoleRetornarFalha(bool barber)
    {
        await using var scenario = await RegistrationApiScenario.CriarAsync(barber, RegistrationFailure.RoleRejected);
        var before = await scenario.CaptureAsync();
        scenario.ArmFailure();
        using var result = await scenario.RegisterAsync();
        Assert.True(scenario.FailureTriggered, "A falha deve ser o IdentityResult da atribuição de role.");
        var after = await scenario.CaptureAsync();
        Assert.Equal(before, after);
        await AssertNoSuccessAsync(result);
    }

    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cadastro_NaoDeveDeixarPerfilNovo_QuandoIdentityRecusarSenha(bool barber)
    {
        await using var scenario = await RegistrationApiScenario.CriarAsync(barber);
        var before = await scenario.CaptureAsync();
        using var result = await scenario.RegisterAsync(password: "ONLYFORTESTSNODIGIT");
        Assert.Null(result.Failure);
        Assert.NotNull(result.Response);
        Assert.Equal(HttpStatusCode.BadRequest, result.Response.StatusCode);
        Assert.Equal(before, await scenario.CaptureAsync());
        await AssertNoSuccessAsync(result);
    }

    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cadastro_DeveDesfazerTodasAsGravacoes_QuandoFalhaOcorrerAposSalvarPerfil(bool barber)
    {
        await using var scenario = await RegistrationApiScenario.CriarAsync(barber, RegistrationFailure.AfterProfileWrite);
        var before = await scenario.CaptureAsync();
        scenario.ArmFailure();
        using var result = await scenario.RegisterAsync();
        Assert.True(scenario.FailureTriggered, "A falha deve ocorrer após o SaveChanges real do perfil.");
        Assert.Equal(before, await scenario.CaptureAsync());
        await AssertNoSuccessAsync(result);
    }

    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cadastro_NaoDeveDeixarPerfil_QuandoGravacaoDoIdentityLancarFalha(bool barber)
    {
        await using var scenario = await RegistrationApiScenario.CriarAsync(barber, RegistrationFailure.BeforeIdentityWrite);
        var before = await scenario.CaptureAsync();
        scenario.ArmFailure();
        using var result = await scenario.RegisterAsync();
        Assert.True(scenario.FailureTriggered, "A falha deve alcançar a escrita do novo ApplicationUser.");
        Assert.Equal(before, await scenario.CaptureAsync());
        await AssertNoSuccessAsync(result);
    }

    [PostgresTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CadastroDuplicado_DevePreservarCadastroAnteriorSemCriarResiduos(bool barber)
    {
        await using var scenario = await RegistrationApiScenario.CriarAsync(barber);
        using (var first = await scenario.RegisterAsync())
        {
            Assert.Null(first.Failure);
            Assert.NotNull(first.Response);
            Assert.Equal(barber ? HttpStatusCode.Created : HttpStatusCode.OK, first.Response.StatusCode);
        }
        var before = await scenario.CaptureAsync();
        using var duplicate = await scenario.RegisterAsync();
        Assert.Null(duplicate.Failure);
        Assert.NotNull(duplicate.Response);
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.Response.StatusCode);
        Assert.Equal(before, await scenario.CaptureAsync());
        await AssertNoSuccessAsync(duplicate);
    }

    [PostgresFact]
    public async Task RegistroCliente_NaoDeveTomarPosseDePerfilAnteriorSemIdentityOuDeixarUsuarioNovo()
    {
        await using var scenario = await RegistrationApiScenario.CriarAsync(barber: false);
        await using (var seed = scenario.CriarContexto())
        {
            seed.Clientes.Add(new Cliente("ONLY-FOR-TESTS-UNLINKED", scenario.Email, "11999990003"));
            await seed.SaveChangesAsync();
        }
        var before = await scenario.CaptureAsync();
        using var result = await scenario.RegisterAsync();
        Assert.Equal(before, await scenario.CaptureAsync());
        await AssertNoSuccessAsync(result);
    }

    [PostgresTheory]
    [InlineData(false, null, null, 401)]
    [InlineData(false, "ONLY-FOR-TESTS-WRONG-API-KEY", null, 403)]
    [InlineData(true, null, "Admin", 401)]
    [InlineData(true, "ONLY-FOR-TESTS-WRONG-API-KEY", "Admin", 403)]
    [InlineData(true, BarberAppApiFactory.ApiKey, null, 401)]
    [InlineData(true, BarberAppApiFactory.ApiKey, "Cliente", 403)]
    [InlineData(true, BarberAppApiFactory.ApiKey, "ONLY-FOR-TESTS-UNKNOWN-ROLE", 403)]
    public async Task Cadastro_DevePreservarBarreirasDeAcessoSemModificarDados(bool barber, string? key, string? role, int status)
    {
        await using var scenario = await RegistrationApiScenario.CriarAsync(barber);
        var before = await scenario.CaptureAsync();
        using var result = await scenario.RegisterAsync(apiKey: key, jwtRole: role);
        Assert.Null(result.Failure);
        Assert.NotNull(result.Response);
        Assert.Equal((HttpStatusCode)status, result.Response.StatusCode);
        Assert.Equal(before, await scenario.CaptureAsync());
        await AssertNoSuccessAsync(result);
    }

    private static string[] Fields(JsonElement element) =>
        element.EnumerateObject().Select(property => property.Name).OrderBy(name => name).ToArray();

    private static void AssertAuth(JsonElement body, RegistrationApiScenario scenario, string userId)
    {
        Assert.Equal(scenario.Email, body.GetProperty("email").GetString());
        Assert.Equal(scenario.Name, body.GetProperty("nome").GetString());
        Assert.Equal(new[] { scenario.Role }, body.GetProperty("roles").EnumerateArray().Select(role => role.GetString()).ToArray());
        Assert.True(body.GetProperty("expiraEm").GetDateTime() > DateTime.UtcNow);
        var token = new JwtSecurityTokenHandler().ReadJwtToken(body.GetProperty("token").GetString());
        Assert.Equal(userId, Assert.Single(token.Claims, claim => claim.Type == ClaimTypes.NameIdentifier).Value);
        Assert.Equal(scenario.Role, Assert.Single(token.Claims, claim => claim.Type == ClaimTypes.Role).Value);
    }

    private static async Task AssertNoSuccessAsync(RegistrationApiScenario.SendResult result)
    {
        if (result.Response is null)
        {
            Assert.NotNull(result.Failure);
            return;
        }
        Assert.False(result.Response.IsSuccessStatusCode, "Cadastro incompleto não pode retornar sucesso.");
        var content = await result.Response.Content.ReadAsStringAsync();
        if (string.IsNullOrWhiteSpace(content)) return;
        try
        {
            using var json = JsonDocument.Parse(content);
            if (json.RootElement.ValueKind == JsonValueKind.Object)
                Assert.DoesNotContain(json.RootElement.EnumerateObject(), property => property.Name.Equals("token", StringComparison.OrdinalIgnoreCase));
        }
        catch (JsonException)
        {
            // O contrato global para erros de infraestrutura ainda não foi escolhido.
        }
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
