# efcore-n1-guard

Interceptor EF Core que detecta N+1 queries em tempo de execução, por escopo de DI.
Nenhuma mudança na lógica de negócio — o guard fica invisível no container.

| Ambiente    | Comportamento                                                       |
|-------------|---------------------------------------------------------------------|
| Development | Lança `PerformanceThresholdException` — fail fast, detecta no dev  |
| Production  | `LogCritical` com StackTrace — não interrompe, rastrea para análise |

---

## O problema N+1

Quando você acessa uma propriedade de navegação dentro de um loop sem usar `Include`,
o EF Core dispara uma query SQL para **cada item**:

```csharp
// ❌ 1 query para listar + 1 query POR produto = N+1
var produtos = await db.Products.ToListAsync();
foreach (var p in produtos)
    _ = await db.Categories.FindAsync(p.CategoryId); // SELECT por produto
```

Com 20 produtos, isso gera **21 queries** em vez de 1. Em produção com tabelas grandes,
esse padrão destrói a performance silenciosamente.

```sql
-- O que você escreveu
var produtos = await db.Products.ToListAsync();

-- O que realmente acontece no banco
SELECT * FROM "Products";
SELECT * FROM "Categories" WHERE "Id" = 1;
SELECT * FROM "Categories" WHERE "Id" = 2;
SELECT * FROM "Categories" WHERE "Id" = 3;
-- ... (N vezes)
```

---

## Por que testes unitários não detectam

Testes unitários geralmente mockam o `DbContext` ou usam o provider `InMemory`.
Nenhum dos dois executa SQL real — o N+1 só aparece quando um banco de verdade
(SQLite, PostgreSQL, SQL Server) está envolvido.

Este guard detecta o padrão em **runtime**, no ambiente de desenvolvimento,
onde o custo de uma exceção é zero.

---

## Como funciona

```
HTTP Request / Worker scope
    │
    ▼
ContadorDeQueriesPorEscopo (Scoped — zera a cada novo escopo)
    │
    │  após cada comando SQL (SELECT, INSERT, UPDATE, DELETE)
    ▼
InterceptorDePerformanceN1 (Scoped)
    │
    ├── queries ≤ limite → passthrough
    │
    └── queries > limite
          ├── Development → PerformanceThresholdException  ← fail fast
          └── Production  → ILogger.LogCritical + StackTrace
```

Os dois serviços são **Scoped**: isolados por request HTTP ou por `CreateScope()` em Workers.
O contador zera automaticamente a cada novo escopo — sem estado compartilhado entre requests.

---

## Quick Start

### 1. Copie os 4 arquivos para a camada Infra/Data do seu projeto

```
src/Infra/Data/
├── ContadorDeQueriesPorEscopo.cs
├── InterceptorDePerformanceN1.cs
├── PerformanceThresholdException.cs
└── N1GuardExtensions.cs
```

### 2. Ajuste o namespace e registre no container

```csharp
// Program.cs
builder.Services.AddN1Guard();

builder.Services.AddDbContext<AppDbContext>((sp, options) =>
{
    options.UseSqlite("Data Source=app.db"); // ou UseSqlServer, UseNpgsql, etc.
    options.UseN1Guard(sp);                  // ← conecta o interceptor
});
```

### 3. Rode em Development — o N+1 vai aparecer

```
System.Exception: N+1 detectado: 16 queries no escopo (limite = 15).
Use Include/AsNoTracking e verifique loops com acesso ao DbContext.
```

---

## Corrigindo N+1

```csharp
// ✅ Include — tudo em 1 JOIN, zero queries extras
var produtos = await db.Products
    .Include(p => p.Category)
    .AsNoTracking()
    .ToListAsync();

// ✅ Ou carregue os IDs e faça 1 query Where...In
var ids = produtos.Select(p => p.CategoryId).Distinct();
var categorias = await db.Categories
    .Where(c => ids.Contains(c.Id))
    .ToDictionaryAsync(c => c.Id);
```

---

## Limite configurável

O padrão é **15 queries por escopo**. Para ajustar:

```json
// appsettings.json
{
  "N1Guard": {
    "QueryLimit": 10
  }
}
```

---

## Rodando o sample

```bash
cd sample/N1Guard.Sample
ASPNETCORE_ENVIRONMENT=Development dotnet run
```

| Rota              | O que acontece                                              |
|-------------------|-------------------------------------------------------------|
| `GET /products/bad`  | N+1 — 21 queries → `PerformanceThresholdException` (Dev) |
| `GET /products/good` | `Include` — 1 query → OK                                |

---

## Por que Scoped e não Singleton?

Um Singleton compartilharia o contador entre todos os requests concorrentes:
- Request A incrementa o contador do request B → falsos positivos
- Potencial race condition sem `Interlocked`

Scoped garante isolamento perfeito: um contador por request.

---

## Rodando os testes

```bash
dotnet test
```

Os testes usam SQLite em arquivo temporário (um por caso de teste) e cobrem:
- `Development_Lanca_Excecao_Quando_N1_Detectado`
- `Production_Nao_Lanca_Excecao_Com_N1`
- `Development_Nao_Lanca_Com_Include_Correto`
- `Contador_Incrementa_Thread_Safe`

---

## Inspiração

Implementação extraída do projeto [AfonsoV2 / Hub Afiliado](https://github.com/Pa1loh/AfonsoV2),
onde o guard detectou N+1 em Workers rodando num Orange Pi ARM64 — sem Redis, sem APM pago.

---

## Licença

MIT
