using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using BarberApp.Application.DTOs;
using BarberApp.Domain.Entities;
using BarberApp.Domain.Interfaces;
using BarberApp.Infrastructure.Data;
using BarberApp.Infrastructure.Repositories;
using BarberApp.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace BarberApp.IntegrationTests.Customers;

public sealed class ClienteCreationErrorPrivacyTests
{
    private const string MensagemGenerica = "Não foi possível cadastrar o cliente.";
    private const string DiagnosticoFicticio = "ONLY-FOR-TESTS-CLIENT-PRIVATE-DIAGNOSTIC";
    private const string CausaFicticia = "ONLY-FOR-TESTS-CLIENT-INNER-DIAGNOSTIC";
    private const string ControleLogger = "ONLY-FOR-TESTS-CLIENT-LOGGER-CONTROL";

    [Theory]
    [InlineData("Testing", "consulta")]
    [InlineData("Development", "consulta")]
    [InlineData("Testing", "inclusao")]
    [InlineData("Development", "inclusao")]
    public async Task Criar_DeveOcultarFalhaInesperada_PreservandoContratoLegado(string ambiente, string falha)
    {
        using var scenario = new Cenario(ambiente, falha);
        await scenario.PrepararAsync();
        using var response = await scenario.CriarAsync();
        scenario.ValidarControleLogger();
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        Assert.Equal(new[] { "mensagem" }, json.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(MensagemGenerica, json.RootElement.GetProperty("mensagem").GetString());
        var headers = string.Join("\n", response.Headers.Concat(response.Content.Headers)
            .Select(header => $"{header.Key}: {string.Join(", ", header.Value)}"));
        foreach (var texto in new[] { body, headers, string.Join("\n", scenario.Logs.Entradas) })
        {
            Assert.DoesNotContain(DiagnosticoFicticio, texto);
            Assert.DoesNotContain(CausaFicticia, texto);
            Assert.DoesNotContain("InvalidOperationException", texto);
            Assert.DoesNotContain("DbUpdateException", texto);
            Assert.DoesNotContain(" at BarberApp.", texto);
        }
        await scenario.ValidarSomentePerfilAnteriorAsync();
        // A falha de inclusão é anterior ao save; isto não é uma prova de rollback após gravação.
    }

    [Fact]
    public async Task Criar_DevePreservar201LocationEPerfilSemIdentity_QuandoApiKeyForValidaESemJwt()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.CriarAsync();
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var id = json.RootElement.GetProperty("id").GetGuid();
        ValidarCliente(json.RootElement, id, scenario.Request);
        var location = Assert.IsType<Uri>(response.Headers.Location);
        var caminho = location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString;
        Assert.Equal($"/api/clientes/{id}", caminho.ToLowerInvariant());
        using var get = await scenario.ObterAsync(location, scenario.Request.Email);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var savedJson = JsonDocument.Parse(await get.Content.ReadAsStringAsync());
        ValidarCliente(savedJson.RootElement, id, scenario.Request);
        Assert.Equal(1, scenario.Observacao.ConsultasEmail);
        Assert.Equal(1, scenario.Observacao.Inclusoes);
        await scenario.ValidarNovoPerfilSemIdentityAsync(id);
    }

    [Fact]
    public async Task Criar_DevePreservar400MensagemEPerfilAnterior_QuandoEmailJaExistir()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        var request = scenario.Request with { Email = scenario.Existente.Email };
        using var response = await scenario.CriarAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await ValidarMensagemAsync(response, "Já existe um cliente com este e-mail.");
        Assert.Equal(1, scenario.Observacao.ConsultasEmail);
        Assert.Equal(0, scenario.Observacao.Inclusoes);
        await scenario.ValidarSomentePerfilAnteriorAsync();
    }

    [Theory]
    [InlineData("nome", "Nome é obrigatório.")]
    [InlineData("email", "Email deve ser um endereço de email válido.")]
    [InlineData("telefone", "Telefone deve conter apenas números.")]
    public async Task Criar_DevePreservarErrosDeValidacao_SemAcessarRepositorio(string campo, string mensagem)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        var request = campo switch
        {
            "nome" => scenario.Request with { Nome = "" },
            "email" => scenario.Request with { Email = "email-invalido" },
            _ => scenario.Request with { Telefone = "119A" }
        };
        using var response = await scenario.CriarAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "erros" }, json.RootElement.EnumerateObject().Select(p => p.Name));
        var erro = Assert.Single(json.RootElement.GetProperty("erros").EnumerateArray());
        Assert.Equal(mensagem, erro.GetString());
        scenario.ValidarSemAcessoDeCriacao();
        await scenario.ValidarSomentePerfilAnteriorAsync();
    }

    [Theory]
    [InlineData("sem-chave", 401)]
    [InlineData("chave-invalida", 403)]
    public async Task Criar_DevePreservarApiKey_SemAcessarRepositorio(string identidade, int status)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.CriarAsync(identidade: identidade);
        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        scenario.ValidarSemAcessoDeCriacao();
        await scenario.ValidarSomentePerfilAnteriorAsync();
    }

    private static async Task ValidarMensagemAsync(HttpResponseMessage response, string mensagem)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "mensagem" }, json.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(mensagem, json.RootElement.GetProperty("mensagem").GetString());
    }

    private static void ValidarCliente(JsonElement body, Guid id, CriarClienteRequest request)
    {
        Assert.Equal(new[] { "email", "id", "nome", "telefone" },
            body.EnumerateObject().Select(p => p.Name).OrderBy(name => name));
        Assert.Equal(id, body.GetProperty("id").GetGuid());
        Assert.Equal(request.Nome, body.GetProperty("nome").GetString());
        Assert.Equal(request.Email, body.GetProperty("email").GetString());
        Assert.Equal(request.Telefone, body.GetProperty("telefone").GetString());
    }

    private sealed class Cenario : IDisposable
    {
        private readonly WebApplicationFactory<BarberApp.API.Controllers.ServicosController> _factory;
        private readonly HttpClient _client;
        private ClientePersistido? _perfilAnterior;
        public Cliente Existente { get; } = new("Perfil existente", "existente@example.test", "11999990001");
        public CriarClienteRequest Request { get; } = new("Cliente de teste", "novo@example.test", "11999990002");
        public ObservacaoRepositorio Observacao { get; } = new();
        public CapturadorLogs Logs { get; } = new();

        public Cenario(string ambiente = "Testing", string falha = "nenhuma")
        {
            var database = $"ClienteCreationPrivacy-{Guid.NewGuid()}";
            _factory = new BarberAppApiFactory(ambiente).WithWebHostBuilder(builder =>
            {
                builder.UseSetting("BootstrapAdmin:Enabled", "false");
                builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["BootstrapAdmin:Enabled"] = "false",
                        ["Logging:LogLevel:Default"] = "Information"
                    }));
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<AppDbContext>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(database));
                    services.RemoveAll<IClienteRepository>();
                    services.AddScoped<IClienteRepository>(provider => new RepositorioObservado(
                        new ClienteRepository(provider.GetRequiredService<AppDbContext>()), Observacao, falha));
                    services.RemoveAll<IHttpClientFactory>();
                    services.AddSingleton<IHttpClientFactory>(new ProvedorHttpProibido());
                    services.AddSingleton<ILoggerProvider>(Logs);
                });
            });
            _client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            _factory.Services.GetRequiredService<ILoggerFactory>()
                .CreateLogger("BarberApp.Tests.Controle").LogWarning("{Controle}", ControleLogger);
        }

        public void ValidarControleLogger() =>
            Assert.Contains(Logs.Entradas, entrada => entrada.Contains(ControleLogger, StringComparison.Ordinal));

        public async Task PrepararAsync()
        {
            using var scope = _factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            context.Clientes.Add(Existente);
            await context.SaveChangesAsync();
            _perfilAnterior = Capturar(Existente);
        }

        public async Task<HttpResponseMessage> CriarAsync(CriarClienteRequest? request = null, string identidade = "valida")
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, "/api/clientes")
            {
                Content = JsonContent.Create(request ?? Request)
            };
            if (identidade != "sem-chave")
                message.Headers.Add("X-API-Key", identidade == "chave-invalida"
                    ? "ONLY-FOR-TESTS-WRONG-KEY" : BarberAppApiFactory.ApiKey);
            // Esta rota pública de perfil legado não recebe JWT e não cria usuário Identity.
            return await EnviarAsync(message);
        }

        public async Task<HttpResponseMessage> ObterAsync(Uri uri, string email)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Add("X-API-Key", BarberAppApiFactory.ApiKey);
            var token = new JwtSecurityToken(issuer: "BarberApp.IntegrationTests", audience: "BarberApp.IntegrationTests",
                claims: new[]
                {
                    new Claim(ClaimTypes.Email, email),
                    new Claim(ClaimTypes.NameIdentifier, "ONLY-FOR-TESTS-USER-ID"),
                    new Claim(ClaimTypes.Role, "Cliente")
                }, expires: DateTime.UtcNow.AddMinutes(5),
                signingCredentials: new SigningCredentials(new SymmetricSecurityKey(
                    Encoding.UTF8.GetBytes("integration-tests-secret-key-with-at-least-32-characters")), SecurityAlgorithms.HmacSha256));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
            return await EnviarAsync(request);
        }

        private async Task<HttpResponseMessage> EnviarAsync(HttpRequestMessage request)
        {
            try
            {
                return await _client.SendAsync(request);
            }
            finally
            {
                using var scope = _factory.Services.CreateScope();
                var saved = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Clientes
                    .AsNoTracking().SingleAsync(cliente => cliente.Id == Existente.Id);
                Assert.Equal(_perfilAnterior, Capturar(saved));
            }
        }

        public void ValidarSemAcessoDeCriacao()
        {
            Assert.Equal(0, Observacao.ConsultasEmail);
            Assert.Equal(0, Observacao.Inclusoes);
        }

        public async Task ValidarSomentePerfilAnteriorAsync()
        {
            using var scope = _factory.Services.CreateScope();
            var rows = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Clientes.AsNoTracking().ToListAsync();
            Assert.Equal(_perfilAnterior, Capturar(Assert.Single(rows)));
        }

        public async Task ValidarNovoPerfilSemIdentityAsync(Guid id)
        {
            using var scope = _factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var rows = await context.Clientes.AsNoTracking().ToListAsync();
            Assert.Equal(2, rows.Count);
            var created = Assert.Single(rows, cliente => cliente.Id == id);
            Assert.Equal(Request.Nome, created.Nome);
            Assert.Equal(Request.Email, created.Email);
            Assert.Equal(Request.Telefone, created.Telefone);
            Assert.Empty(await context.Users.AsNoTracking().Where(user => user.Email == Request.Email).ToListAsync());
        }

        private static ClientePersistido Capturar(Cliente cliente) => new(cliente.Id, cliente.Nome, cliente.Email,
            cliente.Telefone, cliente.CridoEm, cliente.AtualizadoEm);

        public void Dispose()
        {
            _client.Dispose();
            _factory.Dispose();
        }
    }

    private sealed record ClientePersistido(Guid Id, string Nome, string Email, string Telefone,
        DateTime CriadoEm, DateTime? AtualizadoEm);

    private sealed class ObservacaoRepositorio
    {
        private int _consultasEmail;
        private int _inclusoes;
        public int ConsultasEmail => _consultasEmail;
        public int Inclusoes => _inclusoes;
        public void RegistrarConsulta() => Interlocked.Increment(ref _consultasEmail);
        public void RegistrarInclusao() => Interlocked.Increment(ref _inclusoes);
    }

    private sealed class RepositorioObservado(IClienteRepository real, ObservacaoRepositorio observacao, string falha)
        : IClienteRepository
    {
        public Task<Cliente?> ObterPorIdAsync(Guid id) => real.ObterPorIdAsync(id);

        public Task<Cliente?> ObterPorEmailAsync(string email)
        {
            observacao.RegistrarConsulta();
            if (falha == "consulta")
                throw new DbUpdateException("Já existe um cliente com este e-mail.",
                    new InvalidOperationException($"{DiagnosticoFicticio}: {CausaFicticia}"));
            return real.ObterPorEmailAsync(email);
        }

        public Task AdicionarAsync(Cliente cliente)
        {
            observacao.RegistrarInclusao();
            if (falha == "inclusao")
                throw new DbUpdateException(DiagnosticoFicticio, new InvalidOperationException(CausaFicticia));
            return real.AdicionarAsync(cliente);
        }

        public Task AtualizarAsync(Cliente cliente) => real.AtualizarAsync(cliente);
    }

    private sealed class CapturadorLogs : ILoggerProvider
    {
        public ConcurrentQueue<string> Entradas { get; } = new();
        public ILogger CreateLogger(string categoryName) => new LoggerCapturado(Entradas);
        public void Dispose() { }

        private sealed class LoggerCapturado(ConcurrentQueue<string> entradas) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                var valores = state is IEnumerable<KeyValuePair<string, object?>> estrutura
                    ? string.Join(" | ", estrutura.Select(item => $"{item.Key}={item.Value}"))
                    : state?.ToString();
                entradas.Enqueue($"{formatter(state, exception)} | {valores} | {exception}");
            }
        }
    }

    private sealed class ProvedorHttpProibido : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            throw new InvalidOperationException("ONLY-FOR-TESTS-NO-REMOTE-CALL-ALLOWED");
    }
}
