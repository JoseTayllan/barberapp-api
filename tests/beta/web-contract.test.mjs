import assert from "node:assert/strict";
import { createServer } from "node:http";
import { existsSync, readFileSync } from "node:fs";
import { registerHooks, stripTypeScriptTypes } from "node:module";
import path from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { after, before, test } from "node:test";

// Contratos de integração, sem instalar React/Next nem alterar o frontend.
// A alternativa legada executa a configuração de rewrite com origem substituída
// pelo servidor fictício. Isto NÃO é uma execução do servidor Next/renderização.
const root = path.resolve(process.env.BARBERAPP_WEB_ROOT ?? "../barberapp-web");
const sourceRoot = path.join(root, "src");
const privateKey = "ONLY-FOR-TESTS-BETA-SERVER-KEY";
const bearer = "Bearer ONLY-FOR-TESTS-USER-TOKEN";
const originalFetch = globalThis.fetch;
const originalWindow = globalThis.window;
const envNames = ["BARBERAPP_API_BASE_URL", "BARBERAPP_API_KEY", "NEXT_PUBLIC_API_BASE_URL"];
const originalEnv = Object.fromEntries(envNames.map((name) => [name, process.env[name]]));
const requests = [];
let upstream;
let upstreamUrl;

registerHooks({
  resolve(specifier, context, nextResolve) {
    if (specifier.startsWith("@/")) {
      return { url: pathToFileURL(path.join(sourceRoot, `${specifier.slice(2)}.ts`)).href, shortCircuit: true };
    }
    return nextResolve(specifier, context);
  },
  load(url, context, nextLoad) {
    if (url.startsWith("file:") && url.endsWith(".ts")) {
      const filename = fileURLToPath(url);
      const relative = path.relative(root, filename);
      if (relative.startsWith("..") || path.isAbsolute(relative)) throw new Error("Testes só carregam fontes do frontend indicado.");
      return {
        format: "module",
        source: stripTypeScriptTypes(readFileSync(filename, "utf8"), { mode: "strip", sourceUrl: url }),
        shortCircuit: true,
      };
    }
    return nextLoad(url, context);
  },
});

before(async () => {
  assert.ok(existsSync(path.join(root, "next.config.ts")), "Informe BARBERAPP_WEB_ROOT para o frontend existente.");
  upstream = createServer(async (req, res) => {
    const chunks = [];
    for await (const chunk of req) chunks.push(chunk);
    const body = Buffer.concat(chunks).toString("utf8");
    requests.push({ url: req.url, headers: req.headers, body });
    res.setHeader("Content-Type", "application/json");
    if (req.headers["x-api-key"] !== privateKey) {
      res.statusCode = 401;
      res.end(JSON.stringify({ mensagem: "API key ausente no servidor fictício." }));
      return;
    }
    // O gateway deve selecionar headers de resposta, sem expor credenciais.
    res.setHeader("X-API-Key", privateKey);
    res.statusCode = 200;
    res.end(JSON.stringify({ ok: true }));
  });
  await new Promise((resolve, reject) => {
    upstream.once("error", reject);
    upstream.listen(0, "127.0.0.1", resolve);
  });
  upstreamUrl = `http://127.0.0.1:${upstream.address().port}`;
  process.env.BARBERAPP_API_BASE_URL = upstreamUrl;
  process.env.BARBERAPP_API_KEY = privateKey;
  process.env.NEXT_PUBLIC_API_BASE_URL = "/backend";
});

after(async () => {
  globalThis.fetch = originalFetch;
  globalThis.window = originalWindow;
  for (const name of envNames) {
    if (originalEnv[name] === undefined) delete process.env[name];
    else process.env[name] = originalEnv[name];
  }
  if (upstream) {
    upstream.closeAllConnections();
    await new Promise((resolve) => upstream.close(resolve));
  }
});

async function gateway(request, segments) {
  const config = (await import(pathToFileURL(path.join(root, "next.config.ts")).href)).default;
  const configuredRules = typeof config.rewrites === "function" ? await config.rewrites() : [];
  const rules = Array.isArray(configuredRules) ? configuredRules : [
    ...(configuredRules.beforeFiles ?? []), ...(configuredRules.afterFiles ?? []), ...(configuredRules.fallback ?? []),
  ];
  const routeFile = path.join(root, "src/app/backend/[...path]/route.ts");
  if (existsSync(routeFile)) {
    assert.equal(rules.some((rule) => rule.source.startsWith("/backend") || rule.source === "/:path*"), false,
      "O gateway gerenciado não pode coexistir com rewrite alternativo que encaminhe /backend diretamente.");
    const handlers = await import(pathToFileURL(routeFile).href);
    assert.equal(typeof handlers[request.method], "function", `Gateway precisa aceitar ${request.method}.`);
    return handlers[request.method](request, { params: Promise.resolve({ path: segments }) });
  }
  // Execução controlada do encaminhamento definido hoje, sem tocar em5087.
  const legacy = rules.find((rule) => rule.source === "/backend/:path*");
  assert.ok(legacy, "Nem handler nem regra de gateway configurados.");
  const configured = new URL(legacy.destination.replace(":path*", segments.map(encodeURIComponent).join("/")));
  const target = new URL(configured.pathname + new URL(request.url).search, upstreamUrl);
  return originalFetch(target, {
    method: request.method,
    headers: request.headers,
    body: ["GET", "HEAD"].includes(request.method) ? undefined : await request.arrayBuffer(),
    redirect: "manual",
  });
}

for (const [method, segments, payload] of [
  ["GET", ["api", "Agendamentos"], null],
  ["POST", ["api", "Auth", "login"], { email: "beta@example.test", password: "ONLY-FOR-TESTS-PASSWORD" }],
  ["PUT", ["api", "perfil"], { nomeCompleto: "Cliente beta fictício", telefone: "11999990000" }],
  ["PATCH", ["api", "Agendamentos", "00000000-0000-0000-0000-000000000001", "cancelar"], null],
]) test(`gateway ${method} envia chave privada e JWT sem expor chave ao navegador`, async () => {
  requests.length = 0;
  process.env.BARBERAPP_API_KEY = privateKey;
  const apiPath = `/${segments.join("/")}?pagina=1`;
  const request = new Request(`http://localhost/backend${apiPath}`, {
    method,
    headers: payload ? { Authorization: bearer, "Content-Type": "application/json" } : { Authorization: bearer },
    body: payload ? JSON.stringify(payload) : undefined,
  });
  const response = await gateway(request, segments);
  assert.equal(response.status, 200);
  assert.equal(request.headers.has("X-API-Key"), false);
  assert.equal(response.headers.has("X-API-Key"), false);
  assert.equal(requests.length, 1);
  assert.equal(requests[0].headers["x-api-key"], privateKey);
  assert.equal(requests[0].headers.authorization, bearer);
  assert.equal(requests[0].url, apiPath);
  if (payload) assert.deepEqual(JSON.parse(requests[0].body), payload);
  else assert.equal(requests[0].body, "");
  assert.equal((await response.text()).includes(privateKey), false);
});

test("gateway sem configuração falha com503 antes de chamar upstream", async () => {
  requests.length = 0;
  delete process.env.BARBERAPP_API_KEY;
  const response = await gateway(new Request("http://localhost/backend/api/Servicos"), ["api", "Servicos"]);
  assert.equal(response.status, 503);
  assert.equal(requests.length, 0);
});

test("gateway restringe encaminhamento ao namespace da API", async () => {
  requests.length = 0;
  process.env.BARBERAPP_API_KEY = privateKey;
  const response = await gateway(new Request("http://localhost/backend/fora-da-api"), ["fora-da-api"]);
  assert.equal(response.status, 404);
  assert.equal(requests.length, 0);
});

async function apiClient() {
  globalThis.window = { localStorage: { getItem: () => null } };
  return (await import(pathToFileURL(path.join(sourceRoot, "lib/barberapp-api.ts")).href)).barberAppApi;
}

test("formulário apresenta erros conhecidos de validação", async () => {
  const client = await apiClient();
  globalThis.fetch = async () => new Response(JSON.stringify({ erros: ["Nome é obrigatório.", "Telefone inválido."] }), {
    status: 400, headers: { "Content-Type": "application/json" },
  });
  await assert.rejects(client.createServico({ nome: "", preco: 40, duracaoMinutos: 30 }),
    (error) => error.status === 400 && error.message.includes("Nome é obrigatório.") && error.message.includes("Telefone inválido."));
});

test("cliente HTTP preserva mensagem e status existentes", async () => {
  const client = await apiClient();
  globalThis.fetch = async () => new Response(JSON.stringify({ mensagem: "Acesso negado." }), { status: 403 });
  await assert.rejects(client.getServicos(), (error) => error.status === 403 && error.message === "Acesso negado.");
});

test("cancelamento204 é aceito sem tentar ler JSON vazio", async () => {
  const client = await apiClient();
  globalThis.fetch = async () => new Response(null, { status: 204 });
  assert.equal(await client.cancelarAgendamento("ONLY-FOR-TESTS-ID"), null);
});
