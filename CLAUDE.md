# CLAUDE.md — efcore-n1-guard

## O que é este repositório

Interceptor EF Core que detecta N+1 queries por escopo de DI.
Três arquivos de lógica + um de extensão, zero dependências externas além do EF Core.

---

## Regras críticas para agentes

### Lifetime dos serviços é Scoped — nunca alterar

`ContadorDeQueriesPorEscopo` e `InterceptorDePerformanceN1` **devem ser Scoped**.

| Lifetime   | Problema                                                              |
|------------|-----------------------------------------------------------------------|
| Singleton  | Contador compartilhado entre requests → falsos positivos e race       |
| Transient  | Novo contador por query → nunca acumula, nunca detecta nada           |
| **Scoped** | ✅ Um contador por request/scope — comportamento correto              |

### Quando `PerformanceThresholdException` é lançada

É N+1. **Nunca suprimir ou aumentar o limite sem justificativa.**

1. Ler o StackTrace — identifica o loop culpado
2. Substituir acesso dentro do loop por `.Include()` ou query `Where...In`
3. Adicionar `AsNoTracking()` em queries de leitura pura

```csharp
// ❌ N+1 — 1 query por produto
var produtos = await db.Products.ToListAsync();
foreach (var p in produtos)
    _ = await db.Categories.FindAsync(p.CategoryId);

// ✅ Include — 1 query total
var produtos = await db.Products
    .Include(p => p.Category)
    .AsNoTracking()
    .ToListAsync();
```

### Testes

- Use SQLite em arquivo (não InMemory) para que as queries sejam reais
- Rode com `ASPNETCORE_ENVIRONMENT=Development` para ativar o modo fail-fast
- O seed dos testes deve usar um contexto **sem o interceptor** para não contar queries de bootstrap

### O que não fazer

- Não remova `UseN1Guard(sp)` do `AddDbContext` para "corrigir" uma exceção
- Não aumente `N1Guard:QueryLimit` arbitrariamente — corrija o N+1
- Não registre `InterceptorDePerformanceN1` como Singleton mesmo que o DI avise sobre Scoped em Singleton
