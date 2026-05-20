using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using N1Guard;
using Xunit;

namespace N1Guard.Tests;

// Entidades mínimas para os testes
public sealed class TestCategory { public int Id { get; set; } public string Name { get; set; } = ""; }
public sealed class TestProduct  { public int Id { get; set; } public string Name { get; set; } = ""; public int CategoryId { get; set; } public TestCategory? Category { get; set; } }

public sealed class TestDbContext(DbContextOptions<TestDbContext> options) : DbContext(options)
{
    public DbSet<TestProduct>  Products   => Set<TestProduct>();
    public DbSet<TestCategory> Categories => Set<TestCategory>();
}

public sealed class N1InterceptorTests : IAsyncLifetime
{
    // Arquivo isolado por instância de teste para evitar conflito entre casos
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"n1test_{Guid.NewGuid():N}.db");

    // Cria um ServiceProvider com o ambiente especificado
    private ServiceProvider BuildProvider(string environment)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ASPNETCORE_ENVIRONMENT"] = environment
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddLogging();
        services.AddN1Guard();
        services.AddDbContext<TestDbContext>((sp, opt) =>
        {
            opt.UseSqlite($"Data Source={_dbPath}");
            opt.UseN1Guard(sp);
        });

        return services.BuildServiceProvider();
    }

    public async Task InitializeAsync()
    {
        // Seed sem interceptor — não queremos contar queries de bootstrap
        var opts = new DbContextOptionsBuilder<TestDbContext>()
            .UseSqlite($"Data Source={_dbPath}")
            .Options;

        await using var db = new TestDbContext(opts);
        await db.Database.EnsureCreatedAsync();

        var categories = Enumerable.Range(1, 5)
            .Select(i => new TestCategory { Name = $"Category {i}" })
            .ToList();
        db.Categories.AddRange(categories);
        await db.SaveChangesAsync();

        var products = Enumerable.Range(1, 20)
            .Select(i => new TestProduct
            {
                Name = $"Product {i}",
                CategoryId = categories[(i - 1) % 5].Id
            })
            .ToList();
        db.Products.AddRange(products);
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync()
    {
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Em Development, ultrapassar o limite de queries lança PerformanceThresholdException.
    /// Cenário: 1 query para listar 20 produtos + 20 queries individuais de categoria = 21 total > 15.
    /// </summary>
    [Fact]
    public async Task Development_Lanca_Excecao_Quando_N1_Detectado()
    {
        await using var provider = BuildProvider("Development");
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TestDbContext>();

        var products = await db.Products.AsNoTracking().ToListAsync(); // query #1

        // queries #2 a #21 — deve lançar na query #16 (primeira a ultrapassar o limite 15)
        await Assert.ThrowsAsync<PerformanceThresholdException>(async () =>
        {
            foreach (var p in products)
            {
                await db.Categories
                    .AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == p.CategoryId);
            }
        });
    }

    /// <summary>
    /// Em Production, o N+1 é logado mas não lança exceção.
    /// </summary>
    [Fact]
    public async Task Production_Nao_Lanca_Excecao_Com_N1()
    {
        await using var provider = BuildProvider("Production");
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TestDbContext>();

        var products = await db.Products.AsNoTracking().ToListAsync();

        // Não deve lançar mesmo com 21 queries — apenas LogCritical
        foreach (var p in products)
        {
            await db.Categories
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == p.CategoryId);
        }
    }

    /// <summary>
    /// Include carrega tudo em 1 JOIN — contador nunca ultrapassa o limite.
    /// </summary>
    [Fact]
    public async Task Development_Nao_Lanca_Com_Include_Correto()
    {
        await using var provider = BuildProvider("Development");
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TestDbContext>();

        // 1 única query — nenhuma exceção
        var products = await db.Products
            .Include(p => p.Category)
            .AsNoTracking()
            .ToListAsync();

        foreach (var p in products)
            _ = p.Category?.Name;
    }

    /// <summary>
    /// O contador usa Interlocked.Increment — thread-safe sob concorrência.
    /// </summary>
    [Fact]
    public void Contador_Incrementa_Thread_Safe()
    {
        var contador = new ContadorDeQueriesPorEscopo();

        Parallel.For(0, 100, _ => contador.Incrementar());

        Assert.Equal(100, contador.Total);
    }
}
