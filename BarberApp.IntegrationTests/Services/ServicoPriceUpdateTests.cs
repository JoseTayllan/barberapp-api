using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using BarberApp.Domain.Entities;
using BarberApp.Domain.Enums;
using BarberApp.Infrastructure.Data;
using BarberApp.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace BarberApp.IntegrationTests.Services;

public sealed class ServicoPriceUpdateTests
{
    [Theory]
    [InlineData("0.01")]
    [InlineData("50.99")]
    [InlineData("99999999.99")]
    public async Task AlterarPreco_DevePersistirValorSemArredondar_EPreservarDemaisCampos(string value)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        var price = decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        using var response = await scenario.AlterarAsync(new { preco = price, nome = "Nome forjado", duracaoMinutos = 1 });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        ValidarServico(json.RootElement, scenario.Servico.Id, price);
        using var scope = scenario.Factory.Services.CreateScope();
        var saved = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Servicos.AsNoTracking()
            .SingleAsync(s => s.Id == scenario.Servico.Id);
        Assert.Equal(price, saved.Preco);
        Assert.Equal("Corte de teste", saved.Nome);
        Assert.Equal("Descrição de teste", saved.Descricao);
        Assert.Equal(30, saved.DuracaoMinuto);
        Assert.True(saved.Ativo);
        Assert.NotNull(saved.AtualizadoEm);
        Assert.Equal(DateTimeKind.Utc, saved.AtualizadoEm!.Value.Kind);
        using var catalog = await scenario.ConsultarAsync("/api/servicos");
        ValidarServico(Assert.Single(catalog.RootElement.EnumerateArray()), scenario.Servico.Id, price);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("0.001")]
    [InlineData("40.999")]
    [InlineData("100000000")]
    public async Task AlterarPreco_DeveRecusarValorInvalidoSemModificarServico(string value)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.AlterarBodyAsync("{\"preco\":" + value + "}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await scenario.ValidarSemAlteracaoAsync();
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"preco\":null}")]
    [InlineData("{\"preco\":\"invalido\"}")]
    [InlineData("null")]
    public async Task AlterarPreco_DeveRecusarBodyInvalidoSemModificarServico(string body)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.AlterarBodyAsync(body);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await scenario.ValidarSemAlteracaoAsync();
    }

    [Theory]
    [InlineData("missing-key", 401)]
    [InlineData("invalid-key", 403)]
    [InlineData("missing-jwt", 401)]
    [InlineData("Cliente", 403)]
    [InlineData("Barbeiro", 403)]
    public async Task AlterarPreco_DeveExigirApiKeyJwtEAdmin_SemModificarServico(string identity, int status)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.AlterarAsync(new { preco = 50m }, identity);
        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        await scenario.ValidarSemAlteracaoAsync();
    }

    [Fact]
    public async Task AlterarPreco_DeveRetornar404SemCriarServico_QuandoIdNaoExistir()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.AlterarAsync(new { preco = 50m }, id: Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await scenario.ValidarSemAlteracaoAsync();
    }

    [Fact]
    public async Task AlterarPreco_DeveModificarSomenteServicoSelecionado()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        Guid otherId;
        using (var scope = scenario.Factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var other = new Servico("Outro serviço", 75m, 45);
            context.Servicos.Add(other);
            await context.SaveChangesAsync();
            otherId = other.Id;
        }
        using var response = await scenario.AlterarAsync(new { preco = 50m });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var verification = scenario.Factory.Services.CreateScope();
        var saved = await verification.ServiceProvider.GetRequiredService<AppDbContext>().Servicos.AsNoTracking()
            .SingleAsync(s => s.Id == otherId);
        Assert.Equal(75m, saved.Preco);
        Assert.Null(saved.AtualizadoEm);
    }

    [Fact]
    public async Task AlterarPreco_DevePreservarReservasAnteriores_EAplicarPrecoNovoSomenteANovasReservas()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        var oldId = await scenario.AgendarAsync(10);
        Guid legacyId;
        using (var scope = scenario.Factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var legacy = new Agendamento(scenario.Cliente.Id, scenario.Barbeiro.Id, scenario.Servico.Id,
                DateTime.SpecifyKind(scenario.BookingDay.AddHours(15), DateTimeKind.Utc));
            context.Agendamentos.Add(legacy);
            await context.SaveChangesAsync();
            legacyId = legacy.Id;
        }
        using var updated = await scenario.AlterarAsync(new { preco = 50.99m });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using var oldBooking = await scenario.ConsultarAsync($"/api/agendamentos/{oldId}", "Cliente");
        Assert.Equal(40m, oldBooking.RootElement.GetProperty("precoAgendado").GetDecimal());
        Assert.Equal(50.99m, oldBooking.RootElement.GetProperty("precoServico").GetDecimal());
        Assert.Equal("Pendente", oldBooking.RootElement.GetProperty("status").GetString());
        var nextId = await scenario.AgendarAsync(11);
        using var next = await scenario.ConsultarAsync($"/api/agendamentos/{nextId}", "Cliente");
        Assert.Equal(50.99m, next.RootElement.GetProperty("precoAgendado").GetDecimal());
        using var legacyBooking = await scenario.ConsultarAsync($"/api/agendamentos/{legacyId}", "Cliente");
        Assert.Equal(JsonValueKind.Null, legacyBooking.RootElement.GetProperty("precoAgendado").ValueKind);
        using var list = await scenario.ConsultarAsync("/api/agendamentos", "Cliente");
        Assert.Equal(3, list.RootElement.GetArrayLength());
        Assert.Equal(40m, list.RootElement.EnumerateArray().Single(b => b.GetProperty("id").GetGuid() == oldId)
            .GetProperty("precoAgendado").GetDecimal());
    }

    [Fact]
    public async Task Listar_DevePreservarContratoAtual_QuandoRotaDeEdicaoForAdicionada()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var json = await scenario.ConsultarAsync("/api/servicos");
        ValidarServico(Assert.Single(json.RootElement.EnumerateArray()), scenario.Servico.Id, 40m);
    }

    [Fact]
    public async Task Criar_DevePreservarContratoAtual_QuandoRotaDeEdicaoForAdicionada()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var request = scenario.Request(HttpMethod.Post, "/api/servicos");
        request.Content = JsonContent.Create(new { nome = "Novo corte", preco = 60.99m, duracaoMinutos = 45, descricao = "Novo" });
        using var response = await scenario.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.NotEqual(Guid.Empty, json.RootElement.GetProperty("id").GetGuid());
        Assert.Equal("Novo corte", json.RootElement.GetProperty("nome").GetString());
        Assert.Equal("Novo", json.RootElement.GetProperty("descricao").GetString());
        Assert.Equal(60.99m, json.RootElement.GetProperty("preco").GetDecimal());
        Assert.Equal(45, json.RootElement.GetProperty("duracaoMinutos").GetInt32());
        ValidarCampos(json.RootElement);
    }

    private static void ValidarServico(JsonElement item, Guid id, decimal price)
    {
        Assert.Equal(id, item.GetProperty("id").GetGuid());
        Assert.Equal("Corte de teste", item.GetProperty("nome").GetString());
        Assert.Equal("Descrição de teste", item.GetProperty("descricao").GetString());
        Assert.Equal(price, item.GetProperty("preco").GetDecimal());
        Assert.Equal(30, item.GetProperty("duracaoMinutos").GetInt32());
        ValidarCampos(item);
    }

    private static void ValidarCampos(JsonElement item) => Assert.Equal(
        new[] { "descricao", "duracaoMinutos", "id", "nome", "preco" },
        item.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToArray());

    private sealed class Cenario : IDisposable
    {
        public WebApplicationFactory<BarberApp.API.Controllers.ServicosController> Factory { get; }
        public HttpClient Client { get; }
        public Servico Servico { get; } = new("Corte de teste", 40m, 30, "Descrição de teste");
        public Cliente Cliente { get; } = new("Cliente de teste", "price-update@example.test", "11999990000");
        public Barbeiro Barbeiro { get; } = new("Barbeiro de teste", "11999990001", null);
        public DateTime BookingDay { get; }

        public Cenario()
        {
            var future = DateTime.UtcNow.Date.AddDays(14);
            BookingDay = DateTime.SpecifyKind(future.AddDays(((int)DayOfWeek.Monday - (int)future.DayOfWeek + 7) % 7),
                DateTimeKind.Unspecified);
            var database = $"ServicoPriceUpdate-{Guid.NewGuid()}";
            Factory = new BarberAppApiFactory().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<AppDbContext>();
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(database));
                services.RemoveAll<IHttpClientFactory>();
                services.AddSingleton<IHttpClientFactory>(new ProvedorProibido());
            }));
            Client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        }

        public async Task PrepararAsync()
        {
            using var scope = Factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            context.Servicos.Add(Servico);
            context.Clientes.Add(Cliente);
            context.Barbeiros.Add(Barbeiro);
            context.DisponibilidadesBarbeiros.Add(new DisponibilidadeBarbeiro(Barbeiro.Id, DiaSemana.Segunda,
                TimeSpan.FromHours(8), TimeSpan.FromHours(18)));
            await context.SaveChangesAsync();
        }

        public Task<HttpResponseMessage> AlterarAsync(object body, string identity = "Admin", Guid? id = null) =>
            AlterarBodyAsync(JsonSerializer.Serialize(body), identity, id);

        public async Task<HttpResponseMessage> AlterarBodyAsync(string body, string identity = "Admin", Guid? id = null)
        {
            using var request = Request(HttpMethod.Patch, $"/api/servicos/{id ?? Servico.Id}/preco", identity);
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            return await Client.SendAsync(request);
        }

        public async Task ValidarSemAlteracaoAsync()
        {
            using var scope = Factory.Services.CreateScope();
            var saved = Assert.Single(await scope.ServiceProvider.GetRequiredService<AppDbContext>()
                .Servicos.AsNoTracking().ToListAsync());
            Assert.Equal(Servico.Id, saved.Id);
            Assert.Equal(40m, saved.Preco);
            Assert.Equal("Corte de teste", saved.Nome);
            Assert.Equal("Descrição de teste", saved.Descricao);
            Assert.Equal(30, saved.DuracaoMinuto);
            Assert.True(saved.Ativo);
            Assert.Null(saved.AtualizadoEm);
        }

        public async Task<Guid> AgendarAsync(int hour)
        {
            using var request = Request(HttpMethod.Post, "/api/agendamentos", "Cliente");
            request.Content = JsonContent.Create(new
            {
                barbeiroId = Barbeiro.Id,
                servicoId = Servico.Id,
                dataHora = BookingDay.AddHours(hour),
                observacao = "ONLY-FOR-TESTS-PRICE-UPDATE"
            });
            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return json.RootElement.GetProperty("id").GetGuid();
        }

        public async Task<JsonDocument> ConsultarAsync(string path, string identity = "Admin")
        {
            using var request = Request(HttpMethod.Get, path, identity);
            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        }

        public HttpRequestMessage Request(HttpMethod method, string path, string identity = "Admin")
        {
            var request = new HttpRequestMessage(method, path);
            if (identity != "missing-key") request.Headers.Add("X-API-Key",
                identity == "invalid-key" ? "ONLY-FOR-TESTS-WRONG-KEY" : BarberAppApiFactory.ApiKey);
            if (identity == "missing-jwt") return request;
            var role = identity is "Cliente" or "Barbeiro" ? identity : "Admin";
            var jwt = new JwtSecurityToken(issuer: "BarberApp.IntegrationTests", audience: "BarberApp.IntegrationTests",
                claims: new[] { new Claim(ClaimTypes.Role, role), new Claim(ClaimTypes.Email, Cliente.Email),
                    new Claim(ClaimTypes.NameIdentifier, "ONLY-FOR-TESTS-USER-ID") },
                expires: DateTime.UtcNow.AddMinutes(5),
                signingCredentials: new SigningCredentials(new SymmetricSecurityKey(
                    Encoding.UTF8.GetBytes("integration-tests-secret-key-with-at-least-32-characters")), SecurityAlgorithms.HmacSha256));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(jwt));
            return request;
        }

        public void Dispose()
        {
            Client.Dispose();
            Factory.Dispose();
        }

        private sealed class ProvedorProibido : IHttpClientFactory
        {
            public HttpClient CreateClient(string name) =>
                throw new InvalidOperationException("ONLY-FOR-TESTS-NO-REMOTE-CALL-ALLOWED");
        }
    }
}
